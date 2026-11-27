using Regain.Core.Models;

namespace Regain.Core.Interfaces;

public interface IActivityRepository
{
    Task<IReadOnlyList<FocusActivity>> GetAllAsync(CancellationToken ct = default);
    Task<FocusActivity> AddAsync(string name, string colorHex = "#7C6BFF", string iconGlyph = "★", CancellationToken ct = default);
    Task DeleteAsync(int id, CancellationToken ct = default);
}

public interface ISessionRepository
{
    Task AddAsync(FocusSessionRecord record, CancellationToken ct = default);
    Task<IReadOnlyList<FocusSessionRecord>> GetRecentAsync(int limit = 50, CancellationToken ct = default);
    Task<int> GetTotalFocusedSecondsForLocalDateAsync(DateTime localDate, CancellationToken ct = default);
    Task<int> GetCurrentStreakDaysAsync(DateTime localToday, CancellationToken ct = default);
}

public interface IScheduleRepository
{
    Task<IReadOnlyList<StudySchedule>> GetAllAsync(CancellationToken ct = default);
    Task<StudySchedule> UpsertAsync(StudySchedule schedule, CancellationToken ct = default);
    Task DeleteAsync(int id, CancellationToken ct = default);
}

public interface ISettingsRepository
{
    Task<UserSettings> GetAsync(CancellationToken ct = default);
    Task SaveAsync(UserSettings settings, CancellationToken ct = default);
}

public interface ISnapshotRepository
{
    Task<ActiveTimerSnapshot?> GetAsync(CancellationToken ct = default);
    Task SaveAsync(ActiveTimerSnapshot snapshot, CancellationToken ct = default);
    Task ClearAsync(CancellationToken ct = default);
}

public interface INotificationService
{
    void NotifyFocusCompleted(string activityName, int focusedMinutes, bool playSound);
    void NotifyBreakCompleted(string activityName, bool autoResumedFocus, bool playSound);
}

public interface IConfirmationService
{
    bool ConfirmEarlySessionEnd(string activityName, TimeSpan focusedSoFar);
}
