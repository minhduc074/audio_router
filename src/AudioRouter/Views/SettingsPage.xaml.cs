using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AudioRouter.Core.Audio;
using AudioRouter.Core.Routing;
using AudioRouter.Core.Storage;
using AudioRouter.Localization;
using AudioRouter.Services;
using AudioRouter.ViewModels;

namespace AudioRouter.Views;

public partial class SettingsPage : UserControl, IPage
{
    private static readonly int[] SweepMinutes = { 1, 3, 5, 10, 15 };

    private readonly ConfigService _config;
    private readonly RoutingEngine _engine;
    private readonly DispatcherTimer _timer;
    private bool _loading = true;

    public SettingsPage(ConfigService config, RoutingEngine engine)
    {
        _config = config;
        _engine = engine;
        InitializeComponent();

        PopulateCombos();
        LoadSettings();

        LanguageCombo.SelectionChanged += Language_Changed;
        SweepCombo.SelectionChanged += Sweep_Changed;
        _loading = false;

        Loc.Instance.PropertyChanged += OnLocChanged;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000) };
        _timer.Tick += (_, _) => RefreshDynamic();
        RefreshDynamic();
    }

    public void Activate()
    {
        LoadSettings();
        PopulateCombos();
        RefreshDynamic();
        _timer.Start();
    }

    public void Deactivate()
    {
        _timer.Stop();
    }

    private void OnLocChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => OnLocChanged(sender, e)));
            return;
        }

        _loading = true;
        PopulateCombos();
        LoadSettings();
        _loading = false;
        RefreshDynamic();
    }

    private void PopulateCombos()
    {
        var languageIndex = LanguageCombo.SelectedIndex;
        var sweepIndex = SweepCombo.SelectedIndex;

        LanguageCombo.ItemsSource = new List<DeviceChoice>
        {
            new() { Id = "system", Label = Loc.Instance["Settings_LanguageSystem"] },
            new() { Id = "vi", Label = Loc.Instance["Settings_LanguageVi"] },
            new() { Id = "en", Label = Loc.Instance["Settings_LanguageEn"] },
        };

        SweepCombo.ItemsSource = SweepMinutes
            .Select(m => new DeviceChoice { Id = m.ToString(), Label = Loc.Instance.Format("Settings_Minutes", m) })
            .ToList();

        LanguageCombo.SelectedIndex = languageIndex;
        SweepCombo.SelectedIndex = sweepIndex;
    }

    private void LoadSettings()
    {
        var settings = _config.GetSettingsSnapshot();
        var wasLoading = _loading;
        _loading = true;

        LanguageCombo.SelectedIndex = settings.Language switch
        {
            "vi" => 1,
            "en" => 2,
            _ => 0,
        };
        SweepCombo.SelectedIndex = Array.IndexOf(SweepMinutes, settings.SafetySweepMinutes) is var index and >= 0 ? index : 2;
        StartWithWindowsCheck.IsChecked = settings.StartWithWindows;
        StartMinimizedCheck.IsChecked = settings.StartMinimizedToTray;
        ShowPeaksCheck.IsChecked = settings.ShowPeaks;
        ResetOnExitCheck.IsChecked = settings.ResetRoutesOnExit;

        _loading = wasLoading;
    }

    private void RefreshDynamic()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
        AboutText.Text = Loc.Instance.Format("Settings_AboutText", version);
        OpenConfigButton.Content = Loc.Instance["Settings_OpenConfig"];
        OpenLogsButton.Content = Loc.Instance["Settings_OpenLogs"];

        var snapshot = _engine.GetSnapshot();
        if (snapshot.PolicyAvailable)
        {
            PolicyStatusText.Text = Loc.Instance["Settings_PolicyOk"];
        }
        else
        {
            var error = string.IsNullOrWhiteSpace(snapshot.PolicyError) ? string.Empty : $" — {snapshot.PolicyError}";
            PolicyStatusText.Text = Loc.Instance["Settings_PolicyFail"] + error;
        }
    }

    private void Language_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || LanguageCombo.SelectedItem is not DeviceChoice choice || choice.Id is null)
        {
            return;
        }

        var language = choice.Id;
        _config.UpdateSettings(s => s.Language = language);
        Loc.Instance.SetPreference(language);
    }

    private void Sweep_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || SweepCombo.SelectedItem is not DeviceChoice choice || choice.Id is null)
        {
            return;
        }

        var minutes = int.Parse(choice.Id);
        _config.UpdateSettings(s => s.SafetySweepMinutes = minutes);
        _engine.RequestRefresh();
    }

    private void Settings_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        _config.UpdateSettings(s =>
        {
            s.StartWithWindows = StartWithWindowsCheck.IsChecked == true;
            s.StartMinimizedToTray = StartMinimizedCheck.IsChecked == true;
            s.ShowPeaks = ShowPeaksCheck.IsChecked == true;
            s.ResetRoutesOnExit = ResetOnExitCheck.IsChecked == true;
        });

        var settings = _config.GetSettingsSnapshot();
        AutoStartService.Apply(settings.StartWithWindows, settings.StartMinimizedToTray);
        _engine.RequestRefresh();
    }

    private void OpenConfig_Click(object sender, RoutedEventArgs e)
    {
        OpenFolder(_config.DataDirectory);
    }

    private void OpenLogs_Click(object sender, RoutedEventArgs e)
    {
        OpenFolder(FileLog.LogDirectory);
    }

    private static void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            FileLog.Warn($"Open folder failed: {ex.Message}");
        }
    }
}
