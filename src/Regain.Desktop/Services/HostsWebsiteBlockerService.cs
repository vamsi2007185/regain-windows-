using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;
using Regain.Core.Blocking;

namespace Regain.Desktop.Services;

public interface IHostsFileOperations
{
    bool FileExists(string path);
    string ReadAllText(string path);
    Task<string> ReadAllTextAsync(string path, CancellationToken ct);
    Task WriteAndFlushTempAsync(string tempPath, string content, CancellationToken ct);
    void ReplaceFile(string tempPath, string targetPath);
    void CopyFile(string sourcePath, string destinationPath, bool overwrite);
    void EnsureDirectory(string directoryPath);
    void DeleteIfExists(string path);
    IEnumerable<string> EnumerateFiles(string directoryPath, string searchPattern);
}

public sealed class PhysicalHostsFileOperations : IHostsFileOperations
{
    public bool FileExists(string path) => File.Exists(path);
    public string ReadAllText(string path) => File.ReadAllText(path);
    public Task<string> ReadAllTextAsync(string path, CancellationToken ct) => File.ReadAllTextAsync(path, ct);

    public async Task WriteAndFlushTempAsync(string tempPath, string content, CancellationToken ct)
    {
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        await using var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true);
        await using var writer = new StreamWriter(fs, encoding, 4096, leaveOpen: true);
        await writer.WriteAsync(content.AsMemory(), ct).ConfigureAwait(false);
        await writer.FlushAsync(ct).ConfigureAwait(false);
        fs.Flush(flushToDisk: true);
    }

    public void ReplaceFile(string tempPath, string targetPath)
    {
        if (File.Exists(targetPath))
        {
            File.Replace(tempPath, targetPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
        }
        else
        {
            File.Move(tempPath, targetPath, overwrite: false);
        }
    }

    public void CopyFile(string sourcePath, string destinationPath, bool overwrite)
        => File.Copy(sourcePath, destinationPath, overwrite);

    public void EnsureDirectory(string directoryPath)
    {
        if (!string.IsNullOrWhiteSpace(directoryPath))
        {
            Directory.CreateDirectory(directoryPath);
        }
    }

    public void DeleteIfExists(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    public IEnumerable<string> EnumerateFiles(string directoryPath, string searchPattern)
        => Directory.Exists(directoryPath)
            ? Directory.EnumerateFiles(directoryPath, searchPattern)
            : [];
}

public sealed class HostsWebsiteBlockerService : IWebsiteBlockerDriver
{
    private readonly string _hostsFilePath;
    private readonly string _backupFilePath;
    private readonly string _recoveryCopyPath;
    private readonly IHostsFileOperations _fileOps;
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
        Func<CancellationToken, Task<bool>>? dnsFlushOverride = null,
        IHostsFileOperations? fileOps = null)
    {
        _hostsFilePath = hostsFilePath ?? throw new ArgumentNullException(nameof(hostsFilePath));
        _backupFilePath = backupFilePath ?? throw new ArgumentNullException(nameof(backupFilePath));
        var backupDir = Path.GetDirectoryName(_backupFilePath) ?? Path.GetTempPath();
        _recoveryCopyPath = Path.Combine(backupDir, "hosts.pre-write-recovery.bak");
        _isAdministratorOverride = isAdministratorOverride;
        _dnsFlushOverride = dnsFlushOverride;
        _fileOps = fileOps ?? new PhysicalHostsFileOperations();
    }

    public string HostsPath => _hostsFilePath;
    public string BackupPath => _backupFilePath;
    public string RecoveryCopyPath => _recoveryCopyPath;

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

    public HostsInspectionResult InspectHosts()
    {
        try
        {
            if (!_fileOps.FileExists(_hostsFilePath))
            {
                return new HostsInspectionResult(HostsInspectionState.Missing, []);
            }

            var content = _fileOps.ReadAllText(_hostsFilePath);
            if (!content.Contains(HostsBlockFormatter.BeginMarker, StringComparison.Ordinal))
            {
                return new HostsInspectionResult(HostsInspectionState.Clean, []);
            }

            var domains = ParseManagedDomains(content);
            return new HostsInspectionResult(HostsInspectionState.HasManagedEntries, domains);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            return new HostsInspectionResult(HostsInspectionState.ReadFailed, [], ex.Message);
        }
    }

    public bool HasManagedEntries() => InspectHosts().HasManagedEntries;

    public IReadOnlyList<string> GetManagedDomains() => InspectHosts().ManagedDomains;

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
            CleanupStaleTempFiles();
            await TryRecoverMissingHostsFromRecoveryAsync(ct).ConfigureAwait(false);

            var domainList = domains.ToList();
            string existing;
            try
            {
                existing = _fileOps.FileExists(_hostsFilePath)
                    ? await _fileOps.ReadAllTextAsync(_hostsFilePath, ct).ConfigureAwait(false)
                    : string.Empty;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
            {
                return new WebsiteBlockOperationResult(
                    Succeeded: false,
                    RequiresElevation: ex is UnauthorizedAccessException or SecurityException,
                    RequiresUserConsent: false,
                    Message: $"Cannot read hosts file before applying blocks: {ex.Message}");
            }

            await EnsureBaselineBackupAsync(existing, ct).ConfigureAwait(false);
            var updated = HostsBlockFormatter.UpsertManagedSection(existing, domainList);
            if (!string.Equals(existing, updated, StringComparison.Ordinal))
            {
                await SaveRecoveryCopyAsync(existing, ct).ConfigureAwait(false);
                await SafeWriteHostsAsync(updated, ct).ConfigureAwait(false);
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

    public async Task<WebsiteBlockOperationResult> RestoreNetworkSettingsAsync(CancellationToken ct = default)
    {
        if (IsAdministrator())
        {
            CleanupStaleTempFiles();
            await TryRecoverMissingHostsFromRecoveryAsync(ct).ConfigureAwait(false);
        }

        var inspection = InspectHosts();
        if (inspection.State == HostsInspectionState.Missing)
        {
            return new WebsiteBlockOperationResult(true, false, false, "Hosts file does not exist; nothing to restore.");
        }

        if (inspection.State == HostsInspectionState.Clean)
        {
            return new WebsiteBlockOperationResult(true, false, false, "Hosts file has no Regain-managed entries to remove.");
        }

        if (inspection.State == HostsInspectionState.ReadFailed)
        {
            return new WebsiteBlockOperationResult(
                Succeeded: false,
                RequiresElevation: !IsAdministrator(),
                RequiresUserConsent: false,
                Message: $"Cannot inspect hosts file for cleanup: {inspection.ErrorMessage}");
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
            var existing = await _fileOps.ReadAllTextAsync(_hostsFilePath, ct).ConfigureAwait(false);
            var expectedUnrelatedEntries = HostsBlockFormatter.ExtractUnrelatedEntries(existing);
            var restored = HostsBlockFormatter.StripManagedSection(existing);

            if (!string.Equals(existing, restored, StringComparison.Ordinal))
            {
                await SaveRecoveryCopyAsync(existing, ct).ConfigureAwait(false);
                await SafeWriteHostsAsync(restored, ct).ConfigureAwait(false);
            }

            // Re-read and verify restoration explicitly.
            var postInspection = InspectHosts();
            if (postInspection.IsReadFailed)
            {
                return new WebsiteBlockOperationResult(
                    Succeeded: false,
                    RequiresElevation: false,
                    RequiresUserConsent: false,
                    Message: $"Hosts restoration wrote changes, but post-restoration verification failed to read the file: {postInspection.ErrorMessage}");
            }

            if (postInspection.HasManagedEntries)
            {
                return new WebsiteBlockOperationResult(
                    Succeeded: false,
                    RequiresElevation: false,
                    RequiresUserConsent: false,
                    Message: "Post-restoration verification failed: Regain-managed entries are still present in the hosts file.");
            }

            var postContent = await _fileOps.ReadAllTextAsync(_hostsFilePath, ct).ConfigureAwait(false);
            if (postContent.Contains(HostsBlockFormatter.BeginMarker, StringComparison.Ordinal)
                || postContent.Contains(HostsBlockFormatter.EndMarker, StringComparison.Ordinal))
            {
                return new WebsiteBlockOperationResult(
                    Succeeded: false,
                    RequiresElevation: false,
                    RequiresUserConsent: false,
                    Message: "Post-restoration verification failed: Regain-managed markers remain in the hosts file.");
            }

            var postUnrelated = HostsBlockFormatter.ExtractUnrelatedEntries(postContent)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var expectedEntry in expectedUnrelatedEntries)
            {
                if (!postUnrelated.Contains(expectedEntry))
                {
                    return new WebsiteBlockOperationResult(
                        Succeeded: false,
                        RequiresElevation: false,
                        RequiresUserConsent: false,
                        Message: "Post-restoration verification failed: unrelated hosts entries could not be verified after restoration.");
                }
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

    private async Task SafeWriteHostsAsync(string content, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(_hostsFilePath) ?? Path.GetTempPath();
        _fileOps.EnsureDirectory(dir);
        var fileName = Path.GetFileName(_hostsFilePath);
        var tempPath = Path.Combine(dir, $"{fileName}.regain.{Guid.NewGuid():N}.tmp");

        try
        {
            await _fileOps.WriteAndFlushTempAsync(tempPath, content, ct).ConfigureAwait(false);
            _fileOps.ReplaceFile(tempPath, _hostsFilePath);
        }
        finally
        {
            try
            {
                _fileOps.DeleteIfExists(tempPath);
            }
            catch
            {
                // Ignore temp cleanup failure if file was already moved or locked.
            }
        }
    }

    private async Task TryRecoverMissingHostsFromRecoveryAsync(CancellationToken ct)
    {
        if (_fileOps.FileExists(_hostsFilePath) || !_fileOps.FileExists(_recoveryCopyPath))
        {
            return;
        }

        try
        {
            var recovered = await _fileOps.ReadAllTextAsync(_recoveryCopyPath, ct).ConfigureAwait(false);
            var cleanRecovered = HostsBlockFormatter.StripManagedSection(recovered);
            await SafeWriteHostsAsync(cleanRecovered, ct).ConfigureAwait(false);
        }
        catch
        {
            // Recovery is best-effort; callers still inspect hosts afterwards and report any error.
        }
    }

    private void CleanupStaleTempFiles()
    {
        try
        {
            var dir = Path.GetDirectoryName(_hostsFilePath);
            if (string.IsNullOrWhiteSpace(dir)) return;
            var prefix = Path.GetFileName(_hostsFilePath) + ".regain.";
            foreach (var stale in _fileOps.EnumerateFiles(dir, prefix + "*.tmp"))
            {
                try { _fileOps.DeleteIfExists(stale); } catch { }
            }
        }
        catch
        {
            // Non-fatal temp file cleanup.
        }
    }

    private async Task EnsureBaselineBackupAsync(string existingHosts, CancellationToken ct)
    {
        if (_fileOps.FileExists(_backupFilePath)) return;
        var dir = Path.GetDirectoryName(_backupFilePath);
        if (!string.IsNullOrWhiteSpace(dir)) _fileOps.EnsureDirectory(dir);
        var cleanBaseline = HostsBlockFormatter.StripManagedSection(existingHosts);
        await WriteBackupFileAsync(_backupFilePath, cleanBaseline, ct).ConfigureAwait(false);
    }

    private async Task SaveRecoveryCopyAsync(string existingHosts, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(_recoveryCopyPath);
        if (!string.IsNullOrWhiteSpace(dir)) _fileOps.EnsureDirectory(dir);
        var tempRecovery = _recoveryCopyPath + ".tmp";
        try
        {
            _fileOps.DeleteIfExists(tempRecovery);
            await _fileOps.WriteAndFlushTempAsync(tempRecovery, existingHosts, ct).ConfigureAwait(false);
            _fileOps.ReplaceFile(tempRecovery, _recoveryCopyPath);
        }
        finally
        {
            try { _fileOps.DeleteIfExists(tempRecovery); } catch { }
        }
    }

    private async Task WriteBackupFileAsync(string path, string content, CancellationToken ct)
    {
        var tempPath = path + ".tmp";
        try
        {
            _fileOps.DeleteIfExists(tempPath);
            await _fileOps.WriteAndFlushTempAsync(tempPath, content, ct).ConfigureAwait(false);
            _fileOps.ReplaceFile(tempPath, path);
        }
        finally
        {
            try { _fileOps.DeleteIfExists(tempPath); } catch { }
        }
    }

    private static IReadOnlyList<string> ParseManagedDomains(string content)
    {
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
