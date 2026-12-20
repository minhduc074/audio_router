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

public partial class MixerPage : UserControl, IPage
{
    private readonly ConfigService _config;
    private readonly RoutingEngine _engine;
    private readonly DispatcherTimer _timer;
    private readonly Dictionary<(uint Pid, AudioFlow Flow), MixerItemViewModel> _rows = new();
    private readonly ObservableCollection<MixerItemViewModel> _outputRows = new();
    private readonly ObservableCollection<MixerItemViewModel> _inputRows = new();

    public MixerPage(ConfigService config, RoutingEngine engine)
    {
        _config = config;
        _engine = engine;
        InitializeComponent();
        OutputList.ItemsSource = _outputRows;
        InputList.ItemsSource = _inputRows;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _timer.Tick += (_, _) => Refresh();
    }

    public void Activate()
    {
        _timer.Start();
        Refresh();
    }

    public void Deactivate()
    {
        _timer.Stop();
    }

    private void Refresh()
    {
        var snapshot = _engine.GetSnapshot();
        var settings = _config.GetSettingsSnapshot();
        var signature = Loc.Instance.Lang + "|" +
                        string.Join(";", snapshot.Devices.Select(d => $"{d.Flow}:{d.Id}:{d.Name}:{d.IsDefault}"));
        var live = new HashSet<(uint Pid, AudioFlow Flow)>();

        foreach (var view in snapshot.Sessions)
        {
            var key = (view.Pid, view.Flow);
            live.Add(key);
            if (!_rows.TryGetValue(key, out var vm))
            {
                vm = new MixerItemViewModel(view.Pid, view.Flow);
                vm.VolumeRequested += (item, volume) => _engine.SetVolume(item.Pid, item.Flow, volume);
                vm.MuteRequested += (item, muted) => _engine.SetMute(item.Pid, item.Flow, muted);
                vm.DeviceRequested += OnDeviceRequested;
                _rows[key] = vm;
                if (view.Flow == AudioFlow.Render)
                {
                    _outputRows.Add(vm);
                }
                else
                {
                    _inputRows.Add(vm);
                }
            }

            vm.Update(view, snapshot.Devices, signature, settings.ShowPeaks);
        }

        foreach (var key in _rows.Keys.Where(k => !live.Contains(k)).ToList())
        {
            var vm = _rows[key];
            _rows.Remove(key);
            if (vm.Flow == AudioFlow.Render)
            {
                _outputRows.Remove(vm);
            }
            else
            {
                _inputRows.Remove(vm);
            }
        }

        EmptyOutput.Visibility = _outputRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyInput.Visibility = _inputRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnDeviceRequested(MixerItemViewModel vm, DeviceChoice choice)
    {
        var snapshot = _engine.GetSnapshot();
        var view = snapshot.Sessions.FirstOrDefault(s => s.Pid == vm.Pid && s.Flow == vm.Flow);
        if (view is null)
        {
            return;
        }

        QuickRoute.SetDevice(_config, view, vm.Flow, choice.Id, choice.Id is null ? null : choice.Name);
        _engine.RequestRefresh();
    }

    private void Mute_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is MixerItemViewModel vm)
        {
            vm.RequestToggleMute();
        }
    }
}
