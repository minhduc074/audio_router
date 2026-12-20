using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AudioRouter.Core.Audio;
using AudioRouter.Core.Models;
using AudioRouter.Core.Routing;
using AudioRouter.Core.Storage;
using AudioRouter.Localization;
using AudioRouter.ViewModels;

namespace AudioRouter.Views;

public partial class DevicesPage : UserControl, IPage
{
    private readonly ConfigService _config;
    private readonly RoutingEngine _engine;
    private readonly DispatcherTimer _timer;
    private readonly Dictionary<string, DeviceItemViewModel> _rows = new(StringComparer.OrdinalIgnoreCase);
    private readonly ObservableCollection<DeviceItemViewModel> _outputRows = new();
    private readonly ObservableCollection<DeviceItemViewModel> _inputRows = new();

    public DevicesPage(ConfigService config, RoutingEngine engine)
    {
        _config = config;
        _engine = engine;
        InitializeComponent();
        OutputList.ItemsSource = _outputRows;
        InputList.ItemsSource = _inputRows;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _timer.Tick += (_, _) => Refresh();
    }

    public void Activate()
    {
        Refresh();
        _timer.Start();
    }

    public void Deactivate()
    {
        _timer.Stop();
    }

    private void Refresh()
    {
        var snapshot = _engine.GetSnapshot();
        var rules = _config.GetRulesSnapshot();

        var usedBy = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in rules)
        {
            if (!rule.Enabled)
            {
                continue;
            }

            AddUsage(usedBy, rule.OutputDeviceId, rule.DisplayName);
            AddUsage(usedBy, rule.InputDeviceId, rule.DisplayName);
        }

        var live = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var device in snapshot.Devices)
        {
            live.Add(device.Id);
            if (!_rows.TryGetValue(device.Id, out var vm))
            {
                vm = new DeviceItemViewModel(device.Id, device.Flow);
                vm.VolumeRequested += (item, volume) => _engine.SetDeviceVolume(item.Id, volume);
                vm.MuteRequested += (item, muted) => _engine.SetDeviceMuted(item.Id, muted);
                _rows[device.Id] = vm;
                (device.Flow == AudioFlow.Render ? _outputRows : _inputRows).Add(vm);
            }

            var used = usedBy.TryGetValue(device.Id, out var names) ? string.Join(", ", names) : string.Empty;
            var usedText = used.Length == 0 ? string.Empty : Loc.Instance.Format("Devices_UsedBy", used);
            vm.Update(device, usedText);
        }

        foreach (var key in _rows.Keys.Where(k => !live.Contains(k)).ToList())
        {
            var vm = _rows[key];
            _rows.Remove(key);
            _outputRows.Remove(vm);
            _inputRows.Remove(vm);
        }

        EmptyOutput.Visibility = _outputRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyInput.Visibility = _inputRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Mute_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is DeviceItemViewModel vm)
        {
            vm.RequestToggleMute();
        }
    }

    private static void AddUsage(Dictionary<string, List<string>> map, string? deviceId, string ruleName)
    {
        if (string.IsNullOrEmpty(deviceId))
        {
            return;
        }

        if (!map.TryGetValue(deviceId, out var list))
        {
            map[deviceId] = list = new List<string>();
        }

        if (!list.Contains(ruleName))
        {
            list.Add(ruleName);
        }
    }
}
