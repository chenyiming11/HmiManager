using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using HmiManager.Core.Models;
using HmiManager.Core.Modbus;
using HmiManager.Core.Protocol;

namespace HmiManager.Core.Session
{
    /// <summary>
    /// 一台 HMI 的会话：维护 Modbus TCP 连接、后台轮询 count、串行化全部寄存器事务，
    /// 并提供 读全量 / 新增 / 修改 / 删除 四个高层操作。
    ///
    /// 关键约束：select 窗口 → 读/写参数区的组合不是原子操作，必须全程持有事务锁。
    /// </summary>
    public sealed class HmiDevice : IDisposable
    {
        private const int MaxPersonnelCount = 5000;
        private const int MaxRegistersPerRequest = 120;
        private const int ReconnectDelayMs = 2000;

        private readonly DeviceConfig _config;
        private readonly RegisterMap _map;
        private readonly Func<IModbusChannel> _channelFactory;
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private readonly object _sync = new object();

        private IModbusChannel _channel;
        private CancellationTokenSource _runCts;
        private Task _runTask;

        private volatile List<PersonnelRecord> _cache = new List<PersonnelRecord>();
        private HmiConnectState _state = HmiConnectState.Offline;
        private string _lastError;
        private int? _count;
        private DateTime? _lastSyncTime;
        private bool _forceFullRefresh = true;
        private bool _cacheValid;
        private bool _disposed;

        public HmiDevice(DeviceConfig config, RegisterMap map)
            : this(config, map, () => new ModbusTcpChannel())
        {
        }

        public HmiDevice(DeviceConfig config, RegisterMap map, Func<IModbusChannel> channelFactory)
        {
            if (config == null) throw new ArgumentNullException("config");
            if (map == null) throw new ArgumentNullException("map");
            if (channelFactory == null) throw new ArgumentNullException("channelFactory");
            _config = config;
            _map = map;
            _channelFactory = channelFactory;
        }

        public DeviceConfig Config { get { return _config; } }

        public RegisterMap Map { get { return _map; } }

        public HmiConnectState State
        {
            get { lock (_sync) return _state; }
        }

        public string LastError
        {
            get { lock (_sync) return _lastError; }
        }

        public int? PersonnelCount
        {
            get { lock (_sync) return _count; }
        }

        public DateTime? LastSyncTime
        {
            get { lock (_sync) return _lastSyncTime; }
        }

        /// <summary>最近一次全量读取的人员快照。</summary>
        public IReadOnlyList<PersonnelRecord> Cache { get { return _cache; } }

        public bool IsConnected
        {
            get
            {
                IModbusChannel ch = _channel;
                return ch != null && ch.IsConnected;
            }
        }

        /// <summary>连接状态 / 错误信息变化。</summary>
        public event EventHandler StateChanged;

        /// <summary>人员缓存（全量）变化。</summary>
        public event EventHandler DataChanged;

        /// <summary>操作日志。</summary>
        public event EventHandler<OperationLogEntry> Logged;

        // ------------------------------------------------------------------ 生命周期

        /// <summary>启动后台任务：自动连接、初始全量同步、定时轮询 count、断线重连。</summary>
        public void Start()
        {
            lock (_sync)
            {
                if (_disposed) throw new ObjectDisposedException("HmiDevice");
                if (_runTask != null) return;
                _runCts = new CancellationTokenSource();
                _runTask = Task.Run(() => RunLoopAsync(_runCts.Token));
            }
        }

        public async Task StopAsync()
        {
            CancellationTokenSource cts;
            Task task;
            lock (_sync)
            {
                cts = _runCts;
                task = _runTask;
                _runCts = null;
                _runTask = null;
            }
            if (cts == null) return;

            cts.Cancel();
            try
            {
                if (task != null) await task.ConfigureAwait(false);
            }
            catch
            {
                // 停止过程中的异常忽略
            }
            cts.Dispose();

            DropChannel();
            _cacheValid = false;
            _forceFullRefresh = true;
            SetState(HmiConnectState.Offline, null);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { StopAsync().Wait(3000); } catch { }
            try { _gate.Dispose(); } catch { }
        }

