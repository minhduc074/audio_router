using AudioRouter.Core.Audio;

namespace AudioRouter.Core.Models;

public sealed class AppRef
{
    public string ExeName { get; set; } = string.Empty;
    public string ExePath { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;

    public AppRef Clone() => new()
    {
        ExeName = ExeName,
        ExePath = ExePath,
        DisplayName = DisplayName,
    };
}

public sealed class RoutingRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public List<AppRef> Apps { get; set; } = new();
    public string? OutputDeviceId { get; set; }
    public string OutputDeviceName { get; set; } = string.Empty;
    public string? InputDeviceId { get; set; }
    public string InputDeviceName { get; set; } = string.Empty;
    public float? Volume { get; set; }
    public bool? Muted { get; set; }

    public RoutingRule Clone() => new()
    {
        Id = Id,
        Name = Name,
        Enabled = Enabled,
        Apps = Apps.Select(a => a.Clone()).ToList(),
        OutputDeviceId = OutputDeviceId,
        OutputDeviceName = OutputDeviceName,
        InputDeviceId = InputDeviceId,
        InputDeviceName = InputDeviceName,
        Volume = Volume,
        Muted = Muted,
    };

    public string DisplayName => !string.IsNullOrWhiteSpace(Name)
        ? Name
        : Apps.Count > 0
            ? (string.IsNullOrWhiteSpace(Apps[0].DisplayName) ? Apps[0].ExeName : Apps[0].DisplayName)
            : Id;
}

public sealed class AppSettings
{
    public string Language { get; set; } = "system";
    public bool StartWithWindows { get; set; }
    public bool StartMinimizedToTray { get; set; }
    public bool ResetRoutesOnExit { get; set; }
    public int SafetySweepMinutes { get; set; } = 5;
    public bool ShowPeaks { get; set; } = true;

    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}
