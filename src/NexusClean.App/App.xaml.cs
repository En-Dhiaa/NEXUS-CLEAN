using System.Text.Json;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NexusClean.App.Services;
using NexusClean.App.ViewModels;
using NexusClean.App.Views;
using NexusClean.Application.Services;
using NexusClean.Domain.Interfaces;
using NexusClean.Domain.Utilities;
using NexusClean.Infrastructure.Backup;
using NexusClean.Infrastructure.Logging;
using NexusClean.Infrastructure.Persistence;
using NexusClean.Infrastructure.Reporting;
using NexusClean.Infrastructure.Updates;
using NexusClean.Windows.Security;
using NexusClean.Windows.Services;

namespace NexusClean.App;

public partial class App : System.Windows.Application
{
    private IHost? _host;
    private TrayIconService? _tray;

    protected override async void OnStartup(StartupEventArgs e)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, exArgs) =>
        {
            try
            {
                AppPaths.EnsureAllDirectories();
                File.AppendAllText(Path.Combine(AppPaths.LogsDir, "fatal.log"),
                    $"[{DateTimeOffset.UtcNow:O}] {exArgs.ExceptionObject}\n");
            }
            catch { }
        };
        DispatcherUnhandledException += (_, exArgs) =>
        {
            try
            {
                AppPaths.EnsureAllDirectories();
                File.AppendAllText(Path.Combine(AppPaths.LogsDir, "fatal.log"),
                    $"[{DateTimeOffset.UtcNow:O}] {exArgs.Exception}\n");
            }
            catch { }
        };

        base.OnStartup(e);
        AppPaths.EnsureAllDirectories();

        bool isSelfTest = e.Args.Any(a => a.Equals("--self-test", StringComparison.OrdinalIgnoreCase));
        string? scheduledTaskId = null;
        for (int i = 0; i < e.Args.Length - 1; i++)
        {
            if (e.Args[i].Equals("--scheduled-task", StringComparison.OrdinalIgnoreCase))
                scheduledTaskId = e.Args[i + 1];
        }

        _host = Host.CreateDefaultBuilder()
            .ConfigureLogging(logging =>
            {
                logging.ClearProviders();
                logging.SetMinimumLevel(LogLevel.Information);
                var fileLogger = new NexusStructuredFileLoggerProvider();
                logging.AddProvider(fileLogger);
            })
            .ConfigureServices((_, services) =>
            {
                // Log reader singleton
                services.AddSingleton<ILogReaderService>(_ => new NexusStructuredFileLoggerProvider());

                // Security & Windows Internals
                services.AddSingleton<ISafetyPathValidator, SafetyPathValidator>();
                services.AddSingleton<IRegistrySafetyValidator, RegistrySafetyValidator>();
                services.AddSingleton<IShellOperationsService, WindowsShellOperationsService>();
                services.AddSingleton<ISystemTelemetryService, WindowsSystemTelemetryService>();
                services.AddSingleton<IWindowsRegistryService, WindowsRegistryService>();
                services.AddSingleton<IElevationService, ElevationService>();
                services.AddSingleton<IInstalledAppsService, WindowsInstalledAppsService>();
                services.AddSingleton<IStartupManagerService, WindowsStartupManagerService>();
                services.AddSingleton<WindowsTaskSchedulerService>();

                // Infrastructure
                services.AddSingleton<ISettingsStore, JsonSettingsStore>();
                services.AddSingleton<IHistoryRepository, SqliteHistoryRepository>();
                services.AddSingleton<IBackupService, BackupService>();
                services.AddSingleton<IReportExportService, ReportExportService>();
                services.AddSingleton<IUpdateService, GitHubUpdateService>();

                // Application Engines
                services.AddSingleton<ISmartCleanService, SmartCleanService>();
                services.AddSingleton<IDeepCleanService, DeepCleanService>();
                services.AddSingleton<IDuplicateFinderService, DuplicateFinderService>();
                services.AddSingleton<IDeepUninstallerService, DeepUninstallerService>();
                services.AddSingleton<IDropZoneService, DropZoneService>();
                services.AddSingleton<IDiskAnalyzerService, DiskAnalyzerService>();
                services.AddSingleton<ILargeFilesService, LargeFilesService>();
                services.AddSingleton<IEmptyFoldersService, EmptyFoldersService>();
                services.AddSingleton<IPrivacyCleanerService, PrivacyCleanerService>();
                services.AddSingleton<ScheduledMaintenanceService>();
                services.AddSingleton<IScheduledMaintenanceService>(sp => sp.GetRequiredService<ScheduledMaintenanceService>());
                services.AddHostedService(sp => sp.GetRequiredService<ScheduledMaintenanceService>());

                // UI Services
                services.AddSingleton<LocalizationService>();
                services.AddSingleton<ThemeService>();
                services.AddSingleton<NotificationService>();

                // ViewModels (All 16 + Main)
                services.AddSingleton<MainViewModel>();
                services.AddSingleton(sp => new OverviewViewModel(
                    sp.GetRequiredService<ISystemTelemetryService>(),
                    sp.GetRequiredService<ISmartCleanService>(),
                    sp.GetRequiredService<IInstalledAppsService>(),
                    sp.GetRequiredService<IStartupManagerService>(),
                    sp.GetRequiredService<IHistoryRepository>(),
                    sp.GetRequiredService<NotificationService>(),
                    key => sp.GetRequiredService<MainViewModel>().Navigate(key)));
                services.AddSingleton<SmartCleanViewModel>();
                services.AddSingleton<DeepCleanViewModel>();
                services.AddSingleton<DuplicateFinderViewModel>();
                services.AddSingleton<DeepUninstallerViewModel>();
                services.AddSingleton<DropZoneViewModel>();
                services.AddSingleton<DiskAnalyzerViewModel>();
                services.AddSingleton<LargeFilesViewModel>();
                services.AddSingleton<StartupManagerViewModel>();
                services.AddSingleton<PrivacyCleanerViewModel>();
                services.AddSingleton<EmptyFoldersViewModel>();
                services.AddSingleton<RestoreCenterViewModel>();
                services.AddSingleton<ScheduledMaintenanceViewModel>();
                services.AddSingleton<ReportsViewModel>();
                services.AddSingleton<SettingsViewModel>();
                services.AddSingleton<AboutDeveloperViewModel>();

                services.AddSingleton<MainWindow>();
            })
            .Build();

        await _host.StartAsync();

        var settingsStore = _host.Services.GetRequiredService<ISettingsStore>();
        var settings = await settingsStore.LoadAsync();
        var repo = _host.Services.GetRequiredService<IHistoryRepository>();
        await repo.InitializeAsync();

        // Handle headless scheduled task CLI invocation
        if (!string.IsNullOrWhiteSpace(scheduledTaskId))
        {
            var sched = _host.Services.GetRequiredService<IScheduledMaintenanceService>();
            await sched.RunNowAsync(scheduledTaskId);
            Shutdown(0);
            return;
        }

        // Apply Theme & Language
        var theme = _host.Services.GetRequiredService<ThemeService>();
        var loc = _host.Services.GetRequiredService<LocalizationService>();
        theme.ApplyTheme(settings.Theme, settings.AccentColorHex);
        loc.ApplyLanguage(settings.LanguageCode);

        // Headless WPF GUI Self-Test verification mode
        if (isSelfTest)
        {
            RunSelfTest(theme, loc);
            return;
        }

        var mainWindow = _host.Services.GetRequiredService<MainWindow>();
        if (settings.RememberWindowPosition)
        {
            mainWindow.Width = Math.Max(1060, settings.WindowWidth);
            mainWindow.Height = Math.Max(680, settings.WindowHeight);
            if (settings.WindowMaximized) mainWindow.WindowState = WindowState.Maximized;
        }
        MainWindow = mainWindow;
        mainWindow.FlowDirection = settings.LanguageCode == "ar" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        mainWindow.Show();

        _tray = new TrayIconService();
        _tray.Initialize(
            onOpen: () => Dispatcher.Invoke(() => { mainWindow.Show(); mainWindow.WindowState = WindowState.Normal; mainWindow.Activate(); }),
            onQuickScan: () => Dispatcher.Invoke(() => { mainWindow.Show(); mainWindow.Activate(); _host.Services.GetRequiredService<MainViewModel>().Navigate("SmartClean"); }),
            onExit: () => Dispatcher.Invoke(() => { mainWindow.PrepareForExit(); _tray?.Dispose(); Shutdown(0); }));

        var logger = _host.Services.GetRequiredService<ILogger<App>>();
        logger.LogInformation("NEXUS CLEAN v1.0.0 started successfully.");
    }

    private void RunSelfTest(ThemeService theme, LocalizationService loc)
    {
        var results = new Dictionary<string, object>();
        try
        {
            // Verify Dark + Light themes and EN + AR localization load cleanly
            theme.ApplyTheme(NexusClean.Domain.Enums.AppThemeMode.Dark);
            theme.ApplyTheme(NexusClean.Domain.Enums.AppThemeMode.Light);
            theme.ApplyTheme(NexusClean.Domain.Enums.AppThemeMode.Dark);
            loc.ApplyLanguage("en");
            var enTitle = loc.Get("AppName");
            loc.ApplyLanguage("ar");
            var arTitle = loc.Get("AppName");
            loc.ApplyLanguage("en");

            var mainVm = _host!.Services.GetRequiredService<MainViewModel>();
            var mainWin = _host.Services.GetRequiredService<MainWindow>();

            // Instantiate EVERY ONE of the 16 Views to catch any XAML/resource/binding crash
            var viewInstances = new object[]
            {
                new OverviewView(),
                new SmartCleanView(),
                new DeepCleanView(),
                new DuplicateFinderView(),
                new DeepUninstallerView(),
                new DropZoneView(),
                new DiskAnalyzerView(),
                new LargeFilesView(),
                new StartupManagerView(),
                new PrivacyCleanerView(),
                new EmptyFoldersView(),
                new RestoreCenterView(),
                new ScheduledMaintenanceView(),
                new ReportsView(),
                new SettingsView(),
                new AboutDeveloperView()
            };

            results["status"] = "PASS";
            results["viewsInstantiated"] = viewInstances.Length;
            results["mainWindowCreated"] = mainWin != null;
            results["mainViewModelCreated"] = mainVm != null;
            results["enAppName"] = enTitle;
            results["arAppName"] = arTitle;
            results["sqliteDbPath"] = AppPaths.DatabasePath;

            var reportPath = Path.Combine(AppPaths.TempDir, "self-test-result.json");
            File.WriteAllText(reportPath, JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine(JsonSerializer.Serialize(results));
            Shutdown(0);
        }
        catch (Exception ex)
        {
            results["status"] = "FAIL";
            results["error"] = ex.ToString();
            var reportPath = Path.Combine(AppPaths.TempDir, "self-test-result.json");
            File.WriteAllText(reportPath, JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
            Console.Error.WriteLine(ex.ToString());
            Shutdown(1);
        }
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        if (_host != null)
        {
            await _host.StopAsync(TimeSpan.FromSeconds(2));
            _host.Dispose();
        }
        base.OnExit(e);
    }
}
