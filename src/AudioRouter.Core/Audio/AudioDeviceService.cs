using AudioRouter.Core.Models;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace AudioRouter.Core.Audio;

// Enumerates active endpoints and watches for device topology / default changes.
// Must be created and used on the engine thread; notification callbacks only flip a dirty flag.
public sealed class AudioDeviceService : IDisposable, IMMNotificationClient
{
    private readonly MMDeviceEnumerator _enumerator;
    private int _dirty = 1;
    private bool _disposed;

    public AudioDeviceService()
    {
        _enumerator = new MMDeviceEnumerator();
        _enumerator.RegisterEndpointNotificationCallback(this);
    }

    public bool ConsumeDirty() => Interlocked.Exchange(ref _dirty, 0) != 0;

    public void MarkDirty() => Interlocked.Exchange(ref _dirty, 1);

    public DeviceSnapshot Refresh()
    {
        var devices = new List<AudioDeviceInfo>();
        var defaultRender = TryGetDefault(DataFlow.Render);
        var defaultCapture = TryGetDefault(DataFlow.Capture);

        Collect(devices, AudioFlow.Render, DataFlow.Render, defaultRender);
        Collect(devices, AudioFlow.Capture, DataFlow.Capture, defaultCapture);

        return new DeviceSnapshot(devices, defaultRender, defaultCapture);
    }

    private void Collect(List<AudioDeviceInfo> into, AudioFlow flow, DataFlow dataFlow, string? defaultId)
    {
        try
        {
            foreach (var device in _enumerator.EnumerateAudioEndPoints(dataFlow, DeviceState.Active))
            {
                using (device)
                {
                    try
                    {
                        var id = device.ID;
                        var name = device.FriendlyName;
                        into.Add(new AudioDeviceInfo
                        {
                            Id = id,
                            Name = name,
                            Flow = flow,
                            IsDefault = string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase),
                        });
                    }
                    catch
                    {
                        // endpoint vanished while enumerating
                    }
                }
            }
        }
        catch (Exception ex)
        {
            FileLog.Warn($"Enumerate {flow} endpoints failed: {ex.Message}");
        }
    }

    private string? TryGetDefault(DataFlow flow)
    {
        try
        {
            using var device = _enumerator.GetDefaultAudioEndpoint(flow, Role.Multimedia);
            return device.ID;
        }
        catch
        {
            return null;
        }
    }

    void IMMNotificationClient.OnDeviceStateChanged(string deviceId, DeviceState newState) => MarkDirty();

    void IMMNotificationClient.OnDeviceAdded(string pwstrDeviceId) => MarkDirty();

    void IMMNotificationClient.OnDeviceRemoved(string deviceId) => MarkDirty();

    void IMMNotificationClient.OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId) => MarkDirty();

    void IMMNotificationClient.OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key)
    {
        // Name/icon changes are cosmetic; ignore to avoid refresh churn.
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _enumerator.UnregisterEndpointNotificationCallback(this);
        }
        catch
        {
            // ignore
        }

        _enumerator.Dispose();
    }
}
