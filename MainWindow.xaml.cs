using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MagicTools.Models;
using MagicTools.Services;
using MagicTools.Views;

namespace MagicTools;

public partial class MainWindow : Window
{
    private readonly List<NavGroup> _groups;
    private string _selected = "file";

    public MainWindow()
    {
        InitializeComponent();
        _groups = BuildModel();
        RenderNav();
        SourceInitialized += (_, _) => ElevatedFileDrop.Attach(this, OnFilesDropped);
        MemoryClean.Start();
        ShowPage("file");
    }

    private void OnFilesDropped(string[] files)
    {
        if (Host.Content is ConvertWorkspace workspace)
            workspace.AddDroppedFiles(files);
    }

    private static List<NavGroup> BuildModel() =>
    [
        new NavGroup
        {
            Title = "右键菜单管理",
            Icon = "\uE8A5",
            Expanded = false,
            Sections =
            [
                new NavSection
                {
                    Title = "对象",
                    Expanded = true,
                    Pages =
                    [
                        Page("file", "文件"), Page("folder", "文件夹"), Page("directory", "目录"),
                        Page("background", "目录背景"), Page("desktop", "桌面"), Page("drive", "磁盘"),
                        Page("all", "所有对象"), Page("computer", "此电脑"), Page("recycle", "回收站"), Page("library", "库")
                    ]
                },
                new NavSection
                {
                    Title = "类型",
                    Pages =
                    [
                        Page("lnk", "快捷方式"), Page("uwp", "UWP 快捷方式"), Page("exe", "可执行文件"),
                        Page("custom-ext", "自定义扩展名", true, "扩展名", ".txt"),
                        Page("unknown", "未知类型")
                    ]
                },
                new NavSection
                {
                    Title = "位置",
                    Pages = [Page("shellnew", "新建"), Page("sendto", "发送到"), Page("openwith", "打开方式"), Page("winx", "Win+X")]
                },
                new NavSection
                {
                    Title = "工具",
                    Pages =
                    [
                        Page("store", "公共引用"), Page("guid", "GUID 屏蔽"), Page("ie", "IE 菜单"),
                        Page("custom-path", "自定义路径", true, "注册表路径", @"HKEY_CLASSES_ROOT\*")
                    ]
                }
            ]
        },
        new NavGroup
        {
            Title = "文件转换",
            Icon = "\uE7C3",
            Sections =
            [
                new NavSection
                {
                    Title = "格式",
                    Expanded = true,
                    Pages =
                    [
                        Page("convert-image", "图片"),
                        Page("convert-doc", "文档"),
                        Page("convert-zip", "压缩包"),
                        Page("convert-text", "文本编码")
                    ]
                }
            ]
        },
        new NavGroup
        {
            Title = "Windows 自启项",
            Icon = "\uE7E8",
            Sections =
            [
                new NavSection
                {
                    Title = "",
                    Expanded = true,
                    Pages =
                    [
                        Page("startup-reg", "注册表"),
                        Page("startup-folder", "文件夹"),
                        Page("startup-task", "计划任务"),
                        Page("startup-service", "服务"),
                        Page("startup-app", "应用")
                    ]
                }
            ]
        },
        new NavGroup
        {
            Title = "内存优化",
            Icon = "\uE964",
            PageId = "memory"
        },
        new NavGroup
        {
            Title = "Windows 禁止更新",
            Icon = "\uE895",
            PageId = "update"
        }
    ];

    private static NavPage Page(string id, string title, bool needsArg = false, string prompt = "", string sample = "") =>
        new() { Id = id, Title = title, NeedsArg = needsArg, ArgPrompt = prompt, ArgSample = sample };

    private void RenderNav()
    {
        NavHost.Children.Clear();
        foreach (var group in _groups)
        {
            if (group.PageId != null)
            {
                NavHost.Children.Add(MakeLeaf(group));
                continue;
            }
            var body = new StackPanel { Margin = new Thickness(8, 0, 0, 8), Visibility = group.Expanded ? Visibility.Visible : Visibility.Collapsed };
            var chevron = Chevron(group.Expanded);
            var header = MakeHeader(group.Title, group.Icon, chevron, group.PageId == _selected);
            header.Click += (_, _) =>
            {
                group.Expanded = !group.Expanded;
                body.Visibility = group.Expanded ? Visibility.Visible : Visibility.Collapsed;
                chevron.Text = group.Expanded ? "\uE70D" : "\uE76C";
            };
            NavHost.Children.Add(header);
            foreach (var section in group.Sections)
            {
                if (string.IsNullOrEmpty(section.Title))
                {
                    foreach (var page in section.Pages)
                        body.Children.Add(MakePageButton(page, group.Title));
                    continue;
                }
                var pages = new StackPanel { Visibility = section.Expanded ? Visibility.Visible : Visibility.Collapsed };
                var sectionChevron = Chevron(section.Expanded);
                var sectionHeader = new Button
                {
                    Content = SectionContent(section.Title, sectionChevron),
                    Style = NavItemStyle(),
                    Margin = new Thickness(8, 2, 0, 0),
                    Padding = new Thickness(8, 6, 8, 6),
                    HorizontalContentAlignment = HorizontalAlignment.Left
                };
                sectionHeader.Click += (_, _) =>
                {
                    section.Expanded = !section.Expanded;
                    pages.Visibility = section.Expanded ? Visibility.Visible : Visibility.Collapsed;
                    sectionChevron.Text = section.Expanded ? "\uE70D" : "\uE76C";
                };
                body.Children.Add(sectionHeader);
                foreach (var page in section.Pages)
                    pages.Children.Add(MakePageButton(page, group.Title + "  /  " + section.Title));
                body.Children.Add(pages);
            }
            NavHost.Children.Add(body);
        }
    }

