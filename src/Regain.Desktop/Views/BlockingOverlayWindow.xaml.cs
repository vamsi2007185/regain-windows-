using System.Windows;

namespace Regain.Desktop.Views;

public partial class BlockingOverlayWindow : Window
{
    public bool EmergencyExitRequested { get; private set; }

    public BlockingOverlayWindow(string blockedTarget, string reason, string remainingFocus)
    {
        InitializeComponent();
        BlockedTargetText.Text = $"{blockedTarget} is blocked";
        ReasonText.Text = reason;
        UpdateRemainingTime(remainingFocus);
    }

    public string CurrentRemainingDisplay => RemainingTimeText.Text;

    public void UpdateRemainingTime(string remainingFocus)
    {
        RemainingTimeText.Text = $"Remaining focus: {remainingFocus}";
    }

    private void OnReturnToFocusClick(object sender, RoutedEventArgs e)
    {
        EmergencyExitRequested = false;
        Close();
    }

    private void OnEmergencyExitClick(object sender, RoutedEventArgs e)
    {
        EmergencyExitRequested = true;
        Close();
    }
}
