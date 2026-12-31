using System.Windows;
using System.Windows.Interop;
using NexusClean.App.ViewModels;
using NexusClean.Domain.Interfaces;
using NexusClean.Windows.Native;

namespace NexusClean.App;

public partial class MainWindow : Window
{
    private readonly ISettingsStore _settings;
    private bool _allowExit;

    public MainWindow(MainViewModel vm, ISettingsStore settings)
    {
        InitializeComponent();
        DataContext = vm;
        _settings = settings;

        Loaded += (_, _) =>
        {
            ApplyDwmChrome();
            _ = vm.OverviewVm.RefreshAsync();
        };

        Closing += (_, e) =>
        {
            if (!_allowExit && _settings.Current.MinimizeToTray)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            if (_settings.Current.RememberWindowPosition)
            {
                _settings.Current.WindowWidth = Width;
                _settings.Current.WindowHeight = Height;
                _settings.Current.WindowMaximized = WindowState == WindowState.Maximized;
                _ = _settings.SaveAsync(_settings.Current);
            }
        };
    }

    public void PrepareForExit() => _allowExit = true;

    private void ApplyDwmChrome()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            int useDark = 1;
            NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int));
            int cornerPref = NativeMethods.DWMWCP_ROUND;
            NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));
        }
        catch { }
    }
}
