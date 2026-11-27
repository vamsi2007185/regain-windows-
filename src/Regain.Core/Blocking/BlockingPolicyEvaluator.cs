using Regain.Core.Models;
using Regain.Core.Timer;

namespace Regain.Core.Blocking;

public static class SystemProcessSafetyGuard
{
    private static readonly HashSet<string> CriticalProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        // Core Windows OS & shell
        "system", "idle", "registry", "smss", "csrss", "wininit", "winlogon",
        "services", "lsass", "lsaiso", "svchost", "dwm", "fontdrvhost", "sihost",
        "explorer", "taskmgr", "taskhostw", "conhost", "ctfmon", "audiodg",
        "spoolsv", "searchindexer", "runtimebroker", "applicationframehost",
        "shellexperiencehost", "startmenuexperiencehost", "textinputhost",
        "werfault", "wmiprvse", "dllhost", "rundll32", "consent", "mmc",
        // Windows Security & Defender
        "securityhealthservice", "securityhealthsystray", "sechealthui",
        "msmpeng", "nissrv", "smartscreen", "windowsdefender",
        // Windows Accessibility Tools
        "narrator", "magnify", "osk", "tabtip", "atbroker", "voiceaccess",
        // Regain itself
        "regain", "regain.desktop"
    };

    public static string NormalizeProcessName(string rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName)) return string.Empty;
        var trimmed = rawName.Trim();
        if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^4];
        }
        return trimmed.ToLowerInvariant();
    }

    public static bool IsSystemCritical(string processName)
    {
        var normalized = NormalizeProcessName(processName);
        return string.IsNullOrWhiteSpace(normalized) || CriticalProcessNames.Contains(normalized);
    }
}

public static class BlockingPolicyEvaluator
{
    public static ActiveBlockingDecision Evaluate(
        TimerPhase timerPhase,
        IEnumerable<StudySchedule> schedules,
        IEnumerable<BlockedAppRule> appRules,
        IEnumerable<BlockedWebsiteRule> websiteRules,
        DateTime localNow,
        bool isStrictLocked = false)
    {
        bool focusActive = timerPhase == TimerPhase.Focusing
            || (timerPhase == TimerPhase.PausedFocus && isStrictLocked);
        var activeScheduleIds = schedules
            .Where(s => s.IsActiveAt(localNow))
            .Select(s => s.Id)
            .ToHashSet();
        bool anyScheduleActive = activeScheduleIds.Count > 0;

        var apps = appRules
            .Where(r => r.IsEnabled && !SystemProcessSafetyGuard.IsSystemCritical(r.ProcessName))
            .Where(r =>
                (r.BlockDuringFocus && focusActive) ||
                (r.BlockOnSchedule && (r.ScheduleId.HasValue ? activeScheduleIds.Contains(r.ScheduleId.Value) : anyScheduleActive)))
            .ToList();

        var websites = websiteRules
            .Where(r => r.IsEnabled)
            .Where(r =>
                (r.BlockDuringFocus && focusActive) ||
                (r.BlockOnSchedule && (r.ScheduleId.HasValue ? activeScheduleIds.Contains(r.ScheduleId.Value) : anyScheduleActive)))
            .ToList();

        return new ActiveBlockingDecision(apps, websites, focusActive, anyScheduleActive);
    }
}
