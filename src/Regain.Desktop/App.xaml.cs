using System.Windows;
using Regain.Data;
using Regain.Desktop.Services;
using Regain.Desktop.ViewModels;

namespace Regain.Desktop;

public partial class App : System.Windows.Application
{
    private MainViewModel? _mainViewModel;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var database = new SqliteDatabase();
        var trayService = new WindowsTrayNotificationService();
        var watcher = new Win32ForegroundWindowWatcher();
        _mainViewModel = new MainViewModel(
            database,
            new SqliteActivityRepository(database),
            new SqliteSessionRepository(database),
            new SqliteScheduleRepository(database),
            new SqliteSettingsRepository(database),
            new SqliteSnapshotRepository(database),
            new SqliteBlockedAppRepository(database),
            new SqliteBlockedWebsiteRepository(database),
            new Win32ForegroundAppDetector(),
            new Win32ProcessPresenceChecker(),
            new HostsWebsiteBlockerService(),
            trayService,
            watcher,
            new WpfConfirmationService());

        var window = new MainWindow(_mainViewModel, trayService);
        trayService.AttachWindow(window);
        MainWindow = window;
        window.Show();

        try
        {
            await _mainViewModel.InitializeAsync();
            watcher.Start();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                $"Failed to initialize Regain local database:\n{ex.Message}",
                "Regain Startup Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_mainViewModel is not null)
        {
            _mainViewModel.FlushSnapshotSync();
            _mainViewModel.Dispose();
        }
        base.OnExit(e);
    }
}
