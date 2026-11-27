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
    public string HostsContent { get; set; } = "127.0.0.1 localhost\r\n10.0.0.2 internal.corp\r\n# trailing comment\r\n192.168.1.50 nas.local\r\n";
    public bool Admin { get; set; } = true;
    public bool SimulateReadFailure { get; set; }
    public bool SimulateWriteFailure { get; set; }
    public int ApplyCalls { get; private set; }
    public int RestoreCalls { get; private set; }

    public bool IsAdministrator() => Admin;

    public HostsInspectionResult InspectHosts()
    {
        if (SimulateReadFailure)
        {
            return new HostsInspectionResult(HostsInspectionState.ReadFailed, [], "Simulated hosts read lock");
        }

        if (!HostsContent.Contains(HostsBlockFormatter.BeginMarker, StringComparison.Ordinal))
        {
            return new HostsInspectionResult(HostsInspectionState.Clean, []);
        }

        return new HostsInspectionResult(HostsInspectionState.HasManagedEntries, GetManagedDomains());
    }

    public bool HasManagedEntries() => InspectHosts().HasManagedEntries;

    public IReadOnlyList<string> GetManagedDomains()
    {
        if (!HostsContent.Contains(HostsBlockFormatter.BeginMarker, StringComparison.Ordinal)) return [];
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

    public Task<WebsiteBlockOperationResult> ApplyBlocklistAsync(IEnumerable<string> domains, CancellationToken ct = default)
    {
        ApplyCalls++;
        if (!Admin)
            return Task.FromResult(new WebsiteBlockOperationResult(false, true, false, "Admin required"));
        if (SimulateWriteFailure)
            return Task.FromResult(new WebsiteBlockOperationResult(false, false, false, "Simulated IO failure"));

        HostsContent = HostsBlockFormatter.UpsertManagedSection(HostsContent, domains);
        return Task.FromResult(new WebsiteBlockOperationResult(true, false, false, "Applied"));
    }

    public Task<WebsiteBlockOperationResult> RestoreNetworkSettingsAsync(CancellationToken ct = default)
    {
        RestoreCalls++;
        if (SimulateReadFailure)
            return Task.FromResult(new WebsiteBlockOperationResult(false, false, false, "Simulated hosts read lock"));
        if (!HasManagedEntries())
            return Task.FromResult(new WebsiteBlockOperationResult(true, false, false, "No managed entries"));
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

        Assert.True(coordinator.EvaluateForeground(discordFg, policy, presence).ShouldShowOverlay);
        coordinator.ResolveOverlay(OverlayResolution.AllowOnce, TimeSpan.FromMinutes(5));

        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.False(coordinator.EvaluateForeground(discordFg, policy, presence).ShouldShowOverlay);
        Assert.NotNull(coordinator.GetRemainingAllowOnceCooldown("discord"));

        clock.Advance(TimeSpan.FromMinutes(3));
        Assert.True(coordinator.EvaluateForeground(discordFg, policy, presence).ShouldShowOverlay);

        coordinator.ResolveOverlay(OverlayResolution.AllowOnce, TimeSpan.FromMinutes(5));
        presence.Running.Remove("discord");
        coordinator.RefreshAllowOncePasses(presence);
        Assert.Null(coordinator.GetRemainingAllowOnceCooldown("discord"));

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

        engine.StartFocus(TimeSpan.FromMinutes(20), TimerMode.Countdown, SampleActivity, strictLock: false);
        var focusingPolicy = BlockingPolicyEvaluator.Evaluate(engine.Phase, [], apps, sites, clock.LocalNow, engine.IsStrictLocked);
        var applyRes = await webCoordinator.ReconcileAsync(focusingPolicy, hasExplicitUserConsent: true);
        Assert.True(applyRes.IsBlockedActive);
        Assert.True(driver.HasManagedEntries());
        Assert.Contains("10.0.0.2 internal.corp", driver.HostsContent);

        engine.Pause();
        var pausedPolicy = BlockingPolicyEvaluator.Evaluate(engine.Phase, [], apps, sites, clock.LocalNow, engine.IsStrictLocked);
        Assert.Empty(pausedPolicy.BlockedApps);
        var pauseRes = await webCoordinator.ReconcileAsync(pausedPolicy, hasExplicitUserConsent: true);
        Assert.False(pauseRes.IsBlockedActive);
        Assert.False(driver.HasManagedEntries());
        Assert.Contains("10.0.0.2 internal.corp", driver.HostsContent);

        engine.Resume();
        var resumedPolicy = BlockingPolicyEvaluator.Evaluate(engine.Phase, [], apps, sites, clock.LocalNow, engine.IsStrictLocked);
        var resumeRes = await webCoordinator.ReconcileAsync(resumedPolicy, hasExplicitUserConsent: true);
        Assert.True(resumeRes.IsBlockedActive);
        Assert.True(driver.HasManagedEntries());

        clock.Advance(TimeSpan.FromMinutes(20));
        engine.Tick();
        Assert.Equal(TimerPhase.Completed, engine.Phase);
        var donePolicy = BlockingPolicyEvaluator.Evaluate(engine.Phase, [], apps, sites, clock.LocalNow, engine.IsStrictLocked);
        var doneRes = await webCoordinator.ReconcileAsync(donePolicy, hasExplicitUserConsent: true);
        Assert.False(doneRes.IsBlockedActive);
        Assert.False(driver.HasManagedEntries());
    }

    [Fact]
    public async Task ConsentRevocation_WithAdmin_RemovesManagedEntriesAndStopsFutureBlocking()
    {
        var driver = new InMemoryHostsWebsiteBlockerDriver { Admin = true };
        var webCoordinator = new WebsiteBlockingCoordinator(driver);
        var sites = new[] { new BlockedWebsiteRule { Id = 1, Domain = "instagram.com", BlockDuringFocus = true, IsEnabled = true } };
        var activePolicy = BlockingPolicyEvaluator.Evaluate(TimerPhase.Focusing, [], [], sites, DateTime.Now);

        // Apply with consent
        var applied = await webCoordinator.ReconcileAsync(activePolicy, hasExplicitUserConsent: true);
        Assert.True(applied.IsBlockedActive);
        Assert.True(driver.HasManagedEntries());

        // Revoke consent WHILE focus session & rules are still active -> MUST remove Regain-managed entries!
        var revoked = await webCoordinator.ReconcileAsync(activePolicy, hasExplicitUserConsent: false);
        Assert.True(revoked.Changed);
        Assert.False(revoked.IsBlockedActive);
        Assert.False(revoked.HasWarning);
        Assert.False(driver.HasManagedEntries());
        Assert.Contains("10.0.0.2 internal.corp", driver.HostsContent);
        Assert.Contains("192.168.1.50 nas.local", driver.HostsContent);

        // Future reconciles while consent remains false must NOT re-apply blocks.
        int applyCountBefore = driver.ApplyCalls;
        var nextCheck = await webCoordinator.ReconcileAsync(activePolicy, hasExplicitUserConsent: false);
        Assert.False(nextCheck.IsBlockedActive);
        Assert.Equal(applyCountBefore, driver.ApplyCalls);
    }

    [Fact]
    public async Task ConsentRevocation_WithoutAdmin_ReportsElevationFailureAndDoesNotClaimClean()
    {
        var driver = new InMemoryHostsWebsiteBlockerDriver { Admin = true };
        var webCoordinator = new WebsiteBlockingCoordinator(driver);
        var sites = new[] { new BlockedWebsiteRule { Id = 1, Domain = "reddit.com", BlockDuringFocus = true, IsEnabled = true } };
        var activePolicy = BlockingPolicyEvaluator.Evaluate(TimerPhase.Focusing, [], [], sites, DateTime.Now);

        await webCoordinator.ReconcileAsync(activePolicy, hasExplicitUserConsent: true);
        Assert.True(driver.HasManagedEntries());

        // Drop admin privileges, then revoke consent -> cleanup must fail loudly with elevation notice.
        driver.Admin = false;
        var revokedNoAdmin = await webCoordinator.ReconcileAsync(activePolicy, hasExplicitUserConsent: false);
        Assert.True(revokedNoAdmin.HasWarning);
        Assert.True(revokedNoAdmin.IsBlockedActive);
        Assert.True(driver.HasManagedEntries());
        Assert.Contains("Administrator privileges are required", revokedNoAdmin.StatusMessage);

        // Once restarted with Admin, cleanup succeeds cleanly.
        driver.Admin = true;
        var cleaned = await webCoordinator.ReconcileAsync(activePolicy, hasExplicitUserConsent: false);
        Assert.False(cleaned.HasWarning);
        Assert.False(cleaned.IsBlockedActive);
        Assert.False(driver.HasManagedEntries());
    }

    [Fact]
    public async Task Coordinator_WhenHostsReadFails_NeverClaimsCleanAndReportsError()
    {
        var driver = new InMemoryHostsWebsiteBlockerDriver { Admin = true, SimulateReadFailure = true };
        var coordinator = new WebsiteBlockingCoordinator(driver);
        var idlePolicy = BlockingPolicyEvaluator.Evaluate(TimerPhase.Idle, [], [], [], DateTime.Now);

        var outcome = await coordinator.ReconcileAsync(idlePolicy, hasExplicitUserConsent: false);
        Assert.True(outcome.HasWarning);
        Assert.True(outcome.IsBlockedActive);
        Assert.Contains("Simulated hosts read lock", outcome.StatusMessage);
    }

    [Fact]
    public async Task ScheduleBasedBlockingAndEndCleanup_WorkWithConsentAndFailureSafety()
    {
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

        var noConsent = await webCoordinator.ReconcileAsync(duringSchedule, hasExplicitUserConsent: false);
        Assert.True(noConsent.HasWarning);
        Assert.False(driver.HasManagedEntries());
        Assert.Equal(0, driver.ApplyCalls);

        var applied = await webCoordinator.ReconcileAsync(duringSchedule, hasExplicitUserConsent: true);
        Assert.True(applied.IsBlockedActive);
        Assert.Contains("tiktok.com", driver.HostsContent);

        driver.SimulateWriteFailure = true;
        var afterSchedule = BlockingPolicyEvaluator.Evaluate(TimerPhase.Idle, schedules, [], sites, new DateTime(2026, 11, 27, 12, 0, 0));
        var failedRestore = await webCoordinator.ReconcileAsync(afterSchedule, hasExplicitUserConsent: true);
        Assert.True(failedRestore.HasWarning);
        Assert.True(failedRestore.IsBlockedActive);
        Assert.Contains("Simulated restore failure", failedRestore.StatusMessage);

        driver.SimulateWriteFailure = false;
        var cleanRestore = await webCoordinator.ReconcileAsync(afterSchedule, hasExplicitUserConsent: true);
        Assert.False(cleanRestore.IsBlockedActive);
        Assert.False(driver.HasManagedEntries());
        Assert.Contains("10.0.0.2 internal.corp", driver.HostsContent);
    }

    [Fact]
    public async Task ApplicationRestartRecovery_HandlesActiveExpiredScheduleRevokedConsentAndNoAdmin()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.Zero));
        var engine1 = new FocusTimerEngine(clock);
        engine1.StartFocus(TimeSpan.FromMinutes(30), TimerMode.Countdown, SampleActivity, strictLock: true);
        var snapshot = engine1.ExportSnapshot()!;

        var driver = new InMemoryHostsWebsiteBlockerDriver();
        var sites = new[] { new BlockedWebsiteRule { Id = 1, Domain = "reddit.com", BlockDuringFocus = true, BlockOnSchedule = true, IsEnabled = true } };
        var apps = new[] { new BlockedAppRule { Id = 1, ProcessName = "discord", DisplayName = "Discord", BlockDuringFocus = true, BlockOnSchedule = true, IsEnabled = true } };
        var schedules = new[]
        {
            new StudySchedule
            {
                Id = 1,
                Title = "Morning Block",
                StartTime = new TimeSpan(9, 0, 0),
                EndTime = new TimeSpan(10, 20, 0),
                DaysOfWeekMask = 127,
                IsEnabled = true
            }
        };

        // Apply active block before restart.
        var coordinator1 = new WebsiteBlockingCoordinator(driver);
        await coordinator1.ReconcileAsync(
            BlockingPolicyEvaluator.Evaluate(engine1.Phase, schedules, apps, sites, clock.LocalNow, engine1.IsStrictLocked),
            hasExplicitUserConsent: true);
        Assert.True(driver.HasManagedEntries());

        // 1. Restart during active session without Admin -> stays active, detects entries.
        driver.Admin = false;
        clock.Advance(TimeSpan.FromMinutes(10));
        var engineRecovered = new FocusTimerEngine(clock);
        engineRecovered.RestoreSnapshot(snapshot, SampleActivity);
        Assert.Equal(TimerPhase.Focusing, engineRecovered.Phase);

        // 2. Restart after BOTH session and schedule expire WITHOUT Admin -> detects stale entries and warns user!
        clock.Advance(TimeSpan.FromMinutes(30));
        var engineExpired = new FocusTimerEngine(clock);
        engineExpired.RestoreSnapshot(snapshot, SampleActivity);
        Assert.Equal(TimerPhase.Completed, engineExpired.Phase);

        var expiredPolicy = BlockingPolicyEvaluator.Evaluate(
            engineExpired.Phase,
            schedules,
            apps,
            sites,
            new DateTime(2026, 11, 27, 10, 40, 0),
            engineExpired.IsStrictLocked);

        var coordinatorNoAdmin = new WebsiteBlockingCoordinator(driver);
        var staleWarn = await coordinatorNoAdmin.ReconcileAsync(expiredPolicy, hasExplicitUserConsent: true);
        Assert.True(staleWarn.HasWarning);
        Assert.True(staleWarn.IsBlockedActive);
        Assert.Contains("Administrator privileges are required", staleWarn.StatusMessage);

        // 3. Restart WITH Admin AND consent already revoked -> still cleans up stale entries cleanly!
        driver.Admin = true;
        var coordinatorRevokedRestart = new WebsiteBlockingCoordinator(driver);
        var cleaned = await coordinatorRevokedRestart.ReconcileAsync(expiredPolicy, hasExplicitUserConsent: false);
        Assert.False(cleaned.HasWarning);
        Assert.False(cleaned.IsBlockedActive);
        Assert.False(driver.HasManagedEntries());
        Assert.Contains("10.0.0.2 internal.corp", driver.HostsContent);
        Assert.Contains("192.168.1.50 nas.local", driver.HostsContent);
    }
}
