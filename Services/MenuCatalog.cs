using MagicTools.Models;

namespace MagicTools.Services;

public sealed class MenuCatalog
{
    private const int Velocity = 0x639bc8;
    public string LastError { get; private set; } = "";
    public bool NeedsRestart { get; private set; }

    public IReadOnlyList<MenuEntry> Load(string pageId, string arg)
    {
        LastError = "";
        return pageId switch
        {
            "shellnew" => LoadShellNew(),
            "sendto" => LoadSendTo(),
            "openwith" => LoadOpenWith(),
            "winx" => LoadWinX(),
            "guid" => LoadGuid(),
            "store" => LoadStore(),
            "ie" => LoadIe(),
            "custom-ext" => LoadScene(SystemAssoc(arg.StartsWith('.') ? arg : "." + arg), true),
            "custom-path" => LoadScene(arg, true),
            "lnk" => LoadScene(ProgId(@".lnk"), true),
            "exe" => LoadScene(SystemAssoc(".exe"), true),
            "uwp" => LoadScene(@"HKEY_CLASSES_ROOT\Launcher.ImmersiveApplication", true),
            "unknown" => LoadScene(@"HKEY_CLASSES_ROOT\Unknown", true),
            "library" => LoadLibrary(),
            _ => LoadScene(ScenePath(pageId), true)
        };
    }

    public bool Toggle(MenuEntry entry)
    {
        LastError = "";
        if (!entry.CanToggle) return false;
        var on = !entry.Visible;
        var ok = entry.Kind switch
        {
            EntryKind.Shell => SetShellVisible(entry, on),
            EntryKind.ShellEx => SetShellExVisible(entry, on),
            EntryKind.ShellNew => MoveLeaf(entry, on ? "ShellNew" : "-ShellNew"),
            EntryKind.SendTo or EntryKind.WinX or EntryKind.WinXGroup => SetHidden(entry, !on),
            EntryKind.OpenWith => SetNoOpenWith(entry, on),
            EntryKind.Ie => MoveUnder(entry, on ? "MenuExt" : "-MenuExt"),
            EntryKind.Rule => SetRule(entry, on),
            _ => false
        };
        if (ok && entry.NeedsRestart) NeedsRestart = true;
        return ok;
    }

    public bool Rename(MenuEntry entry, string text)
    {
        LastError = "";
        if (!entry.CanRename || string.IsNullOrWhiteSpace(text)) return false;
        if (entry.Kind == EntryKind.Shell || entry.Kind == EntryKind.Store)
        {
            RegStore.SetString(entry.RegPath, "MUIVerb", text);
            entry.Title = text;
            return true;
        }
        if (entry.Kind == EntryKind.Ie)
        {
            var dest = RegStore.Join(RegStore.Parent(entry.RegPath), text.Trim());
            if (!RegStore.MoveTree(entry.RegPath, dest)) { LastError = "无法改名"; return false; }
            entry.RegPath = dest;
            entry.Title = text.Trim();
            return true;
        }
        entry.Title = text.Trim();
        return true;
    }

    public bool SetCommand(MenuEntry entry, string command)
    {
        LastError = "";
        if (!entry.CanCommand) return false;
        var path = entry.Kind == EntryKind.Shell || entry.Kind == EntryKind.Store
            ? RegStore.Join(entry.RegPath, "command")
            : entry.RegPath;
        RegStore.SetString(path, "", command);
        entry.Command = command;
        return true;
    }

    public bool Delete(MenuEntry entry)
    {
        LastError = "";
        if (!entry.CanDelete) return false;
        switch (entry.Kind)
        {
            case EntryKind.Shell:
            case EntryKind.Store:
            case EntryKind.ShellNew:
                RegStore.DeleteTree(entry.RegPath);
                break;
            case EntryKind.ShellEx:
                RegStore.DeleteTree(entry.RegPath);
                break;
            case EntryKind.Ie:
                RegStore.DeleteTree(entry.RegPath);
                break;
            case EntryKind.OpenWith:
                RegStore.DeleteTree(entry.RegPath);
                break;
            case EntryKind.GuidBlocked:
                RegStore.DeleteValue(RegStore.BlockLm, entry.GuidText);
                RegStore.DeleteValue(RegStore.BlockCu, entry.GuidText);
                NeedsRestart = true;
                break;
            case EntryKind.SendTo:
            case EntryKind.WinX:
                if (File.Exists(entry.FilePath)) File.Delete(entry.FilePath);
                if (entry.Kind == EntryKind.WinX) NeedsRestart = true;
                break;
            default:
                return false;
        }
        return true;
    }

