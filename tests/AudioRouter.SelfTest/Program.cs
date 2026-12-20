using System.Diagnostics;
using AudioRouter.Core.Audio;
using AudioRouter.Core.Interop;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace AudioRouter.SelfTest;

internal static class Program
{
    private static int Main(string[] args)
    {
        ComThread.EnsureMta();

        if (args.Contains("--probe"))
        {
            return Probe.Run();
        }

        if (args.Contains("--probe-chrome"))
        {
            return ChromeProbe.Run(args);
        }

        if (args.Contains("--voldiag"))
        {
            return VolDiag.Run();
        }

        if (args.Contains("--voltest"))
        {
            return VolTest.Run();
        }

        if (args.Contains("--diag-engine"))
        {
            var dir = Path.Combine(Path.GetTempPath(), "audiorouter_diag_" + Guid.NewGuid().ToString("N"));
            var config = new AudioRouter.Core.Storage.ConfigService(dir);
            using var engine = new AudioRouter.Core.Routing.RoutingEngine(config);
            engine.Start();
            for (var i = 0; i < 6; i++)
            {
                Thread.Sleep(500);
                var snap = engine.GetSnapshot();
                Console.WriteLine($"t={i} devices={snap.Devices.Count} policy={snap.PolicyAvailable} err='{snap.PolicyError}' sessions={snap.Sessions.Count} updated={snap.UpdatedUtc:HH:mm:ss.fff}");
            }
            Console.WriteLine($"logdir exists: {Directory.Exists(AudioRouter.Core.Audio.FileLog.LogDirectory)} ({AudioRouter.Core.Audio.FileLog.LogDirectory})");
            if (Directory.Exists(AudioRouter.Core.Audio.FileLog.LogDirectory))
                foreach (var f in Directory.GetFiles(AudioRouter.Core.Audio.FileLog.LogDirectory)) Console.WriteLine($"log: {f} ({new FileInfo(f).Length} bytes)");
            return 0;
        }

        return TestRunner.Run(args);
    }
}

internal sealed record SessionRow(uint Pid, string DeviceId, AudioSessionState State, float Peak, string InstanceId);

internal static class AudioProbe
{
    public static List<MMDevice> ListDevices(MMDeviceEnumerator enumerator, DataFlow flow)
    {
        return enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active).ToList();
    }

    public static List<SessionRow> EnumerateSessions(MMDeviceEnumerator enumerator, DataFlow flow)
    {
        var result = new List<SessionRow>();
        foreach (var device in enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active))
        {
            using (device)
            {
                try
                {
                    var manager = device.AudioSessionManager;
                    manager.RefreshSessions();
                    var sessions = manager.Sessions;
                    for (var i = 0; i < sessions.Count; i++)
                    {
                        var control = sessions[i];
                        try
                        {
                            var pid = control.GetProcessID;
                            var state = control.State;
                            if (state == AudioSessionState.AudioSessionStateExpired)
                            {
                                continue;
                            }

                            float peak = 0;
                            try
                            {
                                peak = control.AudioMeterInformation.MasterPeakValue;
                            }
                            catch
                            {
                                // some endpoints/sessions do not expose a meter
                            }

                            result.Add(new SessionRow(pid, device.ID, state, peak, control.GetSessionInstanceIdentifier));
                        }
                        catch
                        {
                            // session vanished while enumerating
                        }
                        finally
                        {
                            control.Dispose();
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"  [enumerate {device.ID} failed: {ex.Message}]");
                }
            }
        }

        return result;
    }
}

internal static class Probe
{
    private static readonly Dictionary<string, string> DeviceNames = new(StringComparer.OrdinalIgnoreCase);

