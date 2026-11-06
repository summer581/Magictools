using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MagicTools.Models;
using MagicTools.Services;

namespace MagicTools.Views;

public partial class MenuWorkspace : UserControl
{
    private readonly MenuCatalog _catalog = new();
    private readonly string _pageId;
    private readonly NavPage? _page;
    private string _arg = "";
    private List<MenuEntry> _all = [];

    public MenuWorkspace(string pageId, string title, string crumb, NavPage? page)
    {
        InitializeComponent();
        _pageId = pageId;
        _page = page;
        Title.Text = title;
        Crumb.Text = crumb;
        PickButton.Visibility = page?.NeedsArg == true ? Visibility.Visible : Visibility.Collapsed;
        AddButton.Visibility = pageId is "winx" or "shellnew" or "openwith" ? Visibility.Collapsed : Visibility.Visible;
        if (page?.NeedsArg == true) _arg = page.ArgSample;
        List_SelectionChanged(List, null!);
        Loaded += async (_, _) => await ReloadAsync();
    }

    private MenuEntry? Selected => List.SelectedItem as MenuEntry;

    private string CurrentRoot() => _pageId switch
    {
        "custom-path" => _arg,
        "custom-ext" => string.IsNullOrWhiteSpace(_arg) ? "" : RegStore.Join(@"HKEY_CLASSES_ROOT\SystemFileAssociations", _arg.StartsWith('.') ? _arg : "." + _arg),
        "lnk" => ProgId(@"HKEY_CLASSES_ROOT\.lnk"),
        "exe" => @"HKEY_CLASSES_ROOT\SystemFileAssociations\.exe",
        "uwp" => @"HKEY_CLASSES_ROOT\Launcher.ImmersiveApplication",
        "unknown" => @"HKEY_CLASSES_ROOT\Unknown",
        "library" => @"HKEY_CLASSES_ROOT\LibraryFolder",
        "store" => @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\CommandStore",
        _ => MenuCatalog.ScenePath(_pageId)
    };

    private static string ProgId(string extKey)
    {
        var id = RegStore.GetString(extKey, "");
        return string.IsNullOrWhiteSpace(id) ? "" : RegStore.Join("HKEY_CLASSES_ROOT", id);
    }

    private async Task ReloadAsync()
    {
        Busy.Visibility = Visibility.Visible;
        Empty.Visibility = Visibility.Collapsed;
        List.ItemsSource = null;
        var page = _pageId;
        var arg = _arg;
        var items = await Task.Run(() => _catalog.Load(page, arg));
        _all = items.ToList();
        ApplyFilter();
        Busy.Visibility = Visibility.Collapsed;
    }

