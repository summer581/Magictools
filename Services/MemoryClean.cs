using System.Runtime.InteropServices;
using System.Windows.Threading;
using Microsoft.Win32;

namespace MagicTools.Services;

public sealed class MemorySnapshot
{
    public ulong Total { get; init; }
    public ulong Used { get; init; }
    public int Percent { get; init; }
}

public sealed class MemoryResult
{
    public ulong Freed { get; set; }
    public List<string> Done { get; } = [];
    public List<string> Failed { get; } = [];
    public string Text
    {
        get
        {
            var head = Freed == 0 ? "这次没有腾出可用内存" : "已腾出 " + MemoryClean.Format(Freed);
            if (Failed.Count == 0) return head;
            return head + "。" + string.Join("，", Failed);
        }
    }
}

public static class MemoryClean
{
    public const int WorkingSet = 0x01;
    public const int SystemFileCache = 0x02;
    public const int StandbyLow = 0x04;
    public const int Standby = 0x08;
    public const int ModifiedList = 0x10;
    public const int Combine = 0x20;
    public const int RegistryCache = 0x40;
    public const int ModifiedFile = 0x80;
    public const int DefaultMask = WorkingSet | SystemFileCache | StandbyLow | RegistryCache | Combine | ModifiedFile;
    const int FreezeMask = Standby | ModifiedList;
    const string Settings = @"Software\magictools\Memory";

    const int SystemFileCacheInformation = 21;
    const int SystemMemoryListInformation = 80;
    const int SystemFileCacheInformationEx = 81;
    const int SystemCombinePhysicalMemoryInformation = 130;
    const int SystemRegistryReconciliationInformation = 155;

    const int MemoryEmptyWorkingSets = 2;
    const int MemoryFlushModifiedList = 3;
    const int MemoryPurgeStandbyList = 4;
    const int MemoryPurgeLowPriorityStandbyList = 5;

