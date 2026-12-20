using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Media;
using AudioRouter.Core.Audio;
using AudioRouter.Core.Models;
using AudioRouter.Localization;
using AudioRouter.Services;

namespace AudioRouter.ViewModels;

public sealed class MixerItemViewModel : INotifyPropertyChanged
{
    private bool _suppress;
    private DateTime _userVolumeUntil = DateTime.MinValue;
    private string _displayName = string.Empty;
    private string _subtitle = string.Empty;
    private ImageSource? _icon;
    private bool _isActive;
    private float _peak;
    private float _volumePercent;
    private bool _muted;
    private bool _canRoute = true;
    private DeviceChoice? _selectedDevice;
    private string _deviceSignature = string.Empty;

    public MixerItemViewModel(uint pid, AudioFlow flow)
    {
        Pid = pid;
        Flow = flow;
    }

    public uint Pid { get; }

    public AudioFlow Flow { get; }

    public ObservableCollection<DeviceChoice> DeviceChoices { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    public Action<MixerItemViewModel, float>? VolumeRequested;

    public Action<MixerItemViewModel, bool>? MuteRequested;

    public Action<MixerItemViewModel, DeviceChoice>? DeviceRequested;

    public string DisplayName
    {
        get => _displayName;
        private set
        {
            if (_displayName == value)
            {
                return;
            }

            _displayName = value;
            Raise(nameof(DisplayName));
        }
    }

    public string Subtitle
    {
        get => _subtitle;
        private set
        {
            if (_subtitle == value)
            {
                return;
            }

            _subtitle = value;
            Raise(nameof(Subtitle));
        }
    }

    public ImageSource? Icon
    {
        get => _icon;
        private set
        {
            if (ReferenceEquals(_icon, value))
            {
                return;
            }

            _icon = value;
            Raise(nameof(Icon));
        }
    }

    public bool IsActive
    {
        get => _isActive;
        private set
        {
            if (_isActive == value)
            {
                return;
            }

            _isActive = value;
            Raise(nameof(IsActive));
        }
    }

    public float Peak
    {
        get => _peak;
        private set
        {
            if (Math.Abs(_peak - value) < 0.005f)
            {
                return;
            }

            _peak = value;
            Raise(nameof(Peak));
        }
    }

    public float VolumePercent
    {
        get => _volumePercent;
        set
        {
            var clamped = Math.Clamp(value, 0f, 100f);
            if (Math.Abs(clamped - _volumePercent) < 0.01f)
            {
                return;
            }

            _volumePercent = clamped;
            Raise(nameof(VolumePercent));
            if (_suppress)
            {
                return;
            }

            _userVolumeUntil = DateTime.UtcNow.AddSeconds(1.5);
            VolumeRequested?.Invoke(this, (float)(clamped / 100.0));
        }
    }

    public bool Muted => _muted;

    public string MuteGlyph => _muted ? "\uE74F" : "\uE767";

    public string MuteTooltip => Loc.Instance[_muted ? "Mixer_Unmute" : "Mixer_Mute"];

    public bool CanRoute
    {
        get => _canRoute;
        private set
        {
            if (_canRoute == value)
            {
                return;
            }

            _canRoute = value;
            Raise(nameof(CanRoute));
        }
    }

    public DeviceChoice? SelectedDevice
    {
        get => _selectedDevice;
        set
        {
            if (value is null || ReferenceEquals(_selectedDevice, value))
            {
                return;
            }

            _selectedDevice = value;
            Raise(nameof(SelectedDevice));
            if (_suppress)
            {
                return;
            }

            DeviceRequested?.Invoke(this, value);
        }
    }

    public void RequestToggleMute()
    {
        MuteRequested?.Invoke(this, !_muted);
        SetMutedOptimistic(!_muted);
    }

    public void SetMutedOptimistic(bool muted)
    {
        if (_muted == muted)
        {
            return;
        }

        _muted = muted;
        Raise(nameof(Muted));
        Raise(nameof(MuteGlyph));
        Raise(nameof(MuteTooltip));
    }

    public void Update(AppSessionView view, IReadOnlyList<AudioDeviceInfo> devices, string deviceSignature, bool showPeaks)
    {
        DisplayName = view.IsSystem
            ? Loc.Instance["Mixer_SystemSounds"]
            : string.IsNullOrWhiteSpace(view.DisplayName) ? view.ExeName : view.DisplayName;
        Icon = view.IsSystem ? IconService.GetAppIcon() : IconService.GetExeIcon(view.ExePath);
        IsActive = view.IsActive;
        CanRoute = !view.IsSystem;
        Peak = showPeaks ? Math.Clamp(view.Peak, 0f, 1f) : 0f;

        var parts = new List<string>();
        if (!view.IsSystem && !string.IsNullOrEmpty(view.ExeName))
        {
            parts.Add(view.ExeName);
        }

        var actualDiffers = view.TargetDeviceId is null ||
                            !string.Equals(view.TargetDeviceId, view.ActualDeviceId, StringComparison.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(view.ActualDeviceName) && actualDiffers)
        {
            parts.Add(Loc.Instance.Format(view.Flow == AudioFlow.Render ? "Mixer_Actual" : "Mixer_ActualInput", view.ActualDeviceName));
        }

        Subtitle = string.Join(" · ", parts);

        if (_deviceSignature != deviceSignature)
        {
            _deviceSignature = deviceSignature;
            _suppress = true;
            DeviceChoices.Clear();
            DeviceChoices.Add(new DeviceChoice { Id = null, Label = Loc.Instance["Rules_SystemDefault"] });
            foreach (var device in devices.Where(d => d.Flow == Flow))
            {
                DeviceChoices.Add(new DeviceChoice
                {
                    Id = device.Id,
                    Name = device.Name,
                    Label = device.Name + (device.IsDefault ? " (" + Loc.Instance["Devices_Default"] + ")" : string.Empty),
                });
            }

            _selectedDevice = DeviceChoices.FirstOrDefault(c => string.Equals(c.Id, view.TargetDeviceId, StringComparison.OrdinalIgnoreCase));
            _suppress = false;
            Raise(nameof(SelectedDevice));
        }
        else if (!string.Equals(_selectedDevice?.Id, view.TargetDeviceId, StringComparison.OrdinalIgnoreCase))
        {
            var match = DeviceChoices.FirstOrDefault(c => string.Equals(c.Id, view.TargetDeviceId, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                _suppress = true;
                _selectedDevice = match;
                _suppress = false;
                Raise(nameof(SelectedDevice));
            }
        }

        if (DateTime.UtcNow >= _userVolumeUntil)
        {
            var percent = (float)(view.Volume * 100.0);
            if (Math.Abs(percent - _volumePercent) > 0.5f)
            {
                _suppress = true;
                _volumePercent = percent;
                _suppress = false;
                Raise(nameof(VolumePercent));
            }
        }

        SetMutedOptimistic(view.Muted);
    }

    private void Raise(string name)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
