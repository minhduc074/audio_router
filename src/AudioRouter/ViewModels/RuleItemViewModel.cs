using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using AudioRouter.Core.Models;
using AudioRouter.Localization;
using AudioRouter.Services;

namespace AudioRouter.ViewModels;

public sealed class RuleItemViewModel : INotifyPropertyChanged
{
    private RuleStatusView? _status;

    public RuleItemViewModel(RoutingRule rule)
    {
        Rule = rule;
    }

    public RoutingRule Rule { get; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool Enabled => Rule.Enabled;

    public string Title => Rule.DisplayName;

    public string AppsText => string.Join(", ", Rule.Apps.Select(a => string.IsNullOrEmpty(a.ExeName) ? a.DisplayName : a.ExeName));

    public ImageSource? Icon => IconService.GetExeIcon(Rule.Apps.FirstOrDefault()?.ExePath);

    public string OutputText => Rule.OutputDeviceId is null
        ? Loc.Instance["Rules_SystemDefault"]
        : string.IsNullOrEmpty(Rule.OutputDeviceName) ? Rule.OutputDeviceId : Rule.OutputDeviceName;

    public string InputText => Loc.Instance["Rules_Mic"] + ": " + (Rule.InputDeviceId is null
        ? Loc.Instance["Rules_SystemDefault"]
        : string.IsNullOrEmpty(Rule.InputDeviceName) ? Rule.InputDeviceId : Rule.InputDeviceName);

    public Visibility InputVisibility => string.IsNullOrEmpty(Rule.InputDeviceId) ? Visibility.Collapsed : Visibility.Visible;

    public string ExtraText
    {
        get
        {
            var parts = new List<string>();
            if (Rule.Volume is float volume)
            {
                parts.Add($"{Loc.Instance["Rules_Volume"]}: {Math.Round(volume * 100)}%");
            }

            if (Rule.Muted == true)
            {
                parts.Add(Loc.Instance["Rules_Muted"]);
            }

            return string.Join(" · ", parts);
        }
    }

    public Visibility ExtraVisibility => ExtraText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    public string MatchedText => Loc.Instance.Format("Rules_ActiveApps", _status?.MatchedApps ?? 0);

    public Visibility MatchedVisibility => (_status?.MatchedApps ?? 0) > 0 ? Visibility.Visible : Visibility.Collapsed;

    public string WarningText
    {
        get
        {
            if (_status is null)
            {
                return string.Empty;
            }

            var missingOutput = Rule.OutputDeviceId is not null && !_status.OutputDevicePresent;
            var missingInput = Rule.InputDeviceId is not null && !_status.InputDevicePresent;
            return missingOutput || missingInput ? Loc.Instance["Rules_DeviceMissing"] : string.Empty;
        }
    }

    public Visibility WarningVisibility => WarningText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    public void UpdateLive(RuleStatusView? status)
    {
        var matchedChanged = (status?.MatchedApps ?? 0) != (_status?.MatchedApps ?? 0);
        var presentChanged = status is not null && _status is not null &&
                             (status.OutputDevicePresent != _status.OutputDevicePresent || status.InputDevicePresent != _status.InputDevicePresent);
        var firstStatus = _status is null && status is not null;
        _status = status;

        if (matchedChanged)
        {
            Raise(nameof(MatchedText));
            Raise(nameof(MatchedVisibility));
        }

        if (matchedChanged || presentChanged || firstStatus)
        {
            Raise(nameof(WarningText));
            Raise(nameof(WarningVisibility));
        }
    }

    private void Raise(string name)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
