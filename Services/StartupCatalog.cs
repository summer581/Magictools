using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using Microsoft.Win32;

namespace MagicTools.Services;

public enum StartupPlace
{
    Run,
    Folder,
    Store,
    Registry,
    Task,
    Service,
    Token,
    Lines
}

public sealed class StartupItem : INotifyPropertyChanged
{
    private bool _enabled;
    private readonly string _fixedStatus;

    public required string Title { get; init; }
    public required string Subtitle { get; init; }
    public required string Location { get; init; }
    public string Command { get; init; } = "";
    public string FilePath { get; init; } = "";
    public string RegPath { get; init; } = "";
    public string Badge { get; init; } = "启";
    public bool CanToggle { get; init; } = true;
    public StartupPlace Place { get; init; }
    public RegistryHive Hive { get; init; }
    public string ApprovedSubKey { get; init; } = "";
    public string ValueName { get; init; } = "";
    public string Category { get; init; } = "注册表";
    public bool Protect { get; init; }
    public RegistryValueKind ValueKind { get; init; } = RegistryValueKind.String;
    public int RestoreStart { get; init; } = 2;
    public bool RestoreDelayed { get; init; }

    public StartupItem()
    {
        _fixedStatus = "";
    }

    public string Status
    {
        get
        {
            if (_fixedStatus.Length > 0) return _fixedStatus;
            return _enabled ? "开机运行" : "已关闭";
        }
        init => _fixedStatus = value ?? "";
    }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Enabled)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Status)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public static class StartupCatalog
{
    const string CuRun = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string LmRun = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string LmRun32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    const string ApprovedRun = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    const string ApprovedRun32 = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32";
    const string ApprovedFolder = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder";
    const string StoreRoot = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData";
    const string BackupReg = @"Software\magictools\StartupBackup\Reg";
    const string BackupService = @"Software\magictools\StartupBackup\Services";

    static readonly RegSource[] RegistrySources =
    [
        new(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\RunOnce", "注册表 · RunOnce · 当前用户", false, null),
        new(RegistryHive.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\RunOnce", "注册表 · RunOnce · 所有用户", false, null),
        new(RegistryHive.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\RunOnce", "注册表 · RunOnce · 32 位", false, null),
        new(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer\Run", "注册表 · 策略 · 当前用户", false, null),
        new(RegistryHive.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer\Run", "注册表 · 策略 · 所有用户", false, null),
        new(RegistryHive.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Policies\Explorer\Run", "注册表 · 策略 · 32 位", false, null),
        new(RegistryHive.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\RunServices", "注册表 · RunServices", false, null),
        new(RegistryHive.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\RunServicesOnce", "注册表 · RunServicesOnce", false, null),
        new(RegistryHive.LocalMachine, @"Software\Microsoft\Windows NT\CurrentVersion\Terminal Server\Install\Software\Microsoft\Windows\CurrentVersion\Run", "注册表 · 远程安装 · Run", false, null),
        new(RegistryHive.LocalMachine, @"Software\Microsoft\Windows NT\CurrentVersion\Terminal Server\Install\Software\Microsoft\Windows\CurrentVersion\RunOnce", "注册表 · 远程安装 · RunOnce", false, null),
        new(RegistryHive.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows NT\CurrentVersion\Terminal Server\Install\Software\Microsoft\Windows\CurrentVersion\Run", "注册表 · 远程安装 · Run · 32 位", false, null),
        new(RegistryHive.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows NT\CurrentVersion\Terminal Server\Install\Software\Microsoft\Windows\CurrentVersion\RunOnce", "注册表 · 远程安装 · RunOnce · 32 位", false, null),
        new(RegistryHive.CurrentUser, @"Software\Microsoft\Windows NT\CurrentVersion\Windows", "注册表 · Load/Run · 当前用户", false, ["Run", "Load"]),
        new(RegistryHive.LocalMachine, @"Software\Microsoft\Windows NT\CurrentVersion\Windows", "注册表 · AppInit", true, ["AppInit_DLLs"]),
        new(RegistryHive.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows NT\CurrentVersion\Windows", "注册表 · AppInit · 32 位", true, ["AppInit_DLLs"])
    ];

    public static List<StartupItem> Load()
    {
        var list = new List<StartupItem>();
        var parked = LoadParked();
        ReadRun(list, RegistryHive.CurrentUser, CuRun, ApprovedRun, "注册表 · Run · 当前用户");
        ReadRun(list, RegistryHive.LocalMachine, LmRun, ApprovedRun, "注册表 · Run · 所有用户");
        ReadRun(list, RegistryHive.LocalMachine, LmRun32, ApprovedRun32, "注册表 · Run · 32 位");
        foreach (var source in RegistrySources) ReadMovable(list, parked, source);
        ReadRunOnceEx(list, parked, RegistryHive.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\RunOnceEx", "注册表 · RunOnceEx · 所有用户");
        ReadRunOnceEx(list, parked, RegistryHive.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\RunOnceEx", "注册表 · RunOnceEx · 32 位");
        ReadRunOnceEx(list, parked, RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\RunOnceEx", "注册表 · RunOnceEx · 当前用户");
        ReadActiveSetup(list, parked, @"Software\Microsoft\Active Setup\Installed Components", "注册表 · Active Setup");
        ReadActiveSetup(list, parked, @"Software\WOW6432Node\Microsoft\Active Setup\Installed Components", "注册表 · Active Setup · 32 位");
        ReadWinlogon(list, RegistryHive.LocalMachine, @"Software\Microsoft\Windows NT\CurrentVersion\Winlogon");
        ReadWinlogon(list, RegistryHive.CurrentUser, @"Software\Microsoft\Windows NT\CurrentVersion\Winlogon");
        ReadLines(list, RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager", "BootExecute", "注册表 · BootExecute", static line => line.StartsWith("autocheck", StringComparison.OrdinalIgnoreCase));
        ReadScripts(list, parked, RegistryHive.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Group Policy\Scripts\Startup", "注册表 · 组策略 · 开机脚本");
        ReadScripts(list, parked, RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Group Policy\Scripts\Logon", "注册表 · 组策略 · 登录脚本");
        ReadFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.Startup), RegistryHive.CurrentUser, "启动文件夹 · 当前用户");
        ReadFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), RegistryHive.LocalMachine, "启动文件夹 · 所有用户");
        ReadTasks(list);
        ReadServices(list);
        ReadStore(list);
        list.Sort(static (a, b) =>
        {
            var enabled = b.Enabled.CompareTo(a.Enabled);
            if (enabled != 0) return enabled;
            var rank = Rank(a.Category).CompareTo(Rank(b.Category));
            return rank != 0 ? rank : string.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase);
        });
        return list;
    }

    static int Rank(string category) => category switch
    {
        "注册表" => 0,
        "文件夹" => 1,
        "计划任务" => 2,
        "服务" => 3,
        "应用" => 4,
        _ => 5
    };

    public static void SetEnabled(StartupItem item, bool enabled)
    {
        try
        {
            switch (item.Place)
            {
                case StartupPlace.Store: SetStore(item, enabled); break;
                case StartupPlace.Registry: SetRegistry(item, enabled); break;
                case StartupPlace.Task: SetTask(item, enabled); break;
                case StartupPlace.Service: SetService(item, enabled); break;
                case StartupPlace.Token: SetToken(item, enabled); break;
                case StartupPlace.Lines: SetLines(item, enabled); break;
                default: SetApproved(item, enabled); break;
            }
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("无法修改「" + item.Title + "」：" + ex.Message);
        }
    }

    public static int DisableAll(IEnumerable<StartupItem> items, out string error)
    {
        error = "";
        var done = 0;
        foreach (var item in items)
        {
            if (!item.CanToggle || !item.Enabled || item.Protect) continue;
            try
            {
                SetEnabled(item, false);
                item.Enabled = false;
                done++;
            }
            catch (Exception ex)
            {
                if (error.Length == 0) error = ex.Message;
            }
        }
        return done;
    }

    static void ReadRun(List<StartupItem> list, RegistryHive hive, string runSub, string approvedSub, string location)
    {
        try
        {
            using var root = OpenBase(hive);
            using var run = root.OpenSubKey(runSub);
            if (run == null) return;
            using var approved = root.OpenSubKey(approvedSub);
            foreach (var name in run.GetValueNames())
            {
                if (string.IsNullOrWhiteSpace(name)) continue;
                var raw = run.GetValue(name)?.ToString() ?? "";
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var enabled = IsEnabled(ReadApproved(approved, name));
                var exe = ExeFromCommand(raw);
                list.Add(Make(name, location + "  ·  " + raw, location, raw, HostPath(exe), Full(hive, runSub), enabled, "", true, StartupPlace.Run, hive, approvedSub, name));
            }
        }
        catch
        {
        }
    }

    static void ReadFolder(List<StartupItem> list, string folder, RegistryHive hive, string location)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return;
        string[] files;
        try { files = Directory.GetFiles(folder); }
        catch { return; }
        try
        {
            using var root = OpenBase(hive);
            using var approved = root.OpenSubKey(ApprovedFolder);
            foreach (var file in files)
            {
                var name = Path.GetFileName(file);
                if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                var target = TargetOf(file);
                var shown = string.IsNullOrWhiteSpace(target) ? file : target;
                var enabled = IsEnabled(ReadApproved(approved, name));
                list.Add(Make(Path.GetFileNameWithoutExtension(name), location + "  ·  " + shown, location, shown, file, Full(hive, ApprovedFolder), enabled, "", true, StartupPlace.Folder, hive, ApprovedFolder, name, "文件夹"));
            }
        }
        catch
        {
        }
    }

    static void ReadStore(List<StartupItem> list)
    {
        try
        {
            using var root = OpenBase(RegistryHive.CurrentUser);
            using var apps = root.OpenSubKey(StoreRoot);
            if (apps == null) return;
            foreach (var package in apps.GetSubKeyNames())
            {
                using var pkg = apps.OpenSubKey(package);
                if (pkg == null) continue;
                foreach (var child in pkg.GetSubKeyNames())
                {
                    if (child.Equals("StartupTasks", StringComparison.OrdinalIgnoreCase))
                    {
                        using var tasks = pkg.OpenSubKey(child);
                        if (tasks == null) continue;
                        foreach (var task in tasks.GetSubKeyNames())
                            AddStore(list, tasks, package, task, StoreRoot + "\\" + package + "\\StartupTasks\\" + task);
                        continue;
                    }
                    AddStore(list, pkg, package, child, StoreRoot + "\\" + package + "\\" + child);
                }
            }
        }
        catch
        {
        }
    }

    static void AddStore(List<StartupItem> list, RegistryKey parent, string package, string task, string sub)
    {
        using var key = parent.OpenSubKey(task);
        if (key?.GetValue("State") is not int state || state is < 0 or > 4) return;
        var title = PrettyPackage(package);
        if (!task.Equals(title, StringComparison.OrdinalIgnoreCase)) title = title + "  ·  " + task;
        var (enabled, canToggle, status) = StoreState(state);
        list.Add(Make(title, "应用  ·  " + task, "应用", task, "", Full(RegistryHive.CurrentUser, sub), enabled, status, canToggle, StartupPlace.Store, RegistryHive.CurrentUser, sub, task, "应用"));
    }

    static (bool Enabled, bool CanToggle, string Status) StoreState(int state) => state switch
    {
        2 => (true, true, ""),
        1 => (false, true, ""),
        0 => (false, false, "应用已关闭"),
        4 => (true, false, "策略要求运行"),
        _ => (false, false, "策略已关闭")
    };

    static StartupItem Make(string title, string subtitle, string location, string command, string file, string reg, bool enabled, string status, bool canToggle, StartupPlace place, RegistryHive hive, string approved, string value, string category = "注册表", bool protect = false, RegistryValueKind kind = RegistryValueKind.String, int restoreStart = 2, bool restoreDelayed = false)
    {
        var text = string.IsNullOrWhiteSpace(title) ? value : title.Trim();
        return new StartupItem
        {
            Title = text,
            Subtitle = subtitle,
            Location = location,
            Command = command,
            FilePath = file,
            RegPath = reg,
            Badge = BadgeOf(text),
            CanToggle = canToggle,
            Status = status,
            Place = place,
            Hive = hive,
            ApprovedSubKey = approved,
            ValueName = value,
            Category = category,
            Protect = protect,
            ValueKind = kind,
            RestoreStart = restoreStart,
            RestoreDelayed = restoreDelayed,
            Enabled = enabled
        };
    }

    static void SetApproved(StartupItem item, bool enabled)
    {
        using var root = OpenBase(item.Hive);
        using var key = root.CreateSubKey(item.ApprovedSubKey, true) ?? throw new InvalidOperationException("无法写入「" + item.Title + "」。");
        key.SetValue(item.ValueName, enabled ? EnabledBlob(item.Place == StartupPlace.Folder) : DisabledBlob(), RegistryValueKind.Binary);
    }

    static void SetStore(StartupItem item, bool enabled)
    {
        using var root = OpenBase(item.Hive);
        using var key = root.OpenSubKey(item.ApprovedSubKey, true) ?? throw new InvalidOperationException("找不到「" + item.Title + "」。");
        if (enabled)
        {
            key.SetValue("State", 2, RegistryValueKind.DWord);
            key.SetValue("UserEnabledStartupOnce", 1, RegistryValueKind.DWord);
            return;
        }
        key.SetValue("State", 1, RegistryValueKind.DWord);
        var seconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var kind = key.GetValue("LastDisabledTime") != null && key.GetValueKind("LastDisabledTime") == RegistryValueKind.QWord
            ? RegistryValueKind.QWord
            : RegistryValueKind.DWord;
        key.SetValue("LastDisabledTime", seconds, kind);
    }

    static void ReadMovable(List<StartupItem> list, List<ParkedValue> parked, RegSource source)
    {
        var live = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var root = OpenBase(source.Hive);
            using var key = root.OpenSubKey(source.Sub);
            if (key != null)
            {
                foreach (var name in key.GetValueNames())
                {
                    if (string.IsNullOrEmpty(name) || !Want(source, name)) continue;
                    var kind = key.GetValueKind(name);
                    if (kind is not (RegistryValueKind.String or RegistryValueKind.ExpandString or RegistryValueKind.MultiString)) continue;
                    var raw = DisplayOf(key.GetValue(name, "", RegistryValueOptions.DoNotExpandEnvironmentNames), kind);
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    live.Add(name);
                    AddRegistry(list, source.Location, source.Hive, source.Sub, name, raw, true, source.Protect, kind);
                }
            }
        }
        catch
        {
        }
        foreach (var item in parked)
        {
            if (!item.Place.Equals("Registry", StringComparison.OrdinalIgnoreCase)) continue;
            if (item.Hive != source.Hive || !item.Sub.Equals(source.Sub, StringComparison.OrdinalIgnoreCase)) continue;
            if (!Want(source, item.Name) || live.Contains(item.Name)) continue;
            AddRegistry(list, source.Location, source.Hive, source.Sub, item.Name, item.Data, false, source.Protect, item.Kind);
        }
    }

    static void ReadRunOnceEx(List<StartupItem> list, List<ParkedValue> parked, RegistryHive hive, string sub, string location)
    {
        var live = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var root = OpenBase(hive);
            using var key = root.OpenSubKey(sub);
            if (key != null)
            {
                foreach (var child in key.GetSubKeyNames())
                {
                    using var node = key.OpenSubKey(child);
                    if (node == null) continue;
                    var path = sub + "\\" + child;
                    foreach (var name in node.GetValueNames())
                    {
                        if (name.Equals("Depend", StringComparison.OrdinalIgnoreCase)) continue;
                        var kind = node.GetValueKind(name);
                        if (kind is not (RegistryValueKind.String or RegistryValueKind.ExpandString)) continue;
                        var raw = node.GetValue(name, "", RegistryValueOptions.DoNotExpandEnvironmentNames)?.ToString() ?? "";
                        if (!LooksLikeCommand(raw)) continue;
                        var id = path + "\n" + name;
                        live.Add(id);
                        AddRegistry(list, location, hive, path, name, raw, true, false, kind);
                    }
                }
            }
        }
        catch
        {
        }
        foreach (var item in parked)
        {
            if (!item.Place.Equals("Registry", StringComparison.OrdinalIgnoreCase)) continue;
            if (item.Hive != hive || !item.Sub.StartsWith(sub + "\\", StringComparison.OrdinalIgnoreCase)) continue;
            if (live.Contains(item.Sub + "\n" + item.Name)) continue;
            AddRegistry(list, location, hive, item.Sub, item.Name, item.Data, false, false, item.Kind);
        }
    }

    static void ReadActiveSetup(List<StartupItem> list, List<ParkedValue> parked, string sub, string location)
    {
        var live = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var root = OpenBase(RegistryHive.LocalMachine);
            using var key = root.OpenSubKey(sub);
            if (key != null)
            {
                foreach (var child in key.GetSubKeyNames())
                {
                    using var node = key.OpenSubKey(child);
                    if (node == null) continue;
                    var raw = node.GetValue("StubPath", "", RegistryValueOptions.DoNotExpandEnvironmentNames)?.ToString() ?? "";
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    var path = sub + "\\" + child;
                    live.Add(path);
                    var title = ExpandIndirect(node.GetValue("") as string ?? "");
                    if (string.IsNullOrWhiteSpace(title)) title = child;
                    var kind = node.GetValueKind("StubPath");
                    AddRegistry(list, location, RegistryHive.LocalMachine, path, "StubPath", raw, true, IsWindowsCommand(raw), kind, title);
                }
            }
        }
        catch
        {
        }
        foreach (var item in parked)
        {
            if (!item.Place.Equals("Registry", StringComparison.OrdinalIgnoreCase)) continue;
            if (item.Hive != RegistryHive.LocalMachine || !item.Name.Equals("StubPath", StringComparison.OrdinalIgnoreCase)) continue;
            if (!item.Sub.StartsWith(sub + "\\", StringComparison.OrdinalIgnoreCase) || live.Contains(item.Sub)) continue;
            var title = item.Sub[(item.Sub.LastIndexOf('\\') + 1)..];
            AddRegistry(list, location, RegistryHive.LocalMachine, item.Sub, item.Name, item.Data, false, IsWindowsCommand(item.Data), item.Kind, title);
        }
    }

    static void ReadWinlogon(List<StartupItem> list, RegistryHive hive, string sub)
    {
        try
        {
            using var root = OpenBase(hive);
            using var key = root.OpenSubKey(sub);
            if (key == null) return;
            AddTokens(list, hive, sub, "Shell", key.GetValue("Shell") as string, "注册表 · Winlogon · Shell", IsShellDefault);
            AddTokens(list, hive, sub, "Userinit", key.GetValue("Userinit") as string, "注册表 · Winlogon · Userinit", IsUserinitDefault);
            AddParkedParts(list, hive, sub, "Shell", key.GetValue("Shell") as string, "注册表 · Winlogon · Shell", StartupPlace.Token);
            AddParkedParts(list, hive, sub, "Userinit", key.GetValue("Userinit") as string, "注册表 · Winlogon · Userinit", StartupPlace.Token);
        }
        catch
        {
        }
    }

    static void AddTokens(List<StartupItem> list, RegistryHive hive, string sub, string value, string? text, string location, Func<string, bool> skip)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.Length == 0 || skip(part)) continue;
            var exe = ExeFromCommand(part);
            list.Add(Make(Path.GetFileName(part.Trim('"')), location + "  ·  " + part, location, part, HostPath(exe), Full(hive, sub), true, "", true, StartupPlace.Token, hive, sub, value, "注册表", true));
        }
    }

    static void ReadLines(List<StartupItem> list, RegistryHive hive, string sub, string value, string location, Func<string, bool> skip)
    {
        try
        {
            using var root = OpenBase(hive);
            using var key = root.OpenSubKey(sub);
            if (key?.GetValue(value) is not string[] lines) return;
            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line) || skip(line)) continue;
                var exe = ExeFromCommand(line);
                list.Add(Make(line, location + "  ·  " + line, location, line, HostPath(exe), Full(hive, sub), true, "", true, StartupPlace.Lines, hive, sub, value, "注册表", true));
            }
            AddParkedParts(list, hive, sub, value, string.Join('\n', lines), location, StartupPlace.Lines);
        }
        catch
        {
        }
    }

    static void ReadScripts(List<StartupItem> list, List<ParkedValue> parked, RegistryHive hive, string sub, string location)
    {
        var live = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var root = OpenBase(hive);
            using var key = root.OpenSubKey(sub);
            if (key != null) WalkScripts(list, key, sub, hive, location, live);
        }
        catch
        {
        }
        foreach (var item in parked)
        {
            if (!item.Place.Equals("Registry", StringComparison.OrdinalIgnoreCase) || item.Hive != hive || live.Contains(item.Sub + "\n" + item.Name)) continue;
            if (!item.Sub.StartsWith(sub + "\\", StringComparison.OrdinalIgnoreCase) && !item.Sub.Equals(sub, StringComparison.OrdinalIgnoreCase)) continue;
            if (!item.Name.Equals("Script", StringComparison.OrdinalIgnoreCase) && !item.Name.Equals("FileSysPath", StringComparison.OrdinalIgnoreCase)) continue;
            AddRegistry(list, location, hive, item.Sub, item.Name, item.Data, false, false, item.Kind);
        }
    }

    static void WalkScripts(List<StartupItem> list, RegistryKey node, string path, RegistryHive hive, string location, HashSet<string> live)
    {
        var name = node.GetValue("Script") is string script && script.Length > 0 ? "Script" : "";
        if (name.Length == 0 && node.GetValue("FileSysPath") is string file && file.Length > 0) name = "FileSysPath";
        if (name.Length > 0)
        {
            var raw = node.GetValue(name)?.ToString() ?? "";
            if (raw.Length > 0)
            {
                live.Add(path + "\n" + name);
                var kind = node.GetValueKind(name);
                AddRegistry(list, location, hive, path, name, raw, true, false, kind, Path.GetFileName(raw));
            }
        }
        foreach (var child in node.GetSubKeyNames())
        {
            using var next = node.OpenSubKey(child);
            if (next != null) WalkScripts(list, next, path + "\\" + child, hive, location, live);
        }
    }

    static void AddRegistry(List<StartupItem> list, string location, RegistryHive hive, string sub, string name, string raw, bool enabled, bool protect, RegistryValueKind kind, string? title = null)
    {
        var exe = ExeFromCommand(raw);
        list.Add(Make(string.IsNullOrWhiteSpace(title) ? name : title, location + "  ·  " + raw, location, raw, HostPath(exe), Full(hive, sub), enabled, "", true, StartupPlace.Registry, hive, sub, name, "注册表", protect || IsWindowsCommand(raw), kind));
    }

    static void ReadTasks(List<StartupItem> list)
    {
        object? service = null;
        dynamic? root = null;
        try
        {
            var type = Type.GetTypeFromProgID("Schedule.Service");
            if (type == null) return;
            service = Activator.CreateInstance(type);
            dynamic scheduler = service!;
            scheduler.Connect();
            root = scheduler.GetFolder("\\");
            WalkTasks(root, list);
        }
        catch
        {
        }
        finally
        {
            Release(root);
            Release(service);
        }
    }

    static void WalkTasks(dynamic folder, List<StartupItem> list)
    {
        var subs = new List<object>();
        dynamic? tasks = null;
        dynamic? folders = null;
        try
        {
            try
            {
                tasks = folder.GetTasks(1);
                int count = tasks.Count;
                for (var i = 1; i <= count; i++)
                {
                    dynamic? task = null;
                    try
                    {
                        task = tasks.Item(i);
                        ReadTask(task, list);
                    }
                    catch
                    {
                    }
                    finally { Release(task); }
                }
            }
            catch
            {
            }
            try
            {
                folders = folder.GetFolders(0);
                int count = folders.Count;
                for (var i = 1; i <= count; i++)
                {
                    try { subs.Add(folders.Item(i)); }
                    catch { }
                }
            }
            catch
            {
            }
            foreach (var sub in subs)
            {
                try { WalkTasks((dynamic)sub, list); }
                finally { Release(sub); }
            }
        }
        finally
        {
            Release(tasks);
            Release(folders);
        }
    }

    static void ReadTask(dynamic task, List<StartupItem> list)
    {
        dynamic? definition = null;
        dynamic? triggers = null;
        dynamic? actions = null;
        try
        {
            definition = task.Definition;
            triggers = definition.Triggers;
            var when = "";
            int count = triggers.Count;
            for (var i = 1; i <= count; i++)
            {
                dynamic? trigger = null;
                try
                {
                    trigger = triggers.Item(i);
                    var type = Convert.ToInt32(trigger.Type);
                    if (type == 8) when = "开机";
                    else if (type == 9 && when != "开机") when = "登录";
                }
                catch
                {
                }
                finally { Release(trigger); }
            }
            if (when.Length == 0) return;
            var command = "";
            actions = definition.Actions;
            int actionsCount = actions.Count;
            for (var i = 1; i <= actionsCount; i++)
            {
                dynamic? action = null;
                try
                {
                    action = actions.Item(i);
                    if (Convert.ToInt32(action.Type) != 0) continue;
                    var path = (string)(action.Path ?? "");
                    var args = "";
                    try { args = (string)(action.Arguments ?? ""); } catch { }
                    command = string.IsNullOrWhiteSpace(args) ? path : path + " " + args;
                    if (command.Length > 0) break;
                }
                catch
                {
                }
                finally { Release(action); }
            }
            string pathName = task.Path;
            string name = task.Name;
            var slash = pathName.LastIndexOf('\\');
            var folder = slash <= 0 ? "\\" : pathName[..slash];
            var taskName = slash <= 0 ? pathName.TrimStart('\\') : pathName[(slash + 1)..];
            var protect = pathName.StartsWith(@"\Microsoft\Windows", StringComparison.OrdinalIgnoreCase);
            var location = "计划任务 · " + (protect ? "系统 · " : "") + when;
            var shown = command.Length == 0 ? pathName : command;
            list.Add(Make(name, location + "  ·  " + shown, location, shown, HostPath(ExeFromCommand(shown)), "", (bool)task.Enabled, "", true, StartupPlace.Task, RegistryHive.LocalMachine, folder, taskName, "计划任务", protect));
        }
        finally
        {
            Release(actions);
            Release(triggers);
            Release(definition);
        }
    }

    static void ReadServices(List<StartupItem> list)
    {
        var parked = LoadServiceParks();
        try
        {
            using var root = OpenBase(RegistryHive.LocalMachine);
            using var services = root.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
            if (services == null) return;
            foreach (var name in services.GetSubKeyNames())
            {
                try { ReadService(list, services, parked, name); }
                catch { }
            }
        }
        catch
        {
        }
    }

    static void ReadService(List<StartupItem> list, RegistryKey services, Dictionary<string, ServicePark> parked, string name)
    {
                using var key = services.OpenSubKey(name);
                if (key == null) return;
                var type = key.GetValue("Type") as int? ?? 0;
                if ((type & 0x30) == 0) return;
                var start = key.GetValue("Start") as int? ?? 3;
                var delayed = (key.GetValue("DelayedAutostart") as int? ?? 0) == 1;
                parked.TryGetValue(name, out var park);
                var enabled = start == 2;
                if (!enabled && park == null) return;
                var image = key.GetValue("ImagePath") as string ?? "";
                var dll = "";
                try
                {
                    using var parameters = key.OpenSubKey("Parameters");
                    dll = parameters?.GetValue("ServiceDll") as string ?? "";
                }
                catch
                {
                }
                var expanded = ExpandImage(image);
                var dllPath = string.IsNullOrWhiteSpace(dll) ? "" : ExpandImage(dll);
                var command = string.IsNullOrWhiteSpace(dllPath) ? expanded : expanded + "  ·  " + dllPath;
                var protect = IsWindowsCommand(string.IsNullOrWhiteSpace(dllPath) ? expanded : dllPath);
                var display = ExpandIndirect(key.GetValue("DisplayName") as string ?? "");
                if (string.IsNullOrWhiteSpace(display)) display = name;
                var delayText = (enabled ? delayed : park?.Delayed == true) ? "（延迟）" : "";
                var location = "服务 · " + (protect ? "系统 · " : "") + "自动" + delayText;
                var file = HostPath(ExeFromCommand(string.IsNullOrWhiteSpace(dllPath) ? expanded : dllPath));
                var restoreStart = !enabled && park != null ? park.Start : 2;
                var restoreDelayed = !enabled && park != null ? park.Delayed : delayed;
                list.Add(Make(display, location + "  ·  " + name + "  ·  " + command, location, command, file, Full(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\" + name), enabled, "", true, StartupPlace.Service, RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\" + name, name, "服务", protect, RegistryValueKind.String, restoreStart, restoreDelayed));
    }

    static void SetRegistry(StartupItem item, bool enabled)
    {
        var backup = BackupReg + "\\" + BackupId(item.Hive, item.ApprovedSubKey, item.ValueName, "");
        using var store = OpenBase(RegistryHive.LocalMachine);
        if (enabled)
        {
            using var saved = store.OpenSubKey(backup) ?? throw new InvalidOperationException("找不到「" + item.Title + "」的备份。");
            var data = saved.GetValue("Data") as string ?? "";
            var kind = saved.GetValue("Kind") is int k ? (RegistryValueKind)k : item.ValueKind;
            using var root = OpenBase(item.Hive);
            using var key = root.CreateSubKey(item.ApprovedSubKey, true) ?? throw new InvalidOperationException("无法写回「" + item.Title + "」。");
            WriteRaw(key, item.ValueName, kind, data);
            store.DeleteSubKeyTree(backup, false);
            return;
        }
        using var liveRoot = OpenBase(item.Hive);
        using var live = liveRoot.OpenSubKey(item.ApprovedSubKey, true) ?? throw new InvalidOperationException("找不到「" + item.Title + "」。");
        var valueKind = live.GetValueKind(item.ValueName);
        var packed = Pack(live.GetValue(item.ValueName, "", RegistryValueOptions.DoNotExpandEnvironmentNames), valueKind);
        using (var saved = store.CreateSubKey(backup, true) ?? throw new InvalidOperationException("无法备份「" + item.Title + "」。"))
        {
            saved.SetValue("Place", "Registry", RegistryValueKind.String);
            saved.SetValue("Hive", item.Hive == RegistryHive.CurrentUser ? "HKCU" : "HKLM", RegistryValueKind.String);
            saved.SetValue("Sub", item.ApprovedSubKey, RegistryValueKind.String);
            saved.SetValue("Name", item.ValueName, RegistryValueKind.String);
            saved.SetValue("Kind", (int)valueKind, RegistryValueKind.DWord);
            saved.SetValue("Data", packed, RegistryValueKind.String);
        }
        live.DeleteValue(item.ValueName, false);
    }

    static void SetTask(StartupItem item, bool enabled)
    {
        object? service = null;
        dynamic? folder = null;
        dynamic? task = null;
        try
        {
            var type = Type.GetTypeFromProgID("Schedule.Service") ?? throw new InvalidOperationException("找不到任务计划服务。");
            service = Activator.CreateInstance(type);
            dynamic scheduler = service!;
            scheduler.Connect();
            folder = scheduler.GetFolder(item.ApprovedSubKey);
            task = folder.GetTask(item.ValueName);
            task.Enabled = enabled;
        }
        finally
        {
            Release(task);
            Release(folder);
            Release(service);
        }
    }

    static void SetService(StartupItem item, bool enabled)
    {
        var backup = BackupService + "\\" + item.ValueName;
        using var root = OpenBase(RegistryHive.LocalMachine);
        if (!enabled)
        {
            using (var saved = root.CreateSubKey(backup, true) ?? throw new InvalidOperationException("无法备份服务「" + item.Title + "」。"))
            {
                saved.SetValue("Start", item.RestoreStart == 0 ? 2 : item.RestoreStart, RegistryValueKind.DWord);
                saved.SetValue("Delayed", item.RestoreDelayed ? 1 : 0, RegistryValueKind.DWord);
            }
            try { SetStartType(item.ValueName, 4); }
            catch
            {
                root.DeleteSubKeyTree(backup, false);
                throw;
            }
            return;
        }
        var start = item.RestoreStart == 4 || item.RestoreStart == 0 ? 2 : item.RestoreStart;
        SetStartType(item.ValueName, (uint)start);
        using var key = root.OpenSubKey(item.ApprovedSubKey, true);
        if (key != null)
        {
            if (item.RestoreDelayed) key.SetValue("DelayedAutostart", 1, RegistryValueKind.DWord);
            else try { key.DeleteValue("DelayedAutostart", false); } catch { }
        }
        root.DeleteSubKeyTree(backup, false);
    }

    static void SetToken(StartupItem item, bool enabled)
    {
        if (!enabled) ParkPart(item, "Token");
        EditParts(item, enabled, ',', item.ValueName.Equals("Userinit", StringComparison.OrdinalIgnoreCase));
        if (enabled) DeletePark(item, "Token");
    }

    static void SetLines(StartupItem item, bool enabled)
    {
        if (!enabled) ParkPart(item, "Lines");
        using var root = OpenBase(item.Hive);
        using var key = root.OpenSubKey(item.ApprovedSubKey, true) ?? throw new InvalidOperationException("找不到「" + item.Title + "」。");
        var lines = (key.GetValue(item.ValueName) as string[] ?? []).ToList();
        if (enabled)
        {
            if (!lines.Any(line => line.Equals(item.Command, StringComparison.OrdinalIgnoreCase))) lines.Add(item.Command);
        }
        else lines.RemoveAll(line => line.Equals(item.Command, StringComparison.OrdinalIgnoreCase));
        key.SetValue(item.ValueName, lines.ToArray(), RegistryValueKind.MultiString);
        if (enabled) DeletePark(item, "Lines");
    }

    static void ParkPart(StartupItem item, string place)
    {
        var backup = BackupReg + "\\" + BackupId(item.Hive, item.ApprovedSubKey, item.ValueName, item.Command);
        using var store = OpenBase(RegistryHive.LocalMachine);
        using var saved = store.CreateSubKey(backup, true) ?? throw new InvalidOperationException("无法备份「" + item.Title + "」。");
        saved.SetValue("Place", place, RegistryValueKind.String);
        saved.SetValue("Hive", item.Hive == RegistryHive.CurrentUser ? "HKCU" : "HKLM", RegistryValueKind.String);
        saved.SetValue("Sub", item.ApprovedSubKey, RegistryValueKind.String);
        saved.SetValue("Name", item.ValueName, RegistryValueKind.String);
        saved.SetValue("Kind", (int)RegistryValueKind.String, RegistryValueKind.DWord);
        saved.SetValue("Data", item.Command, RegistryValueKind.String);
    }

    static void DeletePark(StartupItem item, string place)
    {
        using var store = OpenBase(RegistryHive.LocalMachine);
        store.DeleteSubKeyTree(BackupReg + "\\" + BackupId(item.Hive, item.ApprovedSubKey, item.ValueName, item.Command), false);
    }

    static void AddParkedParts(List<StartupItem> list, RegistryHive hive, string sub, string value, string? current, string location, StartupPlace place)
    {
        foreach (var item in LoadParked())
        {
            if (item.Hive != hive || !item.Sub.Equals(sub, StringComparison.OrdinalIgnoreCase) || !item.Name.Equals(value, StringComparison.OrdinalIgnoreCase)) continue;
            if (!item.Place.Equals(place == StartupPlace.Token ? "Token" : "Lines", StringComparison.OrdinalIgnoreCase)) continue;
            if ((current ?? "").Contains(item.Data, StringComparison.OrdinalIgnoreCase)) continue;
            var exe = ExeFromCommand(item.Data);
            list.Add(Make(place == StartupPlace.Lines ? item.Data : Path.GetFileName(item.Data.Trim('"')), location + "  ·  " + item.Data, location, item.Data, HostPath(exe), Full(hive, sub), false, "", true, place, hive, sub, value, "注册表", true));
        }
    }

    static void EditParts(StartupItem item, bool enabled, char separator, bool trailingComma)
    {
        using var root = OpenBase(item.Hive);
        using var key = root.OpenSubKey(item.ApprovedSubKey, true) ?? throw new InvalidOperationException("找不到「" + item.Title + "」。");
        var text = key.GetValue(item.ValueName) as string ?? "";
        var parts = text.Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        if (enabled)
        {
            if (!parts.Any(part => SameToken(part, item.Command))) parts.Add(item.Command);
        }
        else parts.RemoveAll(part => SameToken(part, item.Command));
        var next = string.Join(separator, parts);
        if (trailingComma && next.Length > 0 && !next.EndsWith(separator)) next += separator;
        key.SetValue(item.ValueName, next, RegistryValueKind.String);
    }

    static void SetStartType(string name, uint start)
    {
        var scm = OpenSCManager(null, null, 1);
        if (scm == IntPtr.Zero) throw new InvalidOperationException("无法打开服务管理器。");
        var handle = IntPtr.Zero;
        try
        {
            handle = OpenService(scm, name, 2);
            if (handle == IntPtr.Zero) throw new InvalidOperationException("无法打开服务「" + name + "」。");
            if (!ChangeServiceConfig(handle, 0xFFFFFFFF, start, 0xFFFFFFFF, null, null, IntPtr.Zero, null, null, null, null))
                throw new InvalidOperationException("无法修改服务「" + name + "」。错误 " + Marshal.GetLastWin32Error());
        }
        finally
        {
            if (handle != IntPtr.Zero) CloseServiceHandle(handle);
            CloseServiceHandle(scm);
        }
    }

    static List<ParkedValue> LoadParked()
    {
        var list = new List<ParkedValue>();
        try
        {
            using var root = OpenBase(RegistryHive.LocalMachine);
            using var key = root.OpenSubKey(BackupReg);
            if (key == null) return list;
            foreach (var id in key.GetSubKeyNames())
            {
                using var item = key.OpenSubKey(id);
                if (item == null) continue;
                var place = item.GetValue("Place") as string ?? "Registry";
        var sub = item.GetValue("Sub") as string ?? "";
                var name = item.GetValue("Name") as string ?? "";
                if (sub.Length == 0 || name.Length == 0) continue;
                var hive = (item.GetValue("Hive") as string ?? "").Equals("HKCU", StringComparison.OrdinalIgnoreCase)
                    ? RegistryHive.CurrentUser
                    : RegistryHive.LocalMachine;
                list.Add(new ParkedValue
                {
                    Place = place,
                    Hive = hive,
                    Sub = sub,
                    Name = name,
                    Data = item.GetValue("Data") as string ?? "",
                    Kind = item.GetValue("Kind") is int kind ? (RegistryValueKind)kind : RegistryValueKind.String
                });
            }
        }
        catch
        {
        }
        return list;
    }

    static Dictionary<string, ServicePark> LoadServiceParks()
    {
        var map = new Dictionary<string, ServicePark>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var root = OpenBase(RegistryHive.LocalMachine);
            using var key = root.OpenSubKey(BackupService);
            if (key == null) return map;
            foreach (var name in key.GetSubKeyNames())
            {
                using var item = key.OpenSubKey(name);
                if (item == null) continue;
                map[name] = new ServicePark
                {
                    Start = item.GetValue("Start") as int? ?? 2,
                    Delayed = (item.GetValue("Delayed") as int? ?? 0) == 1
                };
            }
        }
        catch
        {
        }
        return map;
    }

    static string BackupId(RegistryHive hive, string sub, string name, string extra)
    {
        var text = (hive == RegistryHive.CurrentUser ? "HKCU" : "HKLM") + "!" + sub + "!" + name + "!" + extra;
        var chars = text.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (chars[i] is '\\' or '/' or '|' or '*' or '?' or '<' or '>') chars[i] = '!';
        }
        var id = new string(chars);
        return id.Length > 220 ? id[..220] : id;
    }

    static bool Want(RegSource source, string name) =>
        source.Only == null || source.Only.Contains(name, StringComparer.OrdinalIgnoreCase);

    static bool LooksLikeCommand(string value)
    {
        var text = value.Trim();
        return text.Contains('\\') || text.Contains(':') || text.Contains(".exe", StringComparison.OrdinalIgnoreCase) || text.StartsWith('"');
    }

    static bool IsShellDefault(string token) =>
        Path.GetFileName(token.Trim().Trim('"')).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase);

    static bool IsUserinitDefault(string token) =>
        Path.GetFileName(token.Trim().Trim('"')).Equals("userinit.exe", StringComparison.OrdinalIgnoreCase);

    static bool SameToken(string left, string right) =>
        left.Trim().Trim('"').Equals(right.Trim().Trim('"'), StringComparison.OrdinalIgnoreCase);

    static bool IsWindowsCommand(string command)
    {
        var text = ExpandImage(command);
        return text.Contains(@"\Windows\System32\", StringComparison.OrdinalIgnoreCase)
            || text.Contains(@"\Windows\SysWOW64\", StringComparison.OrdinalIgnoreCase)
            || text.Contains(@"\Windows\SystemApps\", StringComparison.OrdinalIgnoreCase);
    }

    static string ExpandImage(string text)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return Environment.ExpandEnvironmentVariables(text.Replace(@"\SystemRoot\", windows + @"\", StringComparison.OrdinalIgnoreCase));
    }

    static string ExpandIndirect(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || !text.TrimStart().StartsWith('@')) return text;
        var buffer = new char[512];
        if (SHLoadIndirectString(text, buffer, buffer.Length, IntPtr.Zero) != 0) return text;
        var value = new string(buffer).TrimEnd('\0');
        return value.Length == 0 ? text : value;
    }

    static string DisplayOf(object? raw, RegistryValueKind kind)
    {
        var packed = Pack(raw, kind);
        return kind == RegistryValueKind.MultiString ? packed.Replace('\n', ' ') : packed;
    }

    static string Pack(object? raw, RegistryValueKind kind) => kind switch
    {
        RegistryValueKind.MultiString when raw is string[] lines => string.Join('\n', lines),
        RegistryValueKind.Binary when raw is byte[] bytes => Convert.ToBase64String(bytes),
        RegistryValueKind.DWord when raw is int number => number.ToString(),
        _ => raw?.ToString() ?? ""
    };

    static void WriteRaw(RegistryKey key, string name, RegistryValueKind kind, string data)
    {
        switch (kind)
        {
            case RegistryValueKind.ExpandString:
                key.SetValue(name, data, RegistryValueKind.ExpandString);
                break;
            case RegistryValueKind.DWord:
                key.SetValue(name, int.TryParse(data, out var number) ? number : 0, RegistryValueKind.DWord);
                break;
            case RegistryValueKind.MultiString:
                key.SetValue(name, data.Split('\n'), RegistryValueKind.MultiString);
                break;
            case RegistryValueKind.Binary:
                key.SetValue(name, Convert.FromBase64String(data), RegistryValueKind.Binary);
                break;
            default:
                key.SetValue(name, data, RegistryValueKind.String);
                break;
        }
    }

    static void Release(object? value)
    {
        if (value != null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value);
    }

    readonly record struct RegSource(RegistryHive Hive, string Sub, string Location, bool Protect, string[]? Only);

    sealed class ParkedValue
    {
        public string Place = "Registry";
        public RegistryHive Hive;
        public string Sub = "";
        public string Name = "";
        public string Data = "";
        public RegistryValueKind Kind;
    }

    sealed class ServicePark
    {
        public int Start;
        public bool Delayed;
    }

    // 首字节偶数是启用（02 注册表项，06 启动文件夹），奇数是已关闭。关闭时带上当前时间，任务管理器也是这样记的。
    static bool IsEnabled(byte[]? data) => data == null || data.Length == 0 || (data[0] & 1) == 0;

    static byte[] EnabledBlob(bool folder)
    {
        var data = new byte[12];
        data[0] = folder ? (byte)6 : (byte)2;
        return data;
    }

    static byte[] DisabledBlob()
    {
        var data = new byte[12];
        data[0] = 3;
        BitConverter.GetBytes(DateTime.UtcNow.ToFileTime()).CopyTo(data, 4);
        return data;
    }

    static byte[]? ReadApproved(RegistryKey? approved, string name)
    {
        if (approved == null) return null;
        var match = approved.GetValueNames().FirstOrDefault(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
        return match == null ? null : approved.GetValue(match) as byte[];
    }

    static string? ExeFromCommand(string command)
    {
        var text = Environment.ExpandEnvironmentVariables(command).Trim();
        if (text.Length == 0) return null;
        string path;
        if (text.StartsWith('"'))
        {
            var end = text.IndexOf('"', 1);
            path = end > 1 ? text[1..end] : text.Trim('"');
        }
        else
        {
            var cut = text.IndexOf(' ');
            path = cut < 0 ? text : text[..cut];
        }
        try { return File.Exists(path) ? path : null; }
        catch { return null; }
    }

    static string HostPath(string? exe)
    {
        if (string.IsNullOrEmpty(exe)) return "";
        var name = Path.GetFileName(exe);
        if (name.Equals("rundll32.exe", StringComparison.OrdinalIgnoreCase)
            || name.Equals("cmd.exe", StringComparison.OrdinalIgnoreCase)
            || name.Equals("powershell.exe", StringComparison.OrdinalIgnoreCase)
            || name.Equals("pwsh.exe", StringComparison.OrdinalIgnoreCase)
            || name.Equals("wscript.exe", StringComparison.OrdinalIgnoreCase)
            || name.Equals("cscript.exe", StringComparison.OrdinalIgnoreCase)
            || name.Equals("mshta.exe", StringComparison.OrdinalIgnoreCase))
            return "";
        return exe;
    }

    static string? TargetOf(string file)
    {
        var ext = Path.GetExtension(file);
        if (ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase)) return ReadLnk(file);
        if (ext.Equals(".url", StringComparison.OrdinalIgnoreCase)) return ReadUrl(file);
        return file;
    }

    static string? ReadUrl(string path)
    {
        try
        {
            foreach (var line in File.ReadLines(path))
            {
                if (line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
                    return line[4..].Trim();
            }
        }
        catch
        {
        }
        return null;
    }

    static string? ReadLnk(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length < 0x4C || BitConverter.ToInt32(bytes, 0) != 0x4C) return null;
            var flags = BitConverter.ToInt32(bytes, 0x14);
            var pos = 0x4C;
            if ((flags & 1) != 0)
            {
                if (pos + 2 > bytes.Length) return null;
                pos += 2 + BitConverter.ToUInt16(bytes, pos);
            }
            if ((flags & 2) == 0 || pos + 0x14 > bytes.Length) return null;
            var size = BitConverter.ToInt32(bytes, pos);
            if (size < 0x1C || pos + size > bytes.Length) return null;
            var header = BitConverter.ToInt32(bytes, pos + 4);
            if (header >= 0x24 && pos + 0x20 <= bytes.Length)
            {
                var unicode = BitConverter.ToInt32(bytes, pos + 0x1C);
                if (unicode > 0 && unicode < size)
                {
                    var text = new StringBuilder();
                    for (var i = pos + unicode; i + 1 < pos + size; i += 2)
                    {
                        var c = (char)BitConverter.ToUInt16(bytes, i);
                        if (c == 0) break;
                        text.Append(c);
                    }
                    if (text.Length > 0) return text.ToString();
                }
            }
            var local = BitConverter.ToInt32(bytes, pos + 0x10);
            if (local > 0 && local < size)
            {
                var start = pos + local;
                var end = start;
                while (end < pos + size && bytes[end] != 0) end++;
                var ansi = Encoding.Default.GetString(bytes, start, end - start);
                if (ansi.Length > 0) return ansi;
            }
        }
        catch
        {
        }
        return null;
    }

    static string PrettyPackage(string package)
    {
        var cut = package.LastIndexOf('_');
        var name = cut > 0 ? package[..cut] : package;
        return name.Replace('.', ' ');
    }

    static string BadgeOf(string title)
    {
        var text = title.Trim();
        return text.Length == 0 ? "启" : char.ToUpperInvariant(text[0]).ToString();
    }

    static string Full(RegistryHive hive, string sub) =>
        (hive == RegistryHive.CurrentUser ? "HKEY_CURRENT_USER\\" : "HKEY_LOCAL_MACHINE\\") + sub;

    static RegistryKey OpenBase(RegistryHive hive)
    {
        try { return RegistryKey.OpenBaseKey(hive, RegistryView.Registry64); }
        catch (ArgumentException) { return RegistryKey.OpenBaseKey(hive, RegistryView.Default); }
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    static extern int SHLoadIndirectString(string source, char[] buffer, int chars, IntPtr reserved);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr OpenSCManager(string? machine, string? database, uint access);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr OpenService(IntPtr manager, string name, uint access);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool ChangeServiceConfig(IntPtr service, uint serviceType, uint startType, uint errorControl, string? binary, string? loadOrder, IntPtr tag, string? dependencies, string? startName, string? password, string? display);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool CloseServiceHandle(IntPtr handle);
}
