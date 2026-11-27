using Regain.Core.Timer;

namespace Regain.Core.Models;

public sealed class UserSettings
{
    public int DefaultFocusMinutes { get; set; } = 25;
    public int DefaultBreakMinutes { get; set; } = 5;
    public TimerMode DefaultTimerMode { get; set; } = TimerMode.Countdown;
    public bool StrictLockByDefault { get; set; }
    public bool PlaySoundOnCompletion { get; set; } = true;
    public bool MinimizeToTray { get; set; }
    public int DailyGoalMinutes { get; set; } = 120;
    public string ActiveRoomName { get; set; } = "Midnight Scholars Hall";
    public bool WebsiteBlockingConsentGranted { get; set; }
}
