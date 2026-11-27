using System.Drawing;
using System.Media;
using System.Windows;
using Regain.Core.Interfaces;
using Forms = System.Windows.Forms;

namespace Regain.Desktop.Services;

public sealed class WindowsTrayNotificationService : INotificationService, IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Icon _trayIcon;
    private Window? _window;

    public WindowsTrayNotificationService()
    {
        _trayIcon = CreateAppIcon();
        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _trayIcon,
            Text = "Regain — Focus & Screen Time",
            Visible = true
        };

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open Regain", null, (_, _) => RestoreWindow());
        menu.Items.Add("Exit", null, (_, _) => System.Windows.Application.Current?.Shutdown());
        _notifyIcon.ContextMenuStrip = menu;
        _notifyIcon.DoubleClick += (_, _) => RestoreWindow();
    }

    public void AttachWindow(Window window)
    {
        _window = window;
    }

    public void HideToTray()
    {
        if (_window is null) return;
        _window.Hide();
        _notifyIcon.ShowBalloonTip(2500, "Regain is running in the background", "Your focus timer continues running accurately.", Forms.ToolTipIcon.Info);
    }

    public void RestoreWindow()
    {
        if (_window is null) return;
        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
        {
            _window.Show();
            if (_window.WindowState == WindowState.Minimized)
            {
                _window.WindowState = WindowState.Normal;
            }
            _window.Activate();
        });
    }

    public void UpdateTooltip(string text)
    {
        // NotifyIcon.Text max length is 63 chars on Windows.
        _notifyIcon.Text = text.Length <= 63 ? text : text[..63];
    }

    public void NotifyFocusCompleted(string activityName, int focusedMinutes, bool playSound)
    {
        if (playSound)
        {
            PlayCompletionChime();
        }

        _notifyIcon.ShowBalloonTip(
            4000,
            "Focus Session Complete!",
            $"Great work on {activityName} ({focusedMinutes} min logged).",
            Forms.ToolTipIcon.Info);
    }

    public void NotifyBreakCompleted(string activityName, bool autoResumedFocus, bool playSound)
    {
        if (playSound)
        {
            PlayGentleAlert();
        }

        var body = autoResumedFocus
            ? $"Break finished — {activityName} focus timer has resumed."
            : $"Break finished — {activityName} session complete!";
        _notifyIcon.ShowBalloonTip(4000, "Break Complete", body, Forms.ToolTipIcon.Info);
    }

    private static void PlayCompletionChime()
    {
        try
        {
            SystemSounds.Exclamation.Play();
        }
        catch
        {
            // Ignore audio device errors on headless/muted systems.
        }
    }

    private static void PlayGentleAlert()
    {
        try
        {
            SystemSounds.Asterisk.Play();
        }
        catch
        {
            // Ignore audio device errors.
        }
    }

    private static Icon CreateAppIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(Color.FromArgb(14, 18, 42));
        using var ringPen = new Pen(Color.FromArgb(132, 112, 255), 3.5f);
        g.DrawEllipse(ringPen, 4, 4, 24, 24);
        using var coreBrush = new SolidBrush(Color.FromArgb(56, 189, 248));
        g.FillEllipse(coreBrush, 12, 12, 8, 8);
        return Icon.FromHandle(bmp.GetHicon());
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _trayIcon.Dispose();
    }
}
