using Regain.Core.Timer;

namespace Regain.Core.Blocking;

public enum OverlayResolution
{
    ReturnToFocus = 0,
    AllowOnce = 1
}

public sealed record AppBlockTrigger(
    bool ShouldShowOverlay,
    bool ShouldReactivateExistingOverlay,
    BlockedAppRule? MatchedRule,
    ForegroundAppInfo? ForegroundApp);

public sealed class AppBlockingCoordinator
{
    public static readonly TimeSpan DefaultAllowOnceCooldown = TimeSpan.FromMinutes(5);

    private readonly ITimeProvider _timeProvider;
    private readonly Dictionary<string, DateTimeOffset> _allowOnceExpirations = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _sync = new();

    private bool _isOverlayOpen;
    private string? _activeOverlayProcess;

    public AppBlockingCoordinator(ITimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? new SystemTimeProvider();
    }

    public bool IsOverlayOpen
    {
        get { lock (_sync) return _isOverlayOpen; }
    }

    public bool HasActiveAllowOncePasses
    {
        get { lock (_sync) return _allowOnceExpirations.Count > 0; }
    }

    public AppBlockTrigger EvaluateForeground(
        ForegroundAppInfo? foreground,
        ActiveBlockingDecision policy,
        IProcessPresenceChecker? processChecker = null)
    {
        lock (_sync)
        {
            CleanupAllowOncePassesLocked(processChecker);

            if (!policy.IsFocusSessionBlockingActive && !policy.IsScheduledBlockingActive)
            {
                _allowOnceExpirations.Clear();
                return new AppBlockTrigger(false, false, null, foreground);
            }

            if (foreground is null || foreground.IsSystemCritical || SystemProcessSafetyGuard.IsSystemCritical(foreground.ProcessName))
            {
                return new AppBlockTrigger(false, false, null, foreground);
            }

            var normalized = SystemProcessSafetyGuard.NormalizeProcessName(foreground.ProcessName);
            var matched = policy.BlockedApps.FirstOrDefault(
                r => r.IsEnabled && string.Equals(
                    SystemProcessSafetyGuard.NormalizeProcessName(r.ProcessName),
                    normalized,
                    StringComparison.OrdinalIgnoreCase));

            if (matched is null)
            {
                return new AppBlockTrigger(false, false, null, foreground);
            }

            if (_isOverlayOpen)
            {
                return new AppBlockTrigger(false, true, matched, foreground);
            }

            if (_allowOnceExpirations.TryGetValue(normalized, out var expiry) && _timeProvider.UtcNow < expiry)
            {
                return new AppBlockTrigger(false, false, matched, foreground);
            }

            _isOverlayOpen = true;
            _activeOverlayProcess = normalized;
            return new AppBlockTrigger(true, false, matched, foreground);
        }
    }

    public void ResolveOverlay(OverlayResolution resolution, TimeSpan? allowOnceCooldown = null)
    {
        lock (_sync)
        {
            if (resolution == OverlayResolution.AllowOnce && !string.IsNullOrWhiteSpace(_activeOverlayProcess))
            {
                var duration = allowOnceCooldown ?? DefaultAllowOnceCooldown;
                _allowOnceExpirations[_activeOverlayProcess] = _timeProvider.UtcNow + duration;
            }

            _isOverlayOpen = false;
            _activeOverlayProcess = null;
        }
    }

    public void RefreshAllowOncePasses(IProcessPresenceChecker? processChecker = null)
    {
        lock (_sync)
        {
            CleanupAllowOncePassesLocked(processChecker);
        }
    }

    public TimeSpan? GetRemainingAllowOnceCooldown(string processName)
    {
        var normalized = SystemProcessSafetyGuard.NormalizeProcessName(processName);
        lock (_sync)
        {
            if (!_allowOnceExpirations.TryGetValue(normalized, out var expiry))
            {
                return null;
            }

            var remaining = expiry - _timeProvider.UtcNow;
            return remaining > TimeSpan.Zero ? remaining : null;
        }
    }

    public void ClearAllAllowOncePasses()
    {
        lock (_sync)
        {
            _allowOnceExpirations.Clear();
        }
    }

    private void CleanupAllowOncePassesLocked(IProcessPresenceChecker? processChecker)
    {
        if (_allowOnceExpirations.Count == 0) return;

        var now = _timeProvider.UtcNow;
        var toRemove = new List<string>();
        foreach (var kv in _allowOnceExpirations)
        {
            if (now >= kv.Value)
            {
                toRemove.Add(kv.Key);
            }
            else if (processChecker is not null && !processChecker.IsProcessRunning(kv.Key))
            {
                toRemove.Add(kv.Key);
            }
        }

        foreach (var key in toRemove)
        {
            _allowOnceExpirations.Remove(key);
        }
    }
}
