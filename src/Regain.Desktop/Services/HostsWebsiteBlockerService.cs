using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using Regain.Core.Blocking;

namespace Regain.Desktop.Services;

public sealed class HostsWebsiteBlockerService : IWebsiteBlockerDriver
{
    private static readonly string HostsFilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.System),
        "drivers",
        "etc",
        "hosts");

    private static readonly string BackupFilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RegainWindows",
        "backups",
        "hosts.pre-regain.bak");

    public bool IsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public bool HasManagedEntries()
    {
        try
        {
            if (!File.Exists(HostsFilePath)) return false;
            var content = File.ReadAllText(HostsFilePath);
            return content.Contains(HostsBlockFormatter.BeginMarker, StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    public IReadOnlyList<string> GetManagedDomains()
    {
        try
        {
            if (!File.Exists(HostsFilePath)) return [];
            var content = File.ReadAllText(HostsFilePath);
            var lines = content.Replace("\r\n", "\n").Split('\n');
            bool inside = false;
            var domains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (line.Equals(HostsBlockFormatter.BeginMarker, StringComparison.Ordinal))
                {
                    inside = true;
                    continue;
                }
                if (line.Equals(HostsBlockFormatter.EndMarker, StringComparison.Ordinal))
                {
                    break;
                }
                if (!inside || string.IsNullOrWhiteSpace(line) || line.StartsWith('#'))
                {
                    continue;
                }

                var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2)
                {
                    var normalized = HostsBlockFormatter.NormalizeDomain(parts[1]);
                    if (!string.IsNullOrWhiteSpace(normalized))
                    {
                        domains.Add(normalized);
                    }
                }
            }

            return domains.OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch
        {
            return [];
        }
    }

    public string PreviewManagedSection(IEnumerable<string> domains)
    {
        var preview = HostsBlockFormatter.BuildManagedSection(domains);
        return string.IsNullOrWhiteSpace(preview)
            ? "# No active domains currently selected for blocking."
            : preview;
    }

    public async Task<WebsiteBlockOperationResult> ApplyBlocklistAsync(
        IEnumerable<string> domains,
        bool hasExplicitUserConsent,
        CancellationToken ct = default)
    {
        if (!hasExplicitUserConsent)
        {
            return new WebsiteBlockOperationResult(
                Succeeded: false,
                RequiresElevation: false,
                RequiresUserConsent: true,
                Message: "Explicit user consent is required before modifying the Windows hosts file.");
        }

        if (!IsAdministrator())
        {
            return new WebsiteBlockOperationResult(
                Succeeded: false,
                RequiresElevation: true,
                RequiresUserConsent: false,
                Message: "Administrator privileges are required to update %SystemRoot%\\System32\\drivers\\etc\\hosts.");
        }

        try
        {
            var domainList = domains.ToList();
            var existing = File.Exists(HostsFilePath)
                ? await File.ReadAllTextAsync(HostsFilePath, ct).ConfigureAwait(false)
                : string.Empty;

            await EnsureBackupAsync(existing, ct).ConfigureAwait(false);
            var updated = HostsBlockFormatter.UpsertManagedSection(existing, domainList);
            await File.WriteAllTextAsync(HostsFilePath, updated, ct).ConfigureAwait(false);

            bool dnsFlushed = await TryFlushDnsCacheAsync(ct).ConfigureAwait(false);
            var dnsNote = dnsFlushed ? " (DNS cache flushed)" : " (DNS flush skipped)";
            return new WebsiteBlockOperationResult(
                Succeeded: true,
                RequiresElevation: false,
                RequiresUserConsent: false,
                Message: $"Website blocking active for {domainList.Count} domain(s){dnsNote}.");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            return new WebsiteBlockOperationResult(
                Succeeded: false,
                RequiresElevation: ex is UnauthorizedAccessException or SecurityException,
                RequiresUserConsent: false,
                Message: $"Failed to update hosts file safely: {ex.Message}");
        }
    }

    public async Task<WebsiteBlockOperationResult> RestoreNetworkSettingsAsync(
        bool hasExplicitUserConsent,
        CancellationToken ct = default)
    {
        if (!hasExplicitUserConsent)
        {
            return new WebsiteBlockOperationResult(
                Succeeded: false,
                RequiresElevation: false,
                RequiresUserConsent: true,
                Message: "Explicit user consent is required before touching the Windows hosts file.");
        }

        if (!IsAdministrator())
        {
            return new WebsiteBlockOperationResult(
                Succeeded: false,
                RequiresElevation: true,
                RequiresUserConsent: false,
                Message: "Administrator privileges are required to restore %SystemRoot%\\System32\\drivers\\etc\\hosts.");
        }

        try
        {
            if (!File.Exists(HostsFilePath))
            {
                return new WebsiteBlockOperationResult(true, false, false, "Hosts file does not exist; nothing to restore.");
            }

            var existing = await File.ReadAllTextAsync(HostsFilePath, ct).ConfigureAwait(false);
            var restored = HostsBlockFormatter.StripManagedSection(existing);
            await File.WriteAllTextAsync(HostsFilePath, restored, ct).ConfigureAwait(false);

            bool dnsFlushed = await TryFlushDnsCacheAsync(ct).ConfigureAwait(false);
            var dnsNote = dnsFlushed ? " (DNS cache flushed)" : string.Empty;
            return new WebsiteBlockOperationResult(
                Succeeded: true,
                RequiresElevation: false,
                RequiresUserConsent: false,
                Message: $"Removed Regain-managed entries and restored clean hosts configuration{dnsNote}.");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            return new WebsiteBlockOperationResult(
                Succeeded: false,
                RequiresElevation: ex is UnauthorizedAccessException or SecurityException,
                RequiresUserConsent: false,
                Message: $"Failed to restore hosts file safely: {ex.Message}");
        }
    }

    private static async Task EnsureBackupAsync(string existingHosts, CancellationToken ct)
    {
        if (File.Exists(BackupFilePath)) return;
        var dir = Path.GetDirectoryName(BackupFilePath);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        // Strip any prior Regain markers when creating baseline backup.
        var cleanBaseline = HostsBlockFormatter.StripManagedSection(existingHosts);
        await File.WriteAllTextAsync(BackupFilePath, cleanBaseline, ct).ConfigureAwait(false);
    }

    private static async Task<bool> TryFlushDnsCacheAsync(CancellationToken ct)
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "ipconfig.exe",
                Arguments = "/flushdns",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (proc is null) return false;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(3));
            await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}
