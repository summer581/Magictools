using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;

namespace MagicTools.Services;

public enum UpdateState
{
    Unknown,
    Running,
    EnabledStopped,
    Disabled,
    DisabledProtected
}

public sealed class ServiceRow
{
    public string Name { get; init; } = "";
    public string Display { get; set; } = "";
    public string StartText { get; set; } = "";
    public bool Exists { get; set; }
    public int EnableType { get; init; }
    public int DisableType { get; init; }
}

public sealed class UpdateOptions
{
    public bool ProtectServices { get; set; } = true;
    public bool Tasks { get; set; } = true;
    public bool NoAutoUpdate { get; set; } = true;
    public bool TrayIcon { get; set; } = true;
    public bool ImagePath { get; set; } = true;
    public bool BlockProcesses { get; set; } = true;
    public bool CloseProcesses { get; set; } = true;
    public bool EnableUpdates { get; set; }
}

public sealed class UpdateReport
{
    public bool Ok { get; set; } = true;
    public List<string> Lines { get; } = [];
    public string Text => string.Join(Environment.NewLine, Lines);
}

public sealed class UpdateGuard
{
    private const string Backup = @"SOFTWARE\WindowsUpdateBlocker";
    private const string BlockedImage = "WubBlocked";
    private const string IfeoDebugger = "WubBlocked.exe";

    private static readonly (string Name, int Enable, int Disable)[] Services =
    [
        ("wuauserv", 2, 4),
        ("dosvc", 2, 4),
        ("WaaSMedicSvc", 3, 4),
        ("UsoSvc", 2, 3),
        ("BITS", 3, 3),
        ("InstallService", 3, 4)
    ];

    private static readonly (string Name, int Enable, int Disable)[] Optional =
    [
        ("SU10Guard", 4, 3),
        ("WinUpdStopSvc", 4, 3),
        ("PushToInstall", 3, 3),
        ("TrustedInstaller", 3, 3)
    ];

    private static readonly (string Path, int OnEnable, int OnDisable)[] Tasks =
    [
        (@"Microsoft\Windows\WindowsUpdate\*", 1, 2),
        (@"Microsoft\Windows\UpdateOrchestrator\Schedule Maintenance Work", 0, 2),
        (@"Microsoft\Windows\UpdateOrchestrator\Schedule Wake To Work", 0, 2),
        (@"Microsoft\Windows\UpdateOrchestrator\Schedule Work", 0, 2),
        (@"Microsoft\Windows\UpdateOrchestrator\*", 1, 2),
        (@"Microsoft\Windows\WaaSMedic\PerformRemediation", 1, 2)
    ];

    private static readonly string[] BlockExes =
    [
        "WaaSMedic.exe", "WaasMedicAgent.exe", "Windows10Upgrade.exe", "Windows10UpgraderApp.exe",
        "UpdateAssistant.exe", "UsoClient.exe", "remsh.exe", "EOSnotify.exe", "SihClient.exe",
        "InstallAgent.exe", "MusNotification.exe", "MusNotificationUx.exe", "MoNotificationUx.exe"
    ];

    private static readonly string[] CloseExes =
    [
        "MusNotifyIcon.exe", "MusNotification.exe", "MusNotificationUx.exe", "MoNotificationUx.exe", "MoUsoCoreWorker.exe"
    ];

    public UpdateState QueryState()
    {
        if (!QueryService("wuauserv", out var start, out var running, out _)) return UpdateState.Unknown;
        if (start == 4) return IsProtected("wuauserv") ? UpdateState.DisabledProtected : UpdateState.Disabled;
        return running ? UpdateState.Running : UpdateState.EnabledStopped;
    }

    public IReadOnlyList<ServiceRow> QueryServices()
    {
        var rows = new List<ServiceRow>();
        foreach (var item in Services)
        {
            QueryService(item.Name, out var start, out _, out var display);
            rows.Add(new ServiceRow
            {
                Name = item.Name,
                Display = string.IsNullOrWhiteSpace(display) ? item.Name : display,
                StartText = start < 0 ? "未安装" : StartName(start),
                Exists = start >= 0,
                EnableType = item.Enable,
                DisableType = item.Disable
            });
        }
        return rows;
    }

