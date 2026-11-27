namespace Regain.Core.Models;

public sealed class StudySchedule
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public int? ActivityId { get; set; }
    public string ActivityName { get; set; } = "Study";
    public TimeSpan StartTime { get; set; }
    public TimeSpan EndTime { get; set; }
    /// <summary>Bitmask: bit 0 = Monday .. bit 6 = Sunday (default 127 = all days).</summary>
    public int DaysOfWeekMask { get; set; } = 127;
    public bool IsEnabled { get; set; } = true;
    public bool AutoStrictLock { get; set; }

    public string TimeWindowDisplay => $"{DateTime.Today.Add(StartTime):hh\\:mm tt} - {DateTime.Today.Add(EndTime):hh\\:mm tt}";

    public bool IsActiveAt(DateTime localNow)
    {
        if (!IsEnabled) return false;
        int dayBit = ((int)localNow.DayOfWeek + 6) % 7; // Monday = 0 .. Sunday = 6
        if ((DaysOfWeekMask & (1 << dayBit)) == 0) return false;

        var time = localNow.TimeOfDay;
        if (EndTime >= StartTime)
        {
            return time >= StartTime && time <= EndTime;
        }
        return time >= StartTime || time <= EndTime;
    }
}
