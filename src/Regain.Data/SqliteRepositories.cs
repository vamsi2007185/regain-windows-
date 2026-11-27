using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Regain.Core.Interfaces;
using Regain.Core.Models;
using Regain.Core.Timer;

namespace Regain.Data;

public sealed class SqliteActivityRepository(SqliteDatabase db) : IActivityRepository
{
    public async Task<IReadOnlyList<FocusActivity>> GetAllAsync(CancellationToken ct = default)
    {
        var list = new List<FocusActivity>();
        await using var conn = db.OpenConnection();
        await using var cmd = new SqliteCommand(
            "SELECT Id, Name, ColorHex, IconGlyph, IsDefault, CreatedUtc FROM Activities ORDER BY IsDefault DESC, Id ASC;",
            conn);
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new FocusActivity
            {
                Id = reader.GetInt32(0),
                Name = reader.GetString(1),
                ColorHex = reader.GetString(2),
                IconGlyph = reader.GetString(3),
                IsDefault = reader.GetInt32(4) == 1,
                CreatedUtc = DateTimeOffset.Parse(reader.GetString(5), CultureInfo.InvariantCulture)
            });
        }
        return list;
    }

    public async Task<FocusActivity> AddAsync(string name, string colorHex = "#7C6BFF", string iconGlyph = "★", CancellationToken ct = default)
    {
        var trimmed = name.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new ArgumentException("Activity name cannot be empty.", nameof(name));
        }

        var now = DateTimeOffset.UtcNow;
        await using var conn = db.OpenConnection();
        await using var cmd = new SqliteCommand(
            """
            INSERT INTO Activities (Name, ColorHex, IconGlyph, IsDefault, CreatedUtc)
            VALUES ($n, $c, $g, 0, $t);
            SELECT last_insert_rowid();
            """,
            conn);
        cmd.Parameters.AddWithValue("$n", trimmed);
        cmd.Parameters.AddWithValue("$c", colorHex);
        cmd.Parameters.AddWithValue("$g", iconGlyph);
        cmd.Parameters.AddWithValue("$t", now.ToString("O"));

        var id = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
        return new FocusActivity
        {
            Id = id,
            Name = trimmed,
            ColorHex = colorHex,
            IconGlyph = iconGlyph,
            IsDefault = false,
            CreatedUtc = now
        };
    }

    public async Task DeleteAsync(int id, CancellationToken ct = default)
    {
        await using var conn = db.OpenConnection();
        await using var cmd = new SqliteCommand("DELETE FROM Activities WHERE Id = $id AND IsDefault = 0;", conn);
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}

public sealed class SqliteSessionRepository(SqliteDatabase db) : ISessionRepository
{
    public async Task AddAsync(FocusSessionRecord record, CancellationToken ct = default)
    {
        await using var conn = db.OpenConnection();
        await using var cmd = new SqliteCommand(
            """
            INSERT INTO FocusSessions (ActivityId, ActivityName, Mode, PlannedDurationSeconds, FocusedSeconds, BreakSeconds, StartedUtc, EndedUtc, Outcome, WasStrictLocked)
            VALUES ($aid, $an, $m, $pd, $fs, $bs, $su, $eu, $o, $sl);
            SELECT last_insert_rowid();
            """,
            conn);
        cmd.Parameters.AddWithValue("$aid", record.ActivityId.HasValue ? record.ActivityId.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("$an", record.ActivityName);
        cmd.Parameters.AddWithValue("$m", (int)record.Mode);
        cmd.Parameters.AddWithValue("$pd", record.PlannedDurationSeconds);
        cmd.Parameters.AddWithValue("$fs", record.FocusedSeconds);
        cmd.Parameters.AddWithValue("$bs", record.BreakSeconds);
        cmd.Parameters.AddWithValue("$su", record.StartedUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$eu", record.EndedUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$o", (int)record.Outcome);
        cmd.Parameters.AddWithValue("$sl", record.WasStrictLocked ? 1 : 0);

        record.Id = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<FocusSessionRecord>> GetRecentAsync(int limit = 50, CancellationToken ct = default)
    {
        var list = new List<FocusSessionRecord>();
        await using var conn = db.OpenConnection();
        await using var cmd = new SqliteCommand(
            """
            SELECT Id, ActivityId, ActivityName, Mode, PlannedDurationSeconds, FocusedSeconds, BreakSeconds, StartedUtc, EndedUtc, Outcome, WasStrictLocked
            FROM FocusSessions
            ORDER BY Id DESC
            LIMIT $lim;
            """,
            conn);
        cmd.Parameters.AddWithValue("$lim", limit);

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new FocusSessionRecord
            {
                Id = reader.GetInt32(0),
                ActivityId = reader.IsDBNull(1) ? null : reader.GetInt32(1),
                ActivityName = reader.GetString(2),
                Mode = (TimerMode)reader.GetInt32(3),
                PlannedDurationSeconds = reader.GetInt32(4),
                FocusedSeconds = reader.GetInt32(5),
                BreakSeconds = reader.GetInt32(6),
                StartedUtc = DateTimeOffset.Parse(reader.GetString(7), CultureInfo.InvariantCulture),
                EndedUtc = DateTimeOffset.Parse(reader.GetString(8), CultureInfo.InvariantCulture),
                Outcome = (SessionOutcome)reader.GetInt32(9),
                WasStrictLocked = reader.GetInt32(10) == 1
            });
        }
        return list;
    }

