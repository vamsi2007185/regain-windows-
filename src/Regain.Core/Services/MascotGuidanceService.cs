using Regain.Core.Timer;

namespace Regain.Core.Services;

public sealed record MascotState(MascotMood Mood, string Title, string Message);

public static class MascotGuidanceService
{
    public static MascotState GetState(TimerPhase phase, bool isStrictLocked, string activityName, int todayFocusMinutes)
    {
        return phase switch
        {
            TimerPhase.Focusing when isStrictLocked => new MascotState(
                MascotMood.Locked,
                "Rega • Strict Shield Active",
                $"Locked in on {activityName}. Distractions stay out until the ring closes."),
            TimerPhase.Focusing => new MascotState(
                MascotMood.Focused,
                "Rega • Deep Orbit",
                $"Stay steady with {activityName}. You have logged {todayFocusMinutes}m today."),
            TimerPhase.PausedFocus => new MascotState(
                MascotMood.Paused,
                "Rega • Holding Steady",
                "Session paused. Resume when you're ready, or take a mindful break."),
            TimerPhase.OnBreak or TimerPhase.PausedBreak => new MascotState(
                MascotMood.Resting,
                "Rega • Recharge Break",
                "Step back, breathe, hydrate—your focus ring is safely waiting."),
            TimerPhase.Completed => new MascotState(
                MascotMood.Proud,
                "Rega • Mission Complete!",
                $"Awesome discipline on {activityName}! Every minute counts toward your streak."),
            _ => new MascotState(
                MascotMood.Calm,
                "Rega • Ready for Orbit",
                todayFocusMinutes > 0
                    ? $"Already {todayFocusMinutes}m focused today. Pick an activity and launch."
                    : "Choose your activity, set a duration, and start your first focus block.")
        };
    }
}
