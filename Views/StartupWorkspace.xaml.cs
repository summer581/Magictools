using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MagicTools.Services;

namespace MagicTools.Views;

public partial class StartupWorkspace : UserControl
{
    private readonly string _category;
    private List<StartupItem> _all = [];
    private bool _busy;

    public StartupWorkspace(string category, string title, string crumb)
    {
        InitializeComponent();
        _category = category;
        Title.Text = title;
        Crumb.Text = crumb;
        Lead.Text = category switch
        {
            "文件夹" => "当前用户和所有用户启动文件夹里的项目。点开关即可关闭，文件仍会留在原处。",
            "计划任务" => "开机或登录时会运行的计划任务。系统自带任务需要单独确认后才能关闭。",
            "服务" => "启动类型为自动的服务，含延迟自动。系统服务需要单独确认后才能关闭。",
            "应用" => "微软商店应用登记的开机任务。被应用或策略锁住的项不能在这里改。",
            _ => "Run、RunOnce、策略、Active Setup 等注册表启动项。点开关即可关闭，不会卸载软件。"
        };
        Loaded += async (_, _) => await ReloadAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ReloadAsync();

    private async Task ReloadAsync()
    {
        if (_busy) return;
        SetBusy(true);
        Busy.Visibility = Visibility.Visible;
        Empty.Visibility = Visibility.Collapsed;
        Hint.Text = "正在读取自启项";
        try
        {
            var items = await Task.Run(StartupCatalog.Load);
            _all = items.Where(item => item.Category == _category).ToList();
            Hint.Text = Summary();
        }
        catch (Exception ex)
        {
            _all = [];
            Hint.Text = ex.Message;
        }
        Busy.Visibility = Visibility.Collapsed;
        ApplyFilter();
        SetBusy(false);
    }

    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        ApplyFilter();
        Hint.Text = Summary();
    }

    private void ApplyFilter()
    {
        var query = Search.Text.Trim();
        var view = string.IsNullOrEmpty(query)
            ? _all
            : _all.Where(item =>
                item.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.Command.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.Location.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.Subtitle.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
        List.ItemsSource = view;
        Empty.Visibility = view.Count == 0 && Busy.Visibility != Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        Empty.Text = _all.Count == 0 ? "这一类没有项目" : "没有匹配的自启项";
    }

    private void Toggle_Down(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_busy || sender is not CheckBox box || box.DataContext is not StartupItem item || !item.CanToggle) return;
        var next = !item.Enabled;
        if (item.Protect && !next && MessageBox.Show(Window.GetWindow(this), "「" + item.Title + "」是系统自启项，关闭后可能影响 Windows 功能。继续吗？", "magictools", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            return;
        try
        {
            StartupCatalog.SetEnabled(item, next);
            item.Enabled = next;
            Hint.Text = next ? "已打开「" + item.Title + "」。" + Summary() : "已关闭「" + item.Title + "」。下次登录不再自动运行。";
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), ex.Message, "magictools", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void DisableAll_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var waiting = _all.Count(item => item.CanToggle && item.Enabled && !item.Protect);
        if (waiting == 0)
        {
            Hint.Text = "这一类没有还能关闭的自启项。系统自带项需要逐项关闭。";
            return;
        }
        if (MessageBox.Show(Window.GetWindow(this), "将关闭这一类里 " + waiting + " 个仍在开机运行的项目。系统自带项会保留。之后可以逐项重新打开。继续吗？", "magictools", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            return;
        var done = StartupCatalog.DisableAll(_all, out var error);
        Hint.Text = error.Length == 0
            ? "已关闭 " + done + " 项。下次登录生效。"
            : "已关闭 " + done + " 项。" + error;
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not StartupItem item) return;
        if (!string.IsNullOrWhiteSpace(item.FilePath) && (File.Exists(item.FilePath) || Directory.Exists(item.FilePath)))
        {
            RegStore.Reveal(item.FilePath);
            return;
        }
        if (!string.IsNullOrWhiteSpace(item.RegPath)) RegStore.JumpRegEdit(item.RegPath);
    }

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (List.SelectedItem is not StartupItem item)
        {
            OpenButton.IsEnabled = false;
            return;
        }
        OpenButton.IsEnabled = !string.IsNullOrWhiteSpace(item.FilePath) || !string.IsNullOrWhiteSpace(item.RegPath);
    }

    private string Summary()
    {
        var enabled = _all.Count(item => item.Enabled);
        return _category + " " + _all.Count + " 项，其中 " + enabled + " 项会开机运行";
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        DisableAllButton.IsEnabled = !busy;
        RefreshButton.IsEnabled = !busy;
    }
}
