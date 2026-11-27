using Regain.Core.Models;

namespace Regain.Core.Timer;

public sealed class FocusTimerEngine
{
    private readonly ITimeProvider _timeProvider;
    private readonly object _sync = new();

    private TimerPhase _phase = TimerPhase.Idle;
    private TimerMode _mode = TimerMode.Countdown;
    private FocusActivity _activity = new() { Id = 1, Name = "Deep Focus", ColorHex = "#7C6BFF", IconGlyph = "★" };
    private TimeSpan _plannedFocusDuration = TimeSpan.FromMinutes(25);
    private TimeSpan _plannedBreakDuration = TimeSpan.FromMinutes(5);
    private TimeSpan _pomodoroBreakDuration = TimeSpan.FromMinutes(5);

    private DateTimeOffset _sessionStartedUtc;
    private DateTimeOffset _phaseStartedUtc;
    private DateTimeOffset? _phaseTargetEndUtc;
    private TimeSpan _remainingAtPause;
    private TimeSpan _remainingFocusBeforeBreak;
    private TimeSpan _accumulatedFocus;
    private TimeSpan _accumulatedBreak;
    private bool _isStrictLocked;

    public FocusTimerEngine(ITimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? new SystemTimeProvider();
    }

    public event EventHandler<FocusSessionRecord>? SessionCompleted;
    public event EventHandler<bool>? BreakCompleted;
    public event EventHandler? FocusPhaseCompletedForBreak;

    public TimerPhase Phase { get { lock (_sync) return _phase; } }
    public TimerMode Mode { get { lock (_sync) return _mode; } }
    public FocusActivity Activity { get { lock (_sync) return _activity; } }
    public bool IsStrictLocked { get { lock (_sync) return _isStrictLocked; } }
    public TimeSpan PlannedFocusDuration { get { lock (_sync) return _plannedFocusDuration; } }
    public TimeSpan PlannedBreakDuration { get { lock (_sync) return _plannedBreakDuration; } }

    public bool IsSessionActive
    {
        get
        {
            lock (_sync)
            {
                return _phase is TimerPhase.Focusing or TimerPhase.PausedFocus or TimerPhase.OnBreak or TimerPhase.PausedBreak;
            }
        }
    }

    public void StartFocus(
        TimeSpan focusDuration,
        TimerMode mode,
        FocusActivity activity,
        bool strictLock,
        TimeSpan? pomodoroBreakDuration = null)
    {
        if (mode != TimerMode.Stopwatch && focusDuration < TimeSpan.FromSeconds(1))
        {
            throw new ArgumentOutOfRangeException(nameof(focusDuration), "Focus duration must be at least 1 second.");
        }

        lock (_sync)
        {
            var now = _timeProvider.UtcNow;
            _mode = mode;
            _activity = activity ?? throw new ArgumentNullException(nameof(activity));
            _plannedFocusDuration = mode == TimerMode.Stopwatch ? TimeSpan.Zero : focusDuration;
            _pomodoroBreakDuration = pomodoroBreakDuration ?? TimeSpan.FromMinutes(5);
            _plannedBreakDuration = _pomodoroBreakDuration;

            _sessionStartedUtc = now;
            _phaseStartedUtc = now;
            _phaseTargetEndUtc = mode == TimerMode.Stopwatch ? null : now + focusDuration;
            _remainingAtPause = TimeSpan.Zero;
            _remainingFocusBeforeBreak = TimeSpan.Zero;
            _accumulatedFocus = TimeSpan.Zero;
            _accumulatedBreak = TimeSpan.Zero;
            _isStrictLocked = strictLock && mode != TimerMode.Stopwatch;
            _phase = TimerPhase.Focusing;
        }
    }

