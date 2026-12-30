# Trae 对话记录：HWD-RFUM5 mini IC 读卡器 C# 读取

- 导出日期：2026-12-30
- 工作区：`d:\Code\HMI`
- Trae 会话 ID：`6b3222f838b87c004d3539fc`
- 对话主题：使用 C# 读取深圳海威达科技有限公司 mini IC 读卡器 HWD-RFUM5（非 C 款）

---

## 1. 用户需求

> 我电脑接入深圳海威达科技有限公司 mini ic读卡器 产品型号 HWD-RFUM5（非C款）尝试C#读取

---

## 2. 对话正文

### 用户（2026-12-28 16:51）

我电脑接入深圳海威达科技有限公司 mini ic读卡器 产品型号 HWD-RFUM5（非C款）尝试C#读取

### 助手

我先检查工作区和当前机器识别到的 USB/HID 设备。

- 工作区是 `HmiManager.sln`（WPF .NET Framework 4.8 的 HMI 人员管理上位机），之前没有读卡器相关代码。
- 枚举即插即用设备后发现一个新接入的 USB 设备：

```text
USB\VID_7788&PID_1226\20000B900000SM20231201_GD17580
  BusReportedDeviceDesc : HID_Reader_Csm20231201_GD17580
  CompatibleIds         : USB\COMPAT_VID_7788&Class_03&SubClass_01&Prot_01, ...
  Service               : HidUsb

HID\VID_7788&PID_1226\7&2D89A312&0&0000
  FriendlyName          : HID Keyboard Device
  HardwareIds           : HID\VID_7788&UP:0001_U:0006, HID_DEVICE_SYSTEM_KEYBOARD, ...
  Service               : kbdhid
```

- 该设备 USB 类为 `03/01/01`（HID 键盘），只有一个键盘 HID 集合，判断为“模拟键盘楔入”输出卡号的读卡器。
- 系统 COM 端口中没有与之相关的串口设备。
- 尝试用 `CreateFile` 直接打开该 HID 集合做了探测：

```text
PATH: \\?\hid#vid_7788&pid_1226#7&2d89a312&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}\kbd
open RW failed: 5
open R failed: 5
```

  即键盘类 HID 集合不能由用户态以文件方式打开，返回 Win32 错误 5（拒绝访问），需要改用 Raw Input 监听。

- 随后编写并验证了 Raw Input 监听探针（注册 `UsagePage=0x01, Usage=0x06` 键盘设备、`RIDEV_INPUTSINK`），并用合成按键确认能正常收到 `WM_INPUT`。启动后台抓包等待刷卡。

### 助手（等待刷卡提示）

设备已经识别到：`VID_7788&PID_1226`，枚举为 **HID 键盘设备**（键盘楔入式输出）。直接打开该 HID 集合会被系统拒绝（错误 5），需要走系统级 Raw Input 监听。

我已经在后台启动了 Raw Input 抓包（监听 3 分钟）。请现在把 IC 卡在读卡器上刷一下（可以多刷几次），然后回复“已刷”，我就能确认它的输出格式（卡号位数/大小写/结尾回车）并固化成可直接使用的 C# 读取程序。

### 抓包结果（第一轮）

3 分钟内只捕获到笔记本内置键盘（`ACPI#MSFT0001`）的按键，没有 `VID_7788&PID_1226` 读卡器的输出。

### 助手

之前 3 分钟的抓包只收到笔记本内置键盘的按键，没有读卡器任何输出，还不能确定卡号格式。我已用新写的 C# 工具重新启动监听（10 分钟）。

请现在把 IC 卡靠近读卡器刷一下（没反应可以换张卡/调整位置再刷一次），然后回复“已刷”。工具已经可以识别该设备：`tools/HwdRfum5Reader/bin/Release/net48/HwdRfum5Reader.exe`，源码在 `tools/HwdRfum5Reader/Program.cs` 和 `tools/HwdRfum5Reader/Rfum5Reader.cs`。

### 抓包结果（第二轮，成功）

用户刷卡后，工具捕获到两次完整读卡输出（`--verbose` 原始日志见附录 A）：

| 次数 | 卡号（原文） | 长度 | 结束方式 | 总耗时 | 按键间隔 |
| --- | --- | --- | --- | --- | --- |
| 1 | `0839568196` | 10 | 回车（VKey 0x0D） | 117 ms | 约 15 ms |
| 2 | `2583654753` | 10 | 回车（VKey 0x0D） | 119 ms | 约 15 ms |