    public bool SetExtended(MenuEntry entry, bool on)
    {
        if (entry.Kind != EntryKind.Shell && entry.Kind != EntryKind.Store) return false;
        if (on) RegStore.SetString(entry.RegPath, "Extended", "");
        else RegStore.DeleteValue(entry.RegPath, "Extended");
        return true;
    }

    public bool SetPosition(MenuEntry entry, string? position)
    {
        if (entry.Kind != EntryKind.Shell && entry.Kind != EntryKind.Store) return false;
        if (string.IsNullOrEmpty(position)) RegStore.DeleteValue(entry.RegPath, "Position");
        else RegStore.SetString(entry.RegPath, "Position", position);
        return true;
    }

    public bool AddShell(string scenePath, string name, string command)
    {
        LastError = "";
        if (string.IsNullOrWhiteSpace(scenePath)) { LastError = "当前页没有注册表位置"; return false; }
        var key = RegStore.Join(RegStore.Join(scenePath, "shell"), Sanitize(name));
        RegStore.SetString(key, "", name);
        RegStore.SetString(RegStore.Join(key, "command"), "", command);
        return true;
    }

    public bool AddGuid(string guid)
    {
        var text = guid.Trim();
        if (!text.StartsWith('{')) text = "{" + text.Trim('{', '}') + "}";
        RegStore.SetString(RegStore.BlockLm, text, "");
        NeedsRestart = true;
        return true;
    }

    public bool AddIe(string name, string command)
    {
        var key = RegStore.Join(@"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Internet Explorer\MenuExt", Sanitize(name));
        RegStore.SetString(key, "", command);
        return true;
    }