    public static int Run()
    {
        Console.WriteLine($"OS build: {Environment.OSVersion.Version.Build} ({Environment.OSVersion.Version})");
        using var policy = new AudioPolicyService();
        Console.WriteLine($"Factory available: {policy.IsAvailable} -> {policy.FactoryDescription}");
        if (!policy.IsAvailable)
        {
            Console.WriteLine($"InitError: {policy.InitError}");
            return 1;
        }

        using var enumerator = new MMDeviceEnumerator();
        var devices = AudioProbe.ListDevices(enumerator, DataFlow.Render);
        var defaultDevice = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        Console.WriteLine($"Render endpoints ({devices.Count}), default = '{defaultDevice.FriendlyName}' ({defaultDevice.ID}):");
        foreach (var d in devices)
        {
            DeviceNames[d.ID] = d.FriendlyName;
            var mark = d.ID == defaultDevice.ID ? " [default]" : string.Empty;
            Console.WriteLine($"  - {d.FriendlyName}{mark}  {d.ID}");
        }

        if (devices.Count < 2)
        {
            Console.WriteLine("Need at least 2 render endpoints to probe routing.");
            return 1;
        }

        var defaultId = defaultDevice.ID;
        var dst = devices.First(d => d.ID != defaultId);
        Console.WriteLine($"Default: {defaultDevice.FriendlyName}");
        Console.WriteLine($"Target:  {dst.FriendlyName}");

        var toneGen = FindToneGen();
        Console.WriteLine($"ToneGen: {toneGen}");

        Console.WriteLine();
        Console.WriteLine("=== Step 0: clear ToneGen persisted policy from earlier runs ===");
        using (var proc = StartToneGen(toneGen, null, 8, 0, 0, "wasapi"))
        {
            var session = WaitForAnySession(enumerator, (uint)proc.Id, TimeSpan.FromSeconds(8));
            if (session is not null)
            {
                Console.WriteLine($"ToneGen session on {Name(session.DeviceId)} ({session.State}); calling SetEndpoint(null)");
                var changed = policy.SetEndpoint((uint)proc.Id, AudioFlow.Render, null);
                Console.WriteLine($"SetEndpoint(null) changed={changed}; GetPersistedRaw='{policy.GetPersistedRaw((uint)proc.Id, AudioFlow.Render, ERole.Console)}'");
            }

            Kill(proc);
        }

        Thread.Sleep(500);
        PrintToneGenRegistry();

        var ok = true;
        ok &= TestMove(policy, enumerator, toneGen, defaultId, dst, "wasapi", "Test 1: raw WASAPI (no stream routing) - active session");
        ok &= TestMove(policy, enumerator, toneGen, defaultId, dst, "waveout", "Test 2: winmm waveOut (stream routing) - active session");
        ok &= TestReset(policy, enumerator, toneGen, defaultId, dst);

        Console.WriteLine();
        Console.WriteLine("=== Registry entries for ToneGen after tests ===");
        PrintToneGenRegistry();

        Console.WriteLine();
        Console.WriteLine("=== Capture endpoints ===");
        var captures = AudioProbe.ListDevices(enumerator, DataFlow.Capture);
        if (captures.Count == 0)
        {
            Console.WriteLine("No active capture endpoints on this machine; input routing cannot be E2E-tested here.");
        }
        else
        {
            foreach (var d in captures)
            {
                Console.WriteLine($"  - {d.FriendlyName}  {d.ID}");
            }
        }

        Console.WriteLine(ok ? "PROBE RESULT: OK" : "PROBE RESULT: FAILED");
        return ok ? 0 : 1;
    }

