using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;

namespace MagicTools.Services;

public static class RegStore
{
    public const string BlockLm = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked";
    public const string BlockCu = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked";

    public static bool Exists(string path) => Open(path, false) != null;

    public static string GetString(string path, string name)
    {
        using var key = Open(path, false);
        return key?.GetValue(name) as string ?? "";
    }

    public static bool TryGetDword(string path, string name, out int value)
    {
        value = 0;
        using var key = Open(path, false);
        if (key?.GetValue(name) is int n)
        {
            value = n;
            return true;
        }
        return false;
    }

    public static bool ValueExists(string path, string name)
    {
        using var key = Open(path, false);
        return key?.GetValue(name) != null || (key != null && key.GetValueNames().Any(n => n.Equals(name, StringComparison.OrdinalIgnoreCase)));
    }

    public static void SetString(string path, string name, string value)
    {
        using var key = Open(path, true, true) ?? throw new InvalidOperationException("无法写入 " + path);
        key.SetValue(name, value, RegistryValueKind.String);
    }

    public static void SetDword(string path, string name, int value)
    {
        using var key = Open(path, true, true) ?? throw new InvalidOperationException("无法写入 " + path);
        key.SetValue(name, value, RegistryValueKind.DWord);
    }

    public static void DeleteValue(string path, string name)
    {
        using var key = Open(path, true);
        try { key?.DeleteValue(name, false); } catch (ArgumentException) { }
    }

    public static IReadOnlyList<string> SubKeys(string path)
    {
        using var key = Open(path, false);
        if (key == null) return [];
        try { return key.GetSubKeyNames(); }
        catch { return []; }
    }

    public static IReadOnlyList<string> ValueNames(string path)
    {
        using var key = Open(path, false);
        if (key == null) return [];
        try { return key.GetValueNames(); }
        catch { return []; }
    }

    public static void DeleteTree(string path)
    {
        if (!Split(path, out var root, out var sub) || string.IsNullOrEmpty(sub)) return;
        var slash = sub.LastIndexOf('\\');
        if (slash < 0)
        {
            try { root.DeleteSubKeyTree(sub, false); } catch { }
            return;
        }
        using var parent = root.OpenSubKey(sub[..slash], true);
        try { parent?.DeleteSubKeyTree(sub[(slash + 1)..], false); } catch { }
    }

    public static bool MoveTree(string source, string dest)
    {
        if (!Exists(source)) return false;
        if (Exists(dest)) return false;
        try
        {
            CopyTree(source, dest);
            DeleteTree(source);
            return Exists(dest);
        }
        catch
        {
            return false;
        }
    }

    public static void CopyTree(string source, string dest)
    {
        using var src = Open(source, false) ?? throw new InvalidOperationException(source);
        using var dst = Open(dest, true, true) ?? throw new InvalidOperationException(dest);
        foreach (var name in src.GetValueNames())
        {
            var value = src.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            var kind = src.GetValueKind(name);
            if (value != null) dst.SetValue(name, value, kind);
        }
        foreach (var child in src.GetSubKeyNames())
            CopyTree(Join(source, child), Join(dest, child));
    }

    public static string Join(string a, string b)
    {
        if (string.IsNullOrEmpty(a)) return b;
        if (string.IsNullOrEmpty(b)) return a;
        return a.EndsWith('\\') ? a + b : a + "\\" + b;
    }

    public static string Parent(string path)
    {
        var i = path.LastIndexOf('\\');
        return i < 0 ? "" : path[..i];
    }

    public static string Name(string path)
    {
        var i = path.LastIndexOf('\\');
        return i < 0 ? path : path[(i + 1)..];
    }

    public static string LoadIndirect(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text[0] != '@') return text;
        var buffer = new char[1024];
        return SHLoadIndirectString(text, buffer, buffer.Length, IntPtr.Zero) == 0
            ? new string(buffer).TrimEnd('\0')
            : "";
    }

    public static void JumpRegEdit(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        SetString(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Applets\Regedit", "LastKey", "Computer\\" + path);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("regedit.exe") { UseShellExecute = true });
    }

    public static void Reveal(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path) && !Directory.Exists(path)) return;
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
    }

    public static RegistryKey? Open(string path, bool writable, bool create = false)
    {
        if (!Split(path, out var root, out var sub)) return null;
        if (string.IsNullOrEmpty(sub)) return root;
        var key = root.OpenSubKey(sub, writable);
        if (key != null || !create) return key;
        try { return root.CreateSubKey(sub, writable); }
        catch (UnauthorizedAccessException)
        {
            TakeOwnership(path);
            return root.CreateSubKey(sub, writable);
        }
    }

    public static void TakeOwnership(string path)
    {
        if (!Split(path, out var root, out var sub) || string.IsNullOrEmpty(sub)) return;
        EnablePrivilege("SeTakeOwnershipPrivilege");
        EnablePrivilege("SeRestorePrivilege");
        using var key = root.OpenSubKey(sub, RegistryRights.TakeOwnership | RegistryRights.ReadPermissions | RegistryRights.ChangePermissions);
        if (key == null) return;
        var admin = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var sec = key.GetAccessControl(AccessControlSections.Owner);
        sec.SetOwner(admin);
        key.SetAccessControl(sec);
        sec = new RegistrySecurity();
        sec.SetOwner(admin);
        sec.AddAccessRule(new RegistryAccessRule(admin, RegistryRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        key.SetAccessControl(sec);
    }

    private static bool Split(string path, out RegistryKey root, out string sub)
    {
        root = Registry.CurrentUser;
        sub = "";
        var i = path.IndexOf('\\');
        var head = i < 0 ? path : path[..i];
        sub = i < 0 ? "" : path[(i + 1)..];
        root = head.ToUpperInvariant() switch
        {
            "HKEY_CLASSES_ROOT" or "HKCR" => Registry.ClassesRoot,
            "HKEY_CURRENT_USER" or "HKCU" => Registry.CurrentUser,
            "HKEY_LOCAL_MACHINE" or "HKLM" => Registry.LocalMachine,
            "HKEY_USERS" or "HKU" => Registry.Users,
            _ => null!
        };
        return root != null;
    }

    private static void EnablePrivilege(string name)
    {
        if (!OpenProcessToken(GetCurrentProcess(), 0x0020 | 0x0008, out var token)) return;
        try
        {
            if (!LookupPrivilegeValue(null, name, out var luid)) return;
            var tp = new TokenPrivileges { Count = 1, Luid = luid, Attributes = 0x00000002 };
            AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero);
        }
        finally { CloseHandle(token); }
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHLoadIndirectString(string source, char[] buffer, int chars, IntPtr reserved);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool LookupPrivilegeValue(string? system, string name, out long luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TokenPrivileges newState, int length, IntPtr prev, IntPtr retLen);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [StructLayout(LayoutKind.Sequential)]
    private struct TokenPrivileges
    {
        public int Count;
        public long Luid;
        public int Attributes;
    }
}
