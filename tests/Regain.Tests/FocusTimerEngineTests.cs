using Regain.Core.Models;
using Regain.Core.Timer;

namespace Regain.Tests;

internal sealed class FakeTimeProvider(DateTimeOffset startUtc) : ITimeProvider
{
    public DateTimeOffset UtcNow { get; private set; } = startUtc;
    public DateTime LocalNow => UtcNow.ToLocalTime().DateTime;

    public void Advance(TimeSpan delta) => UtcNow = UtcNow.Add(delta);
}

public sealed class FocusTimerEngineTests
{
    private static FocusActivity DefaultActivity => new() { Id = 1, Name = "Physics", ColorHex = "#10B981", IconGlyph = "⚛" };

    [Fact]
    public void Countdown_TracksWallClockAcrossMinimizeAndCompletes()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero));
        var engine = new FocusTimerEngine(clock);
        FocusSessionRecord? completed = null;
        engine.SessionCompleted += (_, r) => completed = r;

        engine.StartFocus(TimeSpan.FromMinutes(25), TimerMode.Countdown, DefaultActivity, strictLock: false);
        Assert.Equal(TimerPhase.Focusing, engine.Phase);

        // Simulate 15 minutes passing while window is minimized (no Tick calls in between).
        clock.Advance(TimeSpan.FromMinutes(15));
        Assert.Equal(TimeSpan.FromMinutes(10), engine.GetDisplayTime());
        Assert.Equal(0.6, engine.GetProgressFraction(), precision: 3);

        // Advance past completion.
        clock.Advance(TimeSpan.FromMinutes(11));
        engine.Tick();

        Assert.Equal(TimerPhase.Completed, engine.Phase);
        Assert.NotNull(completed);
        Assert.Equal(25 * 60, completed!.FocusedSeconds);
        Assert.Equal(0, completed.BreakSeconds);
        Assert.Equal(SessionOutcome.Completed, completed.Outcome);
    }

    [Fact]
    public void PauseAndResume_PreservesRemainingFocusTime()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero));
        var engine = new FocusTimerEngine(clock);

        engine.StartFocus(TimeSpan.FromMinutes(30), TimerMode.Countdown, DefaultActivity, strictLock: false);
        clock.Advance(TimeSpan.FromMinutes(10));

        Assert.True(engine.Pause());
        Assert.Equal(TimerPhase.PausedFocus, engine.Phase);
        Assert.Equal(TimeSpan.FromMinutes(20), engine.GetDisplayTime());

        // Time passes while paused -> remaining focus must not change.
        clock.Advance(TimeSpan.FromMinutes(45));
        Assert.Equal(TimeSpan.FromMinutes(20), engine.GetDisplayTime());

        Assert.True(engine.Resume());
        Assert.Equal(TimerPhase.Focusing, engine.Phase);

        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(TimeSpan.FromMinutes(15), engine.GetDisplayTime());
        Assert.Equal(TimeSpan.FromMinutes(15), engine.GetTotalFocusedTime());
    }

    [Fact]
    public void TakeBreak_TracksBreakAndResumesRemainingFocusAutomatically()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero));
        var engine = new FocusTimerEngine(clock);
        bool? autoResumed = null;
        engine.BreakCompleted += (_, resumed) => autoResumed = resumed;

        engine.StartFocus(TimeSpan.FromMinutes(20), TimerMode.Countdown, DefaultActivity, strictLock: false);
        clock.Advance(TimeSpan.FromMinutes(8));

        Assert.True(engine.StartBreak(TimeSpan.FromMinutes(5)));
        Assert.Equal(TimerPhase.OnBreak, engine.Phase);
        Assert.Equal(TimeSpan.FromMinutes(5), engine.GetDisplayTime());

        clock.Advance(TimeSpan.FromMinutes(5));
        engine.Tick();

        Assert.True(autoResumed);
        Assert.Equal(TimerPhase.Focusing, engine.Phase);
        Assert.Equal(TimeSpan.FromMinutes(12), engine.GetDisplayTime());
        Assert.Equal(TimeSpan.FromMinutes(5), engine.GetTotalBreakTime());
    }

    [Fact]
    public void StrictLock_BlocksEarlyStopAndResetUntilCompletion()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero));
        var engine = new FocusTimerEngine(clock);
        FocusSessionRecord? completed = null;
        engine.SessionCompleted += (_, r) => completed = r;

        engine.StartFocus(TimeSpan.FromMinutes(10), TimerMode.Countdown, DefaultActivity, strictLock: true);
        Assert.True(engine.IsStrictLocked);

        Assert.False(engine.Pause());
        Assert.False(engine.StartBreak(TimeSpan.FromMinutes(5)));
        Assert.False(engine.TryEndSessionEarly(out _));
        Assert.False(engine.TryReset());
        Assert.Equal(TimerPhase.Focusing, engine.Phase);

        clock.Advance(TimeSpan.FromMinutes(10));
        engine.Tick();

        Assert.Equal(TimerPhase.Completed, engine.Phase);
        Assert.False(engine.IsStrictLocked);
        Assert.NotNull(completed);
        Assert.True(completed!.WasStrictLocked);
    }

    [Fact]
    public void PomodoroMode_TransitionsFocusToBreakThenCompletes()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero));
        var engine = new FocusTimerEngine(clock);
        bool enteredBreak = false;
        FocusSessionRecord? completed = null;
        engine.FocusPhaseCompletedForBreak += (_, _) => enteredBreak = true;
        engine.SessionCompleted += (_, r) => completed = r;

        engine.StartFocus(TimeSpan.FromMinutes(25), TimerMode.Pomodoro, DefaultActivity, strictLock: false, pomodoroBreakDuration: TimeSpan.FromMinutes(5));

        clock.Advance(TimeSpan.FromMinutes(25));
        engine.Tick();

        Assert.True(enteredBreak);
        Assert.Equal(TimerPhase.OnBreak, engine.Phase);
        Assert.Null(completed);

        clock.Advance(TimeSpan.FromMinutes(5));
        engine.Tick();

        Assert.Equal(TimerPhase.Completed, engine.Phase);
        Assert.NotNull(completed);
        Assert.Equal(25 * 60, completed!.FocusedSeconds);
        Assert.Equal(5 * 60, completed.BreakSeconds);
    }

    [Fact]
    public void SnapshotRestore_RecoversRunningSessionWithoutResetting()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero));
        var original = new FocusTimerEngine(clock);
        original.StartFocus(TimeSpan.FromMinutes(40), TimerMode.Countdown, DefaultActivity, strictLock: true);
        clock.Advance(TimeSpan.FromMinutes(12));

        var snapshot = original.ExportSnapshot();
        Assert.NotNull(snapshot);

        // Simulate app closed for 3 minutes and reopened.
        clock.Advance(TimeSpan.FromMinutes(3));
        var restored = new FocusTimerEngine(clock);
        restored.RestoreSnapshot(snapshot!, DefaultActivity);

        Assert.Equal(TimerPhase.Focusing, restored.Phase);
        Assert.True(restored.IsStrictLocked);
        Assert.Equal(TimeSpan.FromMinutes(25), restored.GetDisplayTime());
    }
}
