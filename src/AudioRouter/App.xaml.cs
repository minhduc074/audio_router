using System.Windows;
using System.Windows.Threading;
using AudioRouter.Core.Audio;
using AudioRouter.Core.Routing;
using AudioRouter.Core.Storage;
using AudioRouter.Localization;
using AudioRouter.Services;

namespace AudioRouter;

public partial class App : Application
{
    private SingleInstance? _single;
    private ConfigService? _config;
    private RoutingEngine? _engine;
    private MainWindow? _window;
    private TrayService? _tray;
    private bool _exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        _single = new SingleInstance();
        if (!_single.IsFirst)
        {
            SingleInstance.SignalExisting();
            Shutdown();
            return;
        }

        _single.ActivationRequested += () => Dispatcher.BeginInvoke(new Action(ShowMainWindow));

        _config = new ConfigService();
        Loc.Instance.SetPreference(_config.GetSettingsSnapshot().Language);
        ThemeService.ApplySystemTheme();

        var settings = _config.GetSettingsSnapshot();
        AutoStartService.Apply(settings.StartWithWindows, settings.StartMinimizedToTray);

        _engine = new RoutingEngine(_config);
        _engine.Start();

        _window = new MainWindow(_config, _engine, () => _exiting);
        MainWindow = _window;

        _tray = new TrayService(_config, _engine, ShowMainWindow, ExitApp);

        if (!e.Args.Contains("--tray"))
        {
            _window.Show();
            _window.Activate();
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        FileLog.Error("Unhandled UI exception", e.Exception);
        e.Handled = true;
    }

    private void ShowMainWindow()
    {
        _window?.ShowFromTray();
    }

    private void ExitApp()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        _window?.Close();
        _tray?.Dispose();
        _engine?.Dispose();
        _single?.Dispose();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _engine?.Dispose();
        _single?.Dispose();
        base.OnExit(e);
    }
}
