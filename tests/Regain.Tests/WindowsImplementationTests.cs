using System.Diagnostics;
using Regain.Core.Blocking;
using Regain.Desktop.Services;
using Regain.Desktop.Views;

namespace Regain.Tests;

internal sealed class FaultInjectingHostsFileOperations : IHostsFileOperations
{
    private readonly PhysicalHostsFileOperations _inner = new();

    public bool FailOnTempWrite { get; set; }
    public bool FailOnReplace { get; set; }
    public bool CorruptOnReplaceKeepManagedMarker { get; set; }
    public bool CorruptOnReplaceDropUnrelatedLine { get; set; }
    public int FailReadAfterCalls { get; set; } = int.MaxValue;
    public int ReadCalls { get; private set; }

    public bool FileExists(string path) => _inner.FileExists(path);

    public string ReadAllText(string path)
    {
        ReadCalls++;
        if (ReadCalls > FailReadAfterCalls)
        {
            throw new IOException("Simulated post-write read failure");
        }
        return _inner.ReadAllText(path);
    }

    public Task<string> ReadAllTextAsync(string path, CancellationToken ct)
    {
        ReadCalls++;
        if (ReadCalls > FailReadAfterCalls)
        {
            throw new IOException("Simulated async read failure");
        }
        return _inner.ReadAllTextAsync(path, ct);
    }

    public async Task WriteAndFlushTempAsync(string tempPath, string content, CancellationToken ct)
    {
        if (FailOnTempWrite)
        {
            // Create partial temp file first to verify cleanup removes it on failure.
            await File.WriteAllTextAsync(tempPath, "partial", ct);
            throw new IOException("Simulated disk full during temp write");
        }

        if (CorruptOnReplaceKeepManagedMarker)
        {
            content += Environment.NewLine + HostsBlockFormatter.BeginMarker + Environment.NewLine + "127.0.0.1 evil.com" + Environment.NewLine + HostsBlockFormatter.EndMarker + Environment.NewLine;
        }
        else if (CorruptOnReplaceDropUnrelatedLine)
        {
            var lines = content.Replace("\r\n", "\n").Split('\n').Where(l => !l.Contains("internal.dev")).ToArray();
            content = string.Join(Environment.NewLine, lines);
        }

        await _inner.WriteAndFlushTempAsync(tempPath, content, ct);
    }

    public void ReplaceFile(string tempPath, string targetPath)
    {
        if (FailOnReplace && !targetPath.EndsWith(".bak", StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException("Simulated file lock during atomic replace");
        }

        _inner.ReplaceFile(tempPath, targetPath);
    }

    public void CopyFile(string sourcePath, string destinationPath, bool overwrite) => _inner.CopyFile(sourcePath, destinationPath, overwrite);
    public void EnsureDirectory(string directoryPath) => _inner.EnsureDirectory(directoryPath);
    public void DeleteIfExists(string path) => _inner.DeleteIfExists(path);
    public IEnumerable<string> EnumerateFiles(string directoryPath, string searchPattern) => _inner.EnumerateFiles(directoryPath, searchPattern);
}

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

        var nonAdminService = new HostsWebsiteBlockerService(_hostsPath, _backupPath, () => false, _ => Task.FromResult(true));
        var noAdmin = await nonAdminService.ApplyBlocklistAsync(["instagram.com"]);
        Assert.False(noAdmin.Succeeded);
        Assert.True(noAdmin.RequiresElevation);
        Assert.Equal(initialHosts, await File.ReadAllTextAsync(_hostsPath));

        var adminServiceDnsFail = new HostsWebsiteBlockerService(_hostsPath, _backupPath, () => true, _ => Task.FromResult(false));
        var applied1 = await adminServiceDnsFail.ApplyBlocklistAsync(["instagram.com", "reddit.com"]);
        Assert.True(applied1.Succeeded);
        Assert.Contains("DNS cache flush failed or was skipped", applied1.Message);
        Assert.True(File.Exists(_backupPath));
        Assert.Equal(initialHosts, await File.ReadAllTextAsync(_backupPath));