### 助手（最终交付）

读取已成功。两次刷卡实测结果如下：

- 卡号 A：`0839568196`
- 卡号 B：`2583654753`

**设备行为**

- USB 标识：`VID_7788&PID_1226`，设备描述 `HID_Reader_Csm20231201_GD17580`，标准 HID 键盘。
- 刷卡后约 118 ms 内逐键输出 **10 位十进制卡号**，按键间隔约 15~16 ms，最后发送**回车（VKey 0x0D）**结束。
- 键盘类 HID 集合不能用 `CreateFile` 直接打开（错误 5 / 拒绝访问），所以改用 **Raw Input** 监听，并按 `VID_7788&PID_1226` 过滤设备路径，不依赖窗口焦点，也不受普通键盘输入干扰。

**交付文件**

- 可直接运行：`tools/HwdRfum5Reader/bin/Release/net48/HwdRfum5Reader.exe`（net48，无参数双击运行，监听刷卡直到回车退出）
- 控制台入口：`tools/HwdRfum5Reader/Program.cs`
- 可复用读取类：`tools/HwdRfum5Reader/Rfum5Reader.cs`
- 项目文件：`tools/HwdRfum5Reader/HwdRfum5Reader.csproj`

命令行示例：

```powershell
HwdRfum5Reader.exe --seconds 30 --verbose
```

核心调用方式：

```csharp
using (var reader = new Rfum5Reader())   // 默认 VID_7788 / PID_1226
{
    reader.CardRead += (s, e) => Console.WriteLine("卡号: " + e.RawText);
    reader.Start();   // 后台线程监听 Raw Input
    // ... 业务等待 ...
    reader.Stop();
}
```

---

### 用户（2026-12-30 21:14）

> 上传github，包括trae对话

### 助手

已确认本机 Git 凭据可登录 GitHub 账号 `chenyiming11`，工作区尚未初始化 Git 仓库。

经询问，用户选择：

- GitHub 仓库：**新建 `chenyiming11/HmiManager`（公开）**
- Trae 对话：**导出本次完整对话**（即本文件）

随后初始化仓库、生成 `.gitignore` 与本文档并推送至 GitHub。

---

## 附录 A：刷卡原始日志（`--verbose`）

