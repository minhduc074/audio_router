using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using AudioRouter.Core.Audio;
using AudioRouter.Core.Models;
using AudioRouter.Core.Routing;
using AudioRouter.Core.Storage;
using AudioRouter.Localization;
using AudioRouter.ViewModels;
using WinForms = System.Windows.Forms;

namespace AudioRouter.Views;

public partial class RuleEditorDialog : Window
{
    private readonly ConfigService _config;
    private readonly RoutingEngine _engine;
    private readonly RoutingRule? _existing;
    private readonly ObservableCollection<AppChipViewModel> _chips = new();
    private readonly List<AppChoice> _appChoices = new();

    public RuleEditorDialog(ConfigService config, RoutingEngine engine, RoutingRule? existing)
    {
        _config = config;
        _engine = engine;
        _existing = existing;

        InitializeComponent();
        AppsList.ItemsSource = _chips;

        TitleText.Text = Loc.Instance[existing is null ? "Editor_Title_New" : "Editor_Title_Edit"];
        NameLabel.Text = Loc.Instance["Editor_Name"];
        NameHint.Text = Loc.Instance["Editor_NameHint"];
        AppsLabel.Text = Loc.Instance["Editor_Apps"];
        OutputLabel.Text = Loc.Instance["Editor_Output"];
        InputLabel.Text = Loc.Instance["Editor_Input"];
        AddAppButton.Content = Loc.Instance["Editor_AddAppButton"];
        BrowseButton.Content = Loc.Instance["Editor_Browse"];
        VolumeCheck.Content = Loc.Instance["Editor_VolumeOverride"];
        MuteCheck.Content = Loc.Instance["Editor_MuteOverride"];
        CancelButton.Content = Loc.Instance["Editor_Cancel"];
        SaveButton.Content = Loc.Instance["Editor_Save"];
        NoAppsText.Text = Loc.Instance["Editor_NoApps"];

        NameBox.Text = existing?.Name ?? string.Empty;
        if (existing is not null)
        {
            foreach (var app in existing.Apps)
            {
                _chips.Add(new AppChipViewModel(app.Clone()));
            }
        }

        var snapshot = _engine.GetSnapshot();
        var outputChoices = BuildDeviceChoices(snapshot.Devices, AudioFlow.Render);
        var inputChoices = BuildDeviceChoices(snapshot.Devices, AudioFlow.Capture);
        OutputCombo.ItemsSource = outputChoices;
        InputCombo.ItemsSource = inputChoices;
        OutputCombo.SelectedItem = outputChoices.FirstOrDefault(c => string.Equals(c.Id, existing?.OutputDeviceId, StringComparison.OrdinalIgnoreCase)) ?? outputChoices[0];
        InputCombo.SelectedItem = inputChoices.FirstOrDefault(c => string.Equals(c.Id, existing?.InputDeviceId, StringComparison.OrdinalIgnoreCase)) ?? inputChoices[0];

        VolumeCheck.IsChecked = existing?.Volume is not null;
        VolumeSlider.Value = (existing?.Volume ?? 0.5f) * 100;
        VolumeSlider.IsEnabled = VolumeCheck.IsChecked == true;
        MuteCheck.IsChecked = existing?.Muted == true;
        VolumeCheck.Checked += (_, _) => VolumeSlider.IsEnabled = true;
        VolumeCheck.Unchecked += (_, _) => VolumeSlider.IsEnabled = false;
        VolumeSlider.ValueChanged += (_, _) => UpdateVolumeText();
        UpdateVolumeText();

        LoadAppChoices(snapshot);
        UpdateEmptyHint();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        AudioRouter.Services.WindowTheme.Apply(this);
    }

    private static List<DeviceChoice> BuildDeviceChoices(IReadOnlyList<AudioDeviceInfo> devices, AudioFlow flow)
    {
        var list = new List<DeviceChoice>
        {
            new() { Id = null, Label = Loc.Instance["Rules_SystemDefault"] },
        };
        foreach (var device in devices.Where(d => d.Flow == flow))
        {
            list.Add(new DeviceChoice
            {
                Id = device.Id,
                Name = device.Name,
                Label = device.Name + (device.IsDefault ? " (" + Loc.Instance["Devices_Default"] + ")" : string.Empty),
            });
        }

        return list;
    }

