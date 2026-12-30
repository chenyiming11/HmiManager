using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace HwdRfum5Reader
{
    /// <summary>刷卡完成事件参数。</summary>
    public sealed class CardReadEventArgs : EventArgs
    {
        /// <summary>读卡器输出的原始字符串（如 10 位十进制卡号）。</summary>
        public string RawText { get; set; }

        /// <summary>true 表示由读卡器发出的回车/制表符结束；false 表示按键间隔超时结束。</summary>
        public bool TerminatedByKey { get; set; }

        /// <summary>从第一个按键到结束的耗时（毫秒）。</summary>
        public long DurationMs { get; set; }

        /// <summary>来源设备路径。</summary>
        public string DeviceName { get; set; }
    }

    /// <summary>
    /// HWD-RFUM5 mini IC 读卡器（VID_7788 / PID_1226）读取器。
    /// 该读卡器在 Windows 下枚举为 USB HID 键盘，刷卡时逐个“敲出”卡号。
    /// 键盘类 HID 集合无法用 CreateFile 直接打开（系统返回 ERROR_ACCESS_DENIED），
    /// 因此这里用 Raw Input 监听键盘输入，并按设备路径过滤出读卡器。
    /// </summary>
    public sealed class Rfum5Reader : IDisposable
    {
        private const uint WM_INPUT = 0x00FF;
        private const uint WM_TIMER = 0x0113;
        private const uint WM_CLOSE = 0x0010;
        private const uint WM_DESTROY = 0x0002;
        private const uint RID_INPUT = 0x10000003;
        private const uint RIDI_DEVICENAME = 0x20000007;
        private const uint RIDEV_INPUTSINK = 0x00000100;
        private const uint RIM_TYPEKEYBOARD = 1;
        private const int GWLP_WNDPROC = -4;
        private const int IdleTimerId = 1;
        private const int GapTimeoutMs = 300;

        private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUTDEVICE
        {
            public ushort usUsagePage;
            public ushort usUsage;
            public uint dwFlags;
            public IntPtr hwndTarget;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUTHEADER
        {
            public uint dwType;
            public uint dwSize;
            public IntPtr hDevice;
            public IntPtr wParam;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWKEYBOARD
        {
            public ushort MakeCode;
            public ushort Flags;
            public ushort Reserved;
            public ushort VKey;
            public uint Message;
            public uint ExtraInformation;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUTKEYBOARD
        {
            public RAWINPUTHEADER header;
            public RAWKEYBOARD keyboard;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUTDEVICELIST
        {
            public IntPtr hDevice;
            public uint dwType;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowEx(uint exStyle, string className, string windowName, uint style,
            int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

        [DllImport("user32.dll")]
        private static extern IntPtr DefWindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        private static extern IntPtr SetWindowLongPtr64(IntPtr hwnd, int index, IntPtr newValue);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
        private static extern int SetWindowLong32(IntPtr hwnd, int index, int newValue);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint numDevices, uint size);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetRawInputData(IntPtr rawInput, uint command, IntPtr data, ref uint size, uint headerSize);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, IntPtr data, ref uint size);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetRawInputDeviceList(IntPtr deviceList, ref uint numDevices, uint size);

        [DllImport("user32.dll")]
        private static extern IntPtr SetTimer(IntPtr hwnd, IntPtr id, uint elapse, IntPtr timerProc);

        [DllImport("user32.dll")]
        private static extern bool KillTimer(IntPtr hwnd, IntPtr id);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);

        [DllImport("user32.dll")]
        private static extern bool TranslateMessage(ref MSG msg);

        [DllImport("user32.dll")]
        private static extern IntPtr DispatchMessage(ref MSG msg);

        [DllImport("user32.dll")]
        private static extern bool PostQuitMessage(int exitCode);

        private readonly ushort _vendorId;
        private readonly ushort _productId;
        private readonly WndProcDelegate _wndProc;
        private readonly Dictionary<IntPtr, string> _deviceNames = new Dictionary<IntPtr, string>();
        private readonly StringBuilder _buffer = new StringBuilder();
        private readonly Stopwatch _swipeClock = new Stopwatch();

        private Thread _thread;
        private IntPtr _hwnd;
        private long _lastKeyTick;
        private bool _hasPending;
        private bool _disposed;

        /// <summary>刷卡完成（在后台线程触发）。</summary>
        public event EventHandler<CardReadEventArgs> CardRead;

        /// <summary>调试/诊断日志（按键、设备匹配等，在后台线程触发）。</summary>
        public event Action<string> Log;

        public Rfum5Reader(ushort vendorId = 0x7788, ushort productId = 0x1226)
        {
            _vendorId = vendorId;
            _productId = productId;
            _wndProc = WindowProc;
        }

        /// <summary>匹配当前 VID/PID 的 HID 键盘设备路径。</summary>
        public IList<string> GetMatchingDeviceNames()
        {
            var result = new List<string>();
            uint count = 0;
            uint itemSize = (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICELIST));
            if (GetRawInputDeviceList(IntPtr.Zero, ref count, itemSize) != 0 || count == 0)
                return result;

            IntPtr list = Marshal.AllocHGlobal((int)(count * itemSize));
            try
            {
                uint actual = count;
                if (GetRawInputDeviceList(list, ref actual, itemSize) == uint.MaxValue)
                    return result;
                for (int i = 0; i < actual; i++)
                {
                    var item = (RAWINPUTDEVICELIST)Marshal.PtrToStructure(
                        new IntPtr(list.ToInt64() + i * itemSize), typeof(RAWINPUTDEVICELIST));
                    if (item.dwType != RIM_TYPEKEYBOARD) continue;
                    string name = GetDeviceName(item.hDevice);
                    if (IsTargetDevice(name)) result.Add(name);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(list);
            }
            return result;
        }

        public void Start()
        {
            if (_disposed) throw new ObjectDisposedException("Rfum5Reader");
            if (_thread != null) return;

            var ready = new ManualResetEventSlim(false);
            _thread = new Thread(() => RunMessageLoop(ready));
            _thread.IsBackground = true;
            _thread.Name = "Rfum5Reader";
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            ready.Wait(3000);
        }

        public void Stop()
        {
            IntPtr hwnd = _hwnd;
            if (hwnd != IntPtr.Zero) PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            Thread thread = _thread;
            if (thread != null && thread.IsAlive) thread.Join(3000);
            _thread = null;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
        }

        private void RunMessageLoop(ManualResetEventSlim ready)
        {
            try
            {
                _hwnd = CreateWindowEx(0, "STATIC", "Rfum5Reader", 0, 0, 0, 0, 0,
                    IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                if (_hwnd == IntPtr.Zero)
                {
                    RaiseLog("创建消息窗口失败，Win32 错误码 " + Marshal.GetLastWin32Error());
                    return;
                }

                IntPtr proc = Marshal.GetFunctionPointerForDelegate(_wndProc);
                if (IntPtr.Size == 8) SetWindowLongPtr64(_hwnd, GWLP_WNDPROC, proc);
                else SetWindowLong32(_hwnd, GWLP_WNDPROC, proc.ToInt32());

                var device = new RAWINPUTDEVICE
                {
                    usUsagePage = 0x01,
                    usUsage = 0x06,
                    dwFlags = RIDEV_INPUTSINK,
                    hwndTarget = _hwnd
                };
                if (!RegisterRawInputDevices(new[] { device }, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE))))
                    RaiseLog("注册 Raw Input 失败，Win32 错误码 " + Marshal.GetLastWin32Error());
            }
            finally
            {
                ready.Set();
            }

            MSG msg;
            while (GetMessage(out msg, IntPtr.Zero, 0, 0))
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
            _hwnd = IntPtr.Zero;
        }

        private IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (msg == WM_INPUT)
            {
                ProcessRawInput(lParam);
            }
            else if (msg == WM_TIMER)
            {
                if (wParam == new IntPtr(IdleTimerId))
                {
                    KillTimer(hwnd, new IntPtr(IdleTimerId));
                    if (_hasPending) EmitCard(false);
                }
            }
            else if (msg == WM_DESTROY)
            {
                PostQuitMessage(0);
            }
            return DefWindowProc(hwnd, msg, wParam, lParam);
        }

        private void ProcessRawInput(IntPtr rawInputHandle)
        {
            uint headerSize = (uint)Marshal.SizeOf(typeof(RAWINPUTHEADER));
            uint size = 0;
            GetRawInputData(rawInputHandle, RID_INPUT, IntPtr.Zero, ref size, headerSize);
            if (size == 0) return;

            IntPtr buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (GetRawInputData(rawInputHandle, RID_INPUT, buffer, ref size, headerSize) != size)
                    return;
                var data = (RAWINPUTKEYBOARD)Marshal.PtrToStructure(buffer, typeof(RAWINPUTKEYBOARD));
                if (data.header.dwType != RIM_TYPEKEYBOARD) return;

                string name = GetDeviceName(data.header.hDevice);
                if (!IsTargetDevice(name)) return;
                _lastDeviceName = name;

                RAWINPUTKEYBOARD k = data;
                bool isKeyUp = (k.keyboard.Flags & 0x01) != 0;
                long now = Environment.TickCount;
                long gap = _hasPending ? unchecked((uint)(now - _lastKeyTick)) : 0;
                if (_hasPending && gap > GapTimeoutMs) EmitCard(false);

                RaiseLog(string.Format("按键 VKey=0x{0:X2} MakeCode=0x{1:X2} 抬起={2} 间隔={3}ms",
                    k.keyboard.VKey, k.keyboard.MakeCode, isKeyUp, gap));
                if (isKeyUp) return;

                _lastKeyTick = now;
                if (k.keyboard.VKey == 0x0D || k.keyboard.VKey == 0x09)
                {
                    if (_hasPending) EmitCard(true);
                    return;
                }

                char ch;
                if (TryMapKey(k.keyboard.VKey, out ch))
                {
                    if (!_hasPending)
                    {
                        _hasPending = true;
                        _swipeClock.Restart();
                    }
                    _buffer.Append(ch);
                    SetTimer(hwnd: _hwnd, id: new IntPtr(IdleTimerId), elapse: GapTimeoutMs, timerProc: IntPtr.Zero);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private static bool TryMapKey(ushort vKey, out char ch)
        {
            ch = '\0';
            if (vKey >= 0x30 && vKey <= 0x39) { ch = (char)vKey; return true; }
            if (vKey >= 0x41 && vKey <= 0x5A) { ch = (char)vKey; return true; }
            if (vKey >= 0x60 && vKey <= 0x69) { ch = (char)('0' + (vKey - 0x60)); return true; }
            switch (vKey)
            {
                case 0x20: ch = ' '; return true;
                case 0xBD: ch = '-'; return true;
                case 0xBE: ch = '.'; return true;
                case 0xBA: ch = ';'; return true;
                case 0xBF: ch = '/'; return true;
                case 0xBB: ch = '='; return true;
                case 0xBC: ch = ','; return true;
                default: return false;
            }
        }

        private void EmitCard(bool terminatedByKey)
        {
            KillTimer(_hwnd, new IntPtr(IdleTimerId));
            string text = _buffer.ToString();
            long duration = _swipeClock.ElapsedMilliseconds;
            _buffer.Clear();
            _hasPending = false;
            if (text.Length == 0) return;

            var handler = CardRead;
            if (handler != null)
            {
                handler(this, new CardReadEventArgs
                {
                    RawText = text,
                    TerminatedByKey = terminatedByKey,
                    DurationMs = duration,
                    DeviceName = _lastDeviceName
                });
            }
        }

        private string _lastDeviceName = string.Empty;

        private string GetDeviceName(IntPtr device)
        {
            string name;
            if (_deviceNames.TryGetValue(device, out name)) return name;

            uint size = 0;
            GetRawInputDeviceInfo(device, RIDI_DEVICENAME, IntPtr.Zero, ref size);
            if (size > 0)
            {
                IntPtr buffer = Marshal.AllocHGlobal((int)size * 2);
                try
                {
                    if (GetRawInputDeviceInfo(device, RIDI_DEVICENAME, buffer, ref size) != uint.MaxValue)
                        name = Marshal.PtrToStringUni(buffer);
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            if (name == null) name = string.Empty;
            _deviceNames[device] = name;
            return name;
        }

        private bool IsTargetDevice(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string expected = string.Format("vid_{0:x4}&pid_{1:x4}", _vendorId, _productId);
            return name.IndexOf(expected, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void RaiseLog(string message)
        {
            var handler = Log;
            if (handler != null) handler(message);
        }
    }
}
