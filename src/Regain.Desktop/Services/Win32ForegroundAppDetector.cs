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
