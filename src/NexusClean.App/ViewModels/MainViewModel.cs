using System.Collections.ObjectModel;
using System.Windows.Input;
using NexusClean.App.Mvvm;
using NexusClean.App.Services;
using NexusClean.Domain.Enums;
using NexusClean.Domain.Interfaces;
using NexusClean.Domain.Models;

namespace NexusClean.App.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private readonly ThemeService _theme;
    private readonly LocalizationService _localization;
    private readonly ISettingsStore _settings;
    private readonly IElevationService _elevation;
    private readonly NotificationService _notifications;

    private string _activePageKey = "Overview";
    private object? _currentViewModel;
    private bool _isNotificationsOpen;
    private string _currentLanguageLabel = "العربية";

    public string ActivePageKey { get => _activePageKey; set => SetProperty(ref _activePageKey, value); }
    public object? CurrentViewModel { get => _currentViewModel; set => SetProperty(ref _currentViewModel, value); }
    public bool IsNotificationsOpen { get => _isNotificationsOpen; set => SetProperty(ref _isNotificationsOpen, value); }
    public string CurrentLanguageLabel { get => _currentLanguageLabel; set => SetProperty(ref _currentLanguageLabel, value); }
    public bool IsElevated => _elevation.IsCurrentProcessElevated;
    public ObservableCollection<AppNotification> Notifications => _notifications.Items;

    public OverviewViewModel OverviewVm { get; }
    public SmartCleanViewModel SmartCleanVm { get; }
    public DeepCleanViewModel DeepCleanVm { get; }
    public DuplicateFinderViewModel DuplicatesVm { get; }
    public DeepUninstallerViewModel UninstallerVm { get; }
    public DropZoneViewModel DropZoneVm { get; }
    public DiskAnalyzerViewModel DiskAnalyzerVm { get; }
    public LargeFilesViewModel LargeFilesVm { get; }
    public StartupManagerViewModel StartupVm { get; }
    public PrivacyCleanerViewModel PrivacyVm { get; }
    public EmptyFoldersViewModel EmptyFoldersVm { get; }
    public RestoreCenterViewModel RestoreVm { get; }
    public ScheduledMaintenanceViewModel ScheduleVm { get; }
    public ReportsViewModel ReportsVm { get; }
    public SettingsViewModel SettingsVm { get; }
    public AboutDeveloperViewModel AboutVm { get; }

    public ICommand NavigateCommand { get; }
    public ICommand ToggleLanguageCommand { get; }
    public ICommand ToggleThemeCommand { get; }
    public ICommand ToggleNotificationsCommand { get; }

    public MainViewModel(
        OverviewViewModel overviewVm,
        SmartCleanViewModel smartCleanVm,
        DeepCleanViewModel deepCleanVm,
        DuplicateFinderViewModel duplicatesVm,
        DeepUninstallerViewModel uninstallerVm,
        DropZoneViewModel dropZoneVm,
        DiskAnalyzerViewModel diskAnalyzerVm,
        LargeFilesViewModel largeFilesVm,
        StartupManagerViewModel startupVm,
        PrivacyCleanerViewModel privacyVm,
        EmptyFoldersViewModel emptyFoldersVm,
        RestoreCenterViewModel restoreVm,
        ScheduledMaintenanceViewModel scheduleVm,
        ReportsViewModel reportsVm,
        SettingsViewModel settingsVm,
        AboutDeveloperViewModel aboutVm,
        ThemeService theme,
        LocalizationService localization,
        ISettingsStore settings,
        IElevationService elevation,
        NotificationService notifications)
    {
        OverviewVm = overviewVm;
        SmartCleanVm = smartCleanVm;
        DeepCleanVm = deepCleanVm;
        DuplicatesVm = duplicatesVm;
        UninstallerVm = uninstallerVm;
        DropZoneVm = dropZoneVm;
        DiskAnalyzerVm = diskAnalyzerVm;
        LargeFilesVm = largeFilesVm;
        StartupVm = startupVm;
        PrivacyVm = privacyVm;
        EmptyFoldersVm = emptyFoldersVm;
        RestoreVm = restoreVm;
        ScheduleVm = scheduleVm;
        ReportsVm = reportsVm;
        SettingsVm = settingsVm;
        AboutVm = aboutVm;

        _theme = theme;
        _localization = localization;
        _settings = settings;
        _elevation = elevation;
        _notifications = notifications;

        NavigateCommand = new RelayCommand<string>(key => { if (!string.IsNullOrEmpty(key)) Navigate(key); });
        ToggleLanguageCommand = new AsyncRelayCommand(ToggleLanguageAsync);
        ToggleThemeCommand = new AsyncRelayCommand(ToggleThemeAsync);
        ToggleNotificationsCommand = new RelayCommand(() => IsNotificationsOpen = !IsNotificationsOpen);

        _currentLanguageLabel = _localization.CurrentLanguage == "ar" ? "English" : "العربية";
        CurrentViewModel = OverviewVm;
    }

    public void Navigate(string pageKey)
    {
        ActivePageKey = pageKey;
        IsNotificationsOpen = false;
        CurrentViewModel = pageKey switch
        {
            "Overview" => OverviewVm,
            "SmartClean" => SmartCleanVm,
            "DeepClean" => DeepCleanVm,
            "Duplicates" => DuplicatesVm,
            "Uninstaller" => UninstallerVm,
            "DropZone" => DropZoneVm,
            "DiskAnalyzer" => DiskAnalyzerVm,
            "LargeFiles" => LargeFilesVm,
            "Startup" => StartupVm,
            "Privacy" => PrivacyVm,
            "EmptyFolders" => EmptyFoldersVm,
            "Restore" => RestoreVm,
            "Schedule" => ScheduleVm,
            "Reports" => ReportsVm,
            "Settings" => SettingsVm,
            "About" => AboutVm,
            _ => OverviewVm
        };

        // Lazy-load live data cleanly when user opens a view
        _ = pageKey switch
        {
            "Overview" => OverviewVm.RefreshAsync(),
            "Uninstaller" when UninstallerVm.FilteredApps.Count == 0 => UninstallerVm.LoadAppsAsync(),
            "Startup" when StartupVm.Items.Count == 0 => StartupVm.RefreshAsync(),
            "Restore" => RestoreVm.RefreshAsync(),
            "Schedule" => ScheduleVm.RefreshAsync(),
            "Reports" => ReportsVm.RefreshAsync(),
            "Settings" => SettingsVm.RefreshDbSizeAsync(),
            _ => Task.CompletedTask
        };
    }

    private async Task ToggleLanguageAsync()
    {
        var next = _localization.CurrentLanguage == "en" ? "ar" : "en";
        _localization.ApplyLanguage(next);
        CurrentLanguageLabel = next == "ar" ? "English" : "العربية";
        _settings.Current.LanguageCode = next;
        await _settings.SaveAsync(_settings.Current);
    }

    private async Task ToggleThemeAsync()
    {
        var next = _theme.CurrentTheme == AppThemeMode.Dark ? AppThemeMode.Light : AppThemeMode.Dark;
        _theme.ApplyTheme(next, _settings.Current.AccentColorHex);
        _settings.Current.Theme = next;
        await _settings.SaveAsync(_settings.Current);
    }
}
