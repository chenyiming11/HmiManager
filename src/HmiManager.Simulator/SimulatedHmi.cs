using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HmiManager.Core.Models;
using HmiManager.Core.Protocol;

namespace HmiManager.Simulator
{
    /// <summary>从站异常（带 Modbus 异常码，如 0x02 非法数据地址）。</summary>
    public sealed class SimulatedException : Exception
    {
        public byte ExceptionCode { get; private set; }

        public SimulatedException(byte exceptionCode)
            : base("Simulated exception " + exceptionCode)
        {
            ExceptionCode = exceptionCode;
        }
    }

    /// <summary>
    /// 模拟一台 HMI 触摸屏的窗口式寄存器逻辑：
    /// 写 select → 参数区映射该条记录；写 command(1/2/3) → 新增/修改/删除 → result 写结果码；
    /// count 始终等于当前人员总数。删除后记录前移，索引随之变化。
    /// </summary>
    public sealed class SimulatedHmi
    {
        private readonly object _lock = new object();
        private readonly RegisterMap _map;
        private readonly ushort[] _registers;
        private readonly List<Dictionary<string, string>> _personnel = new List<Dictionary<string, string>>();

        public SimulatedHmi(RegisterMap map, IEnumerable<IDictionary<string, string>> initialPersonnel = null)
        {
            if (map == null) throw new ArgumentNullException("map");
            map.Validate();
            _map = map;

            int space = 64;
            space = Math.Max(space, map.ParameterStartAddress + map.ParameterRegisterCount + 8);
            space = Math.Max(space, new[] { map.SelectAddress, map.CountAddress, map.CommandAddress, map.ResultAddress }.Max() + 8);
            _registers = new ushort[space];

            _registers[_map.SelectAddress] = (ushort)_map.SelectBaseIndex;
            _registers[_map.CommandAddress] = 0;
            _registers[_map.ResultAddress] = 0;

            if (initialPersonnel != null)
            {
                foreach (var fields in initialPersonnel)
                    _personnel.Add(NormalizeOrThrow(fields));
            }
            _registers[_map.CountAddress] = (ushort)_personnel.Count;
            ApplySelectLocked();
        }

        /// <summary>模拟 HMI 扫描/执行命令耗时（ms）；0 表示在写入 command 的同一时刻立即执行。</summary>
        public int CommandProcessingDelayMs { get; set; }

        public bool LogToConsole { get; set; }

        /// <summary>记录数上限，对应 HMI 的 result=8（真实 HMI 为 10000 笔）。</summary>
        public int MaxRecords { get; set; } = 10000;

        public RegisterMap Map { get { return _map; } }

        public int RegisterSpace { get { return _registers.Length; } }

        public ushort[] ReadRegisters(ushort start, ushort count)
        {
            lock (_lock)
            {
                var result = new ushort[count];
                for (int i = 0; i < count; i++)
                {
                    int addr = start + i;
                    if (addr < 0 || addr >= _registers.Length)
                        throw new SimulatedException(0x02);
                    result[i] = _registers[addr];
                }
                return result;
            }
        }

        public void WriteRegisters(ushort start, ushort[] values)
        {
            if (values == null) return;
            lock (_lock)
            {
                bool selectWritten = false;
                bool commandWritten = false;
                ushort commandValue = 0;

                for (int i = 0; i < values.Length; i++)
                {
                    int addr = start + i;
                    if (addr < 0 || addr >= _registers.Length)
                        throw new SimulatedException(0x02);
                    _registers[addr] = values[i];
                    if (addr == _map.SelectAddress) selectWritten = true;
                    if (addr == _map.CommandAddress)
                    {
                        commandWritten = true;
                        commandValue = values[i];
                    }
                }

                if (selectWritten && !commandWritten)
                    ApplySelectLocked();

                if (commandWritten && commandValue != 0)
                {
                    // HMI 收到命令后立即把 command 清零，并在收到瞬间锁存 select 与参数区快照
                    _registers[_map.CommandAddress] = 0;
                    CommandContext ctx = CaptureCommandLocked(commandValue);
                    if (CommandProcessingDelayMs <= 0)
                    {
                        ExecuteCommandLocked(ctx);
                    }
                    else
                    {
                        Task.Delay(CommandProcessingDelayMs).ContinueWith(_ =>
                        {
                            lock (_lock) ExecuteCommandLocked(ctx);
                        });
                    }
                }
            }
        }

        /// <summary>
        /// 模拟“有人在触摸屏本地改人员表”：直接替换人员列表并刷新 count。
        /// 供测试轮询自动发现变化使用。
        /// </summary>
        public void ReplacePersonnelFromPanel(IEnumerable<IDictionary<string, string>> records)
        {
            lock (_lock)
            {
                _personnel.Clear();
                if (records != null)
                {
                    foreach (var fields in records)
                        _personnel.Add(NormalizeOrThrow(fields));
                }
                _registers[_map.CountAddress] = (ushort)_personnel.Count;
                int idx = _registers[_map.SelectAddress] - _map.SelectBaseIndex;
                if (idx >= _personnel.Count)
                    _registers[_map.SelectAddress] = (ushort)(_map.SelectBaseIndex + Math.Max(0, _personnel.Count - 1));
                ApplySelectLocked();
                Trace("面板本地修改人员表，当前 " + _personnel.Count + " 条");
            }
        }

        // ------------------------------------------------------------------ 内部逻辑（需持有 _lock）

        private sealed class CommandContext
        {
            public ushort Command;
            public ushort SelectValue;
            public Dictionary<string, string> Params;
        }

