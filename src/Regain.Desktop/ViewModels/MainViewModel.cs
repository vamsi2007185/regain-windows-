using System.Collections.ObjectModel;
using System.Globalization;
using System.Timers;
using Regain.Core.Blocking;
using Regain.Core.Interfaces;
using Regain.Core.Models;
using Regain.Core.Services;
using Regain.Core.Timer;
using Regain.Data;
using Regain.Desktop.Services;
using Regain.Desktop.Views;
using MediaColor = System.Windows.Media.Color;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;
using WpfBrush = System.Windows.Media.Brush;

namespace Regain.Desktop.ViewModels;

public enum NavigationTab
{
    Focus = 0,
    Blocker = 1,
    Schedules = 2,
    History = 3,
    Settings = 4
}

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly SqliteDatabase _database;
    private readonly IActivityRepository _activityRepo;
    private readonly ISessionRepository _sessionRepo;
    private readonly IScheduleRepository _scheduleRepo;
    private readonly ISettingsRepository _settingsRepo;
    private readonly ISnapshotRepository _snapshotRepo;
    private readonly IBlockedAppRepository _blockedAppRepo;
    private readonly IBlockedWebsiteRepository _blockedWebsiteRepo;
    private readonly IForegroundAppDetector _foregroundDetector;
    private readonly IProcessPresenceChecker _processChecker;
    private readonly IWebsiteBlockerDriver _websiteDriver;
    private readonly WindowsTrayNotificationService _notificationService;
    private readonly Win32ForegroundWindowWatcher _foregroundWatcher;
    private readonly IConfirmationService _confirmationService;
    private readonly FocusTimerEngine _engine;
    private readonly AppBlockingCoordinator _appBlocker;
    private readonly WebsiteBlockingCoordinator _websiteCoordinator;
    private readonly System.Timers.Timer _backgroundTimer;
    private readonly SynchronizationContext? _uiContext;

    private BlockingOverlayWindow? _activeOverlay;
    private TimerPhase _lastUiPhase = TimerPhase.Idle;
    private bool _lastUiStrictLocked;
    private DateTime _lastSnapshotPersistUtc = DateTime.MinValue;
    private DateTime _lastScheduleRefreshUtc = DateTime.MinValue;
    private DateTime _lastAllowOnceCheckUtc = DateTime.MinValue;
    private DateTime _lastForegroundTabPollUtc = DateTime.MinValue;
    private bool _disposed;

    private NavigationTab _activeTab = NavigationTab.Focus;
    private FocusActivity? _selectedActivity;
    private TimerMode _selectedMode = TimerMode.Countdown;
    private int _focusDurationMinutes = 25;
    private int _breakDurationMinutes = 5;
    private bool _isStrictLockChecked;
    private string _formattedTime = "25:00";
    private double _progressFraction;
    private string _phaseLabel = "COUNTDOWN • READY";
    private string _sessionSubStatus = "Select an activity and press Start Focus";
    private string _statusBanner = string.Empty;
    private string _mascotTitle = "Rega • Ready for Orbit";
    private string _mascotMessage = "Choose your activity, set a duration, and start your first focus block.";
    private MascotMood _mascotMood = MascotMood.Calm;
    private int _todayFocusedSeconds;
    private int _currentStreakDays;
    private int _dailyGoalMinutes = 120;
    private string _activeRoomName = "Midnight Scholars Hall";
    private string _activeScheduleSummary = "No active schedule right now";
    private bool _isScheduleActiveNow;
    private string _newActivityName = string.Empty;

    // Schedule editor fields
    private string _newScheduleTitle = string.Empty;
    private string _newScheduleStartText = "09:00";
    private string _newScheduleEndText = "11:00";
    private bool _newScheduleAutoStrictLock;
    private FocusActivity? _newScheduleActivity;

    // App & Website Blocker fields
    private ForegroundAppInfo? _lastDetectedForeground;
    private string _detectedForegroundDisplay = "Scanning foreground window...";
    private string _newBlockedAppProcess = string.Empty;
    private string _newBlockedAppDisplayName = string.Empty;
    private bool _newBlockedAppFocus = true;
    private bool _newBlockedAppSchedule;
    private string _newBlockedDomain = string.Empty;
    private WebsiteCategory _newBlockedWebsiteCategory = WebsiteCategory.SocialMedia;
    private bool _newBlockedWebsiteFocus = true;
    private bool _newBlockedWebsiteSchedule;
    private bool _websiteBlockingConsentGranted;
    private string _hostsPreviewText = "# No active domains currently selected for blocking.";
    private string _activeBlockingSummary = "Shield standing by (0 apps, 0 sites active under current rules)";

    // Settings fields
    private int _settingsDefaultFocusMinutes = 25;
    private int _settingsDefaultBreakMinutes = 5;
    private TimerMode _settingsDefaultMode = TimerMode.Countdown;
    private bool _settingsStrictLockByDefault;
    private bool _settingsPlaySound = true;
    private bool _settingsMinimizeToTray;
    private int _settingsDailyGoalMinutes = 120;

    public MainViewModel(
        SqliteDatabase database,
        IActivityRepository activityRepo,
        ISessionRepository sessionRepo,
        IScheduleRepository scheduleRepo,
        ISettingsRepository settingsRepo,
        ISnapshotRepository snapshotRepo,
        IBlockedAppRepository blockedAppRepo,
        IBlockedWebsiteRepository blockedWebsiteRepo,
        IForegroundAppDetector foregroundDetector,
        IProcessPresenceChecker processChecker,
        IWebsiteBlockerDriver websiteDriver,
        WindowsTrayNotificationService notificationService,
        Win32ForegroundWindowWatcher foregroundWatcher,
        IConfirmationService confirmationService)
    {
        _database = database;
        _activityRepo = activityRepo;
        _sessionRepo = sessionRepo;
        _scheduleRepo = scheduleRepo;
        _settingsRepo = settingsRepo;
        _snapshotRepo = snapshotRepo;
        _blockedAppRepo = blockedAppRepo;
        _blockedWebsiteRepo = blockedWebsiteRepo;
        _foregroundDetector = foregroundDetector;
        _processChecker = processChecker;
        _websiteDriver = websiteDriver;
        _notificationService = notificationService;
        _foregroundWatcher = foregroundWatcher;
        _confirmationService = confirmationService;
        _uiContext = SynchronizationContext.Current;

        _engine = new FocusTimerEngine();
        _engine.SessionCompleted += OnEngineSessionCompleted;
        _engine.BreakCompleted += OnEngineBreakCompleted;
        _engine.FocusPhaseCompletedForBreak += OnEngineFocusPhaseCompletedForBreak;

        _appBlocker = new AppBlockingCoordinator();
        _websiteCoordinator = new WebsiteBlockingCoordinator(websiteDriver);
        _foregroundWatcher.ForegroundChanged += OnForegroundWindowChanged;

        NavigateCommand = new RelayCommand<string>(tab =>
        {
            if (Enum.TryParse<NavigationTab>(tab, true, out var parsed))
            {
                ActiveTab = parsed;
            }
        });

        SelectPresetMinutesCommand = new RelayCommand<string>(val =>
        {
            if (int.TryParse(val, out var mins) && CanEditSetup)
            {
                FocusDurationMinutes = Math.Clamp(mins, 1, 240);
            }
        });

        StartFocusCommand = new RelayCommand(StartFocus, () => CanStart);
        PauseCommand = new RelayCommand(PauseTimer, () => CanPause);
        ResumeCommand = new RelayCommand(ResumeTimer, () => CanResume);
        TakeBreakCommand = new RelayCommand(TakeBreak, () => CanTakeBreak);
        EndBreakCommand = new RelayCommand(EndBreak, () => CanEndBreak);
        EndSessionEarlyCommand = new RelayCommand(EndSessionEarly, () => CanStopEarly);
        ResetCommand = new RelayCommand(ResetTimer, () => CanReset);
        LockNowCommand = new RelayCommand(LockActiveSession, () => IsSessionActive && !IsStrictLocked && SelectedMode != TimerMode.Stopwatch);

        AddActivityCommand = new AsyncRelayCommand(AddCustomActivityAsync, () => !string.IsNullOrWhiteSpace(NewActivityName), HandleAsyncError);
        AddScheduleCommand = new AsyncRelayCommand(AddScheduleAsync, () => !string.IsNullOrWhiteSpace(NewScheduleTitle), HandleAsyncError);
        ToggleScheduleCommand = new AsyncRelayCommand<StudySchedule>(ToggleScheduleAsync, HandleAsyncError);
        DeleteScheduleCommand = new AsyncRelayCommand<StudySchedule>(DeleteScheduleAsync, HandleAsyncError);
        ApplyScheduleCommand = new RelayCommand<StudySchedule>(ApplySchedule, _ => CanEditSetup);
        SaveSettingsCommand = new AsyncRelayCommand(SaveSettingsAsync, null, HandleAsyncError);

        RefreshForegroundAppCommand = new RelayCommand(PollForegroundApp);
        AddDetectedForegroundAppCommand = new AsyncRelayCommand(AddDetectedForegroundAppAsync, () => CanAddDetectedForegroundApp, HandleAsyncError);
        AddBlockedAppCommand = new AsyncRelayCommand(AddBlockedAppAsync, () => !string.IsNullOrWhiteSpace(NewBlockedAppProcess), HandleAsyncError);
        ToggleBlockedAppCommand = new AsyncRelayCommand<BlockedAppRule>(ToggleBlockedAppAsync, HandleAsyncError);
        DeleteBlockedAppCommand = new AsyncRelayCommand<BlockedAppRule>(DeleteBlockedAppAsync, HandleAsyncError);

        AddBlockedWebsiteCommand = new AsyncRelayCommand(AddBlockedWebsiteAsync, () => !string.IsNullOrWhiteSpace(NewBlockedDomain), HandleAsyncError);
        ToggleBlockedWebsiteCommand = new AsyncRelayCommand<BlockedWebsiteRule>(ToggleBlockedWebsiteAsync, HandleAsyncError);
        DeleteBlockedWebsiteCommand = new AsyncRelayCommand<BlockedWebsiteRule>(DeleteBlockedWebsiteAsync, HandleAsyncError);
        ApplyWebsiteBlocklistCommand = new AsyncRelayCommand(ApplyWebsiteBlocklistAsync, null, HandleAsyncError);
        RestoreWebsiteNetworkCommand = new AsyncRelayCommand(RestoreWebsiteNetworkAsync, null, HandleAsyncError);
        RestartElevatedCommand = new RelayCommand(RestartAsAdministrator, () => !IsRunningAsAdministrator);
        PreviewBlockingOverlayCommand = new RelayCommand(ShowBlockingOverlayPreview);

        _backgroundTimer = new System.Timers.Timer(250) { AutoReset = true };
        _backgroundTimer.Elapsed += OnBackgroundTick;
    }

    public ObservableCollection<FocusActivity> Activities { get; } = [];
    public ObservableCollection<StudySchedule> Schedules { get; } = [];
    public ObservableCollection<FocusSessionRecord> RecentSessions { get; } = [];
    public ObservableCollection<BlockedAppRule> BlockedApps { get; } = [];
    public ObservableCollection<BlockedWebsiteRule> BlockedWebsites { get; } = [];

    public IReadOnlyList<string> CommunityRooms { get; } =
    [
        "Midnight Scholars Hall",
        "JEE / Exam Sprint Room",
        "Deep Code Orbit",
        "Solo Quiet Library"
    ];

    public IReadOnlyList<TimerMode> TimerModes { get; } = [TimerMode.Countdown, TimerMode.Pomodoro, TimerMode.Stopwatch];
    public IReadOnlyList<WebsiteCategory> WebsiteCategories { get; } = Enum.GetValues<WebsiteCategory>();

    public RelayCommand<string> NavigateCommand { get; }
    public RelayCommand<string> SelectPresetMinutesCommand { get; }
    public RelayCommand StartFocusCommand { get; }
    public RelayCommand PauseCommand { get; }
    public RelayCommand ResumeCommand { get; }
    public RelayCommand TakeBreakCommand { get; }
    public RelayCommand EndBreakCommand { get; }
    public RelayCommand EndSessionEarlyCommand { get; }
    public RelayCommand ResetCommand { get; }
    public RelayCommand LockNowCommand { get; }
    public AsyncRelayCommand AddActivityCommand { get; }
    public AsyncRelayCommand AddScheduleCommand { get; }
    public AsyncRelayCommand<StudySchedule> ToggleScheduleCommand { get; }
    public AsyncRelayCommand<StudySchedule> DeleteScheduleCommand { get; }
    public RelayCommand<StudySchedule> ApplyScheduleCommand { get; }
    public AsyncRelayCommand SaveSettingsCommand { get; }
    public RelayCommand RefreshForegroundAppCommand { get; }
    public AsyncRelayCommand AddDetectedForegroundAppCommand { get; }
    public AsyncRelayCommand AddBlockedAppCommand { get; }
    public AsyncRelayCommand<BlockedAppRule> ToggleBlockedAppCommand { get; }
    public AsyncRelayCommand<BlockedAppRule> DeleteBlockedAppCommand { get; }
    public AsyncRelayCommand AddBlockedWebsiteCommand { get; }
    public AsyncRelayCommand<BlockedWebsiteRule> ToggleBlockedWebsiteCommand { get; }
    public AsyncRelayCommand<BlockedWebsiteRule> DeleteBlockedWebsiteCommand { get; }
    public AsyncRelayCommand ApplyWebsiteBlocklistCommand { get; }
    public AsyncRelayCommand RestoreWebsiteNetworkCommand { get; }
    public RelayCommand RestartElevatedCommand { get; }
    public RelayCommand PreviewBlockingOverlayCommand { get; }

    public NavigationTab ActiveTab
    {
        get => _activeTab;
        set
        {
            if (SetProperty(ref _activeTab, value) && value == NavigationTab.Blocker)
            {
                PollForegroundApp();
                RefreshBlockingPolicyPreview();
            }
        }
    }

    public FocusActivity? SelectedActivity
    {
        get => _selectedActivity;
        set => SetProperty(ref _selectedActivity, value);
    }

    public TimerMode SelectedMode
    {
        get => _selectedMode;
        set
        {
            if (CanEditSetup && SetProperty(ref _selectedMode, value))
            {
                OnPropertyChanged(nameof(IsDurationEditable));
                OnPropertyChanged(nameof(CanToggleStrictLockCheckbox));
                if (value == TimerMode.Stopwatch && _isStrictLockChecked)
                {
                    _isStrictLockChecked = false;
                    OnPropertyChanged(nameof(IsStrictLockChecked));
                }
                RefreshDisplayState();
            }
        }
    }

    public int FocusDurationMinutes
    {
        get => _focusDurationMinutes;
        set
        {
            var clamped = Math.Clamp(value, 1, 240);
            if (SetProperty(ref _focusDurationMinutes, clamped))
            {
                RefreshDisplayState();
            }
        }
    }

    public int BreakDurationMinutes
    {
        get => _breakDurationMinutes;
        set => SetProperty(ref _breakDurationMinutes, Math.Clamp(value, 1, 60));
    }

    public bool IsStrictLockChecked
    {
        get => _isStrictLockChecked;
        set
        {
            if (IsSessionActive && _engine.IsStrictLocked && !value)
            {
                StatusBanner = "Strict Lock cannot be disabled until the active session completes.";
                return;
            }

            if (SetProperty(ref _isStrictLockChecked, value))
            {
                if (value && IsSessionActive && !_engine.IsStrictLocked)
                {
                    _engine.EnableStrictLock();
                    _ = SaveSnapshotSafeAsync();
                    _ = ReconcileBlockingPolicyAsync();
                    StatusBanner = "Strict Lock enabled on active session.";
                }
                RefreshDisplayState();
            }
        }
    }

    public string FormattedTime
    {
        get => _formattedTime;
        private set => SetProperty(ref _formattedTime, value);
    }

    public double ProgressFraction
    {
        get => _progressFraction;
        private set => SetProperty(ref _progressFraction, value);
    }

    public string PhaseLabel
    {
        get => _phaseLabel;
        private set => SetProperty(ref _phaseLabel, value);
    }

    public string SessionSubStatus
    {
        get => _sessionSubStatus;
        private set => SetProperty(ref _sessionSubStatus, value);
    }

    public string StatusBanner
    {
        get => _statusBanner;
        private set
        {
            if (SetProperty(ref _statusBanner, value))
            {
                OnPropertyChanged(nameof(HasStatusBanner));
            }
        }
    }

    public bool HasStatusBanner => !string.IsNullOrWhiteSpace(StatusBanner);

    public string MascotTitle
    {
        get => _mascotTitle;
        private set => SetProperty(ref _mascotTitle, value);
    }

    public string MascotMessage
    {
        get => _mascotMessage;
        private set => SetProperty(ref _mascotMessage, value);
    }

    public MascotMood MascotMood
    {
        get => _mascotMood;
        private set
        {
            if (SetProperty(ref _mascotMood, value))
            {
                OnPropertyChanged(nameof(IsMascotResting));
                OnPropertyChanged(nameof(IsMascotFocusedOrLocked));
            }
        }
    }

    public bool IsMascotResting => MascotMood == MascotMood.Resting;
    public bool IsMascotFocusedOrLocked => MascotMood is MascotMood.Focused or MascotMood.Locked or MascotMood.Proud;

    public string ActiveRoomName
    {
        get => _activeRoomName;
        set
        {
            if (SetProperty(ref _activeRoomName, value))
            {
                _ = PersistRoomSelectionAsync(value);
            }
        }
    }

    public string ActiveScheduleSummary
    {
        get => _activeScheduleSummary;
        private set => SetProperty(ref _activeScheduleSummary, value);
    }

    public bool IsScheduleActiveNow
    {
        get => _isScheduleActiveNow;
        private set => SetProperty(ref _isScheduleActiveNow, value);
    }

    public string NewActivityName
    {
        get => _newActivityName;
        set
        {
            if (SetProperty(ref _newActivityName, value))
            {
                AddActivityCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string NewScheduleTitle
    {
        get => _newScheduleTitle;
        set
        {
            if (SetProperty(ref _newScheduleTitle, value))
            {
                AddScheduleCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string NewScheduleStartText
    {
        get => _newScheduleStartText;
        set => SetProperty(ref _newScheduleStartText, value);
    }

    public string NewScheduleEndText
    {
        get => _newScheduleEndText;
        set => SetProperty(ref _newScheduleEndText, value);
    }

    public bool NewScheduleAutoStrictLock
    {
        get => _newScheduleAutoStrictLock;
        set => SetProperty(ref _newScheduleAutoStrictLock, value);
    }

    public FocusActivity? NewScheduleActivity
    {
        get => _newScheduleActivity;
        set => SetProperty(ref _newScheduleActivity, value);
    }

    // Blocker properties
    public string DetectedForegroundDisplay
    {
        get => _detectedForegroundDisplay;
        private set => SetProperty(ref _detectedForegroundDisplay, value);
    }

    public bool CanAddDetectedForegroundApp =>
        _lastDetectedForeground is not null && !_lastDetectedForeground.IsSystemCritical;

    public string NewBlockedAppProcess
    {
        get => _newBlockedAppProcess;
        set
        {
            if (SetProperty(ref _newBlockedAppProcess, value))
            {
                AddBlockedAppCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string NewBlockedAppDisplayName
    {
        get => _newBlockedAppDisplayName;
        set => SetProperty(ref _newBlockedAppDisplayName, value);
    }

    public bool NewBlockedAppFocus
    {
        get => _newBlockedAppFocus;
        set => SetProperty(ref _newBlockedAppFocus, value);
    }

    public bool NewBlockedAppSchedule
    {
        get => _newBlockedAppSchedule;
        set => SetProperty(ref _newBlockedAppSchedule, value);
    }

    public string NewBlockedDomain
    {
        get => _newBlockedDomain;
        set
        {
            if (SetProperty(ref _newBlockedDomain, value))
            {
                AddBlockedWebsiteCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public WebsiteCategory NewBlockedWebsiteCategory
    {
        get => _newBlockedWebsiteCategory;
        set => SetProperty(ref _newBlockedWebsiteCategory, value);
    }

    public bool NewBlockedWebsiteFocus
    {
        get => _newBlockedWebsiteFocus;
        set => SetProperty(ref _newBlockedWebsiteFocus, value);
    }

    public bool NewBlockedWebsiteSchedule
    {
        get => _newBlockedWebsiteSchedule;
        set => SetProperty(ref _newBlockedWebsiteSchedule, value);
    }

    public bool WebsiteBlockingConsentGranted
    {
        get => _websiteBlockingConsentGranted;
        set
        {
            if (SetProperty(ref _websiteBlockingConsentGranted, value))
            {
                _ = OnWebsiteConsentChangedAsync(value);
            }
        }
    }

    public bool IsRunningAsAdministrator => _websiteDriver.IsAdministrator();
    public string AdminStatusBadge => IsRunningAsAdministrator ? "Elevated (Administrator)" : "Standard User (UAC required for hosts edit)";

    public string HostsPreviewText
    {
        get => _hostsPreviewText;
        private set => SetProperty(ref _hostsPreviewText, value);
    }

    public string ActiveBlockingSummary
    {
        get => _activeBlockingSummary;
        private set => SetProperty(ref _activeBlockingSummary, value);
    }

    public int SettingsDefaultFocusMinutes
    {
        get => _settingsDefaultFocusMinutes;
        set => SetProperty(ref _settingsDefaultFocusMinutes, Math.Clamp(value, 1, 240));
    }

    public int SettingsDefaultBreakMinutes
    {
        get => _settingsDefaultBreakMinutes;
        set => SetProperty(ref _settingsDefaultBreakMinutes, Math.Clamp(value, 1, 60));
    }

    public TimerMode SettingsDefaultMode
    {
        get => _settingsDefaultMode;
        set => SetProperty(ref _settingsDefaultMode, value);
    }

    public bool SettingsStrictLockByDefault
    {
        get => _settingsStrictLockByDefault;
        set => SetProperty(ref _settingsStrictLockByDefault, value);
    }

    public bool SettingsPlaySound
    {
        get => _settingsPlaySound;
        set => SetProperty(ref _settingsPlaySound, value);
    }

    public bool SettingsMinimizeToTray
    {
        get => _settingsMinimizeToTray;
        set => SetProperty(ref _settingsMinimizeToTray, value);
    }

    public int SettingsDailyGoalMinutes
    {
        get => _settingsDailyGoalMinutes;
        set => SetProperty(ref _settingsDailyGoalMinutes, Math.Clamp(value, 10, 720));
    }

    public bool ShouldMinimizeToTray => SettingsMinimizeToTray;

    public int TodayFocusedSeconds
    {
        get => _todayFocusedSeconds;
        private set
        {
            if (SetProperty(ref _todayFocusedSeconds, value))
            {
                OnPropertyChanged(nameof(TodayFocusedDisplay));
                OnPropertyChanged(nameof(DailyGoalProgressFraction));
                OnPropertyChanged(nameof(DailyGoalSummary));
            }
        }
    }

    public int CurrentStreakDays
    {
        get => _currentStreakDays;
        private set
        {
            if (SetProperty(ref _currentStreakDays, value))
            {
                OnPropertyChanged(nameof(StreakDisplay));
            }
        }
    }

    public string TodayFocusedDisplay
    {
        get
        {
            var ts = TimeSpan.FromSeconds(TodayFocusedSeconds);
            return ts.TotalHours >= 1
                ? $"{(int)ts.TotalHours}h {ts.Minutes:D2}m"
                : $"{ts.Minutes}m";
        }
    }

    public double DailyGoalProgressFraction => _dailyGoalMinutes <= 0
        ? 0
        : Math.Clamp((TodayFocusedSeconds / 60.0) / _dailyGoalMinutes, 0.0, 1.0);

    public string DailyGoalSummary => $"{TodayFocusedSeconds / 60} / {_dailyGoalMinutes} min daily goal";
    public string StreakDisplay => CurrentStreakDays == 1 ? "1 day streak" : $"{CurrentStreakDays} day streak";

    public bool IsSessionActive => _engine.IsSessionActive;
    public bool IsStrictLocked => _engine.IsStrictLocked;
    public bool CanEditSetup => !_engine.IsSessionActive;
    public bool IsDurationEditable => CanEditSetup && SelectedMode != TimerMode.Stopwatch;
    public bool CanToggleStrictLockCheckbox => !IsStrictLocked && SelectedMode != TimerMode.Stopwatch;
    public bool CanStart => _engine.Phase is TimerPhase.Idle or TimerPhase.Completed;
    public bool CanPause => !_engine.IsStrictLocked && _engine.Phase is TimerPhase.Focusing or TimerPhase.OnBreak;
    public bool CanResume => _engine.Phase is TimerPhase.PausedFocus or TimerPhase.PausedBreak;
    public bool CanTakeBreak => !_engine.IsStrictLocked && _engine.Phase is TimerPhase.Focusing or TimerPhase.PausedFocus;
    public bool CanEndBreak => _engine.Phase is TimerPhase.OnBreak or TimerPhase.PausedBreak;
    public bool CanStopEarly => _engine.IsSessionActive && !_engine.IsStrictLocked;
    public bool CanReset => (!_engine.IsSessionActive || !_engine.IsStrictLocked) && _engine.Phase != TimerPhase.Idle;

    private static readonly WpfBrush BreakRingBrush = CreateFrozenBrush("#10B981");
    private static readonly WpfBrush LockedRingBrush = CreateFrozenBrush("#F59E0B");
    private static readonly WpfBrush PausedRingBrush = CreateFrozenBrush("#94A3B8");
    private static readonly WpfBrush CompletedRingBrush = CreateFrozenBrush("#38BDF8");
    private static readonly WpfBrush FocusRingBrush = CreateFrozenBrush("#7C6BFF");

    private static WpfBrush CreateFrozenBrush(string hex)
    {
        var b = new SolidColorBrush((MediaColor)System.Windows.Media.ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    public WpfBrush RingAccentBrush => _engine.Phase switch
    {
        TimerPhase.OnBreak or TimerPhase.PausedBreak => BreakRingBrush,
        TimerPhase.Focusing when _engine.IsStrictLocked => LockedRingBrush,
        TimerPhase.PausedFocus => PausedRingBrush,
        TimerPhase.Completed => CompletedRingBrush,
        _ => FocusRingBrush
    };

    public async Task InitializeAsync()
    {
        await _database.InitializeAsync();
        await ReloadDataAsync();

        var settings = await _settingsRepo.GetAsync();
        ApplySettingsToProperties(settings);

        var snapshot = await _snapshotRepo.GetAsync();
        if (snapshot is not null)
        {
            var activity = Activities.FirstOrDefault(a => a.Id == snapshot.ActivityId)
                ?? Activities.FirstOrDefault(a => a.Name == snapshot.ActivityName)
                ?? new FocusActivity { Id = snapshot.ActivityId ?? 0, Name = snapshot.ActivityName };

            SelectedActivity = activity;
            _selectedMode = snapshot.Mode;
            OnPropertyChanged(nameof(SelectedMode));
            _focusDurationMinutes = Math.Max(1, snapshot.PlannedFocusSeconds / 60);
            OnPropertyChanged(nameof(FocusDurationMinutes));
            _isStrictLockChecked = snapshot.IsStrictLocked;
            OnPropertyChanged(nameof(IsStrictLockChecked));

            _engine.RestoreSnapshot(snapshot, activity);
            if (_engine.IsSessionActive)
            {
                StatusBanner = "Restored your active focus session from local checkpoint.";
            }
        }

        RefreshScheduleSummary();
        PollForegroundApp();
        RefreshDisplayState();
        await ReconcileBlockingPolicyAsync();
        EvaluateForegroundAppBlocking();
        _backgroundTimer.Start();
    }

    private void StartFocus()
    {
        if (SelectedActivity is null)
        {
            StatusBanner = "Please select or create an activity first.";
            return;
        }

        StatusBanner = string.Empty;
        var focusDur = TimeSpan.FromMinutes(FocusDurationMinutes);
        var breakDur = TimeSpan.FromMinutes(BreakDurationMinutes);

        _appBlocker.ClearAllAllowOncePasses();
        _engine.StartFocus(focusDur, SelectedMode, SelectedActivity, IsStrictLockChecked, breakDur);
        _ = SaveSnapshotSafeAsync();
        _ = ReconcileBlockingPolicyAsync();
        RefreshDisplayState();
        EvaluateForegroundAppBlocking();
    }

    private void PauseTimer()
    {
        if (_engine.IsStrictLocked)
        {
            StatusBanner = "Strict Lock is active — pausing is disabled until completion.";
            return;
        }

        if (_engine.Pause())
        {
            StatusBanner = "Session paused. Your remaining time is preserved.";
            _ = SaveSnapshotSafeAsync();
            _ = ReconcileBlockingPolicyAsync();
            RefreshDisplayState();
        }
    }

    private void ResumeTimer()
    {
        if (_engine.Resume())
        {
            StatusBanner = string.Empty;
            _ = SaveSnapshotSafeAsync();
            _ = ReconcileBlockingPolicyAsync();
            RefreshDisplayState();
            EvaluateForegroundAppBlocking();
        }
    }

    private void TakeBreak()
    {
        if (_engine.IsStrictLocked)
        {
            StatusBanner = "Strict Lock is active — manual breaks are disabled until completion.";
            return;
        }

        if (_engine.StartBreak(TimeSpan.FromMinutes(BreakDurationMinutes)))
        {
            StatusBanner = $"Break started ({BreakDurationMinutes}m). Focus resumes automatically when the break ends.";
            _ = SaveSnapshotSafeAsync();
            _ = ReconcileBlockingPolicyAsync();
            RefreshDisplayState();
        }
    }

    private void EndBreak()
    {
        if (_engine.EndBreakAndResumeFocus(out _))
        {
            StatusBanner = "Break ended — back in focus.";
            _ = SaveSnapshotSafeAsync();
            _ = ReconcileBlockingPolicyAsync();
            RefreshDisplayState();
            EvaluateForegroundAppBlocking();
        }
    }

    private void LockActiveSession()
    {
        if (_engine.EnableStrictLock())
        {
            _isStrictLockChecked = true;
            OnPropertyChanged(nameof(IsStrictLockChecked));
            StatusBanner = "Strict Lock enabled. Reset & early stop are locked until completion.";
            _ = SaveSnapshotSafeAsync();
            _ = ReconcileBlockingPolicyAsync();
            RefreshDisplayState();
        }
    }

    private void EndSessionEarly()
    {
        if (_engine.IsStrictLocked)
        {
            StatusBanner = "Strict Lock is active — cannot end session early.";
            return;
        }

        if (!_confirmationService.ConfirmEarlySessionEnd(SelectedActivity?.Name ?? "Focus", _engine.GetTotalFocusedTime()))
        {
            return;
        }

        if (!_engine.TryEndSessionEarly(out _))
        {
            StatusBanner = "Strict Lock is active — cannot end session early.";
            return;
        }
        _appBlocker.ClearAllAllowOncePasses();
        CloseActiveOverlayIfOpen(OverlayResolution.ReturnToFocus);
        StatusBanner = "Session saved to history.";
        _ = ReconcileBlockingPolicyAsync();
        RefreshDisplayState();
    }

    private void ResetTimer()
    {
        if (!_engine.TryReset())
        {
            StatusBanner = "Strict Lock is active — reset is blocked until completion.";
            return;
        }

        _appBlocker.ClearAllAllowOncePasses();
        CloseActiveOverlayIfOpen(OverlayResolution.ReturnToFocus);
        StatusBanner = string.Empty;
        _ = _snapshotRepo.ClearAsync();
        _ = ReconcileBlockingPolicyAsync();
        RefreshDisplayState();
    }

    private async Task AddCustomActivityAsync()
    {
        var name = NewActivityName.Trim();
        if (string.IsNullOrWhiteSpace(name)) return;

        if (Activities.Any(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            StatusBanner = $"Activity '{name}' already exists.";
            return;
        }

        var created = await _activityRepo.AddAsync(name, "#38BDF8", "✦");
        Activities.Add(created);
        SelectedActivity = created;
        NewActivityName = string.Empty;
        StatusBanner = $"Added activity '{created.Name}'.";
    }

    private async Task AddScheduleAsync()
    {
        if (!TimeSpan.TryParseExact(NewScheduleStartText.Trim(), @"hh\:mm", CultureInfo.InvariantCulture, out var start)
            && !TimeSpan.TryParse(NewScheduleStartText.Trim(), CultureInfo.InvariantCulture, out start))
        {
            StatusBanner = "Start time must be in HH:mm format (e.g. 09:00).";
            return;
        }

        if (!TimeSpan.TryParseExact(NewScheduleEndText.Trim(), @"hh\:mm", CultureInfo.InvariantCulture, out var end)
            && !TimeSpan.TryParse(NewScheduleEndText.Trim(), CultureInfo.InvariantCulture, out end))
        {
            StatusBanner = "End time must be in HH:mm format (e.g. 11:00).";
            return;
        }

        var activity = NewScheduleActivity ?? SelectedActivity ?? Activities.FirstOrDefault();
        var schedule = new StudySchedule
        {
            Title = NewScheduleTitle.Trim(),
            ActivityId = activity?.Id,
            ActivityName = activity?.Name ?? "Deep Focus",
            StartTime = start,
            EndTime = end,
            DaysOfWeekMask = 127,
            IsEnabled = true,
            AutoStrictLock = NewScheduleAutoStrictLock
        };

        await _scheduleRepo.UpsertAsync(schedule);
        Schedules.Add(schedule);
        NewScheduleTitle = string.Empty;
        RefreshScheduleSummary();
        await ReconcileBlockingPolicyAsync();
        StatusBanner = $"Schedule '{schedule.Title}' saved.";
    }

    private async Task ToggleScheduleAsync(StudySchedule? schedule)
    {
        if (schedule is null) return;
        schedule.IsEnabled = !schedule.IsEnabled;
        await _scheduleRepo.UpsertAsync(schedule);
        RefreshScheduleSummary();
        await ReconcileBlockingPolicyAsync();
        var idx = Schedules.IndexOf(schedule);
        if (idx >= 0)
        {
            Schedules.RemoveAt(idx);
            Schedules.Insert(idx, schedule);
        }
    }

    private async Task DeleteScheduleAsync(StudySchedule? schedule)
    {
        if (schedule is null) return;
        await _scheduleRepo.DeleteAsync(schedule.Id);
        Schedules.Remove(schedule);
        RefreshScheduleSummary();
        await ReconcileBlockingPolicyAsync();
    }

    private void ApplySchedule(StudySchedule? schedule)
    {
        if (schedule is null || !CanEditSetup) return;
        var match = Activities.FirstOrDefault(a => a.Id == schedule.ActivityId)
            ?? Activities.FirstOrDefault(a => string.Equals(a.Name, schedule.ActivityName, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            SelectedActivity = match;
        }
        IsStrictLockChecked = schedule.AutoStrictLock;
        ActiveTab = NavigationTab.Focus;
        StatusBanner = $"Loaded schedule '{schedule.Title}' ({schedule.ActivityName}).";
    }

    private void PollForegroundApp()
    {
        var fg = _foregroundDetector.GetCurrentForegroundApp();
        _lastDetectedForeground = fg;
        DetectedForegroundDisplay = fg is null
            ? "No foreground window detected"
            : fg.IsSystemCritical
                ? $"{fg.ProcessName}.exe — \"{fg.WindowTitle}\" (Protected system process)"
                : $"{fg.ProcessName}.exe — \"{fg.WindowTitle}\"";
        OnPropertyChanged(nameof(CanAddDetectedForegroundApp));
        AddDetectedForegroundAppCommand.RaiseCanExecuteChanged();
    }

    private async Task AddDetectedForegroundAppAsync()
    {
        if (_lastDetectedForeground is null) return;
        if (_lastDetectedForeground.IsSystemCritical)
        {
            StatusBanner = $"'{_lastDetectedForeground.ProcessName}' is system-critical and cannot be blocked.";
            return;
        }

        await UpsertBlockedAppInternalAsync(
            _lastDetectedForeground.ProcessName,
            _lastDetectedForeground.ProcessName,
            blockFocus: true,
            blockSchedule: false);
    }

    private async Task AddBlockedAppAsync()
    {
        await UpsertBlockedAppInternalAsync(
            NewBlockedAppProcess,
            string.IsNullOrWhiteSpace(NewBlockedAppDisplayName) ? NewBlockedAppProcess : NewBlockedAppDisplayName,
            NewBlockedAppFocus,
            NewBlockedAppSchedule);
        NewBlockedAppProcess = string.Empty;
        NewBlockedAppDisplayName = string.Empty;
    }

    private async Task UpsertBlockedAppInternalAsync(string rawProcess, string displayName, bool blockFocus, bool blockSchedule)
    {
        var normalized = SystemProcessSafetyGuard.NormalizeProcessName(rawProcess);
        if (SystemProcessSafetyGuard.IsSystemCritical(normalized))
        {
            StatusBanner = $"Blocked safety guard: '{rawProcess}' is a protected Windows/system process.";
            return;
        }

        var rule = new BlockedAppRule
        {
            ProcessName = normalized,
            DisplayName = displayName.Trim(),
            BlockDuringFocus = blockFocus,
            BlockOnSchedule = blockSchedule,
            IsEnabled = true
        };

        await _blockedAppRepo.UpsertAsync(rule);
        await ReloadBlockingRulesAsync();
        await ReconcileBlockingPolicyAsync();
        StatusBanner = $"Added '{rule.ProcessName}.exe' to distraction app rules.";
    }

    private async Task ToggleBlockedAppAsync(BlockedAppRule? rule)
    {
        if (rule is null) return;
        rule.IsEnabled = !rule.IsEnabled;
        await _blockedAppRepo.UpsertAsync(rule);
        await ReloadBlockingRulesAsync();
        await ReconcileBlockingPolicyAsync();
    }

    private async Task DeleteBlockedAppAsync(BlockedAppRule? rule)
    {
        if (rule is null) return;
        await _blockedAppRepo.DeleteAsync(rule.Id);
        BlockedApps.Remove(rule);
        await ReconcileBlockingPolicyAsync();
    }

    private async Task AddBlockedWebsiteAsync()
    {
        var rule = new BlockedWebsiteRule
        {
            Domain = NewBlockedDomain,
            Category = NewBlockedWebsiteCategory,
            BlockDuringFocus = NewBlockedWebsiteFocus,
            BlockOnSchedule = NewBlockedWebsiteSchedule,
            IsEnabled = true
        };

        await _blockedWebsiteRepo.UpsertAsync(rule);
        NewBlockedDomain = string.Empty;
        await ReloadBlockingRulesAsync();
        await ReconcileBlockingPolicyAsync();
        StatusBanner = $"Added '{rule.Domain}' ({rule.Category}) to website blocklist.";
    }

    private async Task ToggleBlockedWebsiteAsync(BlockedWebsiteRule? rule)
    {
        if (rule is null) return;
        rule.IsEnabled = !rule.IsEnabled;
        await _blockedWebsiteRepo.UpsertAsync(rule);
        await ReloadBlockingRulesAsync();
        await ReconcileBlockingPolicyAsync();
    }

    private async Task DeleteBlockedWebsiteAsync(BlockedWebsiteRule? rule)
    {
        if (rule is null) return;
        await _blockedWebsiteRepo.DeleteAsync(rule.Id);
        BlockedWebsites.Remove(rule);
        await ReconcileBlockingPolicyAsync();
    }

    private async Task ApplyWebsiteBlocklistAsync()
    {
        if (!WebsiteBlockingConsentGranted)
        {
            StatusBanner = "Explicit user consent is required before applying website blocks.";
            return;
        }

        var decision = EvaluateCurrentPolicy();
        var domains = decision.BlockedWebsites.Select(w => w.Domain).ToList();
        if (domains.Count == 0)
        {
            domains = BlockedWebsites.Where(w => w.IsEnabled).Select(w => w.Domain).ToList();
        }

        var result = await _websiteDriver.ApplyBlocklistAsync(domains);
        RefreshBlockingPolicyPreview();
        StatusBanner = result.Message;
    }

    private async Task RestoreWebsiteNetworkAsync()
    {
        var result = await _websiteDriver.RestoreNetworkSettingsAsync();
        RefreshBlockingPolicyPreview();
        StatusBanner = result.Message;
    }

    private void RestartAsAdministrator()
    {
        FlushSnapshotSync();
        if (HostsWebsiteBlockerService.TryLaunchElevatedRestart(out var err))
        {
            System.Windows.Application.Current?.Shutdown();
        }
        else if (!string.IsNullOrWhiteSpace(err))
        {
            StatusBanner = err;
        }
    }

    private void ShowBlockingOverlayPreview()
    {
        var target = BlockedApps.FirstOrDefault(a => a.IsEnabled)?.DisplayName
            ?? BlockedWebsites.FirstOrDefault(w => w.IsEnabled)?.Domain
            ?? "Distraction App";
        var dialog = new BlockingOverlayWindow(
            target,
            "Preview of the Regain Shield blocking screen. Active sessions show this screen automatically when a blocked app becomes active.",
            FormattedTime);
        dialog.ShowDialog();
        StatusBanner = dialog.EmergencyExitRequested
            ? "Emergency Exit triggered in blocking screen preview."
            : "Returned safely from blocking screen preview.";
    }

    private async Task SaveSettingsAsync()
    {
        var updated = new UserSettings
        {
            DefaultFocusMinutes = SettingsDefaultFocusMinutes,
            DefaultBreakMinutes = SettingsDefaultBreakMinutes,
            DefaultTimerMode = SettingsDefaultMode,
            StrictLockByDefault = SettingsStrictLockByDefault,
            PlaySoundOnCompletion = SettingsPlaySound,
            MinimizeToTray = SettingsMinimizeToTray,
            DailyGoalMinutes = SettingsDailyGoalMinutes,
            ActiveRoomName = ActiveRoomName,
            WebsiteBlockingConsentGranted = WebsiteBlockingConsentGranted
        };

        await _settingsRepo.SaveAsync(updated);
        _dailyGoalMinutes = updated.DailyGoalMinutes;
        OnPropertyChanged(nameof(DailyGoalProgressFraction));
        OnPropertyChanged(nameof(DailyGoalSummary));

        if (CanEditSetup)
        {
            FocusDurationMinutes = updated.DefaultFocusMinutes;
            BreakDurationMinutes = updated.DefaultBreakMinutes;
            SelectedMode = updated.DefaultTimerMode;
            IsStrictLockChecked = updated.StrictLockByDefault;
        }

        StatusBanner = "Settings saved persistently to SQLite.";
    }

    private async Task PersistRoomSelectionAsync(string roomName)
    {
        try
        {
            var settings = await _settingsRepo.GetAsync();
            settings.ActiveRoomName = roomName;
            await _settingsRepo.SaveAsync(settings);
        }
        catch
        {
            // Non-fatal background setting sync.
        }
    }

    private async Task OnWebsiteConsentChangedAsync(bool consented)
    {
        try
        {
            var settings = await _settingsRepo.GetAsync();
            settings.WebsiteBlockingConsentGranted = consented;
            await _settingsRepo.SaveAsync(settings);
            await ReconcileBlockingPolicyAsync();
        }
        catch
        {
            // Non-fatal setting sync.
        }
    }

    private void OnForegroundWindowChanged(object? sender, EventArgs e)
    {
        if (_disposed) return;
        if (_uiContext is not null) _uiContext.Post(_ => EvaluateForegroundAppBlocking(), null);
        else EvaluateForegroundAppBlocking();
    }

    private void EvaluateForegroundAppBlocking()
    {
        if (_disposed) return;

        var policy = EvaluateCurrentPolicy();
        var fg = _foregroundDetector.GetCurrentForegroundApp();
        var trigger = _appBlocker.EvaluateForeground(fg, policy, _processChecker);

        if (trigger.ShouldReactivateExistingOverlay && _activeOverlay is not null)
        {
            _activeOverlay.Activate();
            return;
        }

        if (!trigger.ShouldShowOverlay || trigger.MatchedRule is null || trigger.ForegroundApp is null)
        {
            return;
        }

        ShowEnforcementOverlay(trigger.MatchedRule, trigger.ForegroundApp, policy);
    }

    private void ShowEnforcementOverlay(BlockedAppRule rule, ForegroundAppInfo fg, ActiveBlockingDecision policy)
    {
        if (_activeOverlay is not null)
        {
            return; // Guard against duplicate overlay windows.
        }

        string reason = policy.IsFocusSessionBlockingActive
            ? $"{rule.DisplayName} ({fg.ProcessName}.exe) is blocked while your focus session is active."
            : $"{rule.DisplayName} ({fg.ProcessName}.exe) is blocked by your active study schedule.";

        var overlay = new BlockingOverlayWindow(rule.DisplayName, reason, FormattedTime);
        _activeOverlay = overlay;
        overlay.Closed += (_, _) =>
        {
            bool emergency = overlay.EmergencyExitRequested;
            _activeOverlay = null;
            _appBlocker.ResolveOverlay(emergency ? OverlayResolution.AllowOnce : OverlayResolution.ReturnToFocus);

            if (emergency)
            {
                StatusBanner = $"Emergency Exit: '{rule.DisplayName}' allowed once (5 min cooldown or until closed).";
            }
            else
            {
                _notificationService.RestoreWindow();
            }
        };

        overlay.Show();
        overlay.Activate();
    }

    private void CloseActiveOverlayIfOpen(OverlayResolution resolution)
    {
        if (_activeOverlay is null) return;
        var overlay = _activeOverlay;
        _activeOverlay = null;
        _appBlocker.ResolveOverlay(resolution);
        overlay.Close();
    }

    private void OnBackgroundTick(object? sender, ElapsedEventArgs e)
    {
        _engine.Tick();

        var nowUtc = DateTime.UtcNow;
        if (_engine.IsSessionActive && (nowUtc - _lastSnapshotPersistUtc).TotalSeconds >= 5)
        {
            _lastSnapshotPersistUtc = nowUtc;
            _ = SaveSnapshotSafeAsync();
        }

        bool shouldRefreshSchedule = (nowUtc - _lastScheduleRefreshUtc).TotalSeconds >= 15;
        if (shouldRefreshSchedule)
        {
            _lastScheduleRefreshUtc = nowUtc;
        }

        bool shouldCheckAllowOnceOrPolicy = (nowUtc - _lastAllowOnceCheckUtc).TotalSeconds >= 1;
        if (shouldCheckAllowOnceOrPolicy)
        {
            _lastAllowOnceCheckUtc = nowUtc;
        }

        bool shouldPollForegroundTab = ActiveTab == NavigationTab.Blocker && (nowUtc - _lastForegroundTabPollUtc).TotalSeconds >= 2;
        if (shouldPollForegroundTab)
        {
            _lastForegroundTabPollUtc = nowUtc;
        }

        bool isRunningTimer = _engine.Phase is TimerPhase.Focusing or TimerPhase.OnBreak;

        if (!isRunningTimer && !shouldRefreshSchedule && !shouldCheckAllowOnceOrPolicy && !shouldPollForegroundTab)
        {
            return;
        }

        void UpdateUi()
        {
            if (isRunningTimer)
            {
                RefreshDisplayState();
            }

            if (_activeOverlay is not null)
            {
                _activeOverlay.UpdateRemainingTime(FormattedTime);
            }

            if (shouldRefreshSchedule)
            {
                RefreshScheduleSummary();
                _ = ReconcileBlockingPolicyAsync();
            }

            if (shouldCheckAllowOnceOrPolicy && _appBlocker.HasActiveAllowOncePasses)
            {
                EvaluateForegroundAppBlocking();
            }

            if (shouldPollForegroundTab)
            {
                PollForegroundApp();
            }
        }

        if (_uiContext is not null) _uiContext.Post(_ => UpdateUi(), null);
        else UpdateUi();
    }

    private void OnEngineSessionCompleted(object? sender, FocusSessionRecord record)
    {
        void Handle()
        {
            _appBlocker.ClearAllAllowOncePasses();
            CloseActiveOverlayIfOpen(OverlayResolution.ReturnToFocus);
            _ = PersistCompletedSessionAsync(record);
            _ = ReconcileBlockingPolicyAsync();
            _notificationService.NotifyFocusCompleted(
                record.ActivityName,
                Math.Max(1, record.FocusedSeconds / 60),
                SettingsPlaySound);
            StatusBanner = $"Completed {record.ActivityName} ({record.FocusedSeconds / 60}m focused). Saved to history!";
            RefreshDisplayState();
        }

        if (_uiContext is not null) _uiContext.Post(_ => Handle(), null);
        else Handle();
    }

    private void OnEngineBreakCompleted(object? sender, bool autoResumedFocus)
    {
        void Handle()
        {
            _notificationService.NotifyBreakCompleted(
                SelectedActivity?.Name ?? "Focus",
                autoResumedFocus,
                SettingsPlaySound);
            StatusBanner = autoResumedFocus
                ? "Break finished — your focus timer has resumed!"
                : "Break finished!";
            _ = SaveSnapshotSafeAsync();
            _ = ReconcileBlockingPolicyAsync();
            RefreshDisplayState();
            if (autoResumedFocus)
            {
                EvaluateForegroundAppBlocking();
            }
        }

        if (_uiContext is not null) _uiContext.Post(_ => Handle(), null);
        else Handle();
    }

    private void OnEngineFocusPhaseCompletedForBreak(object? sender, EventArgs e)
    {
        void Handle()
        {
            CloseActiveOverlayIfOpen(OverlayResolution.ReturnToFocus);
            _notificationService.NotifyFocusCompleted(
                SelectedActivity?.Name ?? "Pomodoro",
                FocusDurationMinutes,
                SettingsPlaySound);
            StatusBanner = "Pomodoro focus complete — enjoy your break!";
            _ = SaveSnapshotSafeAsync();
            _ = ReconcileBlockingPolicyAsync();
            RefreshDisplayState();
        }

        if (_uiContext is not null) _uiContext.Post(_ => Handle(), null);
        else Handle();
    }

    private async Task PersistCompletedSessionAsync(FocusSessionRecord record)
    {
        try
        {
            await _sessionRepo.AddAsync(record);
            await _snapshotRepo.ClearAsync();
            await ReloadStatsAndHistoryAsync();
        }
        catch (Exception ex)
        {
            StatusBanner = $"Failed to save session: {ex.Message}";
        }
    }

    private async Task SaveSnapshotSafeAsync()
    {
        try
        {
            var snap = _engine.ExportSnapshot();
            if (snap is null) await _snapshotRepo.ClearAsync();
            else await _snapshotRepo.SaveAsync(snap);
        }
        catch
        {
            // Ignore transient write conflict.
        }
    }

    public void FlushSnapshotSync()
    {
        try
        {
            var snap = _engine.ExportSnapshot();
            if (snap is null)
            {
                _snapshotRepo.ClearAsync().GetAwaiter().GetResult();

                // Restore clean hosts on exit if no active session/schedule remains.
                var decision = EvaluateCurrentPolicy();
                if (!decision.IsFocusSessionBlockingActive && !decision.IsScheduledBlockingActive)
                {
                    _websiteCoordinator.ReconcileAsync(decision, WebsiteBlockingConsentGranted).GetAwaiter().GetResult();
                }
            }
            else
            {
                _snapshotRepo.SaveAsync(snap).GetAwaiter().GetResult();
            }
        }
        catch
        {
            // Best-effort synchronous flush on app close.
        }
    }

    private async Task ReloadDataAsync()
    {
        var activities = await _activityRepo.GetAllAsync();
        Activities.Clear();
        foreach (var a in activities) Activities.Add(a);
        SelectedActivity ??= Activities.FirstOrDefault();
        NewScheduleActivity ??= Activities.FirstOrDefault();

        var schedules = await _scheduleRepo.GetAllAsync();
        Schedules.Clear();
        foreach (var s in schedules) Schedules.Add(s);

        await ReloadBlockingRulesAsync();
        await ReloadStatsAndHistoryAsync();
    }

    private async Task ReloadBlockingRulesAsync()
    {
        var apps = await _blockedAppRepo.GetAllAsync();
        BlockedApps.Clear();
        foreach (var app in apps) BlockedApps.Add(app);

        var sites = await _blockedWebsiteRepo.GetAllAsync();
        BlockedWebsites.Clear();
        foreach (var site in sites) BlockedWebsites.Add(site);
    }

    private async Task ReloadStatsAndHistoryAsync()
    {
        var recent = await _sessionRepo.GetRecentAsync(50);
        RecentSessions.Clear();
        foreach (var item in recent) RecentSessions.Add(item);

        var today = DateTime.Now;
        TodayFocusedSeconds = await _sessionRepo.GetTotalFocusedSecondsForLocalDateAsync(today);
        CurrentStreakDays = await _sessionRepo.GetCurrentStreakDaysAsync(today);
    }

    private void ApplySettingsToProperties(UserSettings s)
    {
        _focusDurationMinutes = s.DefaultFocusMinutes;
        _breakDurationMinutes = s.DefaultBreakMinutes;
        _selectedMode = s.DefaultTimerMode;
        _isStrictLockChecked = s.StrictLockByDefault;
        _dailyGoalMinutes = s.DailyGoalMinutes;
        _activeRoomName = s.ActiveRoomName;
        _websiteBlockingConsentGranted = s.WebsiteBlockingConsentGranted;

        SettingsDefaultFocusMinutes = s.DefaultFocusMinutes;
        SettingsDefaultBreakMinutes = s.DefaultBreakMinutes;
        SettingsDefaultMode = s.DefaultTimerMode;
        SettingsStrictLockByDefault = s.StrictLockByDefault;
        SettingsPlaySound = s.PlaySoundOnCompletion;
        SettingsMinimizeToTray = s.MinimizeToTray;
        SettingsDailyGoalMinutes = s.DailyGoalMinutes;

        OnPropertyChanged(nameof(FocusDurationMinutes));
        OnPropertyChanged(nameof(BreakDurationMinutes));
        OnPropertyChanged(nameof(SelectedMode));
        OnPropertyChanged(nameof(IsStrictLockChecked));
        OnPropertyChanged(nameof(ActiveRoomName));
        OnPropertyChanged(nameof(WebsiteBlockingConsentGranted));
        OnPropertyChanged(nameof(DailyGoalProgressFraction));
        OnPropertyChanged(nameof(DailyGoalSummary));
    }

    private void RefreshScheduleSummary()
    {
        var now = DateTime.Now;
        var active = Schedules.FirstOrDefault(s => s.IsActiveAt(now));
        if (active is not null)
        {
            IsScheduleActiveNow = true;
            ActiveScheduleSummary = $"Active now: {active.Title} ({active.TimeWindowDisplay})";
            return;
        }

        IsScheduleActiveNow = false;
        var next = Schedules
            .Where(s => s.IsEnabled)
            .OrderBy(s => s.StartTime >= now.TimeOfDay ? s.StartTime - now.TimeOfDay : TimeSpan.FromDays(1) - now.TimeOfDay + s.StartTime)
            .FirstOrDefault();

        ActiveScheduleSummary = next is not null
            ? $"Next schedule: {next.Title} ({next.TimeWindowDisplay})"
            : "No schedules enabled";
    }

    private ActiveBlockingDecision EvaluateCurrentPolicy()
    {
        return BlockingPolicyEvaluator.Evaluate(
            _engine.Phase,
            Schedules,
            BlockedApps,
            BlockedWebsites,
            DateTime.Now,
            _engine.IsStrictLocked);
    }

    private async Task ReconcileBlockingPolicyAsync()
    {
        RefreshBlockingPolicyPreview();

        var decision = EvaluateCurrentPolicy();
        if (!decision.IsFocusSessionBlockingActive && !decision.IsScheduledBlockingActive)
        {
            CloseActiveOverlayIfOpen(OverlayResolution.ReturnToFocus);
        }

        try
        {
            var outcome = await _websiteCoordinator.ReconcileAsync(decision, WebsiteBlockingConsentGranted);
            if ((outcome.Changed || outcome.HasWarning) && !string.IsNullOrWhiteSpace(outcome.StatusMessage))
            {
                StatusBanner = outcome.StatusMessage;
            }
        }
        catch (Exception ex)
        {
            StatusBanner = $"Website blocker error: {ex.Message}";
        }
        finally
        {
            RefreshBlockingPolicyPreview();
        }
    }

    private void RefreshBlockingPolicyPreview()
    {
        var decision = EvaluateCurrentPolicy();
        var inspection = _websiteDriver.InspectHosts();

        var previewDomains = decision.BlockedWebsites.Count > 0
            ? decision.BlockedWebsites.Select(w => w.Domain)
            : BlockedWebsites.Where(w => w.IsEnabled).Select(w => w.Domain);

        HostsPreviewText = _websiteDriver.PreviewManagedSection(previewDomains);

        if (inspection.IsReadFailed)
        {
            ActiveBlockingSummary = $"⚠ Unable to inspect hosts file: {inspection.ErrorMessage}";
        }
        else if (inspection.HasManagedEntries && (!WebsiteBlockingConsentGranted || (!decision.IsFocusSessionBlockingActive && !decision.IsScheduledBlockingActive)))
        {
            ActiveBlockingSummary = "⚠ Stale Regain-managed entries detected in hosts file — click 'Restore Clean Network Hosts' (Admin required).";
        }
        else if (decision.IsFocusSessionBlockingActive || decision.IsScheduledBlockingActive)
        {
            ActiveBlockingSummary = $"Shield ACTIVE ({decision.BlockedApps.Count} app(s), {decision.BlockedWebsites.Count} site(s) enforced)";
        }
        else
        {
            ActiveBlockingSummary = $"Standby ({BlockedApps.Count(a => a.IsEnabled)} app rule(s), {BlockedWebsites.Count(w => w.IsEnabled)} site rule(s) armed)";
        }
    }

    private void RefreshDisplayState()
    {
        var ts = _engine.Phase == TimerPhase.Idle
            ? (SelectedMode == TimerMode.Stopwatch ? TimeSpan.Zero : TimeSpan.FromMinutes(FocusDurationMinutes))
            : _engine.GetDisplayTime();

        var nextFormatted = ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2}"
            : $"{(int)ts.TotalMinutes:D2}:{ts.Seconds:D2}";

        bool timeChanged = nextFormatted != _formattedTime;
        bool phaseChanged = _engine.Phase != _lastUiPhase || _engine.IsStrictLocked != _lastUiStrictLocked;

        FormattedTime = nextFormatted;
        ProgressFraction = _engine.Phase == TimerPhase.Idle ? 0.0 : _engine.GetProgressFraction();

        var focused = _engine.GetTotalFocusedTime();
        var brk = _engine.GetTotalBreakTime();
        SessionSubStatus = _engine.IsSessionActive
            ? $"Focused: {(int)focused.TotalMinutes:D2}:{focused.Seconds:D2}  •  Break: {(int)brk.TotalMinutes:D2}:{brk.Seconds:D2}"
            : "Select an activity and press Start Focus";

        if (timeChanged || phaseChanged)
        {
            _notificationService.UpdateTooltip(_engine.IsSessionActive
                ? $"Regain — {FormattedTime} ({SelectedActivity?.Name})"
                : "Regain — Focus & Screen Time");
        }

        if (!phaseChanged && _engine.IsSessionActive)
        {
            return;
        }

        _lastUiPhase = _engine.Phase;
        _lastUiStrictLocked = _engine.IsStrictLocked;

        PhaseLabel = _engine.Phase switch
        {
            TimerPhase.Focusing when _engine.IsStrictLocked => "STRICT FOCUS • LOCKED",
            TimerPhase.Focusing => $"{SelectedMode.ToString().ToUpperInvariant()} • FOCUSING",
            TimerPhase.PausedFocus => "FOCUS PAUSED",
            TimerPhase.OnBreak => "RECHARGE BREAK",
            TimerPhase.PausedBreak => "BREAK PAUSED",
            TimerPhase.Completed => "SESSION COMPLETE",
            _ => $"{SelectedMode.ToString().ToUpperInvariant()} • READY"
        };

        var mascot = MascotGuidanceService.GetState(
            _engine.Phase,
            _engine.IsStrictLocked,
            SelectedActivity?.Name ?? "Deep Focus",
            TodayFocusedSeconds / 60);
        MascotTitle = mascot.Title;
        MascotMessage = mascot.Message;
        MascotMood = mascot.Mood;

        OnPropertyChanged(nameof(IsSessionActive));
        OnPropertyChanged(nameof(IsStrictLocked));
        OnPropertyChanged(nameof(CanEditSetup));
        OnPropertyChanged(nameof(IsDurationEditable));
        OnPropertyChanged(nameof(CanToggleStrictLockCheckbox));
        OnPropertyChanged(nameof(CanStart));
        OnPropertyChanged(nameof(CanPause));
        OnPropertyChanged(nameof(CanResume));
        OnPropertyChanged(nameof(CanTakeBreak));
        OnPropertyChanged(nameof(CanEndBreak));
        OnPropertyChanged(nameof(CanStopEarly));
        OnPropertyChanged(nameof(CanReset));
        OnPropertyChanged(nameof(RingAccentBrush));

        StartFocusCommand.RaiseCanExecuteChanged();
        PauseCommand.RaiseCanExecuteChanged();
        ResumeCommand.RaiseCanExecuteChanged();
        TakeBreakCommand.RaiseCanExecuteChanged();
        EndBreakCommand.RaiseCanExecuteChanged();
        EndSessionEarlyCommand.RaiseCanExecuteChanged();
        ResetCommand.RaiseCanExecuteChanged();
        LockNowCommand.RaiseCanExecuteChanged();
        ApplyScheduleCommand.RaiseCanExecuteChanged();
    }

    private void HandleAsyncError(Exception ex)
    {
        StatusBanner = $"Error: {ex.Message}";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _foregroundWatcher.ForegroundChanged -= OnForegroundWindowChanged;
        _foregroundWatcher.Dispose();
        _backgroundTimer.Stop();
        _backgroundTimer.Dispose();
        _activeOverlay?.Close();
        _notificationService.Dispose();
    }
}

public sealed class AsyncRelayCommand<T>(Func<T?, Task> executeAsync, Action<Exception>? onError = null) : System.Windows.Input.ICommand
{
    private readonly Func<T?, Task> _executeAsync = executeAsync ?? throw new ArgumentNullException(nameof(executeAsync));
    private readonly Action<Exception>? _onError = onError;
    private bool _isExecuting;

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => !_isExecuting;

    public async void Execute(object? parameter)
    {
        if (!CanExecute(parameter)) return;
        _isExecuting = true;
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        try
        {
            await _executeAsync(parameter is T typed ? typed : default);
        }
        catch (Exception ex)
        {
            _onError?.Invoke(ex);
        }
        finally
        {
            _isExecuting = false;
            CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
