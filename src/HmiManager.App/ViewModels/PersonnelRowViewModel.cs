using System;
using System.Collections.Generic;
using HmiManager.Core.Models;

namespace HmiManager.App.ViewModels
{
    /// <summary>人员表格的一行：Cells 按寄存器地图字段顺序排列，供动态列绑定 Cells[i]。</summary>
    public sealed class PersonnelRowViewModel
    {
        public PersonnelRowViewModel(PersonnelRecord record, IList<string> fieldKeys)
        {
            Record = record;
            var cells = new string[fieldKeys.Count];
            for (int i = 0; i < fieldKeys.Count; i++)
                cells[i] = record.GetField(fieldKeys[i]);
            Cells = cells;
        }

        public PersonnelRecord Record { get; private set; }

        public string[] Cells { get; private set; }

        public string IndexText
        {
            get { return Record.Index >= 0 ? Record.Index.ToString() : "—"; }
        }

        public bool Matches(string keyword)
        {
            if (IndexText.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            for (int i = 0; i < Cells.Length; i++)
            {
                if (Cells[i] != null && Cells[i].IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }
    }

    /// <summary>日志面板的一行。</summary>
    public sealed class LogRowViewModel
    {
        public string TimeText { get; private set; }
        public string DeviceName { get; private set; }
        public string Action { get; private set; }
        public bool Success { get; private set; }
        public string ResultText { get; private set; }
        public string ElapsedText { get; private set; }
        public string Detail { get; private set; }

        public static LogRowViewModel From(OperationLogEntry entry)
        {
            return new LogRowViewModel
            {
                TimeText = entry.Time.ToString("HH:mm:ss"),
                DeviceName = entry.DeviceName ?? string.Empty,
                Action = entry.Action ?? string.Empty,
                Success = entry.Success,
                ResultText = entry.Success ? "成功" : "失败",
                ElapsedText = entry.ElapsedMs > 0 ? entry.ElapsedMs.ToString() : "—",
                Detail = entry.Detail ?? string.Empty
            };
        }
    }
}