        /// <summary>模拟 HMI 扫描到 command 的瞬间：同时锁存 select 与参数区内容，后续执行不受窗口变化影响。</summary>
        private CommandContext CaptureCommandLocked(ushort cmd)
        {
            return new CommandContext
            {
                Command = cmd,
                SelectValue = _registers[_map.SelectAddress],
                Params = ReadParamsLocked()
            };
        }

        private void ExecuteCommandLocked(CommandContext ctx)
        {
            string keyField = _map.UniqueKeyField;

            if (ctx.Command == _map.AddCommand)
            {
                Dictionary<string, string> fields = ctx.Params;
                string key = Get(fields, keyField);
                // 与真实 HMI 配方库一致：不校验唯一键，只校验数据范围与记录上限
                if (!FieldsValid(fields))
                {
                    SetResult(64);
                    Trace("命令 新增 拒绝：数值超出数据范围限制");
                    return;
                }
                if (_personnel.Count >= MaxRecords)
                {
                    SetResult(8);
                    Trace("命令 新增 拒绝：记录达到上限（" + MaxRecords + " 笔）");
                    return;
                }
                _personnel.Add(fields);
                _registers[_map.CountAddress] = (ushort)_personnel.Count;
                SetResult(_map.ResultOk);
                Trace("命令 新增 成功：" + _map.UniqueKeyField + "=" + key + "，总数 " + _personnel.Count);
                return;
            }

            if (ctx.Command == _map.ModifyCommand)
            {
                int idx = ctx.SelectValue - _map.SelectBaseIndex;
                if (idx < 0 || idx >= _personnel.Count)
                {
                    SetResult(2);
                    Trace("命令 修改 拒绝：选择的记录不存在，索引 " + idx);
                    return;
                }
                Dictionary<string, string> fields = ctx.Params;
                string key = Get(fields, keyField);
                if (!FieldsValid(fields))
                {
                    SetResult(64);
                    Trace("命令 修改 拒绝：数值超出数据范围限制");
                    return;
                }
                _personnel[idx] = fields;
                ApplySelectLocked();
                SetResult(_map.ResultOk);
                Trace("命令 修改 成功：索引 " + idx + "，" + keyField + "=" + key);
                return;
            }

            if (ctx.Command == _map.DeleteCommand)
            {
                int idx = ctx.SelectValue - _map.SelectBaseIndex;
                if (idx < 0 || idx >= _personnel.Count)
                {
                    SetResult(2);
                    Trace("命令 删除 拒绝：选择的记录不存在，索引 " + idx);
                    return;
                }
                string key = Get(_personnel[idx], keyField);
                _personnel.RemoveAt(idx);
                _registers[_map.CountAddress] = (ushort)_personnel.Count;
                // 后面的记录前移；若 select 已越界则回退到最后一条有效记录
                int cur = _registers[_map.SelectAddress] - _map.SelectBaseIndex;
                if (cur >= _personnel.Count)
                    cur = Math.Max(0, _personnel.Count - 1);
                _registers[_map.SelectAddress] = (ushort)(_map.SelectBaseIndex + cur);
                ApplySelectLocked();
                SetResult(_map.ResultOk);
                Trace("命令 删除 成功：索引 " + idx + "，" + keyField + "=" + key + "，总数 " + _personnel.Count);
                return;
            }

            SetResult(4);
            Trace("命令 " + ctx.Command + " 不支持");
        }

        private void ApplySelectLocked()
        {
            int start = _map.ParameterStartAddress;
            int total = _map.ParameterRegisterCount;
            for (int i = 0; i < total; i++)
                _registers[start + i] = 0;

            int idx = _registers[_map.SelectAddress] - _map.SelectBaseIndex;
            if (idx < 0 || idx >= _personnel.Count)
                return;

            ushort[] block = RegisterCodec.EncodeRecord(_map, _personnel[idx]);
            Array.Copy(block, 0, _registers, start, total);
        }

        private Dictionary<string, string> ReadParamsLocked()
        {
            int start = _map.ParameterStartAddress;
            int total = _map.ParameterRegisterCount;
            var block = new ushort[total];
            Array.Copy(_registers, start, block, 0, total);
            return RegisterCodec.DecodeRecord(_map, block);
        }

        private bool FieldsValid(Dictionary<string, string> fields)
        {
            foreach (FieldDefinition f in _map.Fields)
            {
                string norm;
                string err;
                if (!RegisterCodec.TryNormalize(f, Get(fields, f.Key), out norm, out err))
                    return false;
            }
            return true;
        }

        private int FindIndexByKeyLocked(string keyField, string keyValue)
        {
            for (int i = 0; i < _personnel.Count; i++)
            {
                if (string.Equals(Get(_personnel[i], keyField), keyValue, StringComparison.Ordinal))
                    return i;
            }
            return -1;
        }

        private Dictionary<string, string> NormalizeOrThrow(IDictionary<string, string> fields)
        {
            Dictionary<string, string> normalized;
            string error;
            if (!RegisterCodec.TryValidateRecord(_map, fields, out normalized, out error))
                throw new ArgumentException("模拟器初始人员数据非法：" + error);
            return normalized;
        }

        private void SetResult(ushort code)
        {
            _registers[_map.ResultAddress] = code;
        }

        private static string Get(IDictionary<string, string> fields, string key)
        {
            string v;
            return fields != null && fields.TryGetValue(key, out v) && v != null ? v : string.Empty;
        }

        private void Trace(string message)
        {
            if (LogToConsole)
                Console.WriteLine("[" + DateTime.Now.ToString("HH:mm:ss.fff") + "] [HMI] " + message);
        }
    }
}
