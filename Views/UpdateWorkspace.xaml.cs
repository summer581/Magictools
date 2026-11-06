using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MagicTools.Services;

namespace MagicTools.Views;

public partial class UpdateWorkspace : UserControl
{
    private readonly UpdateGuard _guard = new();
    private readonly UpdateOptions _options = new();
    private bool _busy;

    public UpdateWorkspace()
    {
        InitializeComponent();
        AddOption("保护服务设置", "锁定服务注册表，避免系统把启动类型改回去", () => _options.ProtectServices, v => _options.ProtectServices = v);
        AddOption("计划任务", "启用或禁用 Windows Update 相关计划任务", () => _options.Tasks, v => _options.Tasks = v);
        AddOption("自动更新策略", "写入 NoAutoUpdate，关闭自动下载安装", () => _options.NoAutoUpdate, v => _options.NoAutoUpdate = v);
        AddOption("更新托盘图标", "禁用时隐藏更新图标，启用时恢复", () => _options.TrayIcon, v => _options.TrayIcon = v);
        AddOption("改写映像路径", "把已禁用服务的启动程序改成占位路径，并保留原路径", () => _options.ImagePath, v => _options.ImagePath = v);
        AddOption("拦截更新程序", "阻止更新助手等程序启动，启用时解除拦截", () => _options.BlockProcesses, v => _options.BlockProcesses = v);
        AddOption("结束更新进程", "关掉正在运行的更新通知进程", () => _options.CloseProcesses, v => _options.CloseProcesses = v);
        Loaded += async (_, _) => await RefreshAsync();
    }

    private void AddOption(string title, string sub, Func<bool> get, Action<bool> set)
    {
        var row = new Grid { Margin = new Thickness(12, 8, 12, 8) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold });
        text.Children.Add(new TextBlock { Text = sub, Foreground = new SolidColorBrush(Color.FromRgb(108, 117, 133)), FontSize = 12, Margin = new Thickness(0, 2, 16, 0), TextWrapping = TextWrapping.Wrap });
        var box = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = get(), VerticalAlignment = VerticalAlignment.Center };
        box.Checked += (_, _) => set(true);
        box.Unchecked += (_, _) => set(false);
        Grid.SetColumn(box, 1);
        row.Children.Add(text);
        row.Children.Add(box);
        OptionHost.Children.Add(row);
    }

    private async Task RefreshAsync()
    {
        var state = await Task.Run(_guard.QueryState);
        var rows = await Task.Run(_guard.QueryServices);
        StatusTitle.Text = state switch
        {
            UpdateState.Running => "更新服务正在运行",
            UpdateState.EnabledStopped => "更新服务已启用，当前未运行",
            UpdateState.Disabled => "更新服务已禁用",
            UpdateState.DisabledProtected => "更新服务已禁用，设置已保护",
            _ => "读不到更新服务状态"
        };
        StatusBody.Text = state switch
        {
            UpdateState.Running or UpdateState.EnabledStopped => "系统可以检查并安装更新。",
            UpdateState.DisabledProtected => "服务已关闭，注册表已锁定，系统不容易自行改回去。",
            UpdateState.Disabled => "服务已关闭。未锁定时，系统或其它程序可能把它重新打开。",
            _ => "需要管理员权限才能读取 wuauserv。"
        };
        StatusDot.Background = state switch
        {
            UpdateState.Running => new SolidColorBrush(Color.FromRgb(14, 143, 98)),
            UpdateState.EnabledStopped => new SolidColorBrush(Color.FromRgb(194, 65, 12)),
            UpdateState.Disabled or UpdateState.DisabledProtected => new SolidColorBrush(Color.FromRgb(197, 52, 52)),
            _ => new SolidColorBrush(Color.FromRgb(108, 117, 133))
        };
        ServiceHost.Children.Clear();
        foreach (var row in rows)
        {
            var line = new Grid { Margin = new Thickness(12, 8, 12, 8) };
            line.ColumnDefinitions.Add(new ColumnDefinition());
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = row.Display, FontWeight = FontWeights.SemiBold });
            text.Children.Add(new TextBlock
            {
                Text = row.Name + "    启用 " + StartName(row.EnableType) + "  ·  禁用 " + StartName(row.DisableType),
                Foreground = new SolidColorBrush(Color.FromRgb(108, 117, 133)),
                FontSize = 12,
                Margin = new Thickness(0, 2, 12, 0)
            });
            var badge = new TextBlock { Text = row.StartText, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Color.FromRgb(36, 87, 214)) };
            Grid.SetColumn(badge, 1);
            line.Children.Add(text);
            line.Children.Add(badge);
            ServiceHost.Children.Add(line);
        }
    }

    private void ChooseEnable(object sender, System.Windows.Input.MouseButtonEventArgs e) => SetChoice(true);
    private void ChooseDisable(object sender, System.Windows.Input.MouseButtonEventArgs e) => SetChoice(false);

    private void SetChoice(bool enable)
    {
        _options.EnableUpdates = enable;
        ApplyHint.Text = enable ? "将启用 Windows 更新" : "将禁用 Windows 更新";
        PaintCard(EnableCard, enable);
        PaintCard(DisableCard, !enable);
    }

    private static void PaintCard(Border card, bool on)
    {
        card.Background = on ? new SolidColorBrush(Color.FromRgb(244, 247, 255)) : Brushes.White;
        card.BorderBrush = on ? new SolidColorBrush(Color.FromRgb(36, 87, 214)) : new SolidColorBrush(Color.FromRgb(228, 232, 238));
    }

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var enable = _options.EnableUpdates;
        var ask = enable
            ? "启用 Windows 更新？\n将按当前选项恢复服务、计划任务和策略。"
            : "禁用 Windows 更新？\n将停止相关服务。勾选的保护、拦截和结束进程会一起执行。";
        if (MessageBox.Show(ask, "magictools", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        _busy = true;
        ApplyHint.Text = "正在写入服务、任务和策略…";
        var report = await Task.Run(() => _guard.Apply(_options));
        await RefreshAsync();
        _busy = false;
        ApplyHint.Text = report.Ok
            ? (enable ? "已启用 Windows 更新" : "已禁用 Windows 更新")
            : "应用时出现问题";
        if (!report.Ok || report.Lines.Count > 0)
            MessageBox.Show(string.IsNullOrWhiteSpace(report.Text) ? ApplyHint.Text : report.Text, "magictools", MessageBoxButton.OK, report.Ok ? MessageBoxImage.Warning : MessageBoxImage.Error);
    }

    private static string StartName(int type) => type switch
    {
        2 => "自动",
        3 => "手动",
        4 => "禁用",
        _ => "其他"
    };
}
