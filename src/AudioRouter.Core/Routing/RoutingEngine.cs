using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using AudioRouter.Core.Audio;
using AudioRouter.Core.Interop;
using AudioRouter.Core.Models;
using AudioRouter.Core.Storage;

namespace AudioRouter.Core.Routing;

// Background engine that owns all Core Audio COM work on one MTA thread:
//  - scans devices/sessions
//  - applies per-app endpoint policies and rule volumes
//  - publishes an immutable snapshot for the UI
public sealed class RoutingEngine : IDisposable
{
    private const int EInvalidArg = unchecked((int)0x80070057);

    private readonly ConfigService _config;
    private readonly Thread _thread;
    private readonly AutoResetEvent _wake = new(false);
    private readonly ConcurrentQueue<Action> _commands = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly object _lifecycleLock = new();

    private volatile EngineSnapshot _snapshot = EngineSnapshot.Empty;
    private volatile bool _paused;
    private volatile bool _uiActive = true;
    private volatile bool _disposed;
    private int _started;

    // Engine-thread state
    private AudioPolicyService? _policy;
    private AudioDeviceService? _devices;
    private AudioSessionService? _sessions;
    private DeviceSnapshot _deviceSnapshot = DeviceSnapshot.Empty;
    private DateTime _lastDeviceRefresh = DateTime.MinValue;
    private readonly Dictionary<(uint Pid, AudioFlow Flow), AppliedPolicy> _applied = new();
    private readonly HashSet<string> _pendingResets = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AppliedVolume> _volumeApplied = new(StringComparer.Ordinal);
    private IReadOnlyList<RoutingRule> _lastRules = Array.Empty<RoutingRule>();
    private DateTime _lastSweepUtc = DateTime.MinValue;
    private bool _policyAvailable;
    private string? _policyError;

    public RoutingEngine(ConfigService config)
    {
        _config = config;
        _thread = new Thread(Loop)
        {
            IsBackground = true,
            Name = "AudioRouter.Engine",
        };
        _config.RulesChanged += OnConfigChanged;
        _config.SettingsChanged += OnConfigChanged;
    }

    public bool IsPaused => _paused;

    public EngineSnapshot GetSnapshot() => _snapshot;

