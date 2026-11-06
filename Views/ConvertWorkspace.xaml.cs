using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MagicTools.Services;
using Microsoft.Win32;

namespace MagicTools.Views;

public partial class ConvertWorkspace : UserControl
{
    private readonly ConvertMode _mode;
    private readonly ObservableCollection<ConvertRow> _rows = [];
    private string _target = "";
    private bool _busy;

    public ConvertWorkspace(string pageId, string title, string crumb)
    {
        InitializeComponent();
        _mode = pageId switch
        {
            "convert-zip" => ConvertMode.Archive,
            "convert-text" => ConvertMode.Text,
            "convert-doc" => ConvertMode.Document,
            _ => ConvertMode.Image
        };
        Title.Text = title;
        Crumb.Text = crumb;
        var engine = _mode == ConvertMode.Document ? FileConvert.DocumentEngine() : null;
        Lead.Text = _mode switch
        {
            ConvertMode.Archive => "把 ZIP 解压到旁边的文件夹，或把选中的文件打成一个压缩包。",
            ConvertMode.Text => "只改文字编码，不改内容。适合把记事本、CSV 和配置文件转成 UTF-8。",
            ConvertMode.Document => "DOC、DOCX、PDF 互相转换，先取出正文再写成目标文件。装了 "
                + (engine ?? "LibreOffice 或 Word")
                + " 时，复杂版式会改用它。结果放在原文件旁边。",
            _ => "拖入图片，选一个格式。结果保存在原文件旁边，不会覆盖原图。"
        };
        DropHint.Text = _mode switch
        {
            ConvertMode.Archive => "ZIP 可以解压，其它文件可以打成一个包。",
            ConvertMode.Document => "拖入 .doc、.docx 或 .pdf，或点击选择。",
            _ => "或点击选择。转换只在这台电脑上进行。"
        };
        QualityRow.Visibility = _mode == ConvertMode.Image ? Visibility.Visible : Visibility.Collapsed;
        Files.ItemsSource = _rows;
        BuildTargets();
        BuildFileTemplate();
    }

    private void BuildTargets()
    {
        var first = true;
        foreach (var target in FileConvert.Targets(_mode))
        {
            var button = new Button
            {
                Content = target.Label,
                Tag = target.Id,
                Margin = new Thickness(0, 0, 8, 8),
                Padding = new Thickness(14, 7, 14, 7),
                MinWidth = 72
            };
            button.Click += (_, _) => SelectTarget(target.Id);
            Targets.Children.Add(button);
            if (first)
            {
                SelectTarget(target.Id);
                first = false;
            }
        }
    }

    private void SelectTarget(string id)
    {
        _target = id;
        foreach (Button button in Targets.Children)
        {
            var on = (string)button.Tag == id;
            button.Background = on ? new SolidColorBrush(Color.FromRgb(36, 87, 214)) : new SolidColorBrush(Color.FromRgb(243, 245, 248));
            button.Foreground = on ? Brushes.White : new SolidColorBrush(Color.FromRgb(23, 32, 51));
            button.BorderBrush = on ? button.Background : new SolidColorBrush(Color.FromRgb(228, 232, 238));
        }
        QualityRow.Visibility = _mode == ConvertMode.Image && id is "jpg" or "webp" ? Visibility.Visible : Visibility.Collapsed;
        Hint.Text = _rows.Count == 0 ? "先加入文件，再选一个目标格式" : "将转为 " + LabelOf(id);
    }

