using Microsoft.Data.Sqlite;
using Regain.Core.Blocking;

namespace Regain.Data;

public sealed class SqliteBlockedAppRepository(SqliteDatabase db) : IBlockedAppRepository
{
    public async Task<IReadOnlyList<BlockedAppRule>> GetAllAsync(CancellationToken ct = default)
    {
        var list = new List<BlockedAppRule>();
        await using var conn = db.OpenConnection();
        await using var cmd = new SqliteCommand(
            "SELECT Id, ProcessName, DisplayName, BlockDuringFocus, BlockOnSchedule, ScheduleId, IsEnabled FROM BlockedApps ORDER BY DisplayName ASC;",
            conn);
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new BlockedAppRule
            {
                Id = reader.GetInt32(0),
                ProcessName = reader.GetString(1),
                DisplayName = reader.GetString(2),
                BlockDuringFocus = reader.GetInt32(3) == 1,
                BlockOnSchedule = reader.GetInt32(4) == 1,
                ScheduleId = reader.IsDBNull(5) ? null : reader.GetInt32(5),
                IsEnabled = reader.GetInt32(6) == 1
            });
        }
        return list;
    }

    public async Task<BlockedAppRule> UpsertAsync(BlockedAppRule rule, CancellationToken ct = default)
    {
        var normalized = SystemProcessSafetyGuard.NormalizeProcessName(rule.ProcessName);
        if (SystemProcessSafetyGuard.IsSystemCritical(normalized))
        {
            throw new InvalidOperationException($"Process '{rule.ProcessName}' is system-critical or protected and cannot be added to the blocklist.");
        }

        rule.ProcessName = normalized;
        rule.DisplayName = string.IsNullOrWhiteSpace(rule.DisplayName) ? normalized : rule.DisplayName.Trim();

        await using var conn = db.OpenConnection();
        if (rule.Id == 0)
        {
            await using var cmd = new SqliteCommand(
                """
                INSERT INTO BlockedApps (ProcessName, DisplayName, BlockDuringFocus, BlockOnSchedule, ScheduleId, IsEnabled)
                VALUES ($p, $d, $f, $s, $sid, $e)
                ON CONFLICT(ProcessName) DO UPDATE SET
                    DisplayName = excluded.DisplayName,
                    BlockDuringFocus = excluded.BlockDuringFocus,
                    BlockOnSchedule = excluded.BlockOnSchedule,
                    ScheduleId = excluded.ScheduleId,
                    IsEnabled = excluded.IsEnabled;
                SELECT Id FROM BlockedApps WHERE ProcessName = $p;
                """,
                conn);
            BindAppParams(cmd, rule);
            rule.Id = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
        }
        else
        {
            await using var cmd = new SqliteCommand(
                """
                UPDATE BlockedApps
                SET ProcessName = $p, DisplayName = $d, BlockDuringFocus = $f, BlockOnSchedule = $s, ScheduleId = $sid, IsEnabled = $e
                WHERE Id = $id;
                """,
                conn);
            cmd.Parameters.AddWithValue("$id", rule.Id);
            BindAppParams(cmd, rule);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        return rule;
    }

    public async Task DeleteAsync(int id, CancellationToken ct = default)
    {
        await using var conn = db.OpenConnection();
        await using var cmd = new SqliteCommand("DELETE FROM BlockedApps WHERE Id = $id;", conn);
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static void BindAppParams(SqliteCommand cmd, BlockedAppRule rule)
    {
        cmd.Parameters.AddWithValue("$p", rule.ProcessName);
        cmd.Parameters.AddWithValue("$d", rule.DisplayName);
        cmd.Parameters.AddWithValue("$f", rule.BlockDuringFocus ? 1 : 0);
        cmd.Parameters.AddWithValue("$s", rule.BlockOnSchedule ? 1 : 0);
        cmd.Parameters.AddWithValue("$sid", rule.ScheduleId.HasValue ? rule.ScheduleId.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("$e", rule.IsEnabled ? 1 : 0);
    }
}

public sealed class SqliteBlockedWebsiteRepository(SqliteDatabase db) : IBlockedWebsiteRepository
{
    public async Task<IReadOnlyList<BlockedWebsiteRule>> GetAllAsync(CancellationToken ct = default)
    {
        var list = new List<BlockedWebsiteRule>();
        await using var conn = db.OpenConnection();
        await using var cmd = new SqliteCommand(
            "SELECT Id, Domain, Category, BlockDuringFocus, BlockOnSchedule, ScheduleId, IsEnabled FROM BlockedWebsites ORDER BY Category ASC, Domain ASC;",
            conn);
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new BlockedWebsiteRule
            {
                Id = reader.GetInt32(0),
                Domain = reader.GetString(1),
                Category = (WebsiteCategory)reader.GetInt32(2),
                BlockDuringFocus = reader.GetInt32(3) == 1,
                BlockOnSchedule = reader.GetInt32(4) == 1,
                ScheduleId = reader.IsDBNull(5) ? null : reader.GetInt32(5),
                IsEnabled = reader.GetInt32(6) == 1
            });
        }
        return list;
    }

    public async Task<BlockedWebsiteRule> UpsertAsync(BlockedWebsiteRule rule, CancellationToken ct = default)
    {
        var normalized = HostsBlockFormatter.NormalizeDomain(rule.Domain);
        if (string.IsNullOrWhiteSpace(normalized) || !normalized.Contains('.'))
        {
            throw new ArgumentException("Please enter a valid domain (e.g. instagram.com).", nameof(rule));
        }

        rule.Domain = normalized;

        await using var conn = db.OpenConnection();
        if (rule.Id == 0)
        {
            await using var cmd = new SqliteCommand(
                """
                INSERT INTO BlockedWebsites (Domain, Category, BlockDuringFocus, BlockOnSchedule, ScheduleId, IsEnabled)
                VALUES ($d, $c, $f, $s, $sid, $e)
                ON CONFLICT(Domain) DO UPDATE SET
                    Category = excluded.Category,
                    BlockDuringFocus = excluded.BlockDuringFocus,
                    BlockOnSchedule = excluded.BlockOnSchedule,
                    ScheduleId = excluded.ScheduleId,
                    IsEnabled = excluded.IsEnabled;
                SELECT Id FROM BlockedWebsites WHERE Domain = $d;
                """,
                conn);
            BindWebParams(cmd, rule);
            rule.Id = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
        }
        else
        {
            await using var cmd = new SqliteCommand(
                """
                UPDATE BlockedWebsites
                SET Domain = $d, Category = $c, BlockDuringFocus = $f, BlockOnSchedule = $s, ScheduleId = $sid, IsEnabled = $e
                WHERE Id = $id;
                """,
                conn);
            cmd.Parameters.AddWithValue("$id", rule.Id);
            BindWebParams(cmd, rule);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        return rule;
    }

    public async Task DeleteAsync(int id, CancellationToken ct = default)
    {
        await using var conn = db.OpenConnection();
        await using var cmd = new SqliteCommand("DELETE FROM BlockedWebsites WHERE Id = $id;", conn);
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static void BindWebParams(SqliteCommand cmd, BlockedWebsiteRule rule)
    {
        cmd.Parameters.AddWithValue("$d", rule.Domain);
        cmd.Parameters.AddWithValue("$c", (int)rule.Category);
        cmd.Parameters.AddWithValue("$f", rule.BlockDuringFocus ? 1 : 0);
        cmd.Parameters.AddWithValue("$s", rule.BlockOnSchedule ? 1 : 0);
        cmd.Parameters.AddWithValue("$sid", rule.ScheduleId.HasValue ? rule.ScheduleId.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("$e", rule.IsEnabled ? 1 : 0);
    }
}