        var applied2 = await adminServiceDnsFail.ApplyBlocklistAsync(["instagram.com", "tiktok.com"]);
        Assert.True(applied2.Succeeded);
        Assert.Equal(initialHosts, await File.ReadAllTextAsync(_backupPath));
        var contentAfter2 = await File.ReadAllTextAsync(_hostsPath);
        Assert.Contains("10.20.30.40 internal.dev", contentAfter2);
        Assert.Contains("192.168.1.10 printer.local", contentAfter2);
        Assert.Equal(["instagram.com", "tiktok.com"], adminServiceDnsFail.GetManagedDomains());
        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));

        File.SetAttributes(_hostsPath, FileAttributes.ReadOnly);
        try
        {
            var failedRestore = await adminServiceDnsFail.RestoreNetworkSettingsAsync();
            Assert.False(failedRestore.Succeeded);
            Assert.True(failedRestore.RequiresElevation);
            Assert.Equal(contentAfter2, await File.ReadAllTextAsync(_hostsPath));
            Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));
        }
        finally
        {
            File.SetAttributes(_hostsPath, FileAttributes.Normal);
        }

        var adminServiceDnsOk = new HostsWebsiteBlockerService(_hostsPath, _backupPath, () => true, _ => Task.FromResult(true));
        var restored1 = await adminServiceDnsOk.RestoreNetworkSettingsAsync();
        Assert.True(restored1.Succeeded);
        Assert.Contains("DNS cache flushed", restored1.Message);
        Assert.False(adminServiceDnsOk.HasManagedEntries());

        var restored2 = await adminServiceDnsOk.RestoreNetworkSettingsAsync();
        Assert.True(restored2.Succeeded);
        var finalHosts = await File.ReadAllTextAsync(_hostsPath);
        Assert.DoesNotContain("instagram.com", finalHosts);
        Assert.DoesNotContain("tiktok.com", finalHosts);
        Assert.Contains("10.20.30.40 internal.dev", finalHosts);
        Assert.Contains("192.168.1.10 printer.local", finalHosts);
        Assert.Contains("# User header", finalHosts);
        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));
    }

    [Fact]
    public async Task HostsWebsiteBlockerService_WhenHostsLockedForRead_NeverReportsCleanupSuccess()
    {
        const string initialHosts = "127.0.0.1 localhost\r\n" + HostsBlockFormatter.BeginMarker + "\r\n127.0.0.1 instagram.com\r\n" + HostsBlockFormatter.EndMarker + "\r\n";
        await File.WriteAllTextAsync(_hostsPath, initialHosts);

        var service = new HostsWebsiteBlockerService(_hostsPath, _backupPath, () => true, _ => Task.FromResult(true));

        // Lock the hosts file exclusively so reading fails with IOException.
        using (var exclusiveLock = new FileStream(_hostsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var inspection = service.InspectHosts();
            Assert.Equal(HostsInspectionState.ReadFailed, inspection.State);
            Assert.False(string.IsNullOrWhiteSpace(inspection.ErrorMessage));

            var restore = await service.RestoreNetworkSettingsAsync();
            Assert.False(restore.Succeeded);
            Assert.Contains("Cannot inspect hosts file for cleanup", restore.Message);
        }

        // Empty hosts file (0 bytes) is still distinguishable from ReadFailed -> Clean.
        await File.WriteAllTextAsync(_hostsPath, string.Empty);
        var emptyInspection = service.InspectHosts();
        Assert.Equal(HostsInspectionState.Clean, emptyInspection.State);
    }

    [Fact]
    public async Task HostsWebsiteBlockerService_TempWriteAndReplaceFailures_PreserveOriginalAndCleanTempFiles()
    {
        const string originalHosts = "127.0.0.1 localhost\r\n10.20.30.40 internal.dev\r\n";
        await File.WriteAllTextAsync(_hostsPath, originalHosts);

        var faultOps = new FaultInjectingHostsFileOperations { FailOnTempWrite = true };
        var service = new HostsWebsiteBlockerService(_hostsPath, _backupPath, () => true, _ => Task.FromResult(true), faultOps);

        var applyFail = await service.ApplyBlocklistAsync(["instagram.com"]);
        Assert.False(applyFail.Succeeded);
        Assert.Equal(originalHosts, await File.ReadAllTextAsync(_hostsPath));
        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));

        faultOps.FailOnTempWrite = false;
        faultOps.FailOnReplace = true;
        var replaceFail = await service.ApplyBlocklistAsync(["instagram.com"]);
        Assert.False(replaceFail.Succeeded);
        Assert.Equal(originalHosts, await File.ReadAllTextAsync(_hostsPath));
        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));

        // Now succeed cleanly.
        faultOps.FailOnReplace = false;
        var ok = await service.ApplyBlocklistAsync(["instagram.com"]);
        Assert.True(ok.Succeeded);
        Assert.True(File.Exists(service.RecoveryCopyPath));
        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));
    }

    [Fact]
    public async Task HostsWebsiteBlockerService_InterruptedWriteRecovery_CleansTempFilesAndRecoversMissingHosts()
    {
        const string originalHosts = "127.0.0.1 localhost\r\n10.20.30.40 internal.dev\r\n";
        await File.WriteAllTextAsync(_hostsPath, originalHosts);

        var service = new HostsWebsiteBlockerService(_hostsPath, _backupPath, () => true, _ => Task.FromResult(true));
        Assert.True((await service.ApplyBlocklistAsync(["reddit.com"])).Succeeded);
        Assert.True(File.Exists(service.RecoveryCopyPath));

        // Simulate interrupted replacement: hosts file missing and stale .tmp file left behind.
        File.Delete(_hostsPath);
        var staleTemp = Path.Combine(_tempDir, "hosts.regain.deadbeef.tmp");
        await File.WriteAllTextAsync(staleTemp, "corrupted-partial-write");

        var recoveredRestore = await service.RestoreNetworkSettingsAsync();
        Assert.True(recoveredRestore.Succeeded);
        Assert.True(File.Exists(_hostsPath));
        Assert.False(File.Exists(staleTemp));
        var recoveredContent = await File.ReadAllTextAsync(_hostsPath);
        Assert.Contains("10.20.30.40 internal.dev", recoveredContent);
        Assert.DoesNotContain("reddit.com", recoveredContent);
    }

    [Fact]
    public async Task HostsWebsiteBlockerService_PostRestoreVerificationFailures_AreReportedAndNeverClaimSuccess()
    {
        const string blockedHosts = "127.0.0.1 localhost\r\n10.20.30.40 internal.dev\r\n\r\n"
            + HostsBlockFormatter.BeginMarker + "\r\n127.0.0.1 instagram.com\r\n" + HostsBlockFormatter.EndMarker + "\r\n";

        // Case A: Marker remains after restore write -> verification fails.
        await File.WriteAllTextAsync(_hostsPath, blockedHosts);
        var markerFaultOps = new FaultInjectingHostsFileOperations { CorruptOnReplaceKeepManagedMarker = true };
        var svcA = new HostsWebsiteBlockerService(_hostsPath, _backupPath, () => true, _ => Task.FromResult(true), markerFaultOps);
        var resA = await svcA.RestoreNetworkSettingsAsync();
        Assert.False(resA.Succeeded);
        Assert.Contains("verification failed", resA.Message, StringComparison.OrdinalIgnoreCase);

        // Case B: Unrelated entry missing after restore write -> verification fails.
        await File.WriteAllTextAsync(_hostsPath, blockedHosts);
        var dropFaultOps = new FaultInjectingHostsFileOperations { CorruptOnReplaceDropUnrelatedLine = true };
        var svcB = new HostsWebsiteBlockerService(_hostsPath, _backupPath, () => true, _ => Task.FromResult(true), dropFaultOps);
        var resB = await svcB.RestoreNetworkSettingsAsync();
        Assert.False(resB.Succeeded);
        Assert.Contains("unrelated hosts entries", resB.Message, StringComparison.OrdinalIgnoreCase);

        // Case C: Post-restore verification read fails -> verification fails.
        await File.WriteAllTextAsync(_hostsPath, blockedHosts);
        var readFaultOps = new FaultInjectingHostsFileOperations { FailReadAfterCalls = 2 };
        var svcC = new HostsWebsiteBlockerService(_hostsPath, _backupPath, () => true, _ => Task.FromResult(true), readFaultOps);
        var resC = await svcC.RestoreNetworkSettingsAsync();
        Assert.False(resC.Succeeded);
        Assert.Contains("post-restoration verification failed", resC.Message, StringComparison.OrdinalIgnoreCase);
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
