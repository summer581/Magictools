namespace MagicTools.Models;

public sealed class NavPage
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public string Hint { get; init; } = "";
    public bool NeedsArg { get; init; }
    public string ArgPrompt { get; init; } = "";
    public string ArgSample { get; init; } = "";
}

public sealed class NavSection
{
    public required string Title { get; init; }
    public bool Expanded { get; set; }
    public required IReadOnlyList<NavPage> Pages { get; init; }
}

public sealed class NavGroup
{
    public required string Title { get; init; }
    public required string Icon { get; init; }
    public string? PageId { get; init; }
    public bool Expanded { get; set; }
    public IReadOnlyList<NavSection> Sections { get; init; } = [];
}