    private static bool TestMove(AudioPolicyService policy, MMDeviceEnumerator enumerator, string toneGen, string defaultId, MMDevice dst, string api, string title)
    {
        Console.WriteLine();
        Console.WriteLine($"=== {title} ===");
        using var proc = StartToneGen(toneGen, null, 25, 0, 0, api);

        var session = WaitForSession(enumerator, (uint)proc.Id, activeOnly: true, TimeSpan.FromSeconds(10));
        if (session is null)
        {
            Console.WriteLine("FAIL: ToneGen active session not found");
            Kill(proc);
            return false;
        }

        var startedOnDefault = session.DeviceId == defaultId;
        Console.WriteLine($"Active session on {Name(session.DeviceId)} ({session.State}, peak={session.Peak:F3}){(startedOnDefault ? " [default]" : " [NOT default]")}");

        var moved = false;
        if (session.DeviceId != dst.ID)
        {
            var changed = policy.SetEndpoint((uint)proc.Id, AudioFlow.Render, dst.ID);
            Console.WriteLine($"SetEndpoint(target) changed={changed}; GetEndpoint -> {Name(policy.GetEndpoint((uint)proc.Id, AudioFlow.Render))}");
            moved = WatchSession(enumerator, (uint)proc.Id, dst.ID, TimeSpan.FromSeconds(8), verbose: true);
            Console.WriteLine(moved ? "PASS: session moved to target" : "NOTE: session did not move (app does not implement stream routing)");
        }
        else
        {
            Console.WriteLine("Session already on target; cannot test move.");
        }

        var cleared = policy.SetEndpoint((uint)proc.Id, AudioFlow.Render, null);
        Console.WriteLine($"cleanup SetEndpoint(null) changed={cleared}");
        Kill(proc);
        return moved;
    }

    private static bool TestReset(AudioPolicyService policy, MMDeviceEnumerator enumerator, string toneGen, string defaultId, MMDevice dst)
    {
        Console.WriteLine();
        Console.WriteLine("=== Test 3: move to target then reset to system default with waveOut ===");
        using var proc = StartToneGen(toneGen, null, 40, 0, 0, "waveout");

        var session = WaitForSession(enumerator, (uint)proc.Id, activeOnly: true, TimeSpan.FromSeconds(10));
        if (session is null)
        {
            Console.WriteLine("FAIL: ToneGen active session not found");
            Kill(proc);
            return false;
        }

        Console.WriteLine($"Started on {Name(session.DeviceId)}");
        var moved = session.DeviceId == dst.ID;
        if (!moved)
        {
            policy.SetEndpoint((uint)proc.Id, AudioFlow.Render, dst.ID);
            moved = WatchSession(enumerator, (uint)proc.Id, dst.ID, TimeSpan.FromSeconds(8), verbose: true);
            Console.WriteLine(moved ? "Moved to target" : "NOTE: did not move to target");
        }

        if (!moved)
        {
            Kill(proc);
            return false;
        }

        var changed = policy.SetEndpoint((uint)proc.Id, AudioFlow.Render, null);
        Console.WriteLine($"SetEndpoint(null) changed={changed}; GetPersistedRaw='{policy.GetPersistedRaw((uint)proc.Id, AudioFlow.Render, ERole.Console)}'");

        var back = WatchSession(enumerator, (uint)proc.Id, defaultId, TimeSpan.FromSeconds(10), verbose: true);
        Console.WriteLine(back ? "PASS: session returned to default" : "NOTE: session did not return to default");
        Kill(proc);
        return back;
    }

    private static void PrintToneGenRegistry()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Internet Explorer\LowRegistry\Audio\PolicyConfig\PropertyStore");
            if (key is null)
            {
                return;
            }

            var found = 0;
            foreach (var name in key.GetSubKeyNames())
            {
                using var sub = key.OpenSubKey(name);
                if (sub?.GetValue(string.Empty) is not string value || !value.Contains("ToneGen", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var device = value.Contains("topo03") ? "topo03" : value.Contains("topo00") ? "topo00" : "?";
                Console.WriteLine($"  reg {name}: device={device}");
                found++;
            }

            if (found == 0)
            {
                Console.WriteLine("  (no ToneGen entries)");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [registry read failed: {ex.Message}]");
        }
    }

    private static Process StartToneGen(string exe, string? deviceName, int seconds, int delayMs, int startDelayMs, string api)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("--api");
        psi.ArgumentList.Add(api);
        if (deviceName is not null)
        {
            psi.ArgumentList.Add("--device");
            psi.ArgumentList.Add(deviceName);
        }

        psi.ArgumentList.Add("--seconds");
        psi.ArgumentList.Add(seconds.ToString());
        psi.ArgumentList.Add("--delay-ms");
        psi.ArgumentList.Add(delayMs.ToString());
        psi.ArgumentList.Add("--start-delay-ms");
        psi.ArgumentList.Add(startDelayMs.ToString());
        psi.ArgumentList.Add("--gain");
        psi.ArgumentList.Add("0.1");

        return Process.Start(psi) ?? throw new InvalidOperationException("Failed to start ToneGen");
    }