    public void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 0)
        {
            _thread.Start();
        }
    }

    public void RequestRefresh()
    {
        if (!_disposed)
        {
            _wake.Set();
        }
    }

    public void SetUiActive(bool active)
    {
        _uiActive = active;
        RequestRefresh();
    }

    public void SetPaused(bool paused)
    {
        if (_disposed)
        {
            return;
        }

        _paused = paused;
        Enqueue(() =>
        {
            if (paused)
            {
                ResetAllApplied("Pause");
            }

            FileLog.Info(paused ? "Routing paused" : "Routing resumed");
        });
        _wake.Set();
    }

    public void SetVolume(uint pid, AudioFlow flow, float volume)
    {
        Enqueue(() => _sessions?.SetVolume(pid, flow, volume));
    }

    public void SetMute(uint pid, AudioFlow flow, bool muted)
    {
        Enqueue(() => _sessions?.SetMute(pid, flow, muted));
    }

    public void SetDeviceVolume(string deviceId, float volume)
    {
        Enqueue(() => _devices?.SetMasterVolume(deviceId, volume));
    }

    public void SetDeviceMuted(string deviceId, bool muted)
    {
        Enqueue(() => _devices?.SetMasterMuted(deviceId, muted));
    }

    private void Enqueue(Action action)
    {
        if (_disposed)
        {
            return;
        }

        _commands.Enqueue(action);
        _wake.Set();
    }

    private void OnConfigChanged() => RequestRefresh();

    private void Loop()
    {
        ComThread.EnsureMta();
        _policy = new AudioPolicyService();
        _devices = new AudioDeviceService();
        _sessions = new AudioSessionService();
        _policyAvailable = _policy.IsAvailable;
        _policyError = _policy.InitError;
        FileLog.Info($"Engine started: policy={_policy.FactoryDescription}, available={_policyAvailable}");

        try
        {
            while (!_cts.IsCancellationRequested)
            {
                DrainCommands();
                try
                {
                    Tick();
                }
                catch (Exception ex)
                {
                    FileLog.Error("Engine tick failed", ex);
                }

                if (_cts.IsCancellationRequested)
                {
                    break;
                }

                _wake.WaitOne(_uiActive ? 250 : 800);
            }
        }
        finally
        {
            try { _sessions?.Dispose(); } catch { }
            try { _devices?.Dispose(); } catch { }
            try { _policy?.Dispose(); } catch { }
            FileLog.Info("Engine stopped");
        }
    }

    private void DrainCommands()
    {
        while (_commands.TryDequeue(out var command))
        {
            try
            {
                command();
            }
            catch (Exception ex)
            {
                FileLog.Error("Engine command failed", ex);
            }
        }
    }

    private void Tick()
    {
        var now = DateTime.UtcNow;
        var settings = _config.GetSettingsSnapshot();
        var rules = _config.GetRulesSnapshot();

        if (!ReferenceEquals(rules, _lastRules))
        {
            HandleRulesChanged(_lastRules, rules);
            _lastRules = rules;
        }

        if (_devices!.ConsumeDirty() || now - _lastDeviceRefresh > TimeSpan.FromSeconds(5))
        {
            _deviceSnapshot = _devices.Refresh();
            _lastDeviceRefresh = now;
        }

        _sessions!.Scan(_deviceSnapshot, samplePeaks: _uiActive && settings.ShowPeaks);
        _devices!.UpdateVolumes(_deviceSnapshot);
        var handles = _sessions.Handles;

        var groups = new Dictionary<(uint Pid, AudioFlow Flow), List<SessionHandle>>();
        foreach (var handle in handles)
        {
            var key = (handle.Pid, handle.Flow);
            if (!groups.TryGetValue(key, out var list))
            {
                groups[key] = list = new List<SessionHandle>();
            }

            list.Add(handle);
        }

        var liveInstanceIds = new HashSet<string>(handles.Select(h => h.InstanceId), StringComparer.Ordinal);
        foreach (var instanceId in _volumeApplied.Keys.Where(id => !liveInstanceIds.Contains(id)).ToList())
        {
            _volumeApplied.Remove(instanceId);
        }

        var views = new List<AppSessionView>(groups.Count);
        var matchedCounts = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var (key, list) in groups)
        {
            var info = _sessions.ResolveProcess(key.Pid);
            var rule = key.Pid == 0 ? null : RuleMatcher.FindMatch(rules, info.ExeName, info.ExePath);
            var targetId = rule is null
                ? null
                : key.Flow == AudioFlow.Render ? rule.OutputDeviceId : rule.InputDeviceId;
            var targetDevice = targetId is null ? null : _deviceSnapshot.Find(targetId, key.Flow);
            var effectiveTargetId = targetDevice?.Id;
            var targetPresent = targetId is null || targetDevice is not null;

            if (key.Pid != 0)
            {
                ApplyPolicy(key.Pid, key.Flow, info, rule, effectiveTargetId);
                ApplyVolume(list, rule);
            }

            if (rule is not null)
            {
                matchedCounts[rule.Id] = matchedCounts.GetValueOrDefault(rule.Id) + 1;
            }

            var activeHandle = list.FirstOrDefault(h => h.Active) ?? list[0];
            var actualDevice = _deviceSnapshot.Find(activeHandle.DeviceId, key.Flow);
            views.Add(new AppSessionView
            {
                Pid = key.Pid,
                Flow = key.Flow,
                ExeName = info.ExeName,
                ExePath = info.ExePath,
                DisplayName = info.DisplayName,
                IsActive = list.Any(h => h.Active),
                IsSystem = key.Pid == 0,
                ActualDeviceId = activeHandle.DeviceId,
                ActualDeviceName = actualDevice?.Name ?? string.Empty,
                Peak = list.Max(h => h.Peak),
                Volume = activeHandle.Volume,
                Muted = activeHandle.Muted,
                RuleId = rule?.Id,
                RuleName = rule?.DisplayName,
                TargetDeviceId = effectiveTargetId,
                TargetDeviceName = targetDevice?.Name ?? (targetId is null ? null : key.Flow == AudioFlow.Render ? rule!.OutputDeviceName : rule!.InputDeviceName),
                TargetDevicePresent = targetPresent,
            });
        }

        foreach (var key in _applied.Keys.ToList())
        {
            if (!groups.ContainsKey(key) && !IsProcessAlive(key.Pid))
            {
                // Process exited: leave the persisted per-app route in Windows so the next launch
                // starts on the right device, just drop our tracking.
                _applied.Remove(key);
            }
        }

        RunSafetySweep(now, settings);

        var ruleStatuses = rules.Select(r => new RuleStatusView
        {
            RuleId = r.Id,
            MatchedApps = matchedCounts.GetValueOrDefault(r.Id),
            OutputDevicePresent = r.OutputDeviceId is null ||
                                  _deviceSnapshot.Find(r.OutputDeviceId, AudioFlow.Render) is not null,
            InputDevicePresent = r.InputDeviceId is null ||
                                 _deviceSnapshot.Find(r.InputDeviceId, AudioFlow.Capture) is not null,
        }).ToList();

        _snapshot = new EngineSnapshot
        {
            Devices = _deviceSnapshot.Devices,
            Sessions = views
                .OrderBy(v => v.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(v => v.Pid)
                .ToList(),
            Rules = ruleStatuses,
            Paused = _paused,
            PolicyAvailable = _policyAvailable,
            PolicyError = _policyError,
            UpdatedUtc = now,
        };
    }

    private void ApplyPolicy(uint pid, AudioFlow flow, ProcessInfo info, RoutingRule? rule, string? targetId)
    {
        var key = (pid, flow);

        if (_paused)
        {
            if (rule is not null && (_applied.ContainsKey(key) || HasPersistedEndpoint(pid, flow)))
            {
                ResetKey(key);
            }
            else if (rule is null && _applied.ContainsKey(key))
            {
                ResetKey(key);
            }
            else if (rule is null && IsPendingReset(info))
            {
                TryPendingReset(pid, flow, info);
            }

            return;
        }

        if (rule is not null && targetId is not null)
        {
            if (_applied.TryGetValue(key, out var applied) &&
                string.Equals(applied.EndpointId, targetId, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            try
            {
                var changed = _policy!.SetEndpoint(pid, flow, targetId);
                _applied[key] = new AppliedPolicy(targetId, info.ExeName, info.ExePath, DateTime.UtcNow);
                FileLog.Info(changed
                    ? $"Routed pid {pid} ({info.ExeName}) {flow} -> '{rule.DisplayName}' ({targetId})"
                    : $"Verified pid {pid} ({info.ExeName}) {flow} already pinned to '{rule.DisplayName}' ({targetId})");
            }
            catch (COMException ex) when (ex.ErrorCode == EInvalidArg)
            {
                // No audio session for this process yet (or it just vanished): retry next tick.
            }
            catch (Exception ex)
            {
                FileLog.Error($"SetEndpoint failed pid {pid} ({info.ExeName}) {flow} -> {targetId}", ex);
            }

            return;
        }

        if (_applied.ContainsKey(key))
        {
            ResetKey(key);
            if (rule is null)
            {
                RemovePendingReset(info);
            }

            return;
        }

        if (rule is null && IsPendingReset(info))
        {
            TryPendingReset(pid, flow, info);
        }
    }

    private void TryPendingReset(uint pid, AudioFlow flow, ProcessInfo info)
    {
        try
        {
            _policy!.SetEndpoint(pid, flow, null);
            RemovePendingReset(info);
            FileLog.Info($"Cleared stale route for pid {pid} ({info.ExeName}) {flow}");
        }
        catch (COMException ex) when (ex.ErrorCode == EInvalidArg)
        {
            // retry next tick while the session exists
        }
        catch (Exception ex)
        {
            RemovePendingReset(info);
            FileLog.Error($"Pending reset failed pid {pid} ({info.ExeName}) {flow}", ex);
        }
    }

    private bool HasPersistedEndpoint(uint pid, AudioFlow flow)
    {
        try
        {
            return _policy!.GetEndpoint(pid, flow) is not null;
        }
        catch
        {
            return false;
        }
    }

    private void ResetKey((uint Pid, AudioFlow Flow) key)
    {
        try
        {
            _policy!.SetEndpoint(key.Pid, key.Flow, null);
            FileLog.Info($"Reset pid {key.Pid} {key.Flow} to system default");
        }
        catch (COMException ex) when (ex.ErrorCode == EInvalidArg)
        {
            // session vanished; nothing to reset now
        }
        catch (Exception ex)
        {
            FileLog.Error($"Reset failed pid {key.Pid} {key.Flow}", ex);
        }

        _applied.Remove(key);
    }

    private void ResetAllApplied(string reason)
    {
        foreach (var key in _applied.Keys.ToList())
        {
            try
            {
                _policy!.SetEndpoint(key.Pid, key.Flow, null);
            }
            catch (Exception ex)
            {
                FileLog.Warn($"{reason}: reset pid {key.Pid} {key.Flow} failed: {ex.Message}");
            }
        }

        _applied.Clear();
        _volumeApplied.Clear();
    }

    private void ApplyVolume(List<SessionHandle> handles, RoutingRule? rule)
    {
        if (rule is null || (rule.Volume is null && rule.Muted is null))
        {
            return;
        }

        foreach (var handle in handles)
        {
            if (_volumeApplied.TryGetValue(handle.InstanceId, out var applied) &&
                applied.RuleId == rule.Id &&
                applied.Volume == rule.Volume &&
                applied.Muted == rule.Muted)
            {
                continue;
            }

            if (rule.Volume is float volume)
            {
                handle.SetVolume(volume);
            }

            if (rule.Muted is bool muted)
            {
                handle.SetMute(muted);
            }

            _volumeApplied[handle.InstanceId] = new AppliedVolume(rule.Id, rule.Volume, rule.Muted);
        }
    }

    private void RunSafetySweep(DateTime now, AppSettings settings)
    {
        var interval = TimeSpan.FromMinutes(Math.Max(1, settings.SafetySweepMinutes));
        if (now - _lastSweepUtc < interval)
        {
            return;
        }

        _lastSweepUtc = now;
        if (_paused)
        {
            return;
        }

        foreach (var (key, applied) in _applied.ToList())
        {
            if (!IsProcessAlive(key.Pid))
            {
                _applied.Remove(key);
                continue;
            }

            try
            {
                var actual = _policy!.GetEndpoint(key.Pid, key.Flow);
                if (!string.Equals(actual, applied.EndpointId, StringComparison.OrdinalIgnoreCase))
                {
                    FileLog.Warn($"Safety sweep: pid {key.Pid} {key.Flow} was '{actual ?? "default"}', re-applying '{applied.EndpointId}'");
                    _policy.SetEndpoint(key.Pid, key.Flow, applied.EndpointId);
                }
            }
            catch (Exception ex)
            {
                FileLog.Error($"Safety sweep failed for pid {key.Pid} {key.Flow}", ex);
            }
        }
    }

    private void HandleRulesChanged(IReadOnlyList<RoutingRule> oldRules, IReadOnlyList<RoutingRule> newRules)
    {
        if (oldRules.Count == 0)
        {
            return;
        }

        foreach (var oldRule in oldRules)
        {
            if (!oldRule.Enabled)
            {
                continue;
            }

            foreach (var app in oldRule.Apps)
            {
                var stillCovered = newRules.Any(r => r.Enabled && r.Apps.Any(a => RuleMatcher.MatchesApp(a, app.ExeName, app.ExePath)));
                if (stillCovered)
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(app.ExeName))
                {
                    _pendingResets.Add(app.ExeName);
                }

                if (!string.IsNullOrEmpty(app.ExePath))
                {
                    _pendingResets.Add(app.ExePath);
                }
            }
        }
    }

    private bool IsPendingReset(ProcessInfo info)
    {
        return (!string.IsNullOrEmpty(info.ExeName) && _pendingResets.Contains(info.ExeName)) ||
               (!string.IsNullOrEmpty(info.ExePath) && _pendingResets.Contains(info.ExePath));
    }

    private void RemovePendingReset(ProcessInfo info)
    {
        if (!string.IsNullOrEmpty(info.ExeName))
        {
            _pendingResets.Remove(info.ExeName);
        }

        if (!string.IsNullOrEmpty(info.ExePath))
        {
            _pendingResets.Remove(info.ExePath);
        }
    }

    private static bool IsProcessAlive(uint pid)
    {
        if (pid == 0)
        {
            return false;
        }

        try
        {
            using var process = Process.GetProcessById((int)pid);
            return !process.HasExited;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        lock (_lifecycleLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        _config.RulesChanged -= OnConfigChanged;
        _config.SettingsChanged -= OnConfigChanged;

        if (_thread.IsAlive)
        {
            if (_config.GetSettingsSnapshot().ResetRoutesOnExit)
            {
                using var done = new ManualResetEventSlim(false);
                _commands.Enqueue(() =>
                {
                    try
                    {
                        ResetAllApplied("Exit");
                    }
                    finally
                    {
                        done.Set();
                    }
                });
                _wake.Set();
                done.Wait(1500);
            }

            _cts.Cancel();
            _wake.Set();
            _thread.Join(2000);
        }

        _wake.Dispose();
        _cts.Dispose();
    }

    private sealed record AppliedPolicy(string EndpointId, string ExeName, string ExePath, DateTime AppliedUtc);

    private sealed record AppliedVolume(string RuleId, float? Volume, bool? Muted);
}
