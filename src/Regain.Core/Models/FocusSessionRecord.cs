using Regain.Core.Timer;

namespace Regain.Core.Models;

public sealed class FocusSessionRecord
{
    public int Id { get; set; }
    public int? ActivityId { get; set; }
    public string ActivityName { get; set; } = "Deep Focus";
    public TimerMode Mode { get; set; }
    public int PlannedDurationSeconds { get; set; }
    public int FocusedSeconds { get; set; }
    public int BreakSeconds { get; set; }
    public DateTimeOffset StartedUtc { get; set; }
    public DateTimeOffset EndedUtc { get; set; }
    public SessionOutcome Outcome { get; set; }
    public bool WasStrictLocked { get; set; }
}