    public UpdateReport Apply(UpdateOptions options)
    {
        var report = new UpdateReport();
        var enable = options.EnableUpdates;
        if (!enable && options.CloseProcesses) CloseNamed(CloseExes, report);
        foreach (var item in Services) Unlock(item.Name, report);
        if (enable)
        {
            foreach (var item in Services) RestoreImage(item.Name, report);
        }
        foreach (var item in Services) Configure(item.Name, enable ? item.Enable : item.Disable, false, enable, report);
        foreach (var item in Optional) Configure(item.Name, enable ? item.Enable : item.Disable, true, enable, report);
        if (!enable && options.ImagePath)
        {
            foreach (var item in Services)
                if (item.Disable == 4) BlockImage(item.Name, report);
        }
        if (!enable && options.ProtectServices)
        {
            foreach (var item in Services) Protect(item.Name, true, report);
        }
        SetPolicy(enable, options, report);
        if (options.Tasks) ApplyTasks(enable, report);
        if (options.BlockProcesses)
        {
            foreach (var exe in BlockExes) SetIfeo(exe, !enable);
        }
        return report;
    }

    private static void Configure(string name, int startType, bool optional, bool enable, UpdateReport report)
    {
        var scm = OpenSCManager(null, null, 0x0001 | 0x0004);
        if (scm == IntPtr.Zero)
        {
            report.Ok = false;
            report.Lines.Add("无法打开服务管理器");
            return;
        }
        try
        {
            var svc = OpenService(scm, name, 0x0001 | 0x0002 | 0x0010 | 0x0020 | 0x0004 | 0x0008);
            if (svc == IntPtr.Zero)
            {
                if (!optional && name.Equals("wuauserv", StringComparison.OrdinalIgnoreCase))
                {
                    report.Ok = false;
                    report.Lines.Add("未找到 Windows Update 服务");
                }
                return;
            }
            try
            {
                if (!ChangeServiceConfig(svc, 0xFFFFFFFF, (uint)startType, 0xFFFFFFFF, null, null, IntPtr.Zero, null, null, null, null))
                    SetStartRegistry(name, startType);
                else
                    SetStartRegistry(name, startType);
                if (!enable && startType != 2) StopService(svc);
                if (enable && startType == 2) StartService(svc, 0, IntPtr.Zero);
            }
            finally { CloseServiceHandle(svc); }
        }
        finally { CloseServiceHandle(scm); }
    }

    private static void StopService(IntPtr svc)
    {
        ServiceStatus status = default;
        ControlService(svc, 1, ref status);
        var start = Environment.TickCount64;
        while (Environment.TickCount64 - start < 15000)
        {
            if (QueryStatus(svc, out var state, out _) && state == 1) return;
            Thread.Sleep(200);
        }
    }

    private static bool QueryService(string name, out int startType, out bool running, out string display)
    {
        startType = -1;
        running = false;
        display = name;
        var scm = OpenSCManager(null, null, 0x0001);
        if (scm == IntPtr.Zero) return false;
        try
        {
            var chars = 0;
            GetServiceDisplayName(scm, name, null, ref chars);
            if (chars > 0)
            {
                var buffer = new char[chars];
                if (GetServiceDisplayName(scm, name, buffer, ref chars))
                    display = new string(buffer, 0, chars);
            }
            var svc = OpenService(scm, name, 0x0001 | 0x0004);
            if (svc == IntPtr.Zero) return false;
            try
            {
                running = QueryStatus(svc, out var state, out _) && (state == 4 || state == 2);
                var bytes = 0;
                QueryServiceConfig(svc, IntPtr.Zero, 0, ref bytes);
                if (bytes <= 0) return true;
                var mem = Marshal.AllocHGlobal(bytes);
                try
                {
                    if (QueryServiceConfig(svc, mem, bytes, ref bytes))
                        startType = Marshal.ReadInt32(mem, 4);
                }
                finally { Marshal.FreeHGlobal(mem); }
                return true;
            }
            finally { CloseServiceHandle(svc); }
        }
        finally { CloseServiceHandle(scm); }
    }

    private static bool QueryStatus(IntPtr svc, out int state, out int pid)
    {
        state = 0;
        pid = 0;
        var bytes = 0;
        var mem = Marshal.AllocHGlobal(64);
        try
        {
            if (!QueryServiceStatusEx(svc, 0, mem, 64, out bytes)) return false;
            state = Marshal.ReadInt32(mem, 4);
            pid = Marshal.ReadInt32(mem, 12);
            return true;
        }
        finally { Marshal.FreeHGlobal(mem); }
    }

