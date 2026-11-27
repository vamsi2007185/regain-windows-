using Regain.Core.Blocking;
using Regain.Core.Models;
using Regain.Core.Timer;

namespace Regain.Tests;

internal sealed class FakeProcessPresenceChecker : IProcessPresenceChecker
{
    public HashSet<string> Running { get; } = new(StringComparer.OrdinalIgnoreCase);
    public bool IsProcessRunning(string processName) => Running.Contains(SystemProcessSafetyGuard.NormalizeProcessName(processName));
}

internal sealed class InMemoryHostsWebsiteBlockerDriver : IWebsiteBlockerDriver
{
    public string HostsContent { get; set; } = "127.0.0.1 localhost\r\n10.0.0.2 internal.corp\r\n";
    public bool Admin { get; set; } = true;
    public bool SimulateWriteFailure { get; set; }
    public int ApplyCalls { get; private set; }
    public int RestoreCalls { get; private set; }

    public bool IsAdministrator() => Admin;

    public bool HasManagedEntries() =>
        HostsContent.Contains(HostsBlockFormatter.BeginMarker, StringComparison.Ordinal);

    public IReadOnlyList<string> GetManagedDomains()
    {
        if (!HasManagedEntries()) return [];
        var lines = HostsContent.Replace("\r\n", "\n").Split('\n');
        bool inside = false;
        var domains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line == HostsBlockFormatter.BeginMarker) { inside = true; continue; }
            if (line == HostsBlockFormatter.EndMarker) break;
            if (!inside || string.IsNullOrWhiteSpace(line) || line.StartsWith('#')) continue;
            var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2) domains.Add(HostsBlockFormatter.NormalizeDomain(parts[1]));
        }
        return domains.OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public string PreviewManagedSection(IEnumerable<string> domains) => HostsBlockFormatter.BuildManagedSection(domains);

    public Task<WebsiteBlockOperationResult> ApplyBlocklistAsync(IEnumerable<string> domains, bool hasExplicitUserConsent, CancellationToken ct = default)
    {
        ApplyCalls++;
        if (!hasExplicitUserConsent)
            return Task.FromResult(new WebsiteBlockOperationResult(false, false, true, "Consent required"));
        if (!Admin)
            return Task.FromResult(new WebsiteBlockOperationResult(false, true, false, "Admin required"));
        if (SimulateWriteFailure)
            return Task.FromResult(new WebsiteBlockOperationResult(false, false, false, "Simulated IO failure"));

        HostsContent = HostsBlockFormatter.UpsertManagedSection(HostsContent, domains);
        return Task.FromResult(new WebsiteBlockOperationResult(true, false, false, "Applied"));
    }

    public Task<WebsiteBlockOperationResult> RestoreNetworkSettingsAsync(bool hasExplicitUserConsent, CancellationToken ct = default)
    {
        RestoreCalls++;
        if (!hasExplicitUserConsent)
            return Task.FromResult(new WebsiteBlockOperationResult(false, false, true, "Consent required"));
        if (!Admin)
            return Task.FromResult(new WebsiteBlockOperationResult(false, true, false, "Admin required"));
        if (SimulateWriteFailure)
            return Task.FromResult(new WebsiteBlockOperationResult(false, false, false, "Simulated restore failure"));

        HostsContent = HostsBlockFormatter.StripManagedSection(HostsContent);
        return Task.FromResult(new WebsiteBlockOperationResult(true, false, false, "Restored"));
    }
}

public sealed class EnforcementCoordinatorTests
{
    private static readonly FocusActivity SampleActivity = new() { Id = 1, Name = "Deep Focus" };