    public bool AddSendTo(string name, string target)
    {
        var dir = Environment.ExpandEnvironmentVariables(@"%AppData%\Microsoft\Windows\SendTo");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, Sanitize(name) + ".lnk");
        CreateShortcut(path, target);
        return true;
    }

    public static string ScenePath(string pageId) => pageId switch
    {
        "file" => @"HKEY_CLASSES_ROOT\*",
        "folder" => @"HKEY_CLASSES_ROOT\Folder",
        "directory" => @"HKEY_CLASSES_ROOT\Directory",
        "background" => @"HKEY_CLASSES_ROOT\Directory\Background",
        "desktop" => @"HKEY_CLASSES_ROOT\DesktopBackground",
        "drive" => @"HKEY_CLASSES_ROOT\Drive",
        "all" => @"HKEY_CLASSES_ROOT\AllFilesystemObjects",
        "computer" => @"HKEY_CLASSES_ROOT\CLSID\{20D04FE0-3AEA-1069-A2D8-08002B30309D}",
        "recycle" => @"HKEY_CLASSES_ROOT\CLSID\{645FF040-5081-101B-9F08-00AA002F954E}",
        "library" => @"HKEY_CLASSES_ROOT\LibraryFolder",
        _ => ""
    };

    private static List<MenuEntry> LoadScene(string path, bool withEx)
    {
        var list = new List<MenuEntry>();
        if (string.IsNullOrWhiteSpace(path)) return list;
        foreach (var name in RegStore.SubKeys(RegStore.Join(path, "shell")))
            list.Add(MakeShell(RegStore.Join(RegStore.Join(path, "shell"), name)));
        if (withEx) list.AddRange(LoadShellEx(RegStore.Join(path, "ShellEx"), false));
        return list;
    }

    private static List<MenuEntry> LoadLibrary()
    {
        var list = LoadScene(@"HKEY_CLASSES_ROOT\LibraryFolder", true);
        list.AddRange(LoadScene(@"HKEY_CLASSES_ROOT\LibraryFolder\Background", true));
        list.AddRange(LoadScene(@"HKEY_CLASSES_ROOT\UserLibraryFolder", true));
        return list;
    }

    private static MenuEntry MakeShell(string path)
    {
        var key = RegStore.Name(path);
        var mui = RegStore.LoadIndirect(RegStore.GetString(path, "MUIVerb"));
        var def = RegStore.LoadIndirect(RegStore.GetString(path, ""));
        var title = First(mui, def, DefaultName(key), key);
        var command = RegStore.GetString(RegStore.Join(path, "command"), "");
        var sub = RegStore.ValueExists(path, "SubCommands") || !string.IsNullOrWhiteSpace(RegStore.GetString(path, "ExtendedSubCommandsKey"));
        return new MenuEntry
        {
            Kind = EntryKind.Shell,
            Title = title,
            Subtitle = path,
            RegPath = path,
            Command = command,
            Visible = ShellVisible(path, sub),
            CanToggle = true,
            CanRename = true,
            CanCommand = !sub,
            CanDelete = true,
            CanReg = true,
            CanFile = File.Exists(ExtractExe(command)),
            FilePath = ExtractExe(command),
            IsOpen = key.Equals("open", StringComparison.OrdinalIgnoreCase),
            IsSubMenu = sub,
            KindLabel = "Shell"
        };
    }

    private static IEnumerable<MenuEntry> LoadShellEx(string shellEx, bool drag)
    {
        var shown = drag ? "DragDropHandlers" : "ContextMenuHandlers";
        var hidden = drag ? "-DragDropHandlers" : "-ContextMenuHandlers";
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in new[] { shown, hidden })
        {
            foreach (var name in RegStore.SubKeys(RegStore.Join(shellEx, part)))
            {
                if (!seen.Add(name)) continue;
                var path = RegStore.Join(RegStore.Join(shellEx, part), name);
                var guid = RegStore.GetString(path, "");
                if (string.IsNullOrWhiteSpace(guid)) guid = name;
                yield return new MenuEntry
                {
                    Kind = EntryKind.ShellEx,
                    Title = name,
                    Subtitle = guid,
                    RegPath = path,
                    GuidText = guid,
                    Visible = part == shown,
                    CanToggle = true,
                    CanDelete = true,
                    CanReg = true,
                    IsDragDrop = drag,
                    KindLabel = "ShellEx"
                };
            }
        }
    }

    private static List<MenuEntry> LoadShellNew()
    {
        var list = new List<MenuEntry>();
        string[] names;
        try { names = RegistryExtensions(); }
        catch { return list; }
        foreach (var ext in names)
        {
            var extKey = RegStore.Join("HKEY_CLASSES_ROOT", ext);
            foreach (var part in new[] { "ShellNew", "-ShellNew" })
            {
                var path = RegStore.Join(extKey, part);
                if (!RegStore.Exists(path)) continue;
                if (!HasNewEffect(path)) continue;
                var text = RegStore.GetString(path, "MenuText");
                if (text.StartsWith('@')) text = RegStore.LoadIndirect(text);
                list.Add(new MenuEntry
                {
                    Kind = EntryKind.ShellNew,
                    Title = string.IsNullOrWhiteSpace(text) ? ext : text,
                    Subtitle = ext + "    " + path,
                    RegPath = path,
                    Extra = ext,
                    Command = RegStore.GetString(path, "Command"),
                    Visible = part == "ShellNew",
                    CanToggle = true,
                    CanDelete = true,
                    CanReg = true,
                    CanCommand = !string.IsNullOrEmpty(RegStore.GetString(path, "Command")),
                    KindLabel = "新建"
                });
                break;
            }
        }
        return list;
    }

    private static List<MenuEntry> LoadSendTo()
    {
        var list = new List<MenuEntry>();
        var dir = Environment.ExpandEnvironmentVariables(@"%AppData%\Microsoft\Windows\SendTo");
        if (!Directory.Exists(dir)) return list;
        foreach (var file in Directory.EnumerateFiles(dir))
        {
            var info = new FileInfo(file);
            var hidden = info.Attributes.HasFlag(FileAttributes.Hidden);
            list.Add(new MenuEntry
            {
                Kind = EntryKind.SendTo,
                Title = Path.GetFileNameWithoutExtension(file),
                Subtitle = file,
                FilePath = file,
                Visible = !hidden,
                CanToggle = true,
                CanDelete = true,
                CanFile = true,
                KindLabel = "发送到"
            });
        }
        return list;
    }

    private static List<MenuEntry> LoadOpenWith()
    {
        var list = new List<MenuEntry>();
        foreach (var app in RegStore.SubKeys(@"HKEY_CLASSES_ROOT\Applications"))
        {
            if (!app.Contains('.')) continue;
            var root = RegStore.Join(@"HKEY_CLASSES_ROOT\Applications", app);
            var cmdPath = RegStore.Join(root, @"shell\open\command");
            var cmd = RegStore.GetString(cmdPath, "");
            var exe = ExtractExe(cmd);
            if (string.IsNullOrEmpty(exe)) continue;
            var friendly = RegStore.LoadIndirect(RegStore.GetString(root, "FriendlyAppName"));
            list.Add(new MenuEntry
            {
                Kind = EntryKind.OpenWith,
                Title = string.IsNullOrWhiteSpace(friendly) ? app : friendly,
                Subtitle = exe,
                RegPath = cmdPath,
                Extra = root,
                FilePath = exe,
                Command = cmd,
                Visible = !RegStore.ValueExists(root, "NoOpenWith"),
                CanToggle = true,
                CanCommand = true,
                CanDelete = true,
                CanReg = true,
                CanFile = true,
                KindLabel = "打开方式"
            });
        }
        return list;
    }

    private static List<MenuEntry> LoadWinX()
    {
        var list = new List<MenuEntry>();
        var root = Environment.ExpandEnvironmentVariables(@"%LocalAppData%\Microsoft\Windows\WinX");
        if (!Directory.Exists(root)) return list;
        foreach (var dir in Directory.EnumerateDirectories(root).OrderByDescending(Path.GetFileName))
        {
            list.Add(new MenuEntry
            {
                Kind = EntryKind.WinXGroup,
                Title = Path.GetFileName(dir),
                Subtitle = dir,
                FilePath = dir,
                Visible = true,
                CanToggle = false,
                KindLabel = "分组"
            });
            foreach (var file in Directory.EnumerateFiles(dir, "*.lnk"))
            {
                var hidden = new FileInfo(file).Attributes.HasFlag(FileAttributes.Hidden);
                list.Add(new MenuEntry
                {
                    Kind = EntryKind.WinX,
                    Title = Path.GetFileNameWithoutExtension(file),
                    Subtitle = file,
                    FilePath = file,
                    Visible = !hidden,
                    CanToggle = true,
                    CanDelete = true,
                    CanFile = true,
                    NeedsRestart = true,
                    KindLabel = "Win+X"
                });
            }
        }
        return list;
    }

    private static List<MenuEntry> LoadGuid()
    {
        var list = new List<MenuEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in new[] { RegStore.BlockLm, RegStore.BlockCu })
        {
            foreach (var name in RegStore.ValueNames(root))
            {
                if (!seen.Add(name)) continue;
                list.Add(new MenuEntry
                {
                    Kind = EntryKind.GuidBlocked,
                    Title = name,
                    Subtitle = root,
                    GuidText = name,
                    RegPath = root,
                    Visible = false,
                    CanToggle = false,
                    CanDelete = true,
                    CanReg = true,
                    NeedsRestart = true,
                    KindLabel = "GUID"
                });
            }
        }
        return list;
    }

    private static List<MenuEntry> LoadStore()
    {
        var root = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\CommandStore\shell";
        return RegStore.SubKeys(root).Select(name =>
        {
            var item = MakeShell(RegStore.Join(root, name));
            return new MenuEntry
            {
                Kind = EntryKind.Store,
                Title = item.Title,
                Subtitle = item.RegPath,
                RegPath = item.RegPath,
                Command = item.Command,
                FilePath = item.FilePath,
                Visible = item.Visible,
                CanToggle = true,
                CanRename = true,
                CanCommand = item.CanCommand,
                CanDelete = true,
                CanReg = true,
                CanFile = item.CanFile,
                IsSubMenu = item.IsSubMenu,
                KindLabel = "公共引用"
            };
        }).ToList();
    }

    private static List<MenuEntry> LoadIe()
    {
        var list = new List<MenuEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in new[] { "MenuExt", "-MenuExt" })
        {
            var root = RegStore.Join(@"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Internet Explorer", part);
            foreach (var name in RegStore.SubKeys(root))
            {
                if (!seen.Add(name)) continue;
                var path = RegStore.Join(root, name);
                var cmd = RegStore.GetString(path, "");
                if (string.IsNullOrWhiteSpace(cmd)) continue;
                list.Add(new MenuEntry
                {
                    Kind = EntryKind.Ie,
                    Title = name,
                    Subtitle = cmd,
                    RegPath = path,
                    Command = cmd,
                    Visible = part == "MenuExt",
                    CanToggle = true,
                    CanRename = true,
                    CanCommand = true,
                    CanDelete = true,
                    CanReg = true,
                    KindLabel = "IE"
                });
            }
        }
        return list;
    }

    private static bool SetShellVisible(MenuEntry entry, bool on)
    {
        var path = entry.RegPath;
        if (on)
        {
            RegStore.DeleteValue(path, "HideBasedOnVelocityId");
            RegStore.DeleteValue(path, "LegacyDisable");
            RegStore.DeleteValue(path, "ProgrammaticAccessOnly");
            entry.Visible = true;
            return true;
        }
        try
        {
            RegStore.SetDword(path, "HideBasedOnVelocityId", Velocity);
            if (!entry.IsSubMenu)
            {
                RegStore.SetString(path, "LegacyDisable", "");
                RegStore.SetString(path, "ProgrammaticAccessOnly", "");
            }
            entry.Visible = false;
            return true;
        }
        catch (Exception ex)
        {
            LastErrorStatic(entry, ex.Message);
            return false;
        }
    }

    private static void LastErrorStatic(MenuEntry entry, string message) { }

    private bool SetShellExVisible(MenuEntry entry, bool on)
    {
        var shown = entry.IsDragDrop ? "DragDropHandlers" : "ContextMenuHandlers";
        var hidden = entry.IsDragDrop ? "-DragDropHandlers" : "-ContextMenuHandlers";
        var parent = RegStore.Parent(entry.RegPath);
        var shellEx = RegStore.Parent(parent);
        var current = RegStore.Name(parent);
        if (current.Equals(on ? shown : hidden, StringComparison.OrdinalIgnoreCase))
        {
            entry.Visible = on;
            return true;
        }
        var dest = RegStore.Join(RegStore.Join(shellEx, on ? shown : hidden), RegStore.Name(entry.RegPath));
        if (!RegStore.MoveTree(entry.RegPath, dest))
        {
            LastError = "没有权限移动这项";
            return false;
        }
        entry.RegPath = dest;
        entry.Subtitle = entry.GuidText;
        entry.Visible = on;
        return true;
    }

    private bool MoveLeaf(MenuEntry entry, string leaf)
    {
        var dest = RegStore.Join(RegStore.Parent(RegStore.Parent(entry.RegPath)), leaf);
        dest = RegStore.Join(RegStore.Parent(entry.RegPath), leaf);
        if (RegStore.Name(entry.RegPath).Equals(leaf, StringComparison.OrdinalIgnoreCase))
        {
            entry.Visible = leaf is "ShellNew" or "MenuExt";
            return true;
        }
        dest = RegStore.Join(RegStore.Parent(entry.RegPath), leaf);
        if (!RegStore.MoveTree(entry.RegPath, dest)) { LastError = "无法切换显示"; return false; }
        entry.RegPath = dest;
        entry.Visible = leaf is "ShellNew" or "MenuExt";
        return true;
    }

    private bool MoveUnder(MenuEntry entry, string folder)
    {
        var ie = @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Internet Explorer";
        var dest = RegStore.Join(RegStore.Join(ie, folder), RegStore.Name(entry.RegPath));
        if (!RegStore.MoveTree(entry.RegPath, dest)) { LastError = "无法切换显示"; return false; }
        entry.RegPath = dest;
        entry.Visible = folder == "MenuExt";
        return true;
    }

    private static bool SetHidden(MenuEntry entry, bool hidden)
    {
        if (!File.Exists(entry.FilePath) && !Directory.Exists(entry.FilePath)) return false;
        var attr = File.GetAttributes(entry.FilePath);
        if (hidden) attr |= FileAttributes.Hidden;
        else attr &= ~FileAttributes.Hidden;
        File.SetAttributes(entry.FilePath, attr);
        entry.Visible = !hidden;
        return true;
    }

    private static bool SetNoOpenWith(MenuEntry entry, bool on)
    {
        if (on) RegStore.DeleteValue(entry.Extra, "NoOpenWith");
        else RegStore.SetString(entry.Extra, "NoOpenWith", "");
        entry.Visible = on;
        return true;
    }

    private static bool SetRule(MenuEntry entry, bool on)
    {
        if (on) RegStore.DeleteValue(entry.RegPath, entry.ValueName);
        else RegStore.SetDword(entry.RegPath, entry.ValueName, 1);
        entry.Visible = on;
        return true;
    }

    private static bool ShellVisible(string path, bool sub)
    {
        if (RegStore.TryGetDword(path, "HideBasedOnVelocityId", out var v) && v == Velocity) return false;
        if (sub) return true;
        if (RegStore.ValueExists(path, "LegacyDisable")) return false;
        if (RegStore.ValueExists(path, "ProgrammaticAccessOnly")) return false;
        return true;
    }

    private static bool HasNewEffect(string path)
    {
        foreach (var name in new[] { "NullFile", "Data", "FileName", "Directory", "Command", "Handler" })
            if (RegStore.ValueExists(path, name)) return true;
        return false;
    }

    private static string[] RegistryExtensions()
    {
        using var root = Microsoft.Win32.Registry.ClassesRoot;
        return root.GetSubKeyNames().Where(n => n.StartsWith('.')).ToArray();
    }

    private static string ProgId(string ext)
    {
        var id = RegStore.GetString(RegStore.Join("HKEY_CLASSES_ROOT", ext), "");
        return string.IsNullOrWhiteSpace(id) ? "" : RegStore.Join("HKEY_CLASSES_ROOT", id);
    }

    private static string SystemAssoc(string ext) =>
        string.IsNullOrWhiteSpace(ext) ? "" : RegStore.Join(@"HKEY_CLASSES_ROOT\SystemFileAssociations", ext);

    private static string DefaultName(string key) => key.ToLowerInvariant() switch
    {
        "open" => "打开",
        "edit" => "编辑",
        "print" => "打印",
        "find" => "查找",
        "explore" => "资源管理器",
        "runas" => "以管理员身份运行",
        _ => ""
    };

    private static string First(params string[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";

    private static string ExtractExe(string command)
    {
        if (string.IsNullOrWhiteSpace(command)) return "";
        command = command.Trim();
        if (command.StartsWith('"'))
        {
            var end = command.IndexOf('"', 1);
            return end > 1 ? command[1..end] : "";
        }
        var space = command.IndexOf(' ');
        var token = space < 0 ? command : command[..space];
        return token.Contains('\\') || token.Contains(':') ? token : "";
    }

    private static string Sanitize(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Trim();
    }

    private static void CreateShortcut(string path, string target)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell");
        if (type == null) return;
        dynamic shell = Activator.CreateInstance(type)!;
        dynamic link = shell.CreateShortcut(path);
        link.TargetPath = target;
        link.Save();
    }
}
