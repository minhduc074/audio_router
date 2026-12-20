using AudioRouter.Core.Audio;

namespace AudioRouter.Core.Models;

public sealed class AudioDeviceInfo
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public AudioFlow Flow { get; init; }
    public bool IsDefault { get; init; }
    public float MasterVolume { get; set; } = 1f;
    public bool MasterMuted { get; set; }
}

public sealed class DeviceSnapshot
{
    public static readonly DeviceSnapshot Empty = new(Array.Empty<AudioDeviceInfo>(), null, null);

    public DeviceSnapshot(IReadOnlyList<AudioDeviceInfo> devices, string? defaultRenderId, string? defaultCaptureId)
    {
        Devices = devices;
        DefaultRenderId = defaultRenderId;
        DefaultCaptureId = defaultCaptureId;
    }

    public IReadOnlyList<AudioDeviceInfo> Devices { get; }
    public string? DefaultRenderId { get; }
    public string? DefaultCaptureId { get; }

    public IReadOnlyList<AudioDeviceInfo> ForFlow(AudioFlow flow) => Devices.Where(d => d.Flow == flow).ToList();

    public AudioDeviceInfo? Find(string? id, AudioFlow flow)
    {
        if (string.IsNullOrEmpty(id))
        {
            return null;
        }

        return Devices.FirstOrDefault(d => d.Flow == flow && string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    public string? DefaultFor(AudioFlow flow) => flow == AudioFlow.Render ? DefaultRenderId : DefaultCaptureId;
}

public sealed class AppSessionView
{
    public uint Pid { get; init; }
    public AudioFlow Flow { get; init; }
    public string ExeName { get; init; } = string.Empty;
    public string ExePath { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public bool IsActive { get; init; }
    public bool IsSystem { get; init; }
    public string ActualDeviceId { get; init; } = string.Empty;
    public string ActualDeviceName { get; init; } = string.Empty;
    public float Peak { get; init; }
    public float Volume { get; init; }
    public bool Muted { get; init; }
    public string? RuleId { get; init; }
    public string? RuleName { get; init; }
    public string? TargetDeviceId { get; init; }
    public string? TargetDeviceName { get; init; }
    public bool TargetDevicePresent { get; init; }
}

public sealed class RuleStatusView
{
    public string RuleId { get; init; } = string.Empty;
    public int MatchedApps { get; init; }
    public bool OutputDevicePresent { get; init; }
    public bool InputDevicePresent { get; init; }
}

public sealed class EngineSnapshot
{
    public static readonly EngineSnapshot Empty = new();

    public IReadOnlyList<AudioDeviceInfo> Devices { get; init; } = Array.Empty<AudioDeviceInfo>();
    public IReadOnlyList<AppSessionView> Sessions { get; init; } = Array.Empty<AppSessionView>();
    public IReadOnlyList<RuleStatusView> Rules { get; init; } = Array.Empty<RuleStatusView>();
    public bool Paused { get; init; }
    public bool PolicyAvailable { get; init; }
    public string? PolicyError { get; init; }
    public DateTime UpdatedUtc { get; init; }
}