        // ------------------------------------------------------------------ 后台循环

        private async Task RunLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await EnsureConnectedAsync(ct).ConfigureAwait(false);

                    await _gate.WaitAsync(ct).ConfigureAwait(false);
                    try
                    {
                        EnsureConnectedForPoll();
                        int count = await ReadCountCoreAsync(ct).ConfigureAwait(false);
                        bool needFull = _forceFullRefresh || !_cacheValid || count != (PersonnelCount ?? -1);
                        if (needFull)
                        {
                            var sw = Stopwatch.StartNew();
                            SetState(HmiConnectState.Syncing, null);
                            List<PersonnelRecord> records = await ReadAllCoreAsync(count, ct).ConfigureAwait(false);
                            UpdateCache(records, count);
                            _forceFullRefresh = false;
                            EndSyncing();
                            AddLog("轮询刷新", "检测到数量变化，读取全部人员，共 " + records.Count + " 条", true, sw.ElapsedMilliseconds);
                        }
                    }
                    finally
                    {
                        _gate.Release();
                    }

                    await Task.Delay(Math.Max(200, _config.PollIntervalMs), ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    HandleTransportFailure(ex, null, null);
                    try
                    {
                        await Task.Delay(ReconnectDelayMs, ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }
        }

        private async Task EnsureConnectedAsync(CancellationToken ct)
        {
            if (IsConnected) return;

            SetState(HmiConnectState.Connecting, null);
            IModbusChannel channel = _channelFactory();
            try
            {
                int timeout = Math.Max(1000, _map.RequestTimeoutMs * 2);
                await channel.ConnectAsync(_config.Host, _config.Port, timeout, ct).ConfigureAwait(false);
            }
            catch
            {
                try { channel.Dispose(); } catch { }
                throw;
            }

            _channel = channel;
            _forceFullRefresh = true;
            _cacheValid = false;
            SetState(HmiConnectState.Online, null);
            AddLog("连接", "已连接 " + _config.Host + ":" + _config.Port, true, 0);
        }

        // ------------------------------------------------------------------ 公共操作

        /// <summary>手动刷新：强制读取 count 并全量重读人员。</summary>
        public async Task<HmiOperationResult> RefreshAsync(CancellationToken ct = default(CancellationToken))
        {
            var sw = Stopwatch.StartNew();
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                HmiOperationResult fail = EnsureConnectedOrFail("手动刷新", sw);
                if (fail != null) return fail;

                try
                {
                    SetState(HmiConnectState.Syncing, null);
                    int count = await ReadCountCoreAsync(ct).ConfigureAwait(false);
                    List<PersonnelRecord> records = await ReadAllCoreAsync(count, ct).ConfigureAwait(false);
                    UpdateCache(records, count);
                    _forceFullRefresh = false;
                    AddLog("手动刷新", "读取全部人员，共 " + records.Count + " 条", true, sw.ElapsedMilliseconds);
                    return HmiOperationResult.Ok("刷新完成，共 " + records.Count + " 条");
                }
                catch (Exception ex) when (!(ex is OperationCanceledException))
                {
                    return HandleOperationFailure(ex, "手动刷新", sw);
                }
                finally
                {
                    EndSyncing();
                }
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>新增人员：写参数寄存器 → command=新增 → 轮询 result → 全量重读确认。</summary>
        public async Task<HmiOperationResult> AddAsync(IDictionary<string, string> fields, CancellationToken ct = default(CancellationToken))
        {
            Dictionary<string, string> normalized;
            string error;
            if (!RegisterCodec.TryValidateRecord(_map, fields, out normalized, out error))
                return HmiOperationResult.Fail(HmiOperationStatus.ValidationFailed, error);

            var sw = Stopwatch.StartNew();
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                HmiOperationResult fail = EnsureConnectedOrFail("新增人员", sw);
                if (fail != null) return fail;

                try
                {
                    SetState(HmiConnectState.Syncing, null);
                    await WriteParamsCoreAsync(normalized, ct).ConfigureAwait(false);
                    HmiOperationResult cmdResult = await ExecuteCommandCoreAsync(_map.AddCommand, ct).ConfigureAwait(false);
                    if (!cmdResult.Success)
                    {
                        if (cmdResult.Status == HmiOperationStatus.Timeout)
                            await TryResyncCoreAsync(ct).ConfigureAwait(false);
                        AddLog("新增人员", "失败：" + cmdResult.Message, false, sw.ElapsedMilliseconds);
                        return cmdResult;
                    }

                    // 新增成功后全量重读，保证本地缓存与设备索引一致
                    int count = await ReadCountCoreAsync(ct).ConfigureAwait(false);
                    List<PersonnelRecord> records = await ReadAllCoreAsync(count, ct).ConfigureAwait(false);
                    UpdateCache(records, count);
                    AddLog("新增人员", PersonnelRecord.DescribeFields(_map, normalized), true, sw.ElapsedMilliseconds);
                    return HmiOperationResult.Ok("新增成功");
                }
                catch (Exception ex) when (!(ex is OperationCanceledException))
                {
                    return HandleOperationFailure(ex, "新增人员", sw);
                }
                finally
                {
                    EndSyncing();
                }
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>
        /// 修改人员：select → 回读校验唯一键（防覆盖冲突）→ 写参数 → command=修改 → 轮询 result → 回读校验。
        /// </summary>
        public async Task<HmiOperationResult> UpdateAsync(PersonnelRecord original, IDictionary<string, string> updatedFields, CancellationToken ct = default(CancellationToken))
        {
            if (original == null) throw new ArgumentNullException("original");
            Dictionary<string, string> normalized;
            string error;
            if (!RegisterCodec.TryValidateRecord(_map, updatedFields, out normalized, out error))
                return HmiOperationResult.Fail(HmiOperationStatus.ValidationFailed, error);

            var sw = Stopwatch.StartNew();
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                HmiOperationResult fail = EnsureConnectedOrFail("修改人员", sw);
                if (fail != null) return fail;

                try
                {
                    SetState(HmiConnectState.Syncing, null);

                    // 1. 选中该记录并回读，确认设备上的唯一键仍与界面上拿到的快照一致
                    await SelectCoreAsync(original.Index, ct).ConfigureAwait(false);
                    ushort[] currentBlock = await ReadBlockCoreAsync(ct).ConfigureAwait(false);
                    Dictionary<string, string> currentFields = RegisterCodec.DecodeRecord(_map, currentBlock);
                    string keyField = _map.UniqueKeyField;
                    string expectedKey = original.GetField(keyField);
                    string actualKey = GetValue(currentFields, keyField);
                    if (!string.Equals(expectedKey, actualKey, StringComparison.Ordinal))
                    {
                        FieldDefinition keyDef = _map.FindField(keyField);
                        string keyName = keyDef == null ? keyField : keyDef.DisplayName;
                        string msg = "该记录已被触摸屏改动（设备当前" + keyName + "为“" + actualKey + "”，界面为“" + expectedKey + "”），请刷新后重试";
                        AddLog("修改人员", "失败：" + msg, false, sw.ElapsedMilliseconds);
                        return HmiOperationResult.Fail(HmiOperationStatus.Conflict, msg);
                    }

                    // 2. 写参数 → command=修改 → 等待 result
                    await WriteParamsCoreAsync(normalized, ct).ConfigureAwait(false);
                    HmiOperationResult cmdResult = await ExecuteCommandCoreAsync(_map.ModifyCommand, ct).ConfigureAwait(false);
                    if (!cmdResult.Success)
                    {
                        if (cmdResult.Status == HmiOperationStatus.Timeout)
                            await TryResyncCoreAsync(ct).ConfigureAwait(false);
                        AddLog("修改人员", "失败：" + cmdResult.Message, false, sw.ElapsedMilliseconds);
                        return cmdResult;
                    }

                    // 3. 回读校验
                    ushort[] readBackBlock = await ReadBlockCoreAsync(ct).ConfigureAwait(false);
                    Dictionary<string, string> readBack = RegisterCodec.DecodeRecord(_map, readBackBlock);
                    string mismatch = FindMismatch(normalized, readBack);
                    if (mismatch != null)
                    {
                        ReplaceCacheRecord(original.Index, readBack);
                        string msg = "写入后回读校验不一致：" + mismatch;
                        AddLog("修改人员", "失败：" + msg, false, sw.ElapsedMilliseconds);
                        return HmiOperationResult.Fail(HmiOperationStatus.ReadBackMismatch, msg);
                    }

                    ReplaceCacheRecord(original.Index, normalized);
                    AddLog("修改人员", "索引 " + original.Index + "：" + PersonnelRecord.DescribeFields(_map, normalized), true, sw.ElapsedMilliseconds);
                    return HmiOperationResult.Ok("修改成功");
                }
                catch (Exception ex) when (!(ex is OperationCanceledException))
                {
                    return HandleOperationFailure(ex, "修改人员", sw);
                }
                finally
                {
                    EndSyncing();
                }
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>
        /// 删除人员：select → 回读校验唯一键 → command=删除 → 轮询 result → 全量重读（删除后索引会前移）。
        /// </summary>
        public async Task<HmiOperationResult> DeleteAsync(PersonnelRecord original, CancellationToken ct = default(CancellationToken))
        {
            if (original == null) throw new ArgumentNullException("original");

            var sw = Stopwatch.StartNew();
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                HmiOperationResult fail = EnsureConnectedOrFail("删除人员", sw);
                if (fail != null) return fail;

                try
                {
                    SetState(HmiConnectState.Syncing, null);

                    await SelectCoreAsync(original.Index, ct).ConfigureAwait(false);
                    ushort[] currentBlock = await ReadBlockCoreAsync(ct).ConfigureAwait(false);
                    Dictionary<string, string> currentFields = RegisterCodec.DecodeRecord(_map, currentBlock);
                    string keyField = _map.UniqueKeyField;
                    string expectedKey = original.GetField(keyField);
                    string actualKey = GetValue(currentFields, keyField);
                    if (!string.Equals(expectedKey, actualKey, StringComparison.Ordinal))
                    {
                        FieldDefinition keyDef = _map.FindField(keyField);
                        string keyName = keyDef == null ? keyField : keyDef.DisplayName;
                        string msg = "该记录已被触摸屏改动（设备当前" + keyName + "为“" + actualKey + "”，界面为“" + expectedKey + "”），请刷新后重试";
                        AddLog("删除人员", "失败：" + msg, false, sw.ElapsedMilliseconds);
                        return HmiOperationResult.Fail(HmiOperationStatus.Conflict, msg);
                    }

                    HmiOperationResult cmdResult = await ExecuteCommandCoreAsync(_map.DeleteCommand, ct).ConfigureAwait(false);
                    if (!cmdResult.Success)
                    {
                        if (cmdResult.Status == HmiOperationStatus.Timeout)
                            await TryResyncCoreAsync(ct).ConfigureAwait(false);
                        AddLog("删除人员", "失败：" + cmdResult.Message, false, sw.ElapsedMilliseconds);
                        return cmdResult;
                    }

                    // 删除后索引前移，必须全量重读
                    int count = await ReadCountCoreAsync(ct).ConfigureAwait(false);
                    List<PersonnelRecord> records = await ReadAllCoreAsync(count, ct).ConfigureAwait(false);
                    UpdateCache(records, count);
                    AddLog("删除人员", "索引 " + original.Index + "：" + PersonnelRecord.DescribeFields(_map, original.Fields) + "，剩余 " + records.Count + " 条", true, sw.ElapsedMilliseconds);
                    return HmiOperationResult.Ok("删除成功");
                }
                catch (Exception ex) when (!(ex is OperationCanceledException))
                {
                    return HandleOperationFailure(ex, "删除人员", sw);
                }
                finally
                {
                    EndSyncing();
                }
            }
            finally
            {
                _gate.Release();
            }
        }

        // ------------------------------------------------------------------ 底层事务（调用方必须持有事务锁）

        private IModbusChannel RequireChannel()
        {
            IModbusChannel ch = _channel;
            if (ch == null || !ch.IsConnected)
                throw new IOException("设备未连接");
            return ch;
        }

        private void EnsureConnectedForPoll()
        {
            RequireChannel();
        }

        private async Task<int> ReadCountCoreAsync(CancellationToken ct)
        {
            IModbusChannel ch = RequireChannel();
            ushort[] regs = await ch.ReadHoldingRegistersAsync(_config.UnitId, (ushort)_map.CountAddress, 1, _map.RequestTimeoutMs, ct).ConfigureAwait(false);
            int count = regs[0];
            if (count > MaxPersonnelCount)
                throw new IOException("count 寄存器值异常：" + count);
            return count;
        }

        private async Task SelectCoreAsync(int selectValue, CancellationToken ct)
        {
            if (selectValue < 0 || selectValue > 65535)
                throw new ArgumentOutOfRangeException("selectValue", "select 值超出 0~65535：" + selectValue);
            IModbusChannel ch = RequireChannel();
            await ch.WriteSingleRegisterAsync(_config.UnitId, (ushort)_map.SelectAddress, (ushort)selectValue, _map.RequestTimeoutMs, ct).ConfigureAwait(false);
            await SettleDelayAsync(ct).ConfigureAwait(false);
        }

        private async Task<ushort[]> ReadBlockCoreAsync(CancellationToken ct)
        {
            IModbusChannel ch = RequireChannel();
            int start = _map.ParameterStartAddress;
            int total = _map.ParameterRegisterCount;
            var block = new ushort[total];
            int done = 0;
            while (done < total)
            {
                int chunk = Math.Min(MaxRegistersPerRequest, total - done);
                ushort[] part = await ch.ReadHoldingRegistersAsync(_config.UnitId, (ushort)(start + done), (ushort)chunk, _map.RequestTimeoutMs, ct).ConfigureAwait(false);
                Array.Copy(part, 0, block, done, chunk);
                done += chunk;
            }
            return block;
        }

        private async Task<List<PersonnelRecord>> ReadAllCoreAsync(int count, CancellationToken ct)
        {
            var list = new List<PersonnelRecord>(count);
            for (int i = 0; i < count; i++)
            {
                ct.ThrowIfCancellationRequested();
                int selectValue = _map.SelectBaseIndex + i;
                await SelectCoreAsync(selectValue, ct).ConfigureAwait(false);
                ushort[] block = await ReadBlockCoreAsync(ct).ConfigureAwait(false);
                list.Add(new PersonnelRecord
                {
                    Index = selectValue,
                    Fields = RegisterCodec.DecodeRecord(_map, block)
                });
            }
            return list;
        }

        private async Task WriteParamsCoreAsync(Dictionary<string, string> normalizedFields, CancellationToken ct)
        {
            IModbusChannel ch = RequireChannel();
            ushort[] block = RegisterCodec.EncodeRecord(_map, normalizedFields);
            int start = _map.ParameterStartAddress;
            int done = 0;
            while (done < block.Length)
            {
                int chunk = Math.Min(MaxRegistersPerRequest, block.Length - done);
                var part = new ushort[chunk];
                Array.Copy(block, done, part, 0, chunk);
                await ch.WriteMultipleRegistersAsync(_config.UnitId, (ushort)(start + done), part, _map.RequestTimeoutMs, ct).ConfigureAwait(false);
                done += chunk;
            }
            await SettleDelayAsync(ct).ConfigureAwait(false);
        }

        /// <summary>写 command 寄存器并轮询 result 直到完成 / 错误 / 超时。</summary>
        private async Task<HmiOperationResult> ExecuteCommandCoreAsync(ushort command, CancellationToken ct)
        {
            IModbusChannel ch = RequireChannel();
            if (_map.ClearResultBeforeCommand)
            {
                await ch.WriteSingleRegisterAsync(_config.UnitId, (ushort)_map.ResultAddress, 0, _map.RequestTimeoutMs, ct).ConfigureAwait(false);
            }
            await ch.WriteSingleRegisterAsync(_config.UnitId, (ushort)_map.CommandAddress, command, _map.RequestTimeoutMs, ct).ConfigureAwait(false);

            var sw = Stopwatch.StartNew();
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                ushort[] regs = await ch.ReadHoldingRegistersAsync(_config.UnitId, (ushort)_map.ResultAddress, 1, _map.RequestTimeoutMs, ct).ConfigureAwait(false);
                ushort code = regs[0];
                if (code == _map.ResultOk)
                    return HmiOperationResult.Ok("操作完成");
                if (code != 0)
                {
                    string msg;
                    if (_map.ResultErrorMessages == null || !_map.ResultErrorMessages.TryGetValue(code.ToString(), out msg) || string.IsNullOrEmpty(msg))
                        msg = "HMI 返回错误码 " + code;
                    return HmiOperationResult.Fail(HmiOperationStatus.Rejected, msg, code);
                }
                if (sw.ElapsedMilliseconds >= _map.ResultTimeoutMs)
                {
                    return HmiOperationResult.Fail(HmiOperationStatus.Timeout,
                        "等待 HMI 操作结果超时（" + _map.ResultTimeoutMs + " ms 内 result 未返回完成）");
                }
                await Task.Delay(_map.ResultPollIntervalMs, ct).ConfigureAwait(false);
            }
        }

        private async Task SettleDelayAsync(CancellationToken ct)
        {
            if (_map.SettleDelayMs > 0)
                await Task.Delay(_map.SettleDelayMs, ct).ConfigureAwait(false);
        }

        /// <summary>命令超时后尽力全量重读，把缓存恢复成设备真实状态；失败则忽略，由外层标记离线/重连。</summary>
        private async Task TryResyncCoreAsync(CancellationToken ct)
        {
            try
            {
                int count = await ReadCountCoreAsync(ct).ConfigureAwait(false);
                List<PersonnelRecord> records = await ReadAllCoreAsync(count, ct).ConfigureAwait(false);
                UpdateCache(records, count);
            }
            catch
            {
                // 忽略：连接异常会由后续轮询/重连处理
            }
        }

        // ------------------------------------------------------------------ 内部辅助

        private void UpdateCache(List<PersonnelRecord> records, int count)
        {
            _cache = records;
            lock (_sync)
            {
                _count = count;
                _lastSyncTime = DateTime.Now;
                _cacheValid = true;
            }
            Raise(DataChanged);
        }

        private void ReplaceCacheRecord(int index, Dictionary<string, string> fields)
        {
            var old = _cache;
            var list = new List<PersonnelRecord>(old.Count + 1);
            bool replaced = false;
            foreach (PersonnelRecord r in old)
            {
                if (r.Index == index)
                {
                    list.Add(new PersonnelRecord { Index = index, Fields = fields });
                    replaced = true;
                }
                else
                {
                    list.Add(r);
                }
            }
            if (!replaced)
                list.Add(new PersonnelRecord { Index = index, Fields = fields });
            _cache = list;
            Raise(DataChanged);
        }

        private static string GetValue(Dictionary<string, string> fields, string key)
        {
            string v;
            return fields != null && fields.TryGetValue(key, out v) && v != null ? v : string.Empty;
        }

        private string FindMismatch(Dictionary<string, string> expected, Dictionary<string, string> actual)
        {
            var diffs = new List<string>();
            foreach (FieldDefinition f in _map.Fields)
            {
                string e = GetValue(expected, f.Key);
                string a = GetValue(actual, f.Key);
                if (!string.Equals(e, a, StringComparison.Ordinal))
                    diffs.Add((f.DisplayName ?? f.Key) + " 期望“" + e + "”实际“" + a + "”");
            }
            return diffs.Count == 0 ? null : string.Join("；", diffs);
        }

        private HmiOperationResult EnsureConnectedOrFail(string action, Stopwatch sw)
        {
            if (IsConnected) return null;
            AddLog(action, "失败：设备离线", false, sw.ElapsedMilliseconds);
            return HmiOperationResult.Fail(HmiOperationStatus.Offline, "设备离线，请等待重连后再试");
        }

        private HmiOperationResult HandleOperationFailure(Exception ex, string action, Stopwatch sw)
        {
            if (ex is ModbusException)
            {
                AddLog(action, "失败：" + ex.Message, false, sw.ElapsedMilliseconds);
                return HmiOperationResult.Fail(HmiOperationStatus.Rejected, ex.Message);
            }

            bool timedOut = ex is TimeoutException;
            HandleTransportFailure(ex, action, sw);
            return timedOut
                ? HmiOperationResult.Fail(HmiOperationStatus.Timeout, ex.Message)
                : HmiOperationResult.Fail(HmiOperationStatus.TransportError, ex.Message);
        }

        private void HandleTransportFailure(Exception ex, string action, Stopwatch sw)
        {
            HmiConnectState previous;
            lock (_sync) previous = _state;

            DropChannel();
            _forceFullRefresh = true;
            _cacheValid = false;
            SetState(HmiConnectState.Offline, ex.Message);

            // 仅在线/同步中掉线或明确的业务操作失败才记日志，避免重连阶段每 2 秒刷一条
            if (action != null || previous == HmiConnectState.Online || previous == HmiConnectState.Syncing)
                AddLog(action ?? "连接", (action == null ? "断开：" : "失败：") + ex.Message, false, sw == null ? 0 : sw.ElapsedMilliseconds);
        }

        private void DropChannel()
        {
            IModbusChannel ch = _channel;
            _channel = null;
            if (ch != null)
            {
                try { ch.Disconnect(); } catch { }
                try { ch.Dispose(); } catch { }
            }
        }

        private void SetState(HmiConnectState state, string error)
        {
            bool changed;
            lock (_sync)
            {
                changed = _state != state || !string.Equals(_lastError, error, StringComparison.Ordinal);
                _state = state;
                _lastError = error;
            }
            if (changed) Raise(StateChanged);
        }

        /// <summary>同步阶段结束：若仍处于 Syncing 且连接正常则恢复 Online。</summary>
        private void EndSyncing()
        {
            bool changed = false;
            lock (_sync)
            {
                if (_state == HmiConnectState.Syncing && IsConnected)
                {
                    _state = HmiConnectState.Online;
                    _lastError = null;
                    changed = true;
                }
            }
            if (changed) Raise(StateChanged);
        }

        private void AddLog(string action, string detail, bool success, long elapsedMs)
        {
            var entry = new OperationLogEntry
            {
                Time = DateTime.Now,
                DeviceId = _config.Id,
                DeviceName = _config.Name,
                Action = action,
                Detail = detail,
                Success = success,
                ElapsedMs = elapsedMs
            };
            EventHandler<OperationLogEntry> handler = Logged;
            if (handler != null) handler(this, entry);
        }

        private void Raise(EventHandler handler)
        {
            if (handler != null) handler(this, EventArgs.Empty);
        }
    }
}
