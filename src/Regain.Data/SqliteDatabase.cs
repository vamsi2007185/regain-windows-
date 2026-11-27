using Microsoft.Data.Sqlite;

namespace Regain.Data;

public sealed class SqliteDatabase
{
    public string ConnectionString { get; }

    public SqliteDatabase(string? databasePath = null)
    {
        var path = databasePath ?? GetDefaultDatabasePath();
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        ConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString();
    }

    public static string GetDefaultDatabasePath()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "RegainWindows", "regain.db");
    }

    public SqliteConnection OpenConnection()
    {
        var conn = new SqliteConnection(ConnectionString);
        conn.Open();
        return conn;
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await using var conn = new SqliteConnection(ConnectionString);
        await conn.OpenAsync(ct).ConfigureAwait(false);

        const string schemaSql = """
            PRAGMA foreign_keys = ON;

            CREATE TABLE IF NOT EXISTS Activities (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL UNIQUE,
                ColorHex TEXT NOT NULL,
                IconGlyph TEXT NOT NULL,
                IsDefault INTEGER NOT NULL DEFAULT 0,
                CreatedUtc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS FocusSessions (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ActivityId INTEGER NULL,
                ActivityName TEXT NOT NULL,
                Mode INTEGER NOT NULL,
                PlannedDurationSeconds INTEGER NOT NULL,
                FocusedSeconds INTEGER NOT NULL,
                BreakSeconds INTEGER NOT NULL,
                StartedUtc TEXT NOT NULL,
                EndedUtc TEXT NOT NULL,
                Outcome INTEGER NOT NULL,
                WasStrictLocked INTEGER NOT NULL,
                FOREIGN KEY (ActivityId) REFERENCES Activities(Id) ON DELETE SET NULL
            );

            CREATE TABLE IF NOT EXISTS StudySchedules (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Title TEXT NOT NULL,
                ActivityId INTEGER NULL,
                ActivityName TEXT NOT NULL,
                StartMinutes INTEGER NOT NULL,
                EndMinutes INTEGER NOT NULL,
                DaysOfWeekMask INTEGER NOT NULL,
                IsEnabled INTEGER NOT NULL,
                AutoStrictLock INTEGER NOT NULL,
                FOREIGN KEY (ActivityId) REFERENCES Activities(Id) ON DELETE SET NULL
            );

            CREATE TABLE IF NOT EXISTS UserSettings (
                Key TEXT PRIMARY KEY,
                Value TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS ActiveTimerSnapshot (
                Id INTEGER PRIMARY KEY CHECK (Id = 1),
                PayloadJson TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS BlockedApps (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ProcessName TEXT NOT NULL UNIQUE,
                DisplayName TEXT NOT NULL,
                BlockDuringFocus INTEGER NOT NULL DEFAULT 1,
                BlockOnSchedule INTEGER NOT NULL DEFAULT 0,
                ScheduleId INTEGER NULL,
                IsEnabled INTEGER NOT NULL DEFAULT 1,
                FOREIGN KEY (ScheduleId) REFERENCES StudySchedules(Id) ON DELETE SET NULL
            );

            CREATE TABLE IF NOT EXISTS BlockedWebsites (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Domain TEXT NOT NULL UNIQUE,
                Category INTEGER NOT NULL DEFAULT 0,
                BlockDuringFocus INTEGER NOT NULL DEFAULT 1,
                BlockOnSchedule INTEGER NOT NULL DEFAULT 0,
                ScheduleId INTEGER NULL,
                IsEnabled INTEGER NOT NULL DEFAULT 1,
                FOREIGN KEY (ScheduleId) REFERENCES StudySchedules(Id) ON DELETE SET NULL
            );
            """;

        await using (var cmd = new SqliteCommand(schemaSql, conn))
        {
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await SeedDefaultsAsync(conn, ct).ConfigureAwait(false);
    }

    private static async Task SeedDefaultsAsync(SqliteConnection conn, CancellationToken ct)
    {
        await using var countCmd = new SqliteCommand("SELECT COUNT(*) FROM Activities;", conn);
        var activityCount = Convert.ToInt32(await countCmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
        if (activityCount == 0)
        {
            var now = DateTimeOffset.UtcNow.ToString("O");
            var defaults = new (string Name, string Color, string Glyph)[]
            {
                ("Deep Focus", "#7C6BFF", "✦"),
                ("Coding & Build", "#38BDF8", "⌨"),
                ("Mathematics", "#F59E0B", "∑"),
                ("Physics", "#10B981", "⚛"),
                ("Reading & Notes", "#EC4899", "📖"),
                ("Exam Prep", "#A78BFA", "🎯")
            };

            foreach (var (name, color, glyph) in defaults)
            {
                await using var insert = new SqliteCommand(
                    "INSERT INTO Activities (Name, ColorHex, IconGlyph, IsDefault, CreatedUtc) VALUES ($n, $c, $g, 1, $t);",
                    conn);
                insert.Parameters.AddWithValue("$n", name);
                insert.Parameters.AddWithValue("$c", color);
                insert.Parameters.AddWithValue("$g", glyph);
                insert.Parameters.AddWithValue("$t", now);
                await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
        }

        await using var schedCountCmd = new SqliteCommand("SELECT COUNT(*) FROM StudySchedules;", conn);
        var schedCount = Convert.ToInt32(await schedCountCmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
        if (schedCount == 0)
        {
            var schedules = new (string Title, string Activity, int StartMin, int EndMin, int Mask, bool Strict)[]
            {
                ("Morning Deep Focus", "Deep Focus", 6 * 60, 9 * 60, 127, true),
                ("Evening Study Sprint", "Coding & Build", 19 * 60, 22 * 60, 127, false)
            };

            foreach (var s in schedules)
            {
                await using var insert = new SqliteCommand(
                    """
                    INSERT INTO StudySchedules (Title, ActivityId, ActivityName, StartMinutes, EndMinutes, DaysOfWeekMask, IsEnabled, AutoStrictLock)
                    VALUES ($t, (SELECT Id FROM Activities WHERE Name = $a LIMIT 1), $a, $sm, $em, $m, 1, $sl);
                    """,
                    conn);
                insert.Parameters.AddWithValue("$t", s.Title);
                insert.Parameters.AddWithValue("$a", s.Activity);
                insert.Parameters.AddWithValue("$sm", s.StartMin);
                insert.Parameters.AddWithValue("$em", s.EndMin);
                insert.Parameters.AddWithValue("$m", s.Mask);
                insert.Parameters.AddWithValue("$sl", s.Strict ? 1 : 0);
                await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
        }

        await using var webCountCmd = new SqliteCommand("SELECT COUNT(*) FROM BlockedWebsites;", conn);
        var webCount = Convert.ToInt32(await webCountCmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
        if (webCount == 0)
        {
            var defaultSites = new (string Domain, int Category, bool Focus, bool Sched)[]
            {
                ("instagram.com", 1, true, true),
                ("tiktok.com", 2, true, true),
                ("reddit.com", 1, true, false),
                ("youtube.com", 3, false, false)
            };

            foreach (var w in defaultSites)
            {
                await using var insert = new SqliteCommand(
                    "INSERT INTO BlockedWebsites (Domain, Category, BlockDuringFocus, BlockOnSchedule, IsEnabled) VALUES ($d, $c, $f, $s, 0);",
                    conn);
                insert.Parameters.AddWithValue("$d", w.Domain);
                insert.Parameters.AddWithValue("$c", w.Category);
                insert.Parameters.AddWithValue("$f", w.Focus ? 1 : 0);
                insert.Parameters.AddWithValue("$s", w.Sched ? 1 : 0);
                await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
        }
    }
}
