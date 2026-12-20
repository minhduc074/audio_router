using System.ComponentModel;
using System.Windows;
using AudioRouter.Core.Audio;
using AudioRouter.Core.Models;
using AudioRouter.Localization;

namespace AudioRouter.ViewModels;

public sealed class DeviceItemViewModel : INotifyPropertyChanged
{
    private bool _suppress;
    private DateTime _userVolumeUntil = DateTime.MinValue;
    private string _name = string.Empty;
    private string _usedByText = string.Empty;
    private bool _isDefault;
    private float _volumePercent;
    private bool _muted;
    private string _defaultBadge = string.Empty;

    public DeviceItemViewModel(string id, AudioFlow flow)
    {
        Id = id;
        Flow = flow;
    }

    public string Id { get; }

    public AudioFlow Flow { get; }

    public string Glyph => Flow == AudioFlow.Render ? "" : "";

    public event PropertyChangedEventHandler? PropertyChanged;

    public Action<DeviceItemViewModel, float>? VolumeRequested;

    public Action<DeviceItemViewModel, bool>? MuteRequested;

    public string Name
    {
        get => _name;
        private set
        {
            if (_name == value)
            {
                return;
            }

            _name = value;
            Raise(nameof(Name));
        }
    }

    public bool IsDefault
    {
        get => _isDefault;
        private set
        {
            if (_isDefault == value)
            {
                return;
            }

            _isDefault = value;
            Raise(nameof(IsDefault));
            Raise(nameof(DefaultVisibility));
        }
    }

    public string DefaultBadge
    {
        get => _defaultBadge;
        private set
        {
            if (_defaultBadge == value)
            {
                return;
            }

            _defaultBadge = value;
            Raise(nameof(DefaultBadge));
        }
    }

    public Visibility DefaultVisibility => IsDefault ? Visibility.Visible : Visibility.Collapsed;

    public string UsedByText
    {
        get => _usedByText;
        private set
        {
            if (_usedByText == value)
            {
                return;
            }

            _usedByText = value;
            Raise(nameof(UsedByText));
            Raise(nameof(UsedByVisibility));
        }
    }

    public Visibility UsedByVisibility => string.IsNullOrEmpty(UsedByText) ? Visibility.Collapsed : Visibility.Visible;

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
            Raise(nameof(VolumeText));
            if (_suppress)
            {
                return;
            }

            _userVolumeUntil = DateTime.UtcNow.AddSeconds(1.5);
            VolumeRequested?.Invoke(this, (float)(clamped / 100.0));
        }
    }

    public string VolumeText => $"{Math.Round(_volumePercent)}%";

    public bool Muted => _muted;

    public string MuteGlyph => _muted ? "" : "";

    public string MuteTooltip => Loc.Instance[_muted ? "Mixer_Unmute" : "Mixer_Mute"];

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

    public void Update(AudioDeviceInfo device, string usedByText)
    {
        Name = device.Name;
        IsDefault = device.IsDefault;
        DefaultBadge = Loc.Instance["Devices_Default"];
        UsedByText = usedByText;

        if (DateTime.UtcNow >= _userVolumeUntil)
        {
            var percent = (float)(device.MasterVolume * 100.0);
            if (Math.Abs(percent - _volumePercent) > 0.5f)
            {
                _suppress = true;
                _volumePercent = percent;
                _suppress = false;
                Raise(nameof(VolumePercent));
                Raise(nameof(VolumeText));
            }
        }

        SetMutedOptimistic(device.MasterMuted);
    }

    private void Raise(string name)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