    private static readonly HashSet<string> IgnoredProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "ApplicationFrameHost.exe",
        "TextInputHost.exe",
        "ShellExperienceHost.exe",
        "SearchHost.exe",
        "StartMenuExperienceHost.exe",
        "RuntimeBroker.exe",
        "SystemSettings.exe",
        "LockApp.exe",
        "Widgets.exe",
        "PhoneExperienceHost.exe",
        "backgroundTaskHost.exe",
        "SearchApp.exe",
        "GameBar.exe",
        "GameBarFTServer.exe",
    };

    private void LoadAppChoices(EngineSnapshot snapshot)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sessionApps = new List<AppChoice>();
        var otherApps = new List<AppChoice>();

        void AddInfo(ProcessInfo info, bool hasSession)
        {
            if (string.IsNullOrEmpty(info.ExeName) || IgnoredProcesses.Contains(info.ExeName))
            {
                return;
            }

            var key = string.IsNullOrEmpty(info.ExePath) ? info.ExeName : info.ExePath;
            if (!seen.Add(key))
            {
                return;
            }

            var display = string.IsNullOrWhiteSpace(info.DisplayName) ? info.ExeName : info.DisplayName;
            var choice = new AppChoice
            {
                ExeName = info.ExeName,
                ExePath = info.ExePath,
                DisplayName = display,
                Label = $"{display}  ({info.ExeName})",
            };
            (hasSession ? sessionApps : otherApps).Add(choice);
        }

        foreach (var session in snapshot.Sessions)
        {
            if (session.IsSystem)
            {
                continue;
            }

            AddInfo(new ProcessInfo
            {
                Pid = session.Pid,
                ExeName = session.ExeName,
                ExePath = session.ExePath,
                DisplayName = session.DisplayName,
            }, hasSession: true);
        }

        foreach (var info in ProcessLookup.EnumerateWindowedProcesses())
        {
            AddInfo(info, hasSession: false);
        }

        _appChoices.AddRange(sessionApps.OrderBy(a => a.Label, StringComparer.CurrentCultureIgnoreCase));
        _appChoices.AddRange(otherApps.OrderBy(a => a.Label, StringComparer.CurrentCultureIgnoreCase));
        AppPicker.ItemsSource = _appChoices;
        if (_appChoices.Count > 0)
        {
            AppPicker.SelectedIndex = 0;
        }
    }

    private void AddApp(AppRef app)
    {
        var duplicate = _chips.Any(c =>
            string.Equals(c.Ref.ExeName, app.ExeName, StringComparison.OrdinalIgnoreCase) &&
            (string.IsNullOrEmpty(c.Ref.ExePath) || string.IsNullOrEmpty(app.ExePath) ||
             string.Equals(c.Ref.ExePath, app.ExePath, StringComparison.OrdinalIgnoreCase)));
        if (!duplicate)
        {
            _chips.Add(new AppChipViewModel(app));
        }

        UpdateEmptyHint();
    }

    private void AddApp_Click(object sender, RoutedEventArgs e)
    {
        if (AppPicker.SelectedItem is AppChoice choice)
        {
            AddApp(new AppRef
            {
                ExeName = choice.ExeName,
                ExePath = choice.ExePath,
                DisplayName = choice.DisplayName,
            });
        }
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new WinForms.OpenFileDialog
        {
            Filter = "Applications (*.exe)|*.exe",
            Title = Loc.Instance["Editor_Browse"],
            CheckFileExists = true,
        };
        if (dialog.ShowDialog() != WinForms.DialogResult.OK)
        {
            return;
        }

        var path = dialog.FileName;
        var exeName = Path.GetFileName(path);
        AddApp(new AppRef
        {
            ExeName = exeName,
            ExePath = path,
            DisplayName = ProcessLookup.DescribeFile(path, Path.GetFileNameWithoutExtension(path)),
        });
    }

    private void RemoveApp_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is AppChipViewModel chip)
        {
            _chips.Remove(chip);
            UpdateEmptyHint();
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_chips.Count == 0)
        {
            ErrorText.Text = Loc.Instance["Editor_NoApps"];
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        var output = OutputCombo.SelectedItem as DeviceChoice;
        var input = InputCombo.SelectedItem as DeviceChoice;
        var rule = new RoutingRule
        {
            Id = _existing?.Id ?? Guid.NewGuid().ToString("N"),
            Name = NameBox.Text.Trim(),
            Enabled = _existing?.Enabled ?? true,
            Apps = _chips.Select(c => c.Ref.Clone()).ToList(),
            OutputDeviceId = output?.Id,
            OutputDeviceName = output?.Id is null ? string.Empty : output.Name,
            InputDeviceId = input?.Id,
            InputDeviceName = input?.Id is null ? string.Empty : input.Name,
            Volume = VolumeCheck.IsChecked == true ? (float)Math.Round(VolumeSlider.Value / 100.0, 2) : null,
            Muted = MuteCheck.IsChecked == true ? true : null,
        };

        if (_existing is null)
        {
            _config.AddRule(rule);
        }
        else
        {
            _config.UpdateRule(rule);
        }

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void UpdateVolumeText()
    {
        VolumeValue.Text = $"{Math.Round(VolumeSlider.Value)}%";
    }

    private void UpdateEmptyHint()
    {
        NoAppsText.Visibility = _chips.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
