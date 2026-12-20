using System.ComponentModel;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using AudioRouter.Core.Routing;
using AudioRouter.Core.Storage;
using AudioRouter.Localization;
using AudioRouter.Services;
using AudioRouter.Views;

namespace AudioRouter;

public partial class MainWindow : Window
{
    private readonly ConfigService _config;
    private readonly RoutingEngine _engine;
    private readonly Func<bool> _isExiting;
    private readonly RulesPage _rulesPage;
    private readonly MixerPage _mixerPage;
    private readonly DevicesPage _devicesPage;
    private readonly SettingsPage _settingsPage;
    private readonly DispatcherTimer _statusTimer;
    private IPage? _activePage;

    public MainWindow(ConfigService config, RoutingEngine engine, Func<bool> isExiting)
    {
        _config = config;
        _engine = engine;
        _isExiting = isExiting;

        InitializeComponent();

        LogoImage.Source = IconService.GetAppIcon();
        Icon = IconService.GetAppIcon();
        VersionText.Text = "v" + (Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0");

        _rulesPage = new RulesPage(config, engine);
        _mixerPage = new MixerPage(config, engine);
        _devicesPage = new DevicesPage(config, engine);
        _settingsPage = new SettingsPage(config, engine);

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _statusTimer.Tick += (_, _) => UpdateStatus();
        _statusTimer.Start();

        Loc.Instance.PropertyChanged += OnLocChanged;
        IsVisibleChanged += (_, _) => UpdateUiActive();
        StateChanged += (_, _) => UpdateUiActive();
        Closing += OnClosing;
        Loaded += (_, _) =>
        {
            NavRules.IsChecked = true;
            UpdateStatus();
        };

        UpdateStatus();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowTheme.Apply(this);
    }

    public void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    private void OnLocChanged(object? sender, PropertyChangedEventArgs e)
    {
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        var snapshot = _engine.GetSnapshot();
        var unavailable = !snapshot.PolicyAvailable && !string.IsNullOrEmpty(snapshot.PolicyError);
        var paused = snapshot.Paused;

        StatusText.Text = unavailable
            ? Loc.Instance["Status_Unavailable"]
            : paused ? Loc.Instance["Status_Paused"] : Loc.Instance["Status_Running"];
        StatusDot.Fill = (Brush)FindResource(unavailable ? "DangerBrush" : paused ? "WarningBrush" : "SuccessBrush");
        PauseButton.Content = paused ? Loc.Instance["Status_Resume"] : Loc.Instance["Status_Pause"];
        PauseButton.IsEnabled = !unavailable;
        Title = Loc.Instance["AppName"];
    }

    private void PauseButton_Click(object sender, RoutedEventArgs e)
    {
        _engine.SetPaused(!_engine.IsPaused);
        _engine.RequestRefresh();
        UpdateStatus();
    }

    private void NavRules_Checked(object sender, RoutedEventArgs e) => Navigate(_rulesPage);

    private void NavMixer_Checked(object sender, RoutedEventArgs e) => Navigate(_mixerPage);

    private void NavDevices_Checked(object sender, RoutedEventArgs e) => Navigate(_devicesPage);

    private void NavSettings_Checked(object sender, RoutedEventArgs e) => Navigate(_settingsPage);

    private void Navigate(IPage page)
    {
        if (_activePage == page)
        {
            return;
        }

        _activePage?.Deactivate();
        _activePage = page;
        PageHost.Content = page;
        page.Activate();
    }

    private void UpdateUiActive()
    {
        _engine.SetUiActive(IsVisible && WindowState != WindowState.Minimized);
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_isExiting())
        {
            _statusTimer.Stop();
            Loc.Instance.PropertyChanged -= OnLocChanged;
            _activePage?.Deactivate();
            return;
        }

        e.Cancel = true;
        Hide();
    }
}
