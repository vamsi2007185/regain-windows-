using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Regain.Core.Blocking;

namespace Regain.Desktop.Services;

public sealed class Win32ForegroundAppDetector : IForegroundAppDetector
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    public ForegroundAppInfo? GetCurrentForegroundApp()
    {
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return null;

            _ = GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0) return null;

            var sb = new StringBuilder(256);
            _ = GetWindowText(hwnd, sb, sb.Capacity);
            var title = sb.ToString();

            using var proc = Process.GetProcessById((int)pid);
            var processName = SystemProcessSafetyGuard.NormalizeProcessName(proc.ProcessName);
            string? exePath = null;
            try
            {
                exePath = proc.MainModule?.FileName;
            }
            catch
            {
                // Elevated/protected processes may deny MainModule access; ProcessName still succeeds.
            }

            return new ForegroundAppInfo(
                (int)pid,
                processName,
                string.IsNullOrWhiteSpace(title) ? processName : title,
                exePath,
                SystemProcessSafetyGuard.IsSystemCritical(processName));
        }
        catch
        {
            return null;
        }
    }
}

public sealed class Win32ProcessPresenceChecker : IProcessPresenceChecker
{
    public bool IsProcessRunning(string processName)
    {
        var normalized = SystemProcessSafetyGuard.NormalizeProcessName(processName);
        if (string.IsNullOrWhiteSpace(normalized)) return false;

        Process[] processes = [];
        try
        {
            processes = Process.GetProcessesByName(normalized);
            return processes.Length > 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            foreach (var p in processes)
            {
                p.Dispose();
            }
        }
    }
}

public sealed class Win32ForegroundWindowWatcher : IDisposable
{
    private const uint EventSystemForeground = 0x0003;
    private const uint WinEventOutOfContext = 0x0000;

    private delegate void WinEventDelegate(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(
        uint eventMin,
        uint eventMax,
        IntPtr hmodWinEventProc,
        WinEventDelegate lpfnWinEventProc,
        uint idProcess,
        uint idThread,
        uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    private readonly WinEventDelegate _callback;
    private IntPtr _hookHandle;
    private bool _disposed;

    public event EventHandler? ForegroundChanged;

    public Win32ForegroundWindowWatcher()
    {
        _callback = OnWinEvent;
    }

    public void Start()
    {
        if (_disposed || _hookHandle != IntPtr.Zero) return;
        _hookHandle = SetWinEventHook(
            EventSystemForeground,
            EventSystemForeground,
            IntPtr.Zero,
            _callback,
            0,
            0,
            WinEventOutOfContext);
    }

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        ForegroundChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_hookHandle != IntPtr.Zero)
        {
            UnhookWinEvent(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }
    }
}