    private static void Kill(Process proc)
    {
        try
        {
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
                proc.WaitForExit(3000);
            }
        }
        catch
        {
            // ignore
        }
    }

    private static SessionRow? WaitForSession(MMDeviceEnumerator enumerator, uint pid, bool activeOnly, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var rows = AudioProbe.EnumerateSessions(enumerator, DataFlow.Render);
            var match = rows.FirstOrDefault(r => r.Pid == pid &&
                                                 (!activeOnly || r.State == AudioSessionState.AudioSessionStateActive));
            if (match is not null)
            {
                return match;
            }

            Thread.Sleep(100);
        }

        return null;
    }

    private static SessionRow? WaitForAnySession(MMDeviceEnumerator enumerator, uint pid, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var rows = AudioProbe.EnumerateSessions(enumerator, DataFlow.Render);
            var match = rows.FirstOrDefault(r => r.Pid == pid);
            if (match is not null)
            {
                return match;
            }

            Thread.Sleep(50);
        }

        return null;
    }

    private static bool WatchSession(MMDeviceEnumerator enumerator, uint pid, string targetDeviceId, TimeSpan timeout, bool verbose)
    {
        var deadline = DateTime.UtcNow + timeout;
        string? lastKey = null;
        while (DateTime.UtcNow < deadline)
        {
            var rows = AudioProbe.EnumerateSessions(enumerator, DataFlow.Render);
            var mine = rows.Where(r => r.Pid == pid).ToList();
            var key = mine.Count == 0
                ? "none"
                : string.Join(",", mine.Select(r => $"{Name(r.DeviceId)}/{r.State}/peak={r.Peak:F2}"));
            if (verbose && key != lastKey)
            {
                Console.WriteLine($"  {DateTime.UtcNow:HH:mm:ss.fff} -> {key}");
                lastKey = key;
            }

            if (mine.Any(r => r.DeviceId == targetDeviceId && r.State == AudioSessionState.AudioSessionStateActive))
            {
                return true;
            }

            Thread.Sleep(150);
        }

        return false;
    }

    private static string Name(string? deviceId)
    {
        if (string.IsNullOrEmpty(deviceId))
        {
            return "null";
        }

        if (DeviceNames.TryGetValue(deviceId, out var name))
        {
            return name;
        }

        var last = deviceId.LastIndexOf('.');
        return last >= 0 ? deviceId[(last + 1)..] : deviceId;
    }

    private static string FindToneGen()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var bin = Path.Combine(dir.FullName, "tests", "AudioRouter.ToneGen", "bin");
            if (Directory.Exists(bin))
            {
                var exe = Directory.GetFiles(bin, "AudioRouter.ToneGen.exe", SearchOption.AllDirectories).FirstOrDefault();
                if (exe is not null)
                {
                    return exe;
                }
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException("AudioRouter.ToneGen.exe not found. Build tests/AudioRouter.ToneGen first.");
    }
}

