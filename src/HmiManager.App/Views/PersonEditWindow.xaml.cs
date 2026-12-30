using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using HmiManager.Core.Models;
using HmiManager.Core.Protocol;

namespace HmiManager.App.Views
{
    /// <summary>人员编辑弹窗：字段完全按寄存器地图动态生成，保存前用 Core 的编解码规则校验。</summary>
    public partial class PersonEditWindow : Window
    {
        private readonly RegisterMap _map;
        private readonly Dictionary<string, TextBox> _boxes = new Dictionary<string, TextBox>(StringComparer.Ordinal);

        public PersonEditWindow(RegisterMap map, string title, IDictionary<string, string> initial)
        {
            InitializeComponent();
            _map = map;
            Title = title;
            BuildFields(initial ?? new Dictionary<string, string>());
        }

        public Dictionary<string, string> ResultFields { get; private set; }

        private void BuildFields(IDictionary<string, string> initial)
        {
            foreach (FieldDefinition f in _map.Fields)
            {
                var label = new TextBlock { Margin = new Thickness(0, 8, 0, 2) };
                label.Inlines.Add(new Run(f.DisplayName ?? f.Key) { FontWeight = FontWeights.SemiBold });
                label.Inlines.Add(new Run("  " + DescribeField(f)) { Foreground = Brushes.Gray, FontSize = 11 });
                FieldsPanel.Children.Add(label);

                var box = new TextBox
                {
                    Height = 28,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Padding = new Thickness(4, 2, 4, 2)
                };
                string value;
                if (!initial.TryGetValue(f.Key, out value) || value == null)
                    value = f.DefaultValue ?? string.Empty;
                box.Text = value;
                box.IsEnabled = !f.ReadOnly;
                _boxes[f.Key] = box;
                FieldsPanel.Children.Add(box);
            }
        }

        private static string DescribeField(FieldDefinition f)
        {
            string desc;
            if (f.DataType == FieldDataType.String)
                desc = "字符串/" + f.Encoding + "，" + f.RegisterCount + " 个寄存器";
            else
                desc = f.DataType + "，" + f.RegisterCount + " 个寄存器";

            if (f.MaxLength > 0 && f.DataType == FieldDataType.String)
                desc += "，最多 " + f.MaxLength + " 字符";
            if (f.ReadOnly) desc += "，只读";
            return desc;
        }

        private void OnOkClick(object sender, RoutedEventArgs e)
        {
            var raw = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in _boxes)
                raw[kv.Key] = kv.Value.Text;

            Dictionary<string, string> normalized;
            string error;
            if (!RegisterCodec.TryValidateRecord(_map, raw, out normalized, out error))
            {
                MessageBox.Show(this, error, "输入有误", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            ResultFields = normalized;
            DialogResult = true;
        }

        private void OnCancelClick(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }
    }
}