    public bool Pause()
    {
        lock (_sync)
        {
            if (_isStrictLocked)
            {
                return false;
            }

            var now = _timeProvider.UtcNow;
            if (_phase == TimerPhase.Focusing)
            {
                var segment = ClampNonNegative(now - _phaseStartedUtc);
                _accumulatedFocus += segment;
                _remainingAtPause = _mode == TimerMode.Stopwatch
                    ? _accumulatedFocus
                    : ClampNonNegative((_phaseTargetEndUtc ?? now) - now);
                _phaseTargetEndUtc = null;
                _phase = TimerPhase.PausedFocus;
                return true;
            }

            if (_phase == TimerPhase.OnBreak)
            {
                var segment = ClampNonNegative(now - _phaseStartedUtc);
                _accumulatedBreak += segment;
                _remainingAtPause = ClampNonNegative((_phaseTargetEndUtc ?? now) - now);
                _phaseTargetEndUtc = null;
                _phase = TimerPhase.PausedBreak;
                return true;
            }

            return false;
        }
    }

    public bool Resume()
    {
        lock (_sync)
        {
            var now = _timeProvider.UtcNow;
            if (_phase == TimerPhase.PausedFocus)
            {
                _phaseStartedUtc = now;
                _phaseTargetEndUtc = _mode == TimerMode.Stopwatch ? null : now + _remainingAtPause;
                _phase = TimerPhase.Focusing;
                return true;
            }

            if (_phase == TimerPhase.PausedBreak)
            {
                _phaseStartedUtc = now;
                _phaseTargetEndUtc = now + _remainingAtPause;
                _phase = TimerPhase.OnBreak;
                return true;
            }

            return false;
        }
    }

    public bool StartBreak(TimeSpan breakDuration)
    {
        if (breakDuration < TimeSpan.FromSeconds(1))
        {
            throw new ArgumentOutOfRangeException(nameof(breakDuration), "Break duration must be at least 1 second.");
        }

        lock (_sync)
        {
            if (_isStrictLocked)
            {
                return false;
            }

            var now = _timeProvider.UtcNow;
            if (_phase == TimerPhase.Focusing)
            {
                var segment = ClampNonNegative(now - _phaseStartedUtc);
                _accumulatedFocus += segment;
                _remainingFocusBeforeBreak = _mode == TimerMode.Stopwatch
                    ? TimeSpan.Zero
                    : ClampNonNegative((_phaseTargetEndUtc ?? now) - now);
            }
            else if (_phase == TimerPhase.PausedFocus)
            {
                _remainingFocusBeforeBreak = _mode == TimerMode.Stopwatch
                    ? TimeSpan.Zero
                    : _remainingAtPause;
            }
            else
            {
                return false;
            }

            _plannedBreakDuration = breakDuration;
            _phaseStartedUtc = now;
            _phaseTargetEndUtc = now + breakDuration;
            _remainingAtPause = breakDuration;
            _phase = TimerPhase.OnBreak;
            return true;
        }
    }

    public bool EndBreakAndResumeFocus(out FocusSessionRecord? completedRecord)
    {
        completedRecord = null;
        bool shouldEmitCompleted = false;

        lock (_sync)
        {
            if (_phase is not (TimerPhase.OnBreak or TimerPhase.PausedBreak))
            {
                return false;
            }

            var now = _timeProvider.UtcNow;
            if (_phase == TimerPhase.OnBreak)
            {
                _accumulatedBreak += ClampNonNegative(now - _phaseStartedUtc);
            }

            if (_mode == TimerMode.Stopwatch || _remainingFocusBeforeBreak > TimeSpan.Zero)
            {
                _phaseStartedUtc = now;
                _phaseTargetEndUtc = _mode == TimerMode.Stopwatch ? null : now + _remainingFocusBeforeBreak;
                _phase = TimerPhase.Focusing;
                return true;
            }

            // Post-focus Pomodoro break ended early -> complete session.
            bool wasLocked = _isStrictLocked;
            _phase = TimerPhase.Completed;
            _phaseTargetEndUtc = null;
            _isStrictLocked = false;
            completedRecord = BuildRecord(now, SessionOutcome.Completed, wasLocked);
            shouldEmitCompleted = true;
        }

        if (shouldEmitCompleted && completedRecord is not null)
        {
            SessionCompleted?.Invoke(this, completedRecord);
        }

        return true;
    }

