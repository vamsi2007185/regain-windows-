using System.IO;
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
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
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

        var domainList = domains.ToList();
        var existing = File.Exists(HostsFilePath)
            ? await File.ReadAllTextAsync(HostsFilePath, ct).ConfigureAwait(false)
            : string.Empty;

        await EnsureBackupAsync(existing, ct).ConfigureAwait(false);
        var updated = HostsBlockFormatter.UpsertManagedSection(existing, domainList);
        await File.WriteAllTextAsync(HostsFilePath, updated, ct).ConfigureAwait(false);

        return new WebsiteBlockOperationResult(
            Succeeded: true,
            RequiresElevation: false,
            RequiresUserConsent: false,
            Message: $"Updated hosts file with {domainList.Count} managed domain rule(s).");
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

        if (!File.Exists(HostsFilePath))
        {
            return new WebsiteBlockOperationResult(true, false, false, "Hosts file does not exist; nothing to restore.");
        }

        var existing = await File.ReadAllTextAsync(HostsFilePath, ct).ConfigureAwait(false);
        var restored = HostsBlockFormatter.StripManagedSection(existing);
        await File.WriteAllTextAsync(HostsFilePath, restored, ct).ConfigureAwait(false);

        return new WebsiteBlockOperationResult(
            Succeeded: true,
            RequiresElevation: false,
            RequiresUserConsent: false,
            Message: "Removed Regain-managed entries and restored clean hosts configuration.");
    }

    private static async Task EnsureBackupAsync(string existingHosts, CancellationToken ct)
    {
        if (File.Exists(BackupFilePath)) return;
        var dir = Path.GetDirectoryName(BackupFilePath);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(BackupFilePath, existingHosts, ct).ConfigureAwait(false);
    }
}