    static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromSeconds(1) };
    static int _mask = DefaultMask;
    static bool _autoUsage;
    static bool _autoInterval;
    static int _usageLimit = 90;
    static int _intervalMinutes = 30;
    static long _lastClean;
    static bool _started;

    public static event Action<MemorySnapshot>? Updated;

    public static int Mask => _mask;
    public static bool AutoUsage => _autoUsage;
    public static bool AutoInterval => _autoInterval;
    public static int UsageLimit => _usageLimit;
    public static int IntervalMinutes => _intervalMinutes;

    public static void Start()
    {
        if (_started) return;
        _started = true;
        Load();
        _lastClean = Environment.TickCount64;
        Timer.Tick += (_, _) =>
        {
            try
            {
                TryAuto();
                Updated?.Invoke(Read());
            }
            catch
            {
            }
        };
        Timer.Start();
    }

    public static MemorySnapshot Read()
    {
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref status))
            return new MemorySnapshot();
        var used = status.TotalPhys > status.AvailPhys ? status.TotalPhys - status.AvailPhys : 0;
        return new MemorySnapshot { Total = status.TotalPhys, Used = used, Percent = (int)status.MemoryLoad };
    }

    public static void Save(int mask, bool autoUsage, int usageLimit, bool autoInterval, int intervalMinutes)
    {
        _mask = mask;
        _autoUsage = autoUsage;
        _autoInterval = autoInterval;
        _usageLimit = Math.Clamp(usageLimit, 50, 99);
        _intervalMinutes = Math.Clamp(intervalMinutes, 1, 720);
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(Settings, true);
            if (key == null) return;
            key.SetValue("Mask", _mask, RegistryValueKind.DWord);
            key.SetValue("AutoUsage", _autoUsage ? 1 : 0, RegistryValueKind.DWord);
            key.SetValue("UsageLimit", _usageLimit, RegistryValueKind.DWord);
            key.SetValue("AutoInterval", _autoInterval ? 1 : 0, RegistryValueKind.DWord);
            key.SetValue("IntervalMinutes", _intervalMinutes, RegistryValueKind.DWord);
        }
        catch
        {
        }
    }

    public static MemoryResult Clean(int mask, bool auto)
    {
        if (auto) mask &= ~FreezeMask;
        var result = new MemoryResult();
        if (mask == 0) return result;
        if (!EnablePrivilege(13) || !EnablePrivilege(5))
            throw new InvalidOperationException("没有拿到清理内存所需的系统权限。请用管理员身份重新打开。");
        var before = Read().Used;
        if ((mask & WorkingSet) != 0) Step(result, "工作集", () => Command(MemoryEmptyWorkingSets));
        if ((mask & SystemFileCache) != 0) Step(result, "系统文件缓存", FlushFileCache);
        if ((mask & ModifiedFile) != 0) Step(result, "已修改文件缓存", FlushVolumes);
        if ((mask & ModifiedList) != 0) Step(result, "已修改页列表", () => Command(MemoryFlushModifiedList));
        if ((mask & Standby) != 0) Step(result, "待机列表", () => Command(MemoryPurgeStandbyList));
        if ((mask & StandbyLow) != 0) Step(result, "低优先级待机列表", () => Command(MemoryPurgeLowPriorityStandbyList));
        if ((mask & RegistryCache) != 0 && Environment.OSVersion.Version >= new Version(6, 3))
            Step(result, "注册表缓存", () => Check(NtSetSystemInformation(SystemRegistryReconciliationInformation, IntPtr.Zero, 0)));
        if ((mask & Combine) != 0 && Environment.OSVersion.Version >= new Version(10, 0))
            Step(result, "合并物理内存", CombineMemory);
        var after = Read().Used;
        result.Freed = before > after ? before - after : 0;
        _lastClean = Environment.TickCount64;
        return result;
    }

    public static string Format(ulong bytes)
    {
        if (bytes < 1024) return bytes + " B";
        if (bytes < 1024 * 1024) return (bytes / 1024d).ToString("0.#") + " KB";
        if (bytes < 1024d * 1024 * 1024) return (bytes / 1024d / 1024d).ToString("0.#") + " MB";
        return (bytes / 1024d / 1024d / 1024d).ToString("0.##") + " GB";
    }

    static void TryAuto()
    {
        if (!_autoUsage && !_autoInterval) return;
        var now = Environment.TickCount64;
        var elapsed = now - _lastClean;
        var byUsage = _autoUsage && Read().Percent >= _usageLimit && elapsed >= 30_000;
        var byInterval = _autoInterval && elapsed >= _intervalMinutes * 60_000L;
        if (byUsage || byInterval) Clean(_mask, true);
    }

    static void Load()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Settings);
            if (key == null) return;
            if (key.GetValue("Mask") is int mask) _mask = mask;
            _autoUsage = key.GetValue("AutoUsage") is int usage && usage != 0;
            _autoInterval = key.GetValue("AutoInterval") is int interval && interval != 0;
            if (key.GetValue("UsageLimit") is int limit) _usageLimit = Math.Clamp(limit, 50, 99);
            if (key.GetValue("IntervalMinutes") is int minutes) _intervalMinutes = Math.Clamp(minutes, 1, 720);
        }
        catch
        {
        }
    }

    static void Step(MemoryResult result, string name, Action action)
    {
        try
        {
            action();
            result.Done.Add(name);
        }
        catch (Exception ex)
        {
            result.Failed.Add(name + "失败：" + ex.Message);
        }
    }

    static void Command(int command)
    {
        var value = command;
        Check(NtSetSystemInformation(SystemMemoryListInformation, ref value, sizeof(int)));
    }

    static void FlushFileCache()
    {
        var info = new FileCacheInfo
        {
            MinimumWorkingSet = nuint.MaxValue,
            MaximumWorkingSet = nuint.MaxValue
        };
        var size = Marshal.SizeOf<FileCacheInfo>();
        var ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(info, ptr, false);
            var status = NtSetSystemInformation(SystemFileCacheInformationEx, ptr, size);
            if (status < 0) status = NtSetSystemInformation(SystemFileCacheInformation, ptr, size);
            Check(status);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    static void CombineMemory()
    {
        var info = new MemoryCombineInformationEx();
        var size = Marshal.SizeOf<MemoryCombineInformationEx>();
        var ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(info, ptr, false);
            Check(NtSetSystemInformation(SystemCombinePhysicalMemoryInformation, ptr, size));
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    static void FlushVolumes()
    {
        var failed = 0;
        var seen = 0;
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (!drive.IsReady || drive.DriveType is not (DriveType.Fixed or DriveType.Removable)) continue;
            var root = drive.Name.TrimEnd('\\');
            if (root.Length < 2) continue;
            seen++;
            var handle = CreateFile(@"\\.\" + root, 0x40000000, 0x3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (handle == new IntPtr(-1))
            {
                failed++;
                continue;
            }
            try
            {
                if (!FlushFileBuffers(handle)) failed++;
            }
            finally
            {
                CloseHandle(handle);
            }
        }
        if (seen > 0 && failed == seen) throw new InvalidOperationException("磁盘缓存没有刷出");
    }

    static void Check(int status)
    {
        if (status >= 0) return;
        var text = status switch
        {
            unchecked((int)0xC0000061) => "没有系统权限",
            unchecked((int)0xC0000022) => "系统拒绝访问",
            _ => "0x" + status.ToString("X8")
        };
        throw new InvalidOperationException(text);
    }

    static bool EnablePrivilege(uint id)
    {
        var status = RtlAdjustPrivilege(id, true, false, out _);
        return status >= 0;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

    [DllImport("ntdll.dll")]
    static extern int RtlAdjustPrivilege(uint privilege, bool enable, bool currentThread, out bool previous);

    [DllImport("ntdll.dll")]
    static extern int NtSetSystemInformation(int cls, ref int info, int length);

    [DllImport("ntdll.dll")]
    static extern int NtSetSystemInformation(int cls, IntPtr info, int length);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool FlushFileBuffers(IntPtr handle);

    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr handle);

    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Explicit, Size = 64)]
    struct FileCacheInfo
    {
        [FieldOffset(24)] public nuint MinimumWorkingSet;
        [FieldOffset(32)] public nuint MaximumWorkingSet;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MemoryCombineInformationEx
    {
        public IntPtr Handle;
        public nuint PagesCombined;
        public uint Flags;
    }
}
