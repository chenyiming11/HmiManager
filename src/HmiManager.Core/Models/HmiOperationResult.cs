namespace HmiManager.Core.Models
{
    /// <summary>一次新增/修改/删除/刷新操作的结果。</summary>
    public sealed class HmiOperationResult
    {
        public bool Success { get; private set; }

        public HmiOperationStatus Status { get; private set; }

        /// <summary>HMI result 寄存器返回值（仅 Rejected 时有意义）。</summary>
        public ushort ResultCode { get; private set; }

        public string Message { get; private set; }

        public static HmiOperationResult Ok(string message)
        {
            return new HmiOperationResult
            {
                Success = true,
                Status = HmiOperationStatus.Success,
                Message = message ?? string.Empty
            };
        }

        public static HmiOperationResult Fail(HmiOperationStatus status, string message, ushort resultCode = 0)
        {
            return new HmiOperationResult
            {
                Success = false,
                Status = status,
                ResultCode = resultCode,
                Message = message ?? string.Empty
            };
        }
    }
}
