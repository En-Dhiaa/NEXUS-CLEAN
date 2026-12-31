using System.Windows;
using Microsoft.Win32;
using NexusClean.Domain.Enums;

namespace NexusClean.App.Services;

public sealed class LocalizationService
{
    public string CurrentLanguage { get; private set; } = "en";
    public event EventHandler<string>? LanguageChanged;

    public void ApplyLanguage(string langCode)
    {
        var code = string.Equals(langCode, "ar", StringComparison.OrdinalIgnoreCase) ? "ar" : "en";
        var app = System.Windows.Application.Current;
        if (app == null) return;

        var uri = new Uri($"pack://application:,,,/NexusClean.App;component/Resources/Strings.{code}.xaml", UriKind.Absolute);
        var newDict = new ResourceDictionary { Source = uri };

        var merged = app.Resources.MergedDictionaries;
        var existing = merged.FirstOrDefault(d => d.Source != null && d.Source.OriginalString.Contains("Strings."));
        if (existing != null) merged.Remove(existing);
        merged.Add(newDict);

        CurrentLanguage = code;
        var flow = code == "ar" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        if (app.MainWindow != null)
            app.MainWindow.FlowDirection = flow;

        LanguageChanged?.Invoke(this, code);
    }

    public string Get(string key, string fallback = "")
    {
        var app = System.Windows.Application.Current;
        if (app?.TryFindResource(key) is string s) return s;
        return string.IsNullOrEmpty(fallback) ? key : fallback;
    }
}

public sealed class ThemeService
{
    public AppThemeMode CurrentTheme { get; private set; } = AppThemeMode.Dark;

    public void ApplyTheme(AppThemeMode mode, string? accentHex = null)
    {
        CurrentTheme = mode;
        var effectiveDark = mode switch
        {
            AppThemeMode.Dark => true,
            AppThemeMode.Light => false,
            AppThemeMode.System => IsWindowsDarkMode(),
            _ => true
        };

        var app = System.Windows.Application.Current;
        if (app == null) return;

        var file = effectiveDark ? "Colors.Dark.xaml" : "Colors.Light.xaml";
        var uri = new Uri($"pack://application:,,,/NexusClean.App;component/Themes/{file}", UriKind.Absolute);
        var newDict = new ResourceDictionary { Source = uri };

        if (!string.IsNullOrWhiteSpace(accentHex))
        {
            try
            {
                var c = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(accentHex);
                newDict["AccentPrimaryColor"] = c;
                newDict["AccentPrimaryBrush"] = new System.Windows.Media.SolidColorBrush(c);
            }
            catch { }
        }

        var merged = app.Resources.MergedDictionaries;
        var existing = merged.FirstOrDefault(d => d.Source != null && d.Source.OriginalString.Contains("Colors."));
        if (existing != null) merged.Remove(existing);
        merged.Insert(0, newDict);
    }

    private static bool IsWindowsDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var val = key?.GetValue("AppsUseLightTheme");
            return val is int i ? i == 0 : true;
        }
        catch { return true; }
    }
}

public sealed class NotificationService
{
    public System.Collections.ObjectModel.ObservableCollection<NexusClean.Domain.Models.AppNotification> Items { get; } = [];
    public event EventHandler<NexusClean.Domain.Models.AppNotification>? ToastRaised;

    public void Push(string title, string message, NotificationSeverity severity = NotificationSeverity.Info)
    {
        var item = new NexusClean.Domain.Models.AppNotification
        {
            Title = title,
            Message = message,
            Severity = severity,
            Timestamp = DateTimeOffset.UtcNow
        };
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher != null && !dispatcher.CheckAccess())
            dispatcher.Invoke(() => { Items.Insert(0, item); while (Items.Count > 40) Items.RemoveAt(Items.Count - 1); });
        else
        {
            Items.Insert(0, item);
            while (Items.Count > 40) Items.RemoveAt(Items.Count - 1);
        }
        ToastRaised?.Invoke(this, item);
    }
}

public sealed class TrayIconService : IDisposable
{
    private System.Windows.Forms.NotifyIcon? _tray;

    public void Initialize(Action onOpen, Action onQuickScan, Action onExit)
    {
        try
        {
            _tray = new System.Windows.Forms.NotifyIcon
            {
                Text = "NEXUS CLEAN — Advanced Windows Care System",
                Visible = true
            };
            var streamInfo = System.Windows.Application.GetResourceStream(
                new Uri("pack://application:,,,/NexusClean.App;component/Assets/nexus-clean.ico", UriKind.Absolute));
            if (streamInfo != null)
                _tray.Icon = new System.Drawing.Icon(streamInfo.Stream);

            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("Open NEXUS CLEAN", null, (_, _) => onOpen());
            menu.Items.Add("Quick Smart Scan", null, (_, _) => onQuickScan());
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            menu.Items.Add("Exit", null, (_, _) => onExit());
            _tray.ContextMenuStrip = menu;
            _tray.DoubleClick += (_, _) => onOpen();
        }
        catch { }
    }

    public void ShowBalloon(string title, string message)
    {
        try { _tray?.ShowBalloonTip(3000, title, message, System.Windows.Forms.ToolTipIcon.Info); }
        catch { }
    }

    public void Dispose()
    {
        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Dispose();
            _tray = null;
        }
    }
}