    public bool EnableStrictLock()
    {
        lock (_sync)
        {
            if (!IsSessionActive || _mode == TimerMode.Stopwatch)
            {
                return false;
            }

            _isStrictLocked = true;
            return true;
        }
    }

    public bool TryEndSessionEarly(out FocusSessionRecord? record, bool force = false)
    {
        record = null;
        lock (_sync)
        {
            if (!IsSessionActive)
            {
                return false;
            }

            if (_isStrictLocked && !force)
            {
                return false;
            }

            var now = _timeProvider.UtcNow;
            BankActiveSegment(now);
            bool wasLocked = _isStrictLocked;
            _phaseTargetEndUtc = null;
            _isStrictLocked = false;

            var outcome = _mode == TimerMode.Stopwatch ? SessionOutcome.Completed : SessionOutcome.EndedEarly;
            _phase = TimerPhase.Completed;
            record = BuildRecord(now, outcome, wasLocked);
        }

        if (record is not null)
        {
            SessionCompleted?.Invoke(this, record);
        }

        return true;
    }

    public bool TryReset(bool force = false)
    {
        lock (_sync)
        {
            if (_isStrictLocked && IsSessionActive && !force)
            {
                return false;
            }

            _phase = TimerPhase.Idle;
            _phaseTargetEndUtc = null;
            _remainingAtPause = TimeSpan.Zero;
            _remainingFocusBeforeBreak = TimeSpan.Zero;
            _accumulatedFocus = TimeSpan.Zero;
            _accumulatedBreak = TimeSpan.Zero;
            _isStrictLocked = false;
            return true;
        }
    }

    public void Tick()
    {
        FocusSessionRecord? completedRecord = null;
        bool? breakAutoResumed = null;
        bool enteredPomodoroBreak = false;

        lock (_sync)
        {
            for (int step = 0; step < 2; step++)
            {
                if (_phase is not (TimerPhase.Focusing or TimerPhase.OnBreak))
                {
                    break;
                }

                if (_phaseTargetEndUtc is null)
                {
                    break; // Stopwatch has no fixed target end
                }

                var now = _timeProvider.UtcNow;
                if (now < _phaseTargetEndUtc.Value)
                {
                    break;
                }

                var target = _phaseTargetEndUtc.Value;

                if (_phase == TimerPhase.Focusing)
                {
                    _accumulatedFocus += ClampNonNegative(target - _phaseStartedUtc);

                    if (_mode == TimerMode.Pomodoro && _pomodoroBreakDuration > TimeSpan.Zero)
                    {
                        _remainingFocusBeforeBreak = TimeSpan.Zero;
                        _plannedBreakDuration = _pomodoroBreakDuration;
                        _phaseStartedUtc = target;
                        _phaseTargetEndUtc = target + _pomodoroBreakDuration;
                        _phase = TimerPhase.OnBreak;
                        enteredPomodoroBreak = true;
                        continue; // Catch up if break also already elapsed
                    }
                    else
                    {
                        bool wasLocked = _isStrictLocked;
                        _phase = TimerPhase.Completed;
                        _phaseTargetEndUtc = null;
                        _isStrictLocked = false;
                        completedRecord = BuildRecord(target, SessionOutcome.Completed, wasLocked);
                        break;
                    }
                }
                else if (_phase == TimerPhase.OnBreak)
                {
                    _accumulatedBreak += ClampNonNegative(target - _phaseStartedUtc);

                    if (_mode == TimerMode.Stopwatch || _remainingFocusBeforeBreak > TimeSpan.Zero)
                    {
                        _phaseStartedUtc = target;
                        _phaseTargetEndUtc = _mode == TimerMode.Stopwatch ? null : target + _remainingFocusBeforeBreak;
                        _phase = TimerPhase.Focusing;
                        breakAutoResumed = true;
                        continue; // Catch up if remaining focus also elapsed
                    }
                    else
                    {
                        bool wasLocked = _isStrictLocked;
                        _phase = TimerPhase.Completed;
                        _phaseTargetEndUtc = null;
                        _isStrictLocked = false;
                        breakAutoResumed = false;
                        completedRecord = BuildRecord(target, SessionOutcome.Completed, wasLocked);
                        break;
                    }
                }
            }
        }

        if (enteredPomodoroBreak)
        {
            FocusPhaseCompletedForBreak?.Invoke(this, EventArgs.Empty);
        }

        if (breakAutoResumed.HasValue)
        {
            BreakCompleted?.Invoke(this, breakAutoResumed.Value);
        }

        if (completedRecord is not null)
        {
            SessionCompleted?.Invoke(this, completedRecord);
        }
    }

