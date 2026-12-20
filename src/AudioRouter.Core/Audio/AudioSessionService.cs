using System.Diagnostics;
using AudioRouter.Core.Interop;
using AudioRouter.Core.Models;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace AudioRouter.Core.Audio;

public sealed class ProcessInfo
{
    public static readonly ProcessInfo System = new()
    {
        Pid = 0,
        ExeName = string.Empty,
        ExePath = string.Empty,
        DisplayName = "System Sounds",
    };

    public uint Pid { get; init; }
    public string ExeName { get; init; } = string.Empty;
    public string ExePath { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
}

public sealed class SessionHandle : IDisposable
{
    public uint Pid { get; init; }
    public AudioFlow Flow { get; init; }
    public string DeviceId { get; init; } = string.Empty;
    public string InstanceId { get; init; } = string.Empty;
    public AudioSessionControl Control { get; init; } = null!;

    public bool Active { get; internal set; }
    public float Peak { get; internal set; }
    public float Volume { get; internal set; }
    public bool Muted { get; internal set; }
    public bool Alive { get; internal set; } = true;

    internal void Refresh(bool samplePeak)
    {
        try
        {
            var state = Control.State;
            if (state == AudioSessionState.AudioSessionStateExpired)
            {
                Alive = false;
                return;
            }

            Active = state == AudioSessionState.AudioSessionStateActive;

            try
            {
                var volume = Control.SimpleAudioVolume;
                Volume = volume.Volume;
                Muted = volume.Mute;
            }
            catch
            {
                // volume interface can fail on dead endpoints
            }

            if (samplePeak)
            {
                try
                {
                    Peak = Control.AudioMeterInformation.MasterPeakValue;
                }
                catch
                {
                    Peak = 0;
                }
            }
            else
            {
                Peak = 0;
            }
        }
        catch
        {
            Alive = false;
        }
    }

    public void SetVolume(float volume)
    {
        try
        {
            var clamped = Math.Clamp(volume, 0f, 1f);
            Control.SimpleAudioVolume.Volume = clamped;
            Volume = clamped;
        }
        catch
        {
            // session disappeared
        }
    }

    public void SetMute(bool muted)
    {
        try
        {
            Control.SimpleAudioVolume.Mute = muted;
            Muted = muted;
        }
        catch
        {
            // session disappeared
        }
    }

    public void Dispose()
    {
        try
        {
            Control.Dispose();
        }
        catch
        {
            // ignore
        }
    }
}

// Owns live AudioSessionControl handles for all active endpoints. Handles are kept between
// scans (keyed by session instance id) so volume/mute/peak reads stay cheap.
public sealed class AudioSessionService : IDisposable
{
    private readonly MMDeviceEnumerator _enumerator = new();
    private readonly Dictionary<string, SessionHandle> _handles = new(StringComparer.Ordinal);
    private readonly Dictionary<uint, ProcessInfo> _processCache = new();
    private readonly List<SessionHandle> _snapshot = new();
    private bool _disposed;

    public IReadOnlyList<SessionHandle> Handles => _snapshot;

    public IReadOnlyList<SessionHandle> Scan(DeviceSnapshot devices, bool samplePeaks)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var dev in devices.Devices)
        {
            MMDevice? device = null;
            try
            {
                device = _enumerator.GetDevice(dev.Id);
            }
            catch
            {
                continue;
            }

            using (device)
            {
                try
                {
                    var manager = device.AudioSessionManager;
                    manager.RefreshSessions();
                    var sessions = manager.Sessions;
                    for (var i = 0; i < sessions.Count; i++)
                    {
                        AudioSessionControl? control = null;
                        try
                        {
                            control = sessions[i];
                            var state = control.State;
                            if (state == AudioSessionState.AudioSessionStateExpired)
                            {
                                control.Dispose();
                                continue;
                            }

                            var instanceId = control.GetSessionInstanceIdentifier;
                            if (string.IsNullOrEmpty(instanceId))
                            {
                                control.Dispose();
                                continue;
                            }

                            if (_handles.ContainsKey(instanceId))
                            {
                                control.Dispose();
                                seen.Add(instanceId);
                                continue;
                            }

                            var isSystem = false;
                            try
                            {
                                isSystem = control.IsSystemSoundsSession;
                            }
                            catch
                            {
                                // ignore
                            }

                            var pid = isSystem ? 0u : control.GetProcessID;
                            _handles[instanceId] = new SessionHandle
                            {
                                Pid = pid,
                                Flow = dev.Flow,
                                DeviceId = dev.Id,
                                InstanceId = instanceId,
                                Control = control,
                            };
                            seen.Add(instanceId);
                            control = null;
                        }
                        catch
                        {
                            // session vanished while enumerating
                        }
                        finally
                        {
                            control?.Dispose();
                        }
                    }
                }
                catch (Exception ex)
                {
                    FileLog.Warn($"Enumerate sessions on {dev.Name} failed: {ex.Message}");
                }
            }
        }

        foreach (var key in _handles.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            _handles[key].Dispose();
            _handles.Remove(key);
        }

        _snapshot.Clear();
        List<string>? dead = null;
        foreach (var handle in _handles.Values)
        {
            handle.Refresh(samplePeaks);
            if (handle.Alive)
            {
                _snapshot.Add(handle);
            }
            else
            {
                (dead ??= new List<string>()).Add(handle.InstanceId);
            }
        }

        if (dead is not null)
        {
            foreach (var key in dead)
            {
                if (_handles.Remove(key, out var handle))
                {
                    handle.Dispose();
                }
            }
        }

        PruneProcessCache();
        return _snapshot;
    }

    public ProcessInfo ResolveProcess(uint pid)
    {
        if (pid == 0)
        {
            return ProcessInfo.System;
        }

        if (_processCache.TryGetValue(pid, out var cached))
        {
            return cached;
        }

        var info = ProcessLookup.Resolve(pid);
        _processCache[pid] = info;
        return info;
    }

    public void SetVolume(uint pid, AudioFlow flow, float volume)
    {
        foreach (var handle in _snapshot)
        {
            if (handle.Pid == pid && handle.Flow == flow)
            {
                handle.SetVolume(volume);
            }
        }
    }

    public void SetMute(uint pid, AudioFlow flow, bool muted)
    {
        foreach (var handle in _snapshot)
        {
            if (handle.Pid == pid && handle.Flow == flow)
            {
                handle.SetMute(muted);
            }
        }
    }

    private void PruneProcessCache()
    {
        if (_processCache.Count == 0)
        {
            return;
        }

        var live = new HashSet<uint>();
        foreach (var handle in _snapshot)
        {
            live.Add(handle.Pid);
        }

        foreach (var pid in _processCache.Keys.Where(pid => !live.Contains(pid)).ToList())
        {
            _processCache.Remove(pid);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var handle in _handles.Values)
        {
            handle.Dispose();
        }

        _handles.Clear();
        _snapshot.Clear();
        _enumerator.Dispose();
    }
}