internal static class VolDiag
{
    public static int Run()
    {
        using var enumerator = new MMDeviceEnumerator();
        foreach (var flow in new[] { DataFlow.Render, DataFlow.Capture })
        {
            Console.WriteLine($"== {flow} endpoints ==");
            foreach (var device in enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active))
            {
                using (device)
                {
                    float master = -1; bool muted = false;
                    try { master = device.AudioEndpointVolume.MasterVolumeLevelScalar; muted = device.AudioEndpointVolume.Mute; } catch { }
                    bool isDefault = false;
                    try
                    {
                        var def = enumerator.GetDefaultAudioEndpoint(flow, NAudio.CoreAudioApi.Role.Multimedia);
                        isDefault = def.ID == device.ID;
                        def.Dispose();
                    }
                    catch { }
                    Console.WriteLine($"  {device.FriendlyName} | master={(master < 0 ? "?" : (master * 100).ToString("0") + "%")} mute={muted}{(isDefault ? " [DEFAULT]" : "")}");
                    try
                    {
                        var manager = device.AudioSessionManager;
                        manager.RefreshSessions();
                        var sessions = manager.Sessions;
                        for (var i = 0; i < sessions.Count; i++)
                        {
                            var control = sessions[i];
                            try
                            {
                                if (control.State == AudioSessionState.AudioSessionStateExpired) continue;
                                var pid = control.GetProcessID;
                                string proc = pid == 0 ? "SystemSounds" : "?";
                                try { if (pid != 0) proc = Process.GetProcessById((int)pid).ProcessName; } catch { }
                                float vol = -1; bool smute = false;
                                try { vol = control.SimpleAudioVolume.Volume; smute = control.SimpleAudioVolume.Mute; } catch { }
                                Console.WriteLine($"    session pid={pid} {proc} state={control.State} vol={(vol < 0 ? "?" : (vol * 100).ToString("0") + "%")} mute={smute}");
                            }
                            catch { }
                            finally { control.Dispose(); }
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"    [sessions failed: {ex.Message}]");
                    }
                }
            }
        }
        return 0;
    }
}

internal static class VolTest
{
    public static int Run()
    {
        using var enumerator = new MMDeviceEnumerator();
        using var target = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, NAudio.CoreAudioApi.Role.Multimedia);
        var id = target.ID;
        var originalVolume = target.AudioEndpointVolume.MasterVolumeLevelScalar;
        var originalMute = target.AudioEndpointVolume.Mute;
        Console.WriteLine($"target: {target.FriendlyName} vol={originalVolume * 100:0}% mute={originalMute}");

        var dir = Path.Combine(Path.GetTempPath(), "audiorouter_voltest_" + Guid.NewGuid().ToString("N"));
        var config = new AudioRouter.Core.Storage.ConfigService(dir);
        using var engine = new AudioRouter.Core.Routing.RoutingEngine(config);
        engine.Start();
        Thread.Sleep(800);

        var failures = 0;
        try
        {
            engine.SetDeviceVolume(id, 0.57f);
            Thread.Sleep(700);
            var readBack = target.AudioEndpointVolume.MasterVolumeLevelScalar;
            var ok = Math.Abs(readBack - 0.57f) < 0.03f;
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  SetDeviceVolume 0.57 -> read {readBack * 100:0}%");
            if (!ok) failures++;

            engine.SetDeviceMuted(id, true);
            Thread.Sleep(700);
            var muted = target.AudioEndpointVolume.Mute;
            Console.WriteLine($"{(muted ? "PASS" : "FAIL")}  SetDeviceMuted true -> mute={muted}");
            if (!muted) failures++;

            engine.SetDeviceMuted(id, false);
            engine.SetDeviceVolume(id, originalVolume);
            Thread.Sleep(700);
            var restored = target.AudioEndpointVolume.MasterVolumeLevelScalar;
            var restoredOk = Math.Abs(restored - originalVolume) < 0.03f && !target.AudioEndpointVolume.Mute;
            Console.WriteLine($"{(restoredOk ? "PASS" : "FAIL")}  restore -> vol={restored * 100:0}% mute={target.AudioEndpointVolume.Mute}");
            if (!restoredOk) failures++;
        }
        finally
        {
            try { target.AudioEndpointVolume.MasterVolumeLevelScalar = originalVolume; target.AudioEndpointVolume.Mute = originalMute; } catch { }
            try { Directory.Delete(dir, true); } catch { }
        }

        Console.WriteLine(failures == 0 ? "VOLTEST: all passed" : $"VOLTEST: {failures} failed");
        return failures == 0 ? 0 : 1;
    }
}
