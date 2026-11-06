using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MagicTools.Services;

namespace MagicTools.Views;

public partial class MemoryWorkspace : UserControl
{
    private bool _ready;

    public MemoryWorkspace()
    {
        InitializeComponent();
        LoadOptions();
        Loaded += (_, _) =>
        {
            MemoryClean.Updated += OnUpdated;
            OnUpdated(MemoryClean.Read());
            SizeChanged += (_, _) => ApplyBar(MemoryClean.Read().Percent);
        };
        Unloaded += (_, _) => MemoryClean.Updated -= OnUpdated;
        foreach (var box in Boxes()) box.Checked += (_, _) => Persist();
        foreach (var box in Boxes()) box.Unchecked += (_, _) => Persist();
        AutoUsage.Checked += (_, _) => Persist();
        AutoUsage.Unchecked += (_, _) => Persist();
        AutoInterval.Checked += (_, _) => Persist();
        AutoInterval.Unchecked += (_, _) => Persist();
        UsageLimit.LostFocus += (_, _) => Persist();
        IntervalMinutes.LostFocus += (_, _) => Persist();
        _ready = true;
    }

    private void OnUpdated(MemorySnapshot snap)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => OnUpdated(snap));
            return;
        }
        UsedText.Text = MemoryClean.Format(snap.Used) + " / " + MemoryClean.Format(snap.Total);
        PercentText.Text = snap.Percent + "%";
        var color = snap.Percent >= 90 ? Color.FromRgb(197, 52, 52) : snap.Percent >= 70 ? Color.FromRgb(194, 65, 12) : Color.FromRgb(36, 87, 214);
        UsedBar.Background = new SolidColorBrush(color);
        PercentText.Foreground = new SolidColorBrush(color);
        ApplyBar(snap.Percent);
    }

    private void ApplyBar(int percent)
    {
        var track = UsedBar.Parent as FrameworkElement;
        var width = track?.ActualWidth ?? 0;
        if (width <= 0) return;
        UsedBar.Width = Math.Max(0, width * Math.Clamp(percent, 0, 100) / 100d);
    }

    private void Clean_Click(object sender, RoutedEventArgs e)
    {
        var mask = CurrentMask();
        if (mask == 0)
        {
            Hint.Text = "先勾选要清理的区域";
            return;
        }
        if (MessageBox.Show(Window.GetWindow(this), "将按勾选的区域清理内存。系统可能短暂停一下，正在用的程序不会被关掉。继续吗？", "magictools", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            return;
        Persist();
        CleanButton.IsEnabled = false;
        Hint.Text = "正在清理…";
        try
        {
            var result = MemoryClean.Clean(mask, false);
            Hint.Text = result.Text;
            OnUpdated(MemoryClean.Read());
        }
        catch (Exception ex)
        {
            Hint.Text = ex.Message;
        }
        CleanButton.IsEnabled = true;
    }

    private void LoadOptions()
    {
        var mask = MemoryClean.Mask;
        OptWorkingSet.IsChecked = (mask & MemoryClean.WorkingSet) != 0;
        OptFileCache.IsChecked = (mask & MemoryClean.SystemFileCache) != 0;
        OptStandbyLow.IsChecked = (mask & MemoryClean.StandbyLow) != 0;
        OptRegistry.IsChecked = (mask & MemoryClean.RegistryCache) != 0;
        OptCombine.IsChecked = (mask & MemoryClean.Combine) != 0;
        OptModifiedFile.IsChecked = (mask & MemoryClean.ModifiedFile) != 0;
        OptStandby.IsChecked = (mask & MemoryClean.Standby) != 0;
        OptModifiedList.IsChecked = (mask & MemoryClean.ModifiedList) != 0;
        AutoUsage.IsChecked = MemoryClean.AutoUsage;
        AutoInterval.IsChecked = MemoryClean.AutoInterval;
        UsageLimit.Text = MemoryClean.UsageLimit.ToString();
        IntervalMinutes.Text = MemoryClean.IntervalMinutes.ToString();
    }

    private void Persist()
    {
        if (!_ready) return;
        MemoryClean.Save(CurrentMask(), AutoUsage.IsChecked == true, Number(UsageLimit.Text, 90), AutoInterval.IsChecked == true, Number(IntervalMinutes.Text, 30));
    }

    private int CurrentMask()
    {
        var mask = 0;
        if (OptWorkingSet.IsChecked == true) mask |= MemoryClean.WorkingSet;
        if (OptFileCache.IsChecked == true) mask |= MemoryClean.SystemFileCache;
        if (OptStandbyLow.IsChecked == true) mask |= MemoryClean.StandbyLow;
        if (OptRegistry.IsChecked == true) mask |= MemoryClean.RegistryCache;
        if (OptCombine.IsChecked == true) mask |= MemoryClean.Combine;
        if (OptModifiedFile.IsChecked == true) mask |= MemoryClean.ModifiedFile;
        if (OptStandby.IsChecked == true) mask |= MemoryClean.Standby;
        if (OptModifiedList.IsChecked == true) mask |= MemoryClean.ModifiedList;
        return mask;
    }

    private IEnumerable<CheckBox> Boxes()
    {
        yield return OptWorkingSet;
        yield return OptFileCache;
        yield return OptStandbyLow;
        yield return OptRegistry;
        yield return OptCombine;
        yield return OptModifiedFile;
        yield return OptStandby;
        yield return OptModifiedList;
    }

    private static int Number(string text, int fallback) => int.TryParse(text.Trim(), out var value) ? value : fallback;
}