    private Button MakeLeaf(NavGroup group)
    {
        var button = MakeHeader(group.Title, group.Icon, null, _selected == group.PageId);
        button.Click += (_, _) => ShowPage(group.PageId!, group.Title, group.Title);
        return button;
    }

    private Button MakePageButton(NavPage page, string crumb)
    {
        var button = new Button
        {
            Content = page.Title,
            Tag = page.Id,
            Style = NavItemStyle(),
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(34, 1, 0, 1),
            Padding = new Thickness(10, 7, 10, 7),
            Foreground = new SolidColorBrush(Color.FromRgb(36, 48, 68))
        };
        if (page.Id == _selected) MarkSelected(button);
        button.Click += (_, _) => ShowPage(page.Id, page.Title, crumb, page);
        return button;
    }

    private void ShowPage(string id, string? title = null, string? crumb = null, NavPage? page = null)
    {
        _selected = id;
        RefreshSelection();
        page ??= FindPage(id);
        title ??= page?.Title ?? id;
        crumb ??= "右键菜单管理";
        if (id == "update")
        {
            Host.Content = new UpdateWorkspace();
            SideStatus.Text = "更改会写入系统服务和策略";
        }
        else if (id == "memory")
        {
            Host.Content = new MemoryWorkspace();
            SideStatus.Text = "清理的是缓存，不会关闭正在运行的程序";
        }
        else if (id.StartsWith("startup-", StringComparison.Ordinal))
        {
            Host.Content = new StartupWorkspace(CategoryOf(id), title, crumb);
            SideStatus.Text = "关闭后下次登录不再自动运行";
        }
        else if (id.StartsWith("convert-", StringComparison.Ordinal))
        {
            Host.Content = new ConvertWorkspace(id, title, crumb);
            SideStatus.Text = "转换在本机完成，文件不会上传";
        }
        else
        {
            Host.Content = new MenuWorkspace(id, title, crumb, page);
            SideStatus.Text = "改动会立即写入注册表";
        }
        ElevatedFileDrop.SetEnabled(Host.Content is ConvertWorkspace);
    }

    private void Nav_Wheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        NavScroll.ScrollToVerticalOffset(NavScroll.VerticalOffset - e.Delta / 3d);
        e.Handled = true;
    }

    private static string CategoryOf(string id) => id switch
    {
        "startup-folder" => "文件夹",
        "startup-task" => "计划任务",
        "startup-service" => "服务",
        "startup-app" => "应用",
        _ => "注册表"
    };

    private void RefreshSelection()
    {
        var viewer = NavHost.Parent as System.Windows.Controls.ScrollViewer;
        var offset = viewer?.VerticalOffset ?? 0;
        RenderNav();
        if (viewer == null) return;
        Dispatcher.BeginInvoke(() => viewer.ScrollToVerticalOffset(offset));
    }

    private NavPage? FindPage(string id)
    {
        foreach (var group in _groups)
            foreach (var section in group.Sections)
                foreach (var page in section.Pages)
                    if (page.Id == id) return page;
        return null;
    }

    private void MarkSelected(Button button)
    {
        button.Background = new SolidColorBrush(Color.FromRgb(232, 238, 252));
        button.Foreground = new SolidColorBrush(Color.FromRgb(36, 87, 214));
        button.FontWeight = FontWeights.SemiBold;
    }

    private static Button MakeHeader(string title, string icon, TextBlock? chevron, bool selected)
    {
        var ink = selected ? new SolidColorBrush(Color.FromRgb(36, 87, 214)) : new SolidColorBrush(Color.FromRgb(55, 65, 81));
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        var glyph = new TextBlock
        {
            Text = icon,
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 16,
            Width = 22,
            Height = 22,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ink
        };
        var label = new TextBlock
        {
            Text = title,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(10, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ink
        };
        Grid.SetColumn(label, 1);
        row.Children.Add(glyph);
        row.Children.Add(label);
        if (chevron != null)
        {
            chevron.HorizontalAlignment = HorizontalAlignment.Center;
            chevron.Margin = new Thickness(0);
            Grid.SetColumn(chevron, 2);
            row.Children.Add(chevron);
        }
        return new Button
        {
            Content = row,
            Style = NavItemStyle(),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = selected ? new SolidColorBrush(Color.FromRgb(232, 238, 252)) : Brushes.Transparent,
            Padding = new Thickness(10, 9, 10, 9),
            Margin = new Thickness(0, 2, 0, 2)
        };
    }

    private static Style NavItemStyle()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        style.Setters.Add(new Setter(Control.CursorProperty, System.Windows.Input.Cursors.Hand));
        style.Setters.Add(new Setter(Control.FocusVisualStyleProperty, null));
        style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Left));
        var over = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        over.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(247, 248, 250))));
        style.Triggers.Add(over);
        return style;
    }

    private static TextBlock Chevron(bool expanded) => new()
    {
        Text = expanded ? "\uE70D" : "\uE76C",
        FontFamily = new FontFamily("Segoe MDL2 Assets"),
        FontSize = 11,
        VerticalAlignment = VerticalAlignment.Center,
        Foreground = new SolidColorBrush(Color.FromRgb(120, 128, 140)),
        Margin = new Thickness(8, 0, 0, 0)
    };

    private static StackPanel SectionContent(string title, TextBlock chevron)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(chevron);
        panel.Children.Add(new TextBlock
        {
            Text = title,
            Margin = new Thickness(8, 0, 0, 0),
            Foreground = new SolidColorBrush(Color.FromRgb(108, 117, 133)),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        return panel;
    }
}
