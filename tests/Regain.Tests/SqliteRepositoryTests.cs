using Regain.Core.Models;
using Regain.Core.Timer;
using Regain.Data;

namespace Regain.Tests;

public sealed class SqliteRepositoryTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteDatabase _db;

    public SqliteRepositoryTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "regain-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _db = new SqliteDatabase(Path.Combine(_tempDir, "test.db"));
    }

    [Fact]
    public async Task Initialize_SeedsDefaultActivitiesAndSchedules()
    {
        await _db.InitializeAsync();
        var activities = await new SqliteActivityRepository(_db).GetAllAsync();
        var schedules = await new SqliteScheduleRepository(_db).GetAllAsync();

        Assert.True(activities.Count >= 5);
        Assert.True(schedules.Count >= 2);
    }

    [Fact]
    public async Task SettingsAndSessions_PersistRoundTrip()
    {
        await _db.InitializeAsync();
        var settingsRepo = new SqliteSettingsRepository(_db);
        var sessionRepo = new SqliteSessionRepository(_db);

        var settings = new UserSettings
        {
            DefaultFocusMinutes = 50,
            DefaultBreakMinutes = 10,
            DefaultTimerMode = TimerMode.Pomodoro,
            StrictLockByDefault = true,
            PlaySoundOnCompletion = false,
            MinimizeToTray = true,
            DailyGoalMinutes = 180,
            ActiveRoomName = "Night Owls"
        };

        await settingsRepo.SaveAsync(settings);
        var loaded = await settingsRepo.GetAsync();

        Assert.Equal(50, loaded.DefaultFocusMinutes);
        Assert.Equal(10, loaded.DefaultBreakMinutes);
        Assert.Equal(TimerMode.Pomodoro, loaded.DefaultTimerMode);
        Assert.True(loaded.StrictLockByDefault);
        Assert.False(loaded.PlaySoundOnCompletion);
        Assert.True(loaded.MinimizeToTray);
        Assert.Equal(180, loaded.DailyGoalMinutes);
        Assert.Equal("Night Owls", loaded.ActiveRoomName);

        var now = DateTimeOffset.UtcNow;
        await sessionRepo.AddAsync(new FocusSessionRecord
        {
            ActivityId = 1,
            ActivityName = "Deep Focus",
            Mode = TimerMode.Countdown,
            PlannedDurationSeconds = 1500,
            FocusedSeconds = 1500,
            BreakSeconds = 120,
            StartedUtc = now.AddMinutes(-27),
            EndedUtc = now,
            Outcome = SessionOutcome.Completed,
            WasStrictLocked = true
        });

        var recent = await sessionRepo.GetRecentAsync(10);
        Assert.Single(recent);
        Assert.Equal(1500, recent[0].FocusedSeconds);
        Assert.True(recent[0].WasStrictLocked);
        Assert.Equal(1500, await sessionRepo.GetTotalFocusedSecondsForLocalDateAsync(now.ToLocalTime().DateTime));
        Assert.Equal(1, await sessionRepo.GetCurrentStreakDaysAsync(now.ToLocalTime().DateTime));
    }

    [Fact]
    public async Task SnapshotRepository_SavesAndClears()
    {
        await _db.InitializeAsync();
        var repo = new SqliteSnapshotRepository(_db);
        await repo.SaveAsync(new ActiveTimerSnapshot
        {
            Phase = TimerPhase.Focusing,
            Mode = TimerMode.Countdown,
            ActivityId = 1,
            ActivityName = "Mathematics",
            PlannedFocusSeconds = 1500,
            PlannedBreakSeconds = 300,
            SessionStartedUtc = DateTimeOffset.UtcNow,
            PhaseStartedUtc = DateTimeOffset.UtcNow,
            PhaseTargetEndUtc = DateTimeOffset.UtcNow.AddMinutes(25),
            IsStrictLocked = true,
            SavedAtUtc = DateTimeOffset.UtcNow
        });

        var loaded = await repo.GetAsync();
        Assert.NotNull(loaded);
        Assert.Equal("Mathematics", loaded!.ActivityName);
        Assert.True(loaded.IsStrictLocked);

        await repo.ClearAsync();
        Assert.Null(await repo.GetAsync());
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
