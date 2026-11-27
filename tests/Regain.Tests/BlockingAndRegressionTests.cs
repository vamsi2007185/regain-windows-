using Regain.Core.Blocking;
using Regain.Core.Models;
using Regain.Core.Timer;
using Regain.Data;

namespace Regain.Tests;

public sealed class BlockingAndRegressionTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteDatabase _db;

    public BlockingAndRegressionTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "regain-m2-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _db = new SqliteDatabase(Path.Combine(_tempDir, "test.db"));
    }

    [Fact]
    public void PomodoroRestore_CatchesUpAcrossBothFocusAndBreakAtomically()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.Zero));
        var activity = new FocusActivity { Id = 1, Name = "Mathematics" };
        var engine = new FocusTimerEngine(clock);

        engine.StartFocus(TimeSpan.FromMinutes(25), TimerMode.Pomodoro, activity, strictLock: true, pomodoroBreakDuration: TimeSpan.FromMinutes(5));
        var snapshot = engine.ExportSnapshot()!;

        // Simulate app closed for 40 minutes (both 25m focus and 5m break elapsed).
        clock.Advance(TimeSpan.FromMinutes(40));
        var restored = new FocusTimerEngine(clock);
        FocusSessionRecord? completed = null;
        restored.SessionCompleted += (_, r) => completed = r;

        restored.RestoreSnapshot(snapshot, activity);

        Assert.Equal(TimerPhase.Completed, restored.Phase);
        Assert.False(restored.IsSessionActive);
        Assert.NotNull(completed);
        Assert.Equal(25 * 60, completed!.FocusedSeconds);
        Assert.Equal(5 * 60, completed.BreakSeconds);
        Assert.True(completed.WasStrictLocked);
    }

    [Fact]
    public void EnableStrictLock_MidSession_EnforcesLockUntilDone()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.Zero));
        var activity = new FocusActivity { Id = 1, Name = "Coding" };
        var engine = new FocusTimerEngine(clock);

        engine.StartFocus(TimeSpan.FromMinutes(15), TimerMode.Countdown, activity, strictLock: false);
        Assert.False(engine.IsStrictLocked);
        Assert.True(engine.EnableStrictLock());
        Assert.True(engine.IsStrictLocked);
        Assert.False(engine.TryEndSessionEarly(out _));
        Assert.False(engine.TryReset());
    }

    [Theory]
    [InlineData("csrss.exe", true)]
    [InlineData("svchost", true)]
    [InlineData("explorer.exe", true)]
    [InlineData("lsass", true)]
    [InlineData("Regain", true)]
    [InlineData("discord.exe", false)]
    [InlineData("steam", false)]
    [InlineData("chrome", false)]
    public void SystemProcessSafetyGuard_ProtectsCriticalProcesses(string proc, bool expectedCritical)
    {
        Assert.Equal(expectedCritical, SystemProcessSafetyGuard.IsSystemCritical(proc));
    }

    [Fact]
    public void BlockingPolicyEvaluator_EvaluatesFocusAndScheduleRules()
    {
        var schedules = new[]
        {
            new StudySchedule
            {
                Id = 10,
                Title = "Morning Block",
                StartTime = new TimeSpan(9, 0, 0),
                EndTime = new TimeSpan(12, 0, 0),
                DaysOfWeekMask = 127,
                IsEnabled = true
            }
        };

        var apps = new[]
        {
            new BlockedAppRule { Id = 1, ProcessName = "discord", BlockDuringFocus = true, BlockOnSchedule = false, IsEnabled = true },
            new BlockedAppRule { Id = 2, ProcessName = "steam", BlockDuringFocus = false, BlockOnSchedule = true, ScheduleId = 10, IsEnabled = true },
            new BlockedAppRule { Id = 3, ProcessName = "svchost", BlockDuringFocus = true, BlockOnSchedule = true, IsEnabled = true },
            new BlockedAppRule { Id = 4, ProcessName = "spotify", BlockDuringFocus = true, IsEnabled = false }
        };

        var sites = new[]
        {
            new BlockedWebsiteRule { Id = 1, Domain = "instagram.com", Category = WebsiteCategory.SocialMedia, BlockDuringFocus = true, IsEnabled = true },
            new BlockedWebsiteRule { Id = 2, Domain = "youtube.com", Category = WebsiteCategory.Entertainment, BlockDuringFocus = false, BlockOnSchedule = true, IsEnabled = true }
        };

        // At 10:00 AM while Idle -> scheduled rules match, focus-only rules do not.
        var at10Idle = BlockingPolicyEvaluator.Evaluate(
            TimerPhase.Idle,
            schedules,
            apps,
            sites,
            new DateTime(2026, 11, 27, 10, 0, 0));

        Assert.Single(at10Idle.BlockedApps);
        Assert.Equal("steam", at10Idle.BlockedApps[0].ProcessName);
        Assert.Single(at10Idle.BlockedWebsites);
        Assert.Equal("youtube.com", at10Idle.BlockedWebsites[0].Domain);

        // At 10:00 AM while Focusing -> both focus and scheduled rules match; svchost & disabled spotify excluded.
        var at10Focus = BlockingPolicyEvaluator.Evaluate(
            TimerPhase.Focusing,
            schedules,
            apps,
            sites,
            new DateTime(2026, 11, 27, 10, 0, 0));

        Assert.Equal(2, at10Focus.BlockedApps.Count);
        Assert.Equal(2, at10Focus.BlockedWebsites.Count);
    }

    [Fact]
    public void HostsBlockFormatter_UpsertsAndRestoresExistingEntriesCleanly()
    {
        const string originalHosts = "127.0.0.1 localhost\n# custom user entry\n10.0.0.5 intranet.local\n";

        var updated = HostsBlockFormatter.UpsertManagedSection(originalHosts, ["https://www.Instagram.com/reels", "reddit.com"]);
        Assert.Contains("10.0.0.5 intranet.local", updated);
        Assert.Contains("127.0.0.1 instagram.com", updated);
        Assert.Contains("127.0.0.1 www.instagram.com", updated);
        Assert.Contains("127.0.0.1 reddit.com", updated);

        var restored = HostsBlockFormatter.StripManagedSection(updated);
        Assert.DoesNotContain("instagram.com", restored);
        Assert.DoesNotContain(HostsBlockFormatter.BeginMarker, restored);
        Assert.Contains("10.0.0.5 intranet.local", restored);
        Assert.Contains("127.0.0.1 localhost", restored);
    }

    [Fact]
    public async Task BlockingRepositories_PersistAndRejectSystemCriticalProcesses()
    {
        await _db.InitializeAsync();
        var appRepo = new SqliteBlockedAppRepository(_db);
        var siteRepo = new SqliteBlockedWebsiteRepository(_db);
        var settingsRepo = new SqliteSettingsRepository(_db);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            appRepo.UpsertAsync(new BlockedAppRule { ProcessName = "explorer.exe", DisplayName = "Explorer" }));

        await appRepo.UpsertAsync(new BlockedAppRule { ProcessName = "Discord.exe", DisplayName = "Discord", BlockDuringFocus = true });
        var apps = await appRepo.GetAllAsync();
        Assert.Single(apps);
        Assert.Equal("discord", apps[0].ProcessName);

        await siteRepo.UpsertAsync(new BlockedWebsiteRule { Domain = "https://www.x.com/home", Category = WebsiteCategory.SocialMedia, IsEnabled = true });
        var sites = await siteRepo.GetAllAsync();
        Assert.Contains(sites, s => s.Domain == "x.com" && s.Category == WebsiteCategory.SocialMedia);

        var settings = await settingsRepo.GetAsync();
        Assert.False(settings.WebsiteBlockingConsentGranted);
        settings.WebsiteBlockingConsentGranted = true;
        await settingsRepo.SaveAsync(settings);
        Assert.True((await settingsRepo.GetAsync()).WebsiteBlockingConsentGranted);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, recursive: true); } catch { }
        }
    }
}
