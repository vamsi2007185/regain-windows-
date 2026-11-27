using System.Windows;
using Regain.Desktop.Services;
using Regain.Desktop.ViewModels;

namespace Regain.Desktop;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly WindowsTrayNotificationService _trayService;

    public MainWindow(MainViewModel viewModel, WindowsTrayNotificationService trayService)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _trayService = trayService;
        DataContext = _viewModel;

        StateChanged += OnWindowStateChanged;
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized && _viewModel.ShouldMinimizeToTray)
        {
            _trayService.HideToTray();
        }
    }
}