    public async Task<int> GetTotalFocusedSecondsForLocalDateAsync(DateTime localDate, CancellationToken ct = default)
    {
        var sessions = await GetRecentAsync(500, ct).ConfigureAwait(false);
        var targetDate = localDate.Date;
        return sessions
            .Where(s => s.StartedUtc.ToLocalTime().Date == targetDate)
            .Sum(s => s.FocusedSeconds);
    }

    public async Task<int> GetCurrentStreakDaysAsync(DateTime localToday, CancellationToken ct = default)
    {
        var sessions = await GetRecentAsync(500, ct).ConfigureAwait(false);
        var activeDates = sessions
            .Where(s => s.FocusedSeconds >= 60)
            .Select(s => s.StartedUtc.ToLocalTime().Date)
            .ToHashSet();

        int streak = 0;
        var cursor = localToday.Date;
        if (!activeDates.Contains(cursor) && activeDates.Contains(cursor.AddDays(-1)))
        {
            cursor = cursor.AddDays(-1);
        }

        while (activeDates.Contains(cursor))
        {
            streak++;
            cursor = cursor.AddDays(-1);
        }

        return streak;
    }
}

public sealed class SqliteScheduleRepository(SqliteDatabase db) : IScheduleRepository
{
    public async Task<IReadOnlyList<StudySchedule>> GetAllAsync(CancellationToken ct = default)
    {
        var list = new List<StudySchedule>();
        await using var conn = db.OpenConnection();
        await using var cmd = new SqliteCommand(
            "SELECT Id, Title, ActivityId, ActivityName, StartMinutes, EndMinutes, DaysOfWeekMask, IsEnabled, AutoStrictLock FROM StudySchedules ORDER BY StartMinutes ASC;",
            conn);
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new StudySchedule
            {
                Id = reader.GetInt32(0),
                Title = reader.GetString(1),
                ActivityId = reader.IsDBNull(2) ? null : reader.GetInt32(2),
                ActivityName = reader.GetString(3),
                StartTime = TimeSpan.FromMinutes(reader.GetInt32(4)),
                EndTime = TimeSpan.FromMinutes(reader.GetInt32(5)),
                DaysOfWeekMask = reader.GetInt32(6),
                IsEnabled = reader.GetInt32(7) == 1,
                AutoStrictLock = reader.GetInt32(8) == 1
            });
        }
        return list;
    }

    public async Task<StudySchedule> UpsertAsync(StudySchedule schedule, CancellationToken ct = default)
    {
        await using var conn = db.OpenConnection();
        if (schedule.Id == 0)
        {
            await using var cmd = new SqliteCommand(
                """
                INSERT INTO StudySchedules (Title, ActivityId, ActivityName, StartMinutes, EndMinutes, DaysOfWeekMask, IsEnabled, AutoStrictLock)
                VALUES ($t, $aid, $an, $sm, $em, $m, $e, $sl);
                SELECT last_insert_rowid();
                """,
                conn);
            BindScheduleParams(cmd, schedule);
            schedule.Id = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
        }
        else
        {
            await using var cmd = new SqliteCommand(
                """
                UPDATE StudySchedules
                SET Title = $t, ActivityId = $aid, ActivityName = $an, StartMinutes = $sm, EndMinutes = $em, DaysOfWeekMask = $m, IsEnabled = $e, AutoStrictLock = $sl
                WHERE Id = $id;
                """,
                conn);
            cmd.Parameters.AddWithValue("$id", schedule.Id);
            BindScheduleParams(cmd, schedule);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        return schedule;
    }

    public async Task DeleteAsync(int id, CancellationToken ct = default)
    {
        await using var conn = db.OpenConnection();
        await using var cmd = new SqliteCommand("DELETE FROM StudySchedules WHERE Id = $id;", conn);
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static void BindScheduleParams(SqliteCommand cmd, StudySchedule schedule)
    {
        cmd.Parameters.AddWithValue("$t", schedule.Title.Trim());
        cmd.Parameters.AddWithValue("$aid", schedule.ActivityId.HasValue ? schedule.ActivityId.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("$an", schedule.ActivityName);
        cmd.Parameters.AddWithValue("$sm", (int)schedule.StartTime.TotalMinutes);
        cmd.Parameters.AddWithValue("$em", (int)schedule.EndTime.TotalMinutes);
        cmd.Parameters.AddWithValue("$m", schedule.DaysOfWeekMask);
        cmd.Parameters.AddWithValue("$e", schedule.IsEnabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$sl", schedule.AutoStrictLock ? 1 : 0);
    }
}

public sealed class SqliteSettingsRepository(SqliteDatabase db) : ISettingsRepository
{
    public async Task<UserSettings> GetAsync(CancellationToken ct = default)
    {
        var settings = new UserSettings();
        await using var conn = db.OpenConnection();
        await using var cmd = new SqliteCommand("SELECT Key, Value FROM UserSettings;", conn);
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            map[reader.GetString(0)] = reader.GetString(1);
        }

        if (map.TryGetValue(nameof(UserSettings.DefaultFocusMinutes), out var fm) && int.TryParse(fm, out var fmi))
            settings.DefaultFocusMinutes = Math.Clamp(fmi, 1, 240);
        if (map.TryGetValue(nameof(UserSettings.DefaultBreakMinutes), out var bm) && int.TryParse(bm, out var bmi))
            settings.DefaultBreakMinutes = Math.Clamp(bmi, 1, 60);
        if (map.TryGetValue(nameof(UserSettings.DefaultTimerMode), out var tm) && Enum.TryParse<TimerMode>(tm, out var tme))
            settings.DefaultTimerMode = tme;
        if (map.TryGetValue(nameof(UserSettings.StrictLockByDefault), out var sl) && bool.TryParse(sl, out var slb))
            settings.StrictLockByDefault = slb;
        if (map.TryGetValue(nameof(UserSettings.PlaySoundOnCompletion), out var ps) && bool.TryParse(ps, out var psb))
            settings.PlaySoundOnCompletion = psb;
        if (map.TryGetValue(nameof(UserSettings.MinimizeToTray), out var mt) && bool.TryParse(mt, out var mtb))
            settings.MinimizeToTray = mtb;
        if (map.TryGetValue(nameof(UserSettings.DailyGoalMinutes), out var dg) && int.TryParse(dg, out var dgi))
            settings.DailyGoalMinutes = Math.Clamp(dgi, 10, 720);
        if (map.TryGetValue(nameof(UserSettings.ActiveRoomName), out var rn) && !string.IsNullOrWhiteSpace(rn))
            settings.ActiveRoomName = rn;
        if (map.TryGetValue(nameof(UserSettings.WebsiteBlockingConsentGranted), out var wc) && bool.TryParse(wc, out var wcb))
            settings.WebsiteBlockingConsentGranted = wcb;

        return settings;
    }

    public async Task SaveAsync(UserSettings settings, CancellationToken ct = default)
    {
        var entries = new Dictionary<string, string>
        {
            [nameof(UserSettings.DefaultFocusMinutes)] = settings.DefaultFocusMinutes.ToString(CultureInfo.InvariantCulture),
            [nameof(UserSettings.DefaultBreakMinutes)] = settings.DefaultBreakMinutes.ToString(CultureInfo.InvariantCulture),
            [nameof(UserSettings.DefaultTimerMode)] = settings.DefaultTimerMode.ToString(),
            [nameof(UserSettings.StrictLockByDefault)] = settings.StrictLockByDefault.ToString(),
            [nameof(UserSettings.PlaySoundOnCompletion)] = settings.PlaySoundOnCompletion.ToString(),
            [nameof(UserSettings.MinimizeToTray)] = settings.MinimizeToTray.ToString(),
            [nameof(UserSettings.DailyGoalMinutes)] = settings.DailyGoalMinutes.ToString(CultureInfo.InvariantCulture),
            [nameof(UserSettings.ActiveRoomName)] = settings.ActiveRoomName,
            [nameof(UserSettings.WebsiteBlockingConsentGranted)] = settings.WebsiteBlockingConsentGranted.ToString()
        };

        await using var conn = db.OpenConnection();
        await using var tx = conn.BeginTransaction();
        foreach (var kv in entries)
        {
            await using var cmd = new SqliteCommand(
                "INSERT INTO UserSettings (Key, Value) VALUES ($k, $v) ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;",
                conn,
                tx);
            cmd.Parameters.AddWithValue("$k", kv.Key);
            cmd.Parameters.AddWithValue("$v", kv.Value);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }
}

public sealed class SqliteSnapshotRepository(SqliteDatabase db) : ISnapshotRepository
{
    public async Task<ActiveTimerSnapshot?> GetAsync(CancellationToken ct = default)
    {
        await using var conn = db.OpenConnection();
        await using var cmd = new SqliteCommand("SELECT PayloadJson FROM ActiveTimerSnapshot WHERE Id = 1;", conn);
        var raw = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) as string;
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return JsonSerializer.Deserialize<ActiveTimerSnapshot>(raw);
    }

    public async Task SaveAsync(ActiveTimerSnapshot snapshot, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(snapshot);
        await using var conn = db.OpenConnection();
        await using var cmd = new SqliteCommand(
            "INSERT INTO ActiveTimerSnapshot (Id, PayloadJson) VALUES (1, $p) ON CONFLICT(Id) DO UPDATE SET PayloadJson = excluded.PayloadJson;",
            conn);
        cmd.Parameters.AddWithValue("$p", json);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task ClearAsync(CancellationToken ct = default)
    {
        await using var conn = db.OpenConnection();
        await using var cmd = new SqliteCommand("DELETE FROM ActiveTimerSnapshot WHERE Id = 1;", conn);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
