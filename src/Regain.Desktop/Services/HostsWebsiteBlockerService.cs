using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using Regain.Core.Blocking;

namespace Regain.Desktop.Services;

public sealed class HostsWebsiteBlockerService : IWebsiteBlockerDriver
{
    private readonly string _hostsFilePath;
    private readonly string _backupFilePath;
    private readonly Func<bool>? _isAdministratorOverride;
    private readonly Func<CancellationToken, Task<bool>>? _dnsFlushOverride;

    public HostsWebsiteBlockerService()
        : this(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "etc", "hosts"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RegainWindows", "backups", "hosts.pre-regain.bak"))
    {
    }

    public HostsWebsiteBlockerService(
        string hostsFilePath,
        string backupFilePath,
        Func<bool>? isAdministratorOverride = null,
        Func<CancellationToken, Task<bool>>? dnsFlushOverride = null)
    {
        _hostsFilePath = hostsFilePath ?? throw new ArgumentNullException(nameof(hostsFilePath));
        _backupFilePath = backupFilePath ?? throw new ArgumentNullException(nameof(backupFilePath));
        _isAdministratorOverride = isAdministratorOverride;
        _dnsFlushOverride = dnsFlushOverride;
    }

    public string HostsPath => _hostsFilePath;
    public string BackupPath => _backupFilePath;

    public bool IsAdministrator()
    {
        if (_isAdministratorOverride is not null) return _isAdministratorOverride();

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
            if (!File.Exists(_hostsFilePath)) return false;
            var content = File.ReadAllText(_hostsFilePath);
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
            if (!File.Exists(_hostsFilePath)) return [];
            var content = File.ReadAllText(_hostsFilePath);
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

    public Task<WebsiteBlockOperationResult> ApplyBlocklistAsync(
        IEnumerable<string> domains,
        bool hasExplicitUserConsent,
        CancellationToken ct = default)
    {
        if (!hasExplicitUserConsent)
        {
            return Task.FromResult(new WebsiteBlockOperationResult(
                Succeeded: false,
                RequiresElevation: false,
                RequiresUserConsent: true,
                Message: "Explicit user consent is required before modifying the Windows hosts file."));
        }

        return ApplyBlocklistAsync(domains, ct);
    }

    public async Task<WebsiteBlockOperationResult> ApplyBlocklistAsync(
        IEnumerable<string> domains,
        CancellationToken ct = default)
    {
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
            var existing = File.Exists(_hostsFilePath)
                ? await File.ReadAllTextAsync(_hostsFilePath, ct).ConfigureAwait(false)
                : string.Empty;

            await EnsureBackupAsync(existing, ct).ConfigureAwait(false);
            var updated = HostsBlockFormatter.UpsertManagedSection(existing, domainList);
            if (!string.Equals(existing, updated, StringComparison.Ordinal))
            {
                var dir = Path.GetDirectoryName(_hostsFilePath);
                if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
                await File.WriteAllTextAsync(_hostsFilePath, updated, ct).ConfigureAwait(false);
            }

            bool dnsFlushed = await TryFlushDnsCacheAsync(ct).ConfigureAwait(false);
            var dnsNote = dnsFlushed
                ? " (DNS cache flushed)"
                : " — warning: DNS cache flush failed or was skipped; run 'ipconfig /flushdns' if needed";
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
        CancellationToken ct = default)
    {
        if (!File.Exists(_hostsFilePath) || !HasManagedEntries())
        {
            return new WebsiteBlockOperationResult(true, false, false, "Hosts file has no Regain-managed entries to remove.");
        }

        if (!IsAdministrator())
        {
            return new WebsiteBlockOperationResult(
                Succeeded: false,
                RequiresElevation: true,
                RequiresUserConsent: false,
                Message: "Administrator privileges are required to remove Regain-managed entries from %SystemRoot%\\System32\\drivers\\etc\\hosts.");
        }

        try
        {
            var existing = await File.ReadAllTextAsync(_hostsFilePath, ct).ConfigureAwait(false);
            var restored = HostsBlockFormatter.StripManagedSection(existing);
            if (!string.Equals(existing, restored, StringComparison.Ordinal))
            {
                await File.WriteAllTextAsync(_hostsFilePath, restored, ct).ConfigureAwait(false);
            }

            bool dnsFlushed = await TryFlushDnsCacheAsync(ct).ConfigureAwait(false);
            var dnsNote = dnsFlushed
                ? " (DNS cache flushed)"
                : " — warning: DNS cache flush failed or was skipped; run 'ipconfig /flushdns' if needed";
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

    public static bool TryLaunchElevatedRestart(out string errorMessage)
    {
        errorMessage = string.Empty;
        try
        {
            var exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath))
            {
                errorMessage = "Could not locate current executable path for restart.";
                return false;
            }

            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = true,
                Verb = "runas"
            };
            Process.Start(psi);
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            errorMessage = "Administrator UAC prompt was cancelled. Regain continues running with standard permissions.";
            return false;
        }
        catch (Exception ex)
        {
            errorMessage = $"Failed to launch elevated instance: {ex.Message}";
            return false;
        }
    }

    private async Task EnsureBackupAsync(string existingHosts, CancellationToken ct)
    {
        if (File.Exists(_backupFilePath)) return;
        var dir = Path.GetDirectoryName(_backupFilePath);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        var cleanBaseline = HostsBlockFormatter.StripManagedSection(existingHosts);
        await File.WriteAllTextAsync(_backupFilePath, cleanBaseline, ct).ConfigureAwait(false);
    }

    private async Task<bool> TryFlushDnsCacheAsync(CancellationToken ct)
    {
        if (_dnsFlushOverride is not null)
        {
            try
            {
                return await _dnsFlushOverride(ct).ConfigureAwait(false);
            }
            catch
            {
                return false;
            }
        }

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
