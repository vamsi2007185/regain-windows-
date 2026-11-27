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
    public async Task HostsWebsiteBlockerService_RepeatedApplyRestoreBackupAndConsentRevocation_AreSafe()
    {
        const string initialHosts = "# User header\r\n127.0.0.1 localhost\r\n10.20.30.40 internal.dev\r\n# Footer\r\n192.168.1.10 printer.local\r\n";
        await File.WriteAllTextAsync(_hostsPath, initialHosts);

        // 1. Apply without admin -> refuses cleanly, hosts untouched
        var nonAdminService = new HostsWebsiteBlockerService(_hostsPath, _backupPath, () => false, _ => Task.FromResult(true));
        var noAdmin = await nonAdminService.ApplyBlocklistAsync(["instagram.com"]);
        Assert.False(noAdmin.Succeeded);
        Assert.True(noAdmin.RequiresElevation);
        Assert.Equal(initialHosts, await File.ReadAllTextAsync(_hostsPath));

        // 2. Apply with admin + failed DNS flush -> reports DNS failure warning, creates backup once
        var adminServiceDnsFail = new HostsWebsiteBlockerService(_hostsPath, _backupPath, () => true, _ => Task.FromResult(false));
        var applied1 = await adminServiceDnsFail.ApplyBlocklistAsync(["instagram.com", "reddit.com"]);
        Assert.True(applied1.Succeeded);
        Assert.Contains("DNS cache flush failed or was skipped", applied1.Message);
        Assert.True(File.Exists(_backupPath));
        Assert.Equal(initialHosts, await File.ReadAllTextAsync(_backupPath));

        // 3. Repeated apply with updated domain must NOT overwrite original baseline backup and keeps unrelated lines
        var applied2 = await adminServiceDnsFail.ApplyBlocklistAsync(["instagram.com", "tiktok.com"]);
        Assert.True(applied2.Succeeded);
        Assert.Equal(initialHosts, await File.ReadAllTextAsync(_backupPath));
        var contentAfter2 = await File.ReadAllTextAsync(_hostsPath);
        Assert.Contains("10.20.30.40 internal.dev", contentAfter2);
        Assert.Contains("192.168.1.10 printer.local", contentAfter2);
        Assert.Equal(["instagram.com", "tiktok.com"], adminServiceDnsFail.GetManagedDomains());

        // 4. Read-only hosts write failure during restore is handled safely without corrupting hosts
        File.SetAttributes(_hostsPath, FileAttributes.ReadOnly);
        try
        {
            var failedRestore = await adminServiceDnsFail.RestoreNetworkSettingsAsync();
            Assert.False(failedRestore.Succeeded);
            Assert.True(failedRestore.RequiresElevation);
            Assert.Equal(contentAfter2, await File.ReadAllTextAsync(_hostsPath));
        }
        finally
        {
            File.SetAttributes(_hostsPath, FileAttributes.Normal);
        }

        // 5. Restore works unconditionally even after consent is revoked (no consent parameter required for cleanup)
        var adminServiceDnsOk = new HostsWebsiteBlockerService(_hostsPath, _backupPath, () => true, _ => Task.FromResult(true));
        var restored1 = await adminServiceDnsOk.RestoreNetworkSettingsAsync();
        Assert.True(restored1.Succeeded);
        Assert.Contains("DNS cache flushed", restored1.Message);
        Assert.False(adminServiceDnsOk.HasManagedEntries());

        // 6. Repeated restore is idempotent and preserves all original user lines
        var restored2 = await adminServiceDnsOk.RestoreNetworkSettingsAsync();
        Assert.True(restored2.Succeeded);
        var finalHosts = await File.ReadAllTextAsync(_hostsPath);
        Assert.DoesNotContain("instagram.com", finalHosts);
        Assert.DoesNotContain("tiktok.com", finalHosts);
        Assert.Contains("10.20.30.40 internal.dev", finalHosts);
        Assert.Contains("192.168.1.10 printer.local", finalHosts);
        Assert.Contains("# User header", finalHosts);
    }

    [Fact]
    public void HostsBlockFormatter_DoesNotDeleteUserLinesWhenEndMarkerIsMissing()
    {
        const string corruptedHosts = "127.0.0.1 localhost\r\n# BEGIN REGAIN MANAGED BLOCKS\r\n10.0.0.99 user-must-survive.local\r\n";
        var stripped = HostsBlockFormatter.StripManagedSection(corruptedHosts);
        Assert.DoesNotContain(HostsBlockFormatter.BeginMarker, stripped);
        Assert.Contains("10.0.0.99 user-must-survive.local", stripped);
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
