using Regain.Core.Timer;

namespace Regain.Core.Models;

public sealed class ActiveTimerSnapshot
{
    public TimerPhase Phase { get; set; }
    public TimerMode Mode { get; set; }
    public int? ActivityId { get; set; }
    public string ActivityName { get; set; } = "Deep Focus";
    public int PlannedFocusSeconds { get; set; }
    public int PlannedBreakSeconds { get; set; }
    public DateTimeOffset SessionStartedUtc { get; set; }
    public DateTimeOffset PhaseStartedUtc { get; set; }
    public DateTimeOffset? PhaseTargetEndUtc { get; set; }
    public double RemainingAtPauseSeconds { get; set; }
    public double RemainingFocusBeforeBreakSeconds { get; set; }
    public double AccumulatedFocusSeconds { get; set; }
    public double AccumulatedBreakSeconds { get; set; }
    public bool IsStrictLocked { get; set; }
    public DateTimeOffset SavedAtUtc { get; set; }
}