    private static void SetStartRegistry(string name, int startType)
    {
        try { RegStore.SetDword(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\" + name, "Start", startType); }
        catch { }
    }

    private static void SetPolicy(bool enable, UpdateOptions options, UpdateReport report)
    {
        const string au = @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU";
        const string wu = @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
        const string tray = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\WindowsUpdate\UX\Settings";
        try
        {
            if (options.NoAutoUpdate)
            {
                if (enable) RegStore.DeleteValue(au, "NoAutoUpdate");
                else RegStore.SetDword(au, "NoAutoUpdate", 1);
            }
            if (options.TrayIcon)
            {
                if (enable)
                {
                    RegStore.DeleteValue(wu, "DisableWindowsUpdateAccess");
                    RegStore.SetDword(tray, "TrayIconVisibility", 1);
                }
                else
                {
                    RegStore.SetDword(wu, "DisableWindowsUpdateAccess", 1);
                    RegStore.SetDword(tray, "TrayIconVisibility", 0);
                }
            }
        }
        catch (Exception ex)
        {
            report.Ok = false;
            report.Lines.Add("策略写入失败：" + ex.Message);
        }
    }

    private static void ApplyTasks(bool enable, UpdateReport report)
    {
        object? service = null;
        try
        {
            var type = Type.GetTypeFromProgID("Schedule.Service");
            if (type == null) return;
            service = Activator.CreateInstance(type);
            dynamic scheduler = service!;
            scheduler.Connect();
            var exact = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var task in Tasks)
            {
                if (task.Path.EndsWith('*')) continue;
                var action = enable ? task.OnEnable : task.OnDisable;
                if (action == 0) continue;
                exact.Add("\\" + task.Path.Replace('/', '\\'));
                SetTask(scheduler, task.Path, action == 1, report);
            }
            foreach (var task in Tasks.Where(t => t.Path.EndsWith('*')))
            {
                var action = enable ? task.OnEnable : task.OnDisable;
                if (action == 0) continue;
                var folder = task.Path[..^1].TrimEnd('\\');
                dynamic? taskFolder = null;
                dynamic? collection = null;
                try
                {
                    taskFolder = scheduler.GetFolder("\\" + folder);
                    collection = taskFolder.GetTasks(1);
                    int count = collection.Count;
                    for (var i = 1; i <= count; i++)
                    {
                        dynamic? item = null;
                        try
                        {
                            item = collection.Item(i);
                            string path = item.Path;
                            if (exact.Contains(path)) continue;
                            item.Enabled = action == 1;
                        }
                        finally { Release(item); }
                    }
                }
                catch { }
                finally
                {
                    Release(collection);
                    Release(taskFolder);
                }
            }
        }
        catch (Exception ex)
        {
            report.Lines.Add("计划任务：" + ex.Message);
        }
        finally { Release(service); }
    }

    private static void SetTask(dynamic scheduler, string path, bool enabled, UpdateReport report)
    {
        var full = "\\" + path.Replace('/', '\\');
        var slash = full.LastIndexOf('\\');
        if (slash <= 0) return;
        dynamic? folder = null;
        dynamic? task = null;
        try
        {
            folder = scheduler.GetFolder(full[..slash]);
            task = folder.GetTask(full[(slash + 1)..]);
            task.Enabled = enabled;
        }
        catch
        {
            report.Lines.Add("未能改动任务 " + path);
        }
        finally
        {
            Release(task);
            Release(folder);
        }
    }

    private static void SetIfeo(string exe, bool block)
    {
        var keys = new[]
        {
            @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\" + exe,
            @"HKEY_LOCAL_MACHINE\SOFTWARE\Wow6432Node\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\" + exe
        };
        foreach (var key in keys)
        {
            if (block) RegStore.SetString(key, "Debugger", IfeoDebugger);
            else if (RegStore.GetString(key, "Debugger").Equals(IfeoDebugger, StringComparison.OrdinalIgnoreCase))
                RegStore.DeleteValue(key, "Debugger");
        }
    }

    private static void CloseNamed(IEnumerable<string> names, UpdateReport report)
    {
        var set = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (!set.Contains(process.ProcessName + ".exe") && !set.Contains(process.ProcessName)) continue;
                process.Kill(true);
            }
            catch (Exception ex)
            {
                report.Lines.Add(process.ProcessName + "：" + ex.Message);
            }
        }
    }

    private static void BlockImage(string service, UpdateReport report)
    {
        var key = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\" + service;
        var current = RegStore.GetString(key, "ImagePath");
        if (string.IsNullOrEmpty(current) || current.Equals(BlockedImage, StringComparison.OrdinalIgnoreCase)) return;
        var backup = @"HKEY_LOCAL_MACHINE\" + Backup + @"\ImagePath";
        if (string.IsNullOrEmpty(RegStore.GetString(backup, service)))
            RegStore.SetString(backup, service, current);
        try { RegStore.SetString(key, "ImagePath", BlockedImage); }
        catch (Exception ex)
        {
            report.Ok = false;
            report.Lines.Add(service + " 映像路径：" + ex.Message);
        }
    }

    private static void RestoreImage(string service, UpdateReport report)
    {
        var backup = @"HKEY_LOCAL_MACHINE\" + Backup + @"\ImagePath";
        var saved = RegStore.GetString(backup, service);
        if (string.IsNullOrEmpty(saved)) return;
        try
        {
            RegStore.SetString(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\" + service, "ImagePath", saved);
            RegStore.DeleteValue(backup, service);
        }
        catch (Exception ex)
        {
            report.Ok = false;
            report.Lines.Add(service + " 恢复映像：" + ex.Message);
        }
    }

    private static void Unlock(string service, UpdateReport report)
    {
        if (!IsProtected(service)) return;
        Protect(service, false, report);
    }

    private static bool IsProtected(string service)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + service, false);
            var rules = key?.GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier));
            if (rules == null) return false;
            foreach (RegistryAccessRule rule in rules)
            {
                if (rule.AccessControlType == AccessControlType.Deny && rule.RegistryRights.HasFlag(RegistryRights.SetValue))
                    return true;
            }
        }
        catch { }
        return false;
    }

    private static void Protect(string service, bool protect, UpdateReport report)
    {
        var sub = @"SYSTEM\CurrentControlSet\Services\" + service;
        try
        {
            RegStore.TakeOwnership(@"HKEY_LOCAL_MACHINE\" + sub);
            using var key = Registry.LocalMachine.OpenSubKey(sub, RegistryRights.ChangePermissions | RegistryRights.ReadPermissions);
            if (key == null) return;
            var sec = new RegistrySecurity();
            var admin = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
            if (protect)
            {
                var deny = RegistryRights.SetValue | RegistryRights.CreateSubKey | RegistryRights.CreateLink | RegistryRights.Delete;
                sec.AddAccessRule(new RegistryAccessRule(everyone, deny, AccessControlType.Deny));
                sec.AddAccessRule(new RegistryAccessRule(system, deny, AccessControlType.Deny));
                sec.AddAccessRule(new RegistryAccessRule(admin, deny, AccessControlType.Deny));
                sec.AddAccessRule(new RegistryAccessRule(admin, RegistryRights.FullControl, AccessControlType.Allow));
                sec.AddAccessRule(new RegistryAccessRule(system, RegistryRights.ReadKey, AccessControlType.Allow));
                sec.AddAccessRule(new RegistryAccessRule(everyone, RegistryRights.ReadKey, AccessControlType.Allow));
            }
            else
            {
                sec.AddAccessRule(new RegistryAccessRule(system, RegistryRights.FullControl, AccessControlType.Allow));
                sec.AddAccessRule(new RegistryAccessRule(admin, RegistryRights.FullControl, AccessControlType.Allow));
                sec.AddAccessRule(new RegistryAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), RegistryRights.ReadKey, AccessControlType.Allow));
            }
            sec.SetAccessRuleProtection(true, false);
            key.SetAccessControl(sec);
        }
        catch (Exception ex)
        {
            report.Ok = false;
            report.Lines.Add(service + (protect ? " 保护失败：" : " 解除保护失败：") + ex.Message);
        }
    }

    private static string StartName(int type) => type switch
    {
        2 => "自动",
        3 => "手动",
        4 => "禁用",
        0 => "启动",
        1 => "系统",
        _ => "未知"
    };

    private static void Release(object? com)
    {
        if (com != null && Marshal.IsComObject(com)) Marshal.FinalReleaseComObject(com);
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManager(string? machine, string? database, uint access);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenService(IntPtr scm, string name, uint access);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CloseServiceHandle(IntPtr handle);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ChangeServiceConfig(IntPtr service, uint type, uint start, uint error, string? path, string? group, IntPtr tag, string? deps, string? startName, string? password, string? display);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetServiceDisplayName(IntPtr scm, string service, char[]? buffer, ref int chars);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryServiceConfig(IntPtr service, IntPtr info, int size, ref int needed);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceStatusEx(IntPtr service, int infoLevel, IntPtr buffer, int size, out int needed);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool ControlService(IntPtr service, int control, ref ServiceStatus status);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool StartService(IntPtr service, int argc, IntPtr argv);

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public int ServiceType;
        public int CurrentState;
        public int ControlsAccepted;
        public int Win32ExitCode;
        public int ServiceSpecificExitCode;
        public int CheckPoint;
        public int WaitHint;
    }
}
