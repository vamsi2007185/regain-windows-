namespace Regain.Core.Timer;

public enum TimerMode
{
    Countdown = 0,
    Pomodoro = 1,
    Stopwatch = 2
}

public enum TimerPhase
{
    Idle = 0,
    Focusing = 1,
    PausedFocus = 2,
    OnBreak = 3,
    PausedBreak = 4,
    Completed = 5
}

public enum SessionOutcome
{
    Completed = 0,
    EndedEarly = 1,
    Cancelled = 2
}

public enum MascotMood
{
    Calm = 0,
    Focused = 1,
    Paused = 2,
    Resting = 3,
    Locked = 4,
    Proud = 5
}
