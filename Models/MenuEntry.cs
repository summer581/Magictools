using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace MagicTools.Models;

public enum EntryKind
{
    Shell,
    ShellEx,
    ShellNew,
    SendTo,
    OpenWith,
    WinXGroup,
    WinX,
    GuidBlocked,
    Store,
    Ie,
    Rule
}

public sealed class MenuEntry : INotifyPropertyChanged
{
    private bool _visible;
    private string _title = "";
    private string _subtitle = "";
    private string _command = "";

    public EntryKind Kind { get; init; }
    public string RegPath { get; set; } = "";
    public string FilePath { get; set; } = "";
    public string GuidText { get; set; } = "";
    public string Extra { get; set; } = "";
    public string ValueName { get; set; } = "";
    public bool CanToggle { get; init; }
    public bool CanRename { get; init; }
    public bool CanCommand { get; init; }
    public bool CanDelete { get; init; }
    public bool CanReg { get; init; }
    public bool CanFile { get; init; }
    public bool IsOpen { get; init; }
    public bool IsSubMenu { get; init; }
    public bool IsDragDrop { get; init; }
    public bool NeedsRestart { get; init; }
    public string KindLabel { get; init; } = "";

    public string Title
    {
        get => _title;
        set { _title = value; Notify(); Notify(nameof(Badge)); }
    }

    public string Subtitle
    {
        get => _subtitle;
        set { _subtitle = value; Notify(); }
    }

    public string Command
    {
        get => _command;
        set { _command = value; Notify(); }
    }

    public bool Visible
    {
        get => _visible;
        set { _visible = value; Notify(); Notify(nameof(StateText)); }
    }

    public string Badge => string.IsNullOrEmpty(Title) ? "·" : Title[..1];
    public string StateText => Visible ? "显示" : "已隐藏";

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Notify([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