    public TimeSpan GetDisplayTime()
    {
        lock (_sync)
        {
            var now = _timeProvider.UtcNow;
            return _phase switch
            {
                TimerPhase.Idle => _mode == TimerMode.Stopwatch ? TimeSpan.Zero : _plannedFocusDuration,
                TimerPhase.Completed => TimeSpan.Zero,
                TimerPhase.PausedFocus => _remainingAtPause,
                TimerPhase.PausedBreak => _remainingAtPause,
                TimerPhase.Focusing when _mode == TimerMode.Stopwatch => _accumulatedFocus + ClampNonNegative(now - _phaseStartedUtc),
                TimerPhase.Focusing => ClampNonNegative((_phaseTargetEndUtc ?? now) - now),
                TimerPhase.OnBreak => ClampNonNegative((_phaseTargetEndUtc ?? now) - now),
                _ => TimeSpan.Zero
            };
        }
    }

    public double GetProgressFraction()
    {
        lock (_sync)
        {
            if (_mode == TimerMode.Stopwatch)
            {
                var elapsed = GetTotalFocusedTimeInternal();
                return (elapsed.TotalSeconds % 3600) / 3600.0;
            }

            if (_phase is TimerPhase.OnBreak or TimerPhase.PausedBreak)
            {
                if (_plannedBreakDuration.TotalSeconds <= 0) return 0;
                var rem = GetDisplayTime();
                return Math.Clamp(1.0 - (rem.TotalSeconds / _plannedBreakDuration.TotalSeconds), 0.0, 1.0);
            }

            if (_phase == TimerPhase.Idle) return 0.0;
            if (_phase == TimerPhase.Completed) return 1.0;

            if (_plannedFocusDuration.TotalSeconds <= 0) return 0;
            var remainingFocus = _phase == TimerPhase.PausedFocus
                ? _remainingAtPause
                : ClampNonNegative((_phaseTargetEndUtc ?? _timeProvider.UtcNow) - _timeProvider.UtcNow);
            return Math.Clamp(1.0 - (remainingFocus.TotalSeconds / _plannedFocusDuration.TotalSeconds), 0.0, 1.0);
        }
    }

    public TimeSpan GetTotalFocusedTime()
    {
        lock (_sync) return GetTotalFocusedTimeInternal();
    }

    public TimeSpan GetTotalBreakTime()
    {
        lock (_sync)
        {
            if (_phase == TimerPhase.OnBreak)
            {
                return _accumulatedBreak + ClampNonNegative(_timeProvider.UtcNow - _phaseStartedUtc);
            }
            return _accumulatedBreak;
        }
    }

