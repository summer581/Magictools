using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;

namespace MagicTools.Services;

/// <summary>
/// 管理员进程收不到资源管理器的 OLE 拖放。这里改走 WM_DROPFILES，
/// 并放行低完整性级别发来的投放消息。不能再把 AllowDrop 设为 true，两者不能同时注册。
/// </summary>
public static class ElevatedFileDrop
{
    const uint WM_DROPFILES = 0x0233;
    const uint WM_COPYDATA = 0x004A;
    const uint WM_COPYGLOBALDATA = 0x0049;
    const uint MSGFLT_ALLOW = 1;

    static IntPtr _hwnd;
    static bool _enabled;
    static Action<string[]>? _callback;

    public static void Attach(Window window, Action<string[]> onFiles)
    {
        if (_hwnd != IntPtr.Zero) return;
        var hwnd = new WindowInteropHelper(window).Handle;
        var source = HwndSource.FromHwnd(hwnd);
        if (source == null || hwnd == IntPtr.Zero) return;
        _callback = onFiles;
        _hwnd = hwnd;

        var status = new ChangeFilterStruct { CbSize = 8 };
        foreach (var msg in new[] { WM_DROPFILES, WM_COPYGLOBALDATA, WM_COPYDATA })
            ChangeWindowMessageFilterEx(_hwnd, msg, MSGFLT_ALLOW, in status);

        source.AddHook(Hook);
        window.Activated += (_, _) => Apply();
        Apply();
    }

    public static void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        Apply();
    }

    static void Apply()
    {
        if (_hwnd == IntPtr.Zero) return;
        if (_enabled) RevokeDragDrop(_hwnd);
        DragAcceptFiles(_hwnd, _enabled);
    }

    static IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if ((uint)msg != WM_DROPFILES) return IntPtr.Zero;
        handled = true;
        try
        {
            var files = ReadFiles(wParam);
            if (_enabled && files.Length > 0) _callback?.Invoke(files);
        }
        finally
        {
            DragFinish(wParam);
        }
        return IntPtr.Zero;
    }

    static string[] ReadFiles(IntPtr hDrop)
    {
        uint count = DragQueryFile(hDrop, 0xFFFFFFFF, null, 0);
        var files = new List<string>((int)count);
        for (uint i = 0; i < count; i++)
        {
            uint len = DragQueryFile(hDrop, i, null, 0);
            if (len == 0) continue;
            var sb = new StringBuilder((int)len + 1);
            if (DragQueryFile(hDrop, i, sb, sb.Capacity) == 0) continue;
            if (sb.Length > 0) files.Add(sb.ToString());
        }
        return files.ToArray();
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool ChangeWindowMessageFilterEx(IntPtr hWnd, uint message, uint action, in ChangeFilterStruct changeFilter);

    [DllImport("shell32.dll")]
    static extern void DragAcceptFiles(IntPtr hWnd, bool fAccept);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "DragQueryFileW")]
    static extern uint DragQueryFile(IntPtr hDrop, uint iFile, StringBuilder? lpszFile, int cch);

    [DllImport("shell32.dll")]
    static extern void DragFinish(IntPtr hDrop);

    [DllImport("ole32.dll")]
    static extern int RevokeDragDrop(IntPtr hwnd);

    [StructLayout(LayoutKind.Sequential)]
    struct ChangeFilterStruct
    {
        public uint CbSize;
        public uint ExtStatus;
    }
}
