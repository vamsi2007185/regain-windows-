namespace Regain.Core.Blocking;

public enum WebsiteCategory
{
    Custom = 0,
    SocialMedia = 1,
    ShortFormVideo = 2,
    Entertainment = 3,
    Gaming = 4,
    News = 5,
    AdultContent = 6
}

public sealed class BlockedAppRule
{
    public int Id { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public bool BlockDuringFocus { get; set; } = true;
    public bool BlockOnSchedule { get; set; }
    public int? ScheduleId { get; set; }
    public bool IsEnabled { get; set; } = true;
}

public sealed class BlockedWebsiteRule
{
    public int Id { get; set; }
    public string Domain { get; set; } = string.Empty;
    public WebsiteCategory Category { get; set; } = WebsiteCategory.Custom;
    public bool BlockDuringFocus { get; set; } = true;
    public bool BlockOnSchedule { get; set; }
    public int? ScheduleId { get; set; }
    public bool IsEnabled { get; set; } = true;
}

public sealed record ForegroundAppInfo(
    int ProcessId,
    string ProcessName,
    string WindowTitle,
    string? ExecutablePath,
    bool IsSystemCritical);

public sealed record ActiveBlockingDecision(
    IReadOnlyList<BlockedAppRule> BlockedApps,
    IReadOnlyList<BlockedWebsiteRule> BlockedWebsites,
    bool IsFocusSessionBlockingActive,
    bool IsScheduledBlockingActive);