    public ActiveTimerSnapshot? ExportSnapshot()
    {
        lock (_sync)
        {
            if (!IsSessionActive)
            {
                return null;
            }

            return new ActiveTimerSnapshot
            {
                Phase = _phase,
                Mode = _mode,
                ActivityId = _activity.Id,
                ActivityName = _activity.Name,
                PlannedFocusSeconds = (int)_plannedFocusDuration.TotalSeconds,
                PlannedBreakSeconds = (int)_plannedBreakDuration.TotalSeconds,
                SessionStartedUtc = _sessionStartedUtc,
                PhaseStartedUtc = _phaseStartedUtc,
                PhaseTargetEndUtc = _phaseTargetEndUtc,
                RemainingAtPauseSeconds = _remainingAtPause.TotalSeconds,
                RemainingFocusBeforeBreakSeconds = _remainingFocusBeforeBreak.TotalSeconds,
                AccumulatedFocusSeconds = _accumulatedFocus.TotalSeconds,
                AccumulatedBreakSeconds = _accumulatedBreak.TotalSeconds,
                IsStrictLocked = _isStrictLocked,
                SavedAtUtc = _timeProvider.UtcNow
            };
        }
    }

    public void RestoreSnapshot(ActiveTimerSnapshot snapshot, FocusActivity resolvedActivity)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(resolvedActivity);

        lock (_sync)
        {
            _phase = snapshot.Phase;
            _mode = snapshot.Mode;
            _activity = resolvedActivity;
            _plannedFocusDuration = TimeSpan.FromSeconds(snapshot.PlannedFocusSeconds);
            _plannedBreakDuration = TimeSpan.FromSeconds(snapshot.PlannedBreakSeconds);
            _pomodoroBreakDuration = _plannedBreakDuration;
            _sessionStartedUtc = snapshot.SessionStartedUtc;
            _phaseStartedUtc = snapshot.PhaseStartedUtc;
            _phaseTargetEndUtc = snapshot.PhaseTargetEndUtc;
            _remainingAtPause = TimeSpan.FromSeconds(snapshot.RemainingAtPauseSeconds);
            _remainingFocusBeforeBreak = TimeSpan.FromSeconds(snapshot.RemainingFocusBeforeBreakSeconds);
            _accumulatedFocus = TimeSpan.FromSeconds(snapshot.AccumulatedFocusSeconds);
            _accumulatedBreak = TimeSpan.FromSeconds(snapshot.AccumulatedBreakSeconds);
            _isStrictLocked = snapshot.IsStrictLocked;
        }

        // Catch up if target end already passed while app was closed.
        Tick();
    }

    private TimeSpan GetTotalFocusedTimeInternal()
    {
        if (_phase == TimerPhase.Focusing)
        {
            return _accumulatedFocus + ClampNonNegative(_timeProvider.UtcNow - _phaseStartedUtc);
        }
        return _accumulatedFocus;
    }

    private void BankActiveSegment(DateTimeOffset now)
    {
        var segment = ClampNonNegative(now - _phaseStartedUtc);
        if (_phase == TimerPhase.Focusing)
        {
            _accumulatedFocus += segment;
        }
        else if (_phase == TimerPhase.OnBreak)
        {
            _accumulatedBreak += segment;
        }
    }

    private FocusSessionRecord BuildRecord(DateTimeOffset endedUtc, SessionOutcome outcome, bool wasStrictLocked)
    {
        return new FocusSessionRecord
        {
            ActivityId = _activity.Id > 0 ? _activity.Id : null,
            ActivityName = _activity.Name,
            Mode = _mode,
            PlannedDurationSeconds = (int)_plannedFocusDuration.TotalSeconds,
            FocusedSeconds = (int)Math.Round(_accumulatedFocus.TotalSeconds),
            BreakSeconds = (int)Math.Round(_accumulatedBreak.TotalSeconds),
            StartedUtc = _sessionStartedUtc,
            EndedUtc = endedUtc,
            Outcome = outcome,
            WasStrictLocked = wasStrictLocked
        };
    }

    private static TimeSpan ClampNonNegative(TimeSpan ts) => ts < TimeSpan.Zero ? TimeSpan.Zero : ts;
}
