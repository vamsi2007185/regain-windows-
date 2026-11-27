using System.Text;

namespace Regain.Core.Blocking;

public interface IForegroundAppDetector
{
    ForegroundAppInfo? GetCurrentForegroundApp();
}

public interface IProcessPresenceChecker
{
    bool IsProcessRunning(string processName);
}

public interface IBlockedAppRepository
{
    Task<IReadOnlyList<BlockedAppRule>> GetAllAsync(CancellationToken ct = default);
    Task<BlockedAppRule> UpsertAsync(BlockedAppRule rule, CancellationToken ct = default);
    Task DeleteAsync(int id, CancellationToken ct = default);
}

public interface IBlockedWebsiteRepository
{
    Task<IReadOnlyList<BlockedWebsiteRule>> GetAllAsync(CancellationToken ct = default);
    Task<BlockedWebsiteRule> UpsertAsync(BlockedWebsiteRule rule, CancellationToken ct = default);
    Task DeleteAsync(int id, CancellationToken ct = default);
}

public enum HostsInspectionState
{
    Missing = 0,
    Clean = 1,
    HasManagedEntries = 2,
    ReadFailed = 3
}

public sealed record HostsInspectionResult(
    HostsInspectionState State,
    IReadOnlyList<string> ManagedDomains,
    string? ErrorMessage = null)
{
    public bool HasManagedEntries => State == HostsInspectionState.HasManagedEntries;
    public bool IsReadFailed => State == HostsInspectionState.ReadFailed;
}

public interface IWebsiteBlockerDriver
{
    bool IsAdministrator();
    HostsInspectionResult InspectHosts();
    bool HasManagedEntries();
    IReadOnlyList<string> GetManagedDomains();
    string PreviewManagedSection(IEnumerable<string> domains);
    Task<WebsiteBlockOperationResult> ApplyBlocklistAsync(IEnumerable<string> domains, CancellationToken ct = default);
    Task<WebsiteBlockOperationResult> RestoreNetworkSettingsAsync(CancellationToken ct = default);
}

public sealed record WebsiteBlockOperationResult(
    bool Succeeded,
    bool RequiresElevation,
    bool RequiresUserConsent,
    string Message);

public static class HostsBlockFormatter
{
    public const string BeginMarker = "# BEGIN REGAIN MANAGED BLOCKS";
    public const string EndMarker = "# END REGAIN MANAGED BLOCKS";

    public static string NormalizeDomain(string rawDomain)
    {
        if (string.IsNullOrWhiteSpace(rawDomain)) return string.Empty;
        var s = rawDomain.Trim().ToLowerInvariant();
        if (s.StartsWith("https://", StringComparison.Ordinal)) s = s[8..];
        else if (s.StartsWith("http://", StringComparison.Ordinal)) s = s[7..];
        var slashIdx = s.IndexOf('/');
        if (slashIdx >= 0) s = s[..slashIdx];
        if (s.StartsWith("www.", StringComparison.Ordinal)) s = s[4..];
        return s.Trim('.');
    }

    public static string BuildManagedSection(IEnumerable<string> domains)
    {
        var normalized = domains
            .Select(NormalizeDomain)
            .Where(d => !string.IsNullOrWhiteSpace(d) && d.Contains('.'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (normalized.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        sb.AppendLine(BeginMarker);
        foreach (var domain in normalized)
        {
            sb.AppendLine($"127.0.0.1 {domain}");
            sb.AppendLine($"127.0.0.1 www.{domain}");
            sb.AppendLine($"::1 {domain}");
            sb.AppendLine($"::1 www.{domain}");
        }
        sb.Append(EndMarker);
        return sb.ToString();
    }

    public static string UpsertManagedSection(string existingHostsContent, IEnumerable<string> domains)
    {
        var cleaned = StripManagedSection(existingHostsContent).TrimEnd();
        var section = BuildManagedSection(domains);
        if (string.IsNullOrEmpty(section))
        {
            return string.IsNullOrEmpty(cleaned) ? string.Empty : cleaned + Environment.NewLine;
        }

        return string.IsNullOrEmpty(cleaned)
            ? section + Environment.NewLine
            : cleaned + Environment.NewLine + Environment.NewLine + section + Environment.NewLine;
    }

    public static string StripManagedSection(string existingHostsContent)
    {
        if (string.IsNullOrEmpty(existingHostsContent))
        {
            return string.Empty;
        }

        bool hasBegin = existingHostsContent.Contains(BeginMarker, StringComparison.Ordinal);
        bool hasEnd = existingHostsContent.Contains(EndMarker, StringComparison.Ordinal);
        var lines = existingHostsContent.Replace("\r\n", "\n").Split('\n');

        // Safety guard: never drop trailing user lines if EndMarker is missing/corrupted.
        if (hasBegin && !hasEnd)
        {
            var safeLines = lines.Where(l => !l.Trim().Equals(BeginMarker, StringComparison.Ordinal));
            var safeResult = string.Join(Environment.NewLine, safeLines).TrimEnd();
            return string.IsNullOrEmpty(safeResult) ? string.Empty : safeResult + Environment.NewLine;
        }

        var kept = new List<string>(lines.Length);
        bool insideBlock = false;

        foreach (var line in lines)
        {
            if (line.Trim().Equals(BeginMarker, StringComparison.Ordinal))
            {
                insideBlock = true;
                continue;
            }
            if (line.Trim().Equals(EndMarker, StringComparison.Ordinal))
            {
                insideBlock = false;
                continue;
            }
            if (!insideBlock)
            {
                kept.Add(line);
            }
        }

        var result = string.Join(Environment.NewLine, kept).TrimEnd();
        return string.IsNullOrEmpty(result) ? string.Empty : result + Environment.NewLine;
    }

    public static IReadOnlyList<string> ExtractUnrelatedEntries(string hostsContent)
    {
        var stripped = StripManagedSection(hostsContent);
        if (string.IsNullOrWhiteSpace(stripped)) return [];

        return stripped
            .Replace("\r\n", "\n")
            .Split('\n')
            .Select(l => l.Trim())
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .ToList();
    }
}
