using System.Windows;
using Regain.Core.Interfaces;

namespace Regain.Desktop.Services;

public sealed class WpfConfirmationService : IConfirmationService
{
    public bool ConfirmEarlySessionEnd(string activityName, TimeSpan focusedSoFar)
    {
        if (focusedSoFar < TimeSpan.FromSeconds(10))
        {
            return true;
        }

        var result = System.Windows.MessageBox.Show(
            $"End your '{activityName}' session early and save {(int)focusedSoFar.TotalMinutes}m {focusedSoFar.Seconds:D2}s to history?",
            "Finish Focus Session Early?",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            MessageBoxResult.No);

        return result == MessageBoxResult.Yes;
    }
}
