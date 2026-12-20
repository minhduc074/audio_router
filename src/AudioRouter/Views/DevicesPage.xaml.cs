using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AudioRouter.Core.Audio;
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
    private string _signature = string.Empty;

    public DevicesPage(ConfigService config, RoutingEngine engine)
    {
        _config = config;
        _engine = engine;
        InitializeComponent();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _timer.Tick += (_, _) => Refresh();
    }

    public void Activate()
    {
        _signature = string.Empty;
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

        var signature = Loc.Instance.Lang + "||" +
                        string.Join(";", snapshot.Devices.Select(d => $"{d.Flow}:{d.Id}:{d.Name}:{d.IsDefault}")) + "||" +
                        string.Join(";", usedBy.OrderBy(kv => kv.Key).SelectMany(kv => kv.Value.Select(v => kv.Key + "=" + v)));
        if (signature == _signature)
        {
            return;
        }

        _signature = signature;

        var output = new List<DeviceItemViewModel>();
        var input = new List<DeviceItemViewModel>();
        foreach (var device in snapshot.Devices)
        {
            var used = usedBy.TryGetValue(device.Id, out var names) ? string.Join(", ", names) : string.Empty;
            var item = new DeviceItemViewModel
            {
                Name = device.Name,
                Id = device.Id,
                Glyph = device.Flow == AudioFlow.Render ? "\uE7F8" : "\uE720",
                IsDefault = device.IsDefault,
                DefaultBadge = Loc.Instance["Devices_Default"],
                UsedByText = used.Length == 0 ? string.Empty : Loc.Instance.Format("Devices_UsedBy", used),
            };
            (device.Flow == AudioFlow.Render ? output : input).Add(item);
        }

        OutputList.ItemsSource = output;
        InputList.ItemsSource = input;
        EmptyOutput.Visibility = output.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyInput.Visibility = input.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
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