    private void BuildFileTemplate()
    {
        var template = new DataTemplate(typeof(ConvertRow));
        var grid = new FrameworkElementFactory(typeof(Grid));
        grid.SetValue(FrameworkElement.MarginProperty, new Thickness(10, 8, 10, 8));
        var name = new FrameworkElementFactory(typeof(TextBlock));
        name.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Title"));
        name.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        var sub = new FrameworkElementFactory(typeof(TextBlock));
        sub.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Detail"));
        sub.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(108, 117, 133)));
        sub.SetValue(TextBlock.FontSizeProperty, 12.0);
        sub.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 2, 0, 0));
        var stack = new FrameworkElementFactory(typeof(StackPanel));
        stack.AppendChild(name);
        stack.AppendChild(sub);
        grid.AppendChild(stack);
        template.VisualTree = grid;
        Files.ItemTemplate = template;
    }

    private void Pick_Click(object sender, MouseButtonEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Multiselect = true,
            Filter = _mode switch
            {
                ConvertMode.Image => "图片|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.tif;*.tiff;*.ico;*.heic;*.svg;*.psd|所有文件|*.*",
                ConvertMode.Archive => "ZIP|*.zip|所有文件|*.*",
                ConvertMode.Document => "文档|*.doc;*.docx;*.pdf|Word|*.doc;*.docx|PDF|*.pdf",
                _ => "文本|*.txt;*.md;*.csv;*.json;*.xml;*.log;*.ini|所有文件|*.*"
            }
        };
        if (dialog.ShowDialog() == true) AddFiles(dialog.FileNames);
    }

    public void AddDroppedFiles(IEnumerable<string> files) => AddFiles(files);

    private void AddFiles(IEnumerable<string> files)
    {
        var added = 0;
        foreach (var file in files)
        {
            if (string.IsNullOrWhiteSpace(file)) continue;
            if (!FileConvert.Accepts(_mode, file) && _mode != ConvertMode.Archive) continue;
            if (_rows.Any(r => r.Path.Equals(file, StringComparison.OrdinalIgnoreCase))) continue;
            FileInfo info;
            try { info = new FileInfo(file); }
            catch { continue; }
            _rows.Add(new ConvertRow
            {
                Path = file,
                Title = info.Name,
                Detail = info.Exists ? FormatSize(info.Length) : "文件夹"
            });
            added++;
        }
        Empty.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (added == 0)
            Hint.Text = "没有可接受的文件";
        else
            Hint.Text = _rows.Count + " 个文件，将转为 " + LabelOf(_target);
        if (added > 0) MarkDropZone(true);
    }

    private void MarkDropZone(bool filled)
    {
        DropZone.Background = new SolidColorBrush(filled
            ? Color.FromRgb(238, 243, 255)
            : Color.FromRgb(248, 250, 252));
        DropZone.BorderBrush = new SolidColorBrush(filled
            ? Color.FromRgb(36, 87, 214)
            : Color.FromRgb(201, 211, 230));
    }

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _rows.Count == 0 || string.IsNullOrEmpty(_target)) return;
        _busy = true;
        RunButton.IsEnabled = false;
        var quality = (int)Quality.Value;
        var target = _target;
        var mode = _mode;
        if (mode == ConvertMode.Archive && target == "zip" && _rows.Count > 1)
        {
            Hint.Text = "正在打包…";
            try
            {
                var output = await Task.Run(() => FileConvert.PackMany(_rows.Select(r => r.Path), null));
                foreach (var row in _rows) row.Detail = "已打入 " + output;
                Hint.Text = "已生成 " + output;
            }
            catch (Exception ex)
            {
                Hint.Text = ex.Message;
            }
            _busy = false;
            RunButton.IsEnabled = true;
            return;
        }
        var done = 0;
        foreach (var row in _rows.ToList())
        {
            row.Detail = "正在转换…";
            Hint.Text = "正在转换 " + (++done) + " / " + _rows.Count;
            try
            {
                var output = await Task.Run(() => FileConvert.Run(mode, row.Path, target, quality, null));
                row.Detail = "完成  ·  " + output;
            }
            catch (Exception ex)
            {
                row.Detail = "失败  ·  " + ex.Message;
            }
        }
        Hint.Text = "转换结束";
        _busy = false;
        RunButton.IsEnabled = true;
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        _rows.Clear();
        Empty.Visibility = Visibility.Visible;
        Hint.Text = "先加入文件，再选一个目标格式";
        MarkDropZone(false);
    }

    private void Quality_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (QualityLabel != null) QualityLabel.Text = ((int)e.NewValue).ToString();
    }

    private string LabelOf(string id) => FileConvert.Targets(_mode).FirstOrDefault(t => t.Id == id)?.Label ?? id;

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024) return bytes + " B";
        if (bytes < 1024 * 1024) return (bytes / 1024d).ToString("0.#") + " KB";
        return (bytes / 1024d / 1024d).ToString("0.#") + " MB";
    }
}

public sealed class ConvertRow : INotifyPropertyChanged
{
    private string _detail = "";
    public string Path { get; set; } = "";
    public string Title { get; set; } = "";
    public string Detail
    {
        get => _detail;
        set { _detail = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Detail))); }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
}