    [Fact]
    public void FocusBasedBlocking_PreventsDuplicateOverlaysAndProtectsAccessibilityTools()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 27, 14, 0, 0, TimeSpan.Zero));
        var coordinator = new AppBlockingCoordinator(clock);
        var apps = new[] { new BlockedAppRule { Id = 1, ProcessName = "discord", DisplayName = "Discord", BlockDuringFocus = true, IsEnabled = true } };
        var policy = BlockingPolicyEvaluator.Evaluate(TimerPhase.Focusing, [], apps, [], clock.LocalNow);

        var discordFg = new ForegroundAppInfo(101, "discord", "Discord", null, false);
        var first = coordinator.EvaluateForeground(discordFg, policy);
        Assert.True(first.ShouldShowOverlay);
        Assert.Equal("discord", first.MatchedRule!.ProcessName);

        // While overlay is open, second evaluation must NOT spawn a duplicate overlay, but requests reactivation.
        var duplicate = coordinator.EvaluateForeground(discordFg, policy);
        Assert.False(duplicate.ShouldShowOverlay);
        Assert.True(duplicate.ShouldReactivateExistingOverlay);

        // Return to focus closes overlay; switching back to discord triggers again.
        coordinator.ResolveOverlay(OverlayResolution.ReturnToFocus);
        var retrigger = coordinator.EvaluateForeground(discordFg, policy);
        Assert.True(retrigger.ShouldShowOverlay);
        coordinator.ResolveOverlay(OverlayResolution.ReturnToFocus);

        // Windows accessibility & security tools must never be blocked.
        Assert.True(SystemProcessSafetyGuard.IsSystemCritical("narrator"));
        Assert.True(SystemProcessSafetyGuard.IsSystemCritical("magnify"));
        Assert.True(SystemProcessSafetyGuard.IsSystemCritical("osk"));
        Assert.True(SystemProcessSafetyGuard.IsSystemCritical("msmpeng"));
        Assert.True(SystemProcessSafetyGuard.IsSystemCritical("smartscreen"));
    }

    [Fact]
    public void EmergencyExit_AllowOnceRespectsCooldownAndReArmsWhenAppCloses()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 27, 14, 0, 0, TimeSpan.Zero));
        var coordinator = new AppBlockingCoordinator(clock);
        var presence = new FakeProcessPresenceChecker();
        presence.Running.Add("discord");

        var apps = new[] { new BlockedAppRule { Id = 1, ProcessName = "discord", DisplayName = "Discord", BlockDuringFocus = true, IsEnabled = true } };
        var policy = BlockingPolicyEvaluator.Evaluate(TimerPhase.Focusing, [], apps, [], clock.LocalNow);
        var discordFg = new ForegroundAppInfo(101, "discord", "Discord", null, false);

        // Trigger -> Emergency Exit (5m Allow Once).
        Assert.True(coordinator.EvaluateForeground(discordFg, policy, presence).ShouldShowOverlay);
        coordinator.ResolveOverlay(OverlayResolution.AllowOnce, TimeSpan.FromMinutes(5));

        // Immediately after Emergency Exit, Discord is allowed while open during cooldown.
        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.False(coordinator.EvaluateForeground(discordFg, policy, presence).ShouldShowOverlay);
        Assert.NotNull(coordinator.GetRemainingAllowOnceCooldown("discord"));

        // After 5m cooldown expires, enforcement resumes automatically.
        clock.Advance(TimeSpan.FromMinutes(3));
        Assert.True(coordinator.EvaluateForeground(discordFg, policy, presence).ShouldShowOverlay);

        // Grant Allow Once again, then simulate user closing Discord before cooldown expires.
        coordinator.ResolveOverlay(OverlayResolution.AllowOnce, TimeSpan.FromMinutes(5));
        presence.Running.Remove("discord");
        coordinator.RefreshAllowOncePasses(presence);
        Assert.Null(coordinator.GetRemainingAllowOnceCooldown("discord"));

        // Reopening Discord triggers block immediately!
        presence.Running.Add("discord");
        Assert.True(coordinator.EvaluateForeground(discordFg, policy, presence).ShouldShowOverlay);
    }

    [Fact]
    public async Task PausingResumingAndSessionCompletion_UpdatesAppAndWebsiteBlockingCorrectly()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 27, 14, 0, 0, TimeSpan.Zero));
        var engine = new FocusTimerEngine(clock);
        var driver = new InMemoryHostsWebsiteBlockerDriver();
        var webCoordinator = new WebsiteBlockingCoordinator(driver);

        var apps = new[] { new BlockedAppRule { Id = 1, ProcessName = "steam", DisplayName = "Steam", BlockDuringFocus = true, IsEnabled = true } };
        var sites = new[] { new BlockedWebsiteRule { Id = 1, Domain = "instagram.com", BlockDuringFocus = true, IsEnabled = true } };

        // Start non-strict focus -> blocking activates.
        engine.StartFocus(TimeSpan.FromMinutes(20), TimerMode.Countdown, SampleActivity, strictLock: false);
        var focusingPolicy = BlockingPolicyEvaluator.Evaluate(engine.Phase, [], apps, sites, clock.LocalNow, engine.IsStrictLocked);
        var applyRes = await webCoordinator.ReconcileAsync(focusingPolicy, hasExplicitUserConsent: true);
        Assert.True(applyRes.IsBlockedActive);
        Assert.True(driver.HasManagedEntries());
        Assert.Contains("10.0.0.2 internal.corp", driver.HostsContent);

        // Pause (non-strict) -> focus blocking pauses and restores hosts.
        engine.Pause();
        var pausedPolicy = BlockingPolicyEvaluator.Evaluate(engine.Phase, [], apps, sites, clock.LocalNow, engine.IsStrictLocked);
        Assert.Empty(pausedPolicy.BlockedApps);
        var pauseRes = await webCoordinator.ReconcileAsync(pausedPolicy, hasExplicitUserConsent: true);
        Assert.False(pauseRes.IsBlockedActive);
        Assert.False(driver.HasManagedEntries());
        Assert.Contains("10.0.0.2 internal.corp", driver.HostsContent);

        // Resume -> blocking activates again.
        engine.Resume();
        var resumedPolicy = BlockingPolicyEvaluator.Evaluate(engine.Phase, [], apps, sites, clock.LocalNow, engine.IsStrictLocked);
        var resumeRes = await webCoordinator.ReconcileAsync(resumedPolicy, hasExplicitUserConsent: true);
        Assert.True(resumeRes.IsBlockedActive);
        Assert.True(driver.HasManagedEntries());

        // Complete session -> blocking stops and hosts restored cleanly.
        clock.Advance(TimeSpan.FromMinutes(20));
        engine.Tick();
        Assert.Equal(TimerPhase.Completed, engine.Phase);
        var donePolicy = BlockingPolicyEvaluator.Evaluate(engine.Phase, [], apps, sites, clock.LocalNow, engine.IsStrictLocked);
        var doneRes = await webCoordinator.ReconcileAsync(donePolicy, hasExplicitUserConsent: true);
        Assert.False(doneRes.IsBlockedActive);
        Assert.False(driver.HasManagedEntries());
    }

    [Fact]
    public async Task ScheduleBasedBlockingAndConsentAndFailureSafety_WorkAsExpected()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 27, 9, 30, 0, TimeSpan.Zero));
        var driver = new InMemoryHostsWebsiteBlockerDriver();
        var webCoordinator = new WebsiteBlockingCoordinator(driver);

        var schedules = new[]
        {
            new StudySchedule
            {
                Id = 1,
                Title = "Morning Study",
                StartTime = new TimeSpan(9, 0, 0),
                EndTime = new TimeSpan(11, 0, 0),
                DaysOfWeekMask = 127,
                IsEnabled = true
            }
        };
        var sites = new[] { new BlockedWebsiteRule { Id = 1, Domain = "tiktok.com", BlockDuringFocus = false, BlockOnSchedule = true, IsEnabled = true } };

        var duringSchedule = BlockingPolicyEvaluator.Evaluate(TimerPhase.Idle, schedules, [], sites, new DateTime(2026, 11, 27, 9, 30, 0));

        // Without explicit consent, hosts is NEVER modified.
        var noConsent = await webCoordinator.ReconcileAsync(duringSchedule, hasExplicitUserConsent: false);
        Assert.True(noConsent.HasWarning);
        Assert.False(driver.HasManagedEntries());
        Assert.Equal(0, driver.ApplyCalls);

        // With consent, scheduled blocking applies.
        var applied = await webCoordinator.ReconcileAsync(duringSchedule, hasExplicitUserConsent: true);
        Assert.True(applied.IsBlockedActive);
        Assert.Contains("tiktok.com", driver.HostsContent);

        // If restoration fails (e.g., permission or IO error), coordinator surfaces warning safely without throwing.
        driver.SimulateWriteFailure = true;
        var afterSchedule = BlockingPolicyEvaluator.Evaluate(TimerPhase.Idle, schedules, [], sites, new DateTime(2026, 11, 27, 12, 0, 0));
        var failedRestore = await webCoordinator.ReconcileAsync(afterSchedule, hasExplicitUserConsent: true);
        Assert.True(failedRestore.HasWarning);
        Assert.Contains("Simulated restore failure", failedRestore.StatusMessage);

        // Once error clears, restoration succeeds and preserves unrelated hosts entries.
        driver.SimulateWriteFailure = false;
        var cleanRestore = await webCoordinator.ReconcileAsync(afterSchedule, hasExplicitUserConsent: true);
        Assert.False(cleanRestore.IsBlockedActive);
        Assert.False(driver.HasManagedEntries());
        Assert.Contains("10.0.0.2 internal.corp", driver.HostsContent);
    }

    [Fact]
    public async Task ApplicationRestartRecovery_RestoresActiveBlockingOrCleansExpiredHosts()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.Zero));
        var engine1 = new FocusTimerEngine(clock);
        engine1.StartFocus(TimeSpan.FromMinutes(30), TimerMode.Countdown, SampleActivity, strictLock: true);
        var snapshot = engine1.ExportSnapshot()!;

        var driver = new InMemoryHostsWebsiteBlockerDriver();
        var sites = new[] { new BlockedWebsiteRule { Id = 1, Domain = "reddit.com", BlockDuringFocus = true, IsEnabled = true } };
        var apps = new[] { new BlockedAppRule { Id = 1, ProcessName = "discord", DisplayName = "Discord", BlockDuringFocus = true, IsEnabled = true } };

        // Simulate hosts having active managed block when app closed.
        var coordinator1 = new WebsiteBlockingCoordinator(driver);
        await coordinator1.ReconcileAsync(
            BlockingPolicyEvaluator.Evaluate(engine1.Phase, [], apps, sites, clock.LocalNow, engine1.IsStrictLocked),
            hasExplicitUserConsent: true);
        Assert.True(driver.HasManagedEntries());

        // Case A: App restarts 10 minutes later (still 20m left) -> session & blocking recover active.
        clock.Advance(TimeSpan.FromMinutes(10));
        var engineRecovered = new FocusTimerEngine(clock);
        engineRecovered.RestoreSnapshot(snapshot, SampleActivity);
        Assert.Equal(TimerPhase.Focusing, engineRecovered.Phase);

        var coordinator2 = new WebsiteBlockingCoordinator(driver);
        var activePolicy = BlockingPolicyEvaluator.Evaluate(engineRecovered.Phase, [], apps, sites, clock.LocalNow, engineRecovered.IsStrictLocked);
        Assert.Single(activePolicy.BlockedApps);
        var recActive = await coordinator2.ReconcileAsync(activePolicy, hasExplicitUserConsent: true);
        Assert.True(recActive.IsBlockedActive);
        Assert.True(driver.HasManagedEntries());

        // Case B: App restarts 25 minutes later (deadline passed) -> engine completes and leftover hosts entries are cleaned up.
        clock.Advance(TimeSpan.FromMinutes(25));
        var engineExpired = new FocusTimerEngine(clock);
        engineExpired.RestoreSnapshot(snapshot, SampleActivity);
        Assert.Equal(TimerPhase.Completed, engineExpired.Phase);

        var coordinator3 = new WebsiteBlockingCoordinator(driver);
        var expiredPolicy = BlockingPolicyEvaluator.Evaluate(engineExpired.Phase, [], apps, sites, clock.LocalNow, engineExpired.IsStrictLocked);
        var recExpired = await coordinator3.ReconcileAsync(expiredPolicy, hasExplicitUserConsent: true);
        Assert.False(recExpired.IsBlockedActive);
        Assert.False(driver.HasManagedEntries());
        Assert.Contains("10.0.0.2 internal.corp", driver.HostsContent);
    }
}