```text
已发现读卡器设备：
  \\?\HID#VID_7788&PID_1226#7&2d89a312&0&0000#{884b96c3-56ef-11d1-bc8c-00a0c91405dd}

请将 IC 卡靠近读卡器刷卡（无需在此窗口有焦点）...
监听 600 秒后自动退出。
[日志] 按键 VKey=0x30 MakeCode=0x0B 抬起=False 间隔=0ms
[日志] 按键 VKey=0x30 MakeCode=0x0B 抬起=True 间隔=0ms
[日志] 按键 VKey=0x38 MakeCode=0x09 抬起=False 间隔=16ms
[日志] 按键 VKey=0x38 MakeCode=0x09 抬起=True 间隔=0ms
[日志] 按键 VKey=0x33 MakeCode=0x04 抬起=False 间隔=0ms
[日志] 按键 VKey=0x33 MakeCode=0x04 抬起=True 间隔=15ms
[日志] 按键 VKey=0x39 MakeCode=0x0A 抬起=False 间隔=15ms
[日志] 按键 VKey=0x39 MakeCode=0x0A 抬起=True 间隔=16ms
[日志] 按键 VKey=0x35 MakeCode=0x06 抬起=False 间隔=16ms
[日志] 按键 VKey=0x35 MakeCode=0x06 抬起=True 间隔=0ms
[日志] 按键 VKey=0x36 MakeCode=0x07 抬起=False 间隔=15ms
[日志] 按键 VKey=0x36 MakeCode=0x07 抬起=True 间隔=0ms
[日志] 按键 VKey=0x38 MakeCode=0x09 抬起=False 间隔=16ms
[日志] 按键 VKey=0x38 MakeCode=0x09 抬起=True 间隔=0ms
[日志] 按键 VKey=0x31 MakeCode=0x02 抬起=False 间隔=0ms
[日志] 按键 VKey=0x31 MakeCode=0x02 抬起=True 间隔=16ms
[日志] 按键 VKey=0x39 MakeCode=0x0A 抬起=False 间隔=16ms
[日志] 按键 VKey=0x39 MakeCode=0x0A 抬起=True 间隔=15ms
[日志] 按键 VKey=0x36 MakeCode=0x07 抬起=False 间隔=15ms
[日志] 按键 VKey=0x36 MakeCode=0x07 抬起=True 间隔=0ms
[日志] 按键 VKey=0x0D MakeCode=0x1C 抬起=False 间隔=16ms

========== 读卡成功 ==========
卡号(原文) : 0839568196
长度       : 10
结束方式   : 读卡器回车/制表符
按键耗时   : 117 ms
==============================

[日志] 按键 VKey=0x0D MakeCode=0x1C 抬起=True 间隔=0ms
[日志] 按键 VKey=0x32 MakeCode=0x03 抬起=False 间隔=0ms
[日志] 按键 VKey=0x32 MakeCode=0x03 抬起=True 间隔=0ms
[日志] 按键 VKey=0x35 MakeCode=0x06 抬起=False 间隔=0ms
[日志] 按键 VKey=0x35 MakeCode=0x06 抬起=True 间隔=15ms
[日志] 按键 VKey=0x38 MakeCode=0x09 抬起=False 间隔=15ms
[日志] 按键 VKey=0x38 MakeCode=0x09 抬起=True 间隔=16ms
[日志] 按键 VKey=0x33 MakeCode=0x04 抬起=False 间隔=16ms
[日志] 按键 VKey=0x33 MakeCode=0x04 抬起=True 间隔=0ms
[日志] 按键 VKey=0x36 MakeCode=0x07 抬起=False 间隔=15ms
[日志] 按键 VKey=0x36 MakeCode=0x07 抬起=True 间隔=0ms
[日志] 按键 VKey=0x35 MakeCode=0x06 抬起=False 间隔=16ms
[日志] 按键 VKey=0x35 MakeCode=0x06 抬起=True 间隔=0ms
[日志] 按键 VKey=0x34 MakeCode=0x05 抬起=False 间隔=0ms
[日志] 按键 VKey=0x34 MakeCode=0x05 抬起=True 间隔=16ms
[日志] 按键 VKey=0x37 MakeCode=0x08 抬起=False 间隔=16ms
[日志] 按键 VKey=0x37 MakeCode=0x08 抬起=True 间隔=0ms
[日志] 按键 VKey=0x35 MakeCode=0x06 抬起=False 间隔=15ms
[日志] 按键 VKey=0x35 MakeCode=0x06 抬起=True 间隔=0ms
[日志] 按键 VKey=0x33 MakeCode=0x04 抬起=False 间隔=16ms
[日志] 按键 VKey=0x33 MakeCode=0x04 抬起=True 间隔=0ms
[日志] 按键 VKey=0x0D MakeCode=0x1C 抬起=False 间隔=0ms

========== 读卡成功 ==========
卡号(原文) : 2583654753
长度       : 10
结束方式   : 读卡器回车/制表符
按键耗时   : 119 ms
==============================

[日志] 按键 VKey=0x0D MakeCode=0x1C 抬起=True 间隔=0ms
```

## 附录 B：技术要点

1. 设备：深圳海威达科技有限公司 mini IC 读卡器 **HWD-RFUM5（非 C 款）**。
2. USB 标识：`VID_7788` / `PID_1226`，USB 设备描述 `HID_Reader_Csm20231201_GD17580`。
3. HID 接口：Usage Page `0x01`（Generic Desktop），Usage `0x06`（Keyboard），InputReport 为键盘报告；Windows 使用系统自带 `HidUsb` + `hidusb/kbdhid` 驱动，无需安装厂商驱动。
4. 输出格式：10 位十进制数字（保留前导 0） + 回车。
5. 读取方式：`RegisterRawInputDevices`（`RIDEV_INPUTSINK`）+ 隐藏消息窗口 + 设备路径过滤 `vid_7788&pid_1226`；读卡器回车提交，另设 300 ms 空闲超时兜底。
6. 直接在 WPF 窗口用 `PreviewTextInput` / `KeyDown` 也能读到，但受焦点影响；Raw Input 可独立于焦点，且能排除普通键盘。
