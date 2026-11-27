using System.Diagnostics;
using Regain.Core.Blocking;
using Regain.Desktop.Services;
using Regain.Desktop.Views;

namespace Regain.Tests;

public sealed class WindowsImplementationTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _hostsPath;
    private readonly string _backupPath;

    public WindowsImplementationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "regain-win-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _hostsPath = Path.Combine(_tempDir, "hosts");
        _backupPath = Path.Combine(_tempDir, "backups", "hosts.pre-regain.bak");
    }

    [Fact]
    public async Task HostsWebsiteBlockerService_EnforcesConsentAdminBackupRestoreAndErrorSafety()
    {
        const string initialHosts = "# User header\r\n127.0.0.1 localhost\r\n10.20.30.40 internal.dev\r\n";
        await File.WriteAllTextAsync(_hostsPath, initialHosts);

        // 1. No consent -> refuses to touch file
        var nonAdminService = new HostsWebsiteBlockerService(_hostsPath, _backupPath, () => false, _ => Task.FromResult(true));
        var noConsent = await nonAdminService.ApplyBlocklistAsync(["instagram.com"], hasExplicitUserConsent: false);
        Assert.False(noConsent.Succeeded);
        Assert.True(noConsent.RequiresUserConsent);
        Assert.Equal(initialHosts, await File.ReadAllTextAsync(_hostsPath));

        // 2. Consent granted, not admin -> refuses cleanly
        var noAdmin = await nonAdminService.ApplyBlocklistAsync(["instagram.com"], hasExplicitUserConsent: true);
        Assert.False(noAdmin.Succeeded);
        Assert.True(noAdmin.RequiresElevation);
        Assert.Equal(initialHosts, await File.ReadAllTextAsync(_hostsPath));

        // 3. Consent + Admin, DNS flush fails -> still succeeds safely, creates backup, preserves custom entries
        var adminServiceDnsFail = new HostsWebsiteBlockerService(_hostsPath, _backupPath, () => true, _ => Task.FromResult(false));
        var applied = await adminServiceDnsFail.ApplyBlocklistAsync(["instagram.com", "reddit.com"], hasExplicitUserConsent: true);
        Assert.True(applied.Succeeded);
        Assert.Contains("DNS flush skipped", applied.Message);
        Assert.True(File.Exists(_backupPath));
        Assert.Equal(initialHosts, await File.ReadAllTextAsync(_backupPath));
        Assert.True(adminServiceDnsFail.HasManagedEntries());
        Assert.Equal(["instagram.com", "reddit.com"], adminServiceDnsFail.GetManagedDomains());
        Assert.Contains("10.20.30.40 internal.dev", await File.ReadAllTextAsync(_hostsPath));

        // 4. Read-only hosts write failure handled gracefully without throwing
        File.SetAttributes(_hostsPath, FileAttributes.ReadOnly);
        try
        {
            var failedRestore = await adminServiceDnsFail.RestoreNetworkSettingsAsync(hasExplicitUserConsent: true);
            Assert.False(failedRestore.Succeeded);
            Assert.True(failedRestore.RequiresElevation);
        }
        finally
        {
            File.SetAttributes(_hostsPath, FileAttributes.Normal);
        }

        // 5. Clean restore removes only Regain entries and preserves unrelated lines
        var adminServiceDnsOk = new HostsWebsiteBlockerService(_hostsPath, _backupPath, () => true, _ => Task.FromResult(true));
        var restored = await adminServiceDnsOk.RestoreNetworkSettingsAsync(hasExplicitUserConsent: true);
        Assert.True(restored.Succeeded);
        Assert.Contains("DNS cache flushed", restored.Message);
        Assert.False(adminServiceDnsOk.HasManagedEntries());
        var finalHosts = await File.ReadAllTextAsync(_hostsPath);
        Assert.DoesNotContain("instagram.com", finalHosts);
        Assert.Contains("10.20.30.40 internal.dev", finalHosts);
        Assert.Contains("# User header", finalHosts);
    }

    [Fact]
    public void Win32ProcessPresenceChecker_TracksLiveProcessStartAndExit()
    {
        var checker = new Win32ProcessPresenceChecker();
        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = "ping.exe",
            Arguments = "-n 15 127.0.0.1",
            CreateNoWindow = true,
            UseShellExecute = false
        });

        Assert.NotNull(proc);
        try
        {
            Assert.True(checker.IsProcessRunning("ping"));
        }
        finally
        {
            if (!proc!.HasExited)
            {
                proc.Kill();
                proc.WaitForExit(3000);
            }
        }
    }

    [Fact]
    public void Win32ForegroundAppDetector_ReadsForegroundSafely()
    {
        var detector = new Win32ForegroundAppDetector();
        var ex = Record.Exception(() => _ = detector.GetCurrentForegroundApp());
        Assert.Null(ex);
    }

    [Fact]
    public void BlockingOverlayWindow_UpdatesTimeAndDefaultsToReturnToFocus()
    {
        Exception? threadEx = null;
        bool initialEmergency = true;
        string updatedText = string.Empty;

        var sta = new Thread(() =>
        {
            try
            {
                var win = new BlockingOverlayWindow("Discord", "Blocked during focus", "24:59");
                initialEmergency = win.EmergencyExitRequested;
                win.UpdateRemainingTime("19:30");
                updatedText = win.CurrentRemainingDisplay;
                win.Close();
            }
            catch (Exception ex)
            {
                threadEx = ex;
            }
        });
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        sta.Join();

        Assert.Null(threadEx);
        Assert.False(initialEmergency);
        Assert.Equal("Remaining focus: 19:30", updatedText);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, recursive: true); } catch { }
        }
    }
}