    private void ApplyFilter()
    {
        var q = Search.Text.Trim();
        var view = string.IsNullOrEmpty(q)
            ? _all
            : _all.Where(e => e.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || e.Subtitle.Contains(q, StringComparison.OrdinalIgnoreCase) || e.GuidText.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        List.ItemsSource = view;
        Empty.Visibility = view.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Text = _page?.NeedsArg == true && string.IsNullOrWhiteSpace(_arg) ? "先点「选择」指定对象" : "这一页没有项目";
    }

    private void Search_Changed(object sender, TextChangedEventArgs e) => ApplyFilter();

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ReloadAsync();

    private async void Pick_Click(object sender, RoutedEventArgs e)
    {
        if (_page == null) return;
        var dlg = new PromptWindow("选择", "这一页需要先指定对象。", _page.ArgPrompt, string.IsNullOrEmpty(_arg) ? _page.ArgSample : _arg)
        {
            Owner = Window.GetWindow(this)
        };
        if (dlg.ShowDialog() != true || string.IsNullOrWhiteSpace(dlg.Value1)) return;
        _arg = dlg.Value1;
        Title.Text = _page.Title + "  ·  " + _arg;
        await ReloadAsync();
    }

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        if (_pageId == "guid")
        {
            var dlg = new PromptWindow("屏蔽 GUID", "写入后资源管理器需要重启才会生效。", "GUID", "") { Owner = Window.GetWindow(this) };
            if (dlg.ShowDialog() == true && _catalog.AddGuid(dlg.Value1)) await ReloadAsync();
            return;
        }
        if (_pageId == "ie")
        {
            var dlg = new PromptWindow("添加 IE 菜单", "名称会显示在 IE 菜单中。", "名称", "", "命令", "") { Owner = Window.GetWindow(this) };
            if (dlg.ShowDialog() == true && _catalog.AddIe(dlg.Value1, dlg.Value2)) await ReloadAsync();
            return;
        }
        if (_pageId == "sendto")
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "程序|*.exe|所有文件|*.*" };
            if (dlg.ShowDialog() != true) return;
            var name = new PromptWindow("发送到", "快捷方式会放到发送到文件夹。", "显示名称", System.IO.Path.GetFileNameWithoutExtension(dlg.FileName)) { Owner = Window.GetWindow(this) };
            if (name.ShowDialog() == true) { _catalog.AddSendTo(name.Value1, dlg.FileName); await ReloadAsync(); }
            return;
        }
        var add = new PromptWindow("添加菜单", "会在当前场景的 shell 下新建一项。", "显示名称", "新建项", "命令", "") { Owner = Window.GetWindow(this) };
        if (add.ShowDialog() != true) return;
        if (_catalog.AddShell(CurrentRoot(), add.Value1, add.Value2)) await ReloadAsync();
        else MessageBox.Show(_catalog.LastError, "magictools", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void Toggle_Down(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (sender is not CheckBox box || box.DataContext is not MenuEntry entry || !entry.CanToggle) return;
        if (entry.IsOpen && entry.Visible)
        {
            if (MessageBox.Show("这是系统「打开」项，隐藏后可能影响双击打开。继续吗？", "magictools", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
                return;
        }
        if (!_catalog.Toggle(entry))
        {
            if (!string.IsNullOrEmpty(_catalog.LastError))
                MessageBox.Show(_catalog.LastError, "magictools", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        box.IsChecked = entry.Visible;
        List_SelectionChanged(List, null!);
    }

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var item = Selected;
        ActionHint.Text = item == null ? "选择一项以编辑" : item.Title;
        var shell = item?.Kind is EntryKind.Shell or EntryKind.Store;
        RenameButton.IsEnabled = item?.CanRename == true;
        CommandButton.IsEnabled = item?.CanCommand == true;
        RegButton.IsEnabled = item?.CanReg == true;
        FileButton.IsEnabled = item?.CanFile == true;
        DeleteButton.IsEnabled = item?.CanDelete == true;
        ShiftButton.IsEnabled = shell;
        TopButton.IsEnabled = shell;
        BottomButton.IsEnabled = shell;
    }

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        var item = Selected;
        if (item == null || !item.CanRename) return;
        var dlg = new PromptWindow("改名", item.Subtitle, "显示名称", item.Title) { Owner = Window.GetWindow(this) };
        if (dlg.ShowDialog() == true) _catalog.Rename(item, dlg.Value1);
    }

    private void Command_Click(object sender, RoutedEventArgs e)
    {
        var item = Selected;
        if (item == null || !item.CanCommand) return;
        var dlg = new PromptWindow("命令", "可用 %1 表示选中的对象。", "命令行", item.Command) { Owner = Window.GetWindow(this) };
        if (dlg.ShowDialog() == true) _catalog.SetCommand(item, dlg.Value1);
    }

    private void Reg_Click(object sender, RoutedEventArgs e)
    {
        if (Selected?.CanReg == true) RegStore.JumpRegEdit(Selected.RegPath);
    }

    private void File_Click(object sender, RoutedEventArgs e)
    {
        if (Selected?.CanFile == true) RegStore.Reveal(Selected.FilePath);
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        var item = Selected;
        if (item == null || !item.CanDelete) return;
        if (MessageBox.Show("确定删除「" + item.Title + "」？", "magictools", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        if (_catalog.Delete(item)) await ReloadAsync();
    }

    private void Shift_Click(object sender, RoutedEventArgs e)
    {
        var item = Selected;
        if (item == null || item.Kind is not (EntryKind.Shell or EntryKind.Store)) return;
        var on = !RegStore.ValueExists(item.RegPath, "Extended");
        _catalog.SetExtended(item, on);
        item.Subtitle = on ? item.Subtitle + "    · Shift" : item.Subtitle.Replace("    · Shift", "");
    }

    private void Top_Click(object sender, RoutedEventArgs e)
    {
        if (Selected != null) _catalog.SetPosition(Selected, "top");
    }

    private void Bottom_Click(object sender, RoutedEventArgs e)
    {
        if (Selected != null) _catalog.SetPosition(Selected, "bottom");
    }
}
