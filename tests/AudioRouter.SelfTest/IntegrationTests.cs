using System.Diagnostics;
using AudioRouter.Core.Audio;
using AudioRouter.Core.Models;
using AudioRouter.Core.Routing;
using AudioRouter.Core.Storage;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace AudioRouter.SelfTest;

internal static class IntegrationTests
{
    private const string ToneGenExeName = "AudioRouter.ToneGen.exe";

    public static void RunEngineRouting()
    {
        var (target, defaultId) = PickDevices();
        var toneGen = FindToneGen();
        var dir = TestRunner.TempDir();

        try
        {
            ResetToneGenPolicy(toneGen);

            var config = new ConfigService(dir);
            using var verifier = new AudioPolicyService();
            var engine = new RoutingEngine(config);
            engine.Start();
            try
            {
                WaitUntil(() => engine.GetSnapshot().Devices.Count >= 2 && engine.GetSnapshot().PolicyAvailable, 6000, "engine snapshot ready");

                var rule = new RoutingRule
                {
                    Name = "ToneGen",
                    Apps = { new AppRef { ExeName = ToneGenExeName, DisplayName = "ToneGen" } },
                    OutputDeviceId = target.ID,
                    OutputDeviceName = target.FriendlyName,
                };
                config.AddRule(rule);

                var proc = StartToneGen(toneGen, "wasapi", seconds: 40);
                try
                {
                    var pid = (uint)proc.Id;
                    WaitUntil(() => SessionOf(engine, pid)?.RuleId == rule.Id, 8000, "engine matched ToneGen session");
                    WaitUntil(() => PolicyGet(verifier, pid) == target.ID, 8000, "engine pinned ToneGen to target");

                    engine.SetVolume(pid, AudioFlow.Render, 0.75f);
                    WaitUntil(() => Math.Abs((SessionOf(engine, pid)?.Volume ?? 0) - 0.75f) < 0.05f, 3000, "engine volume write");
                    engine.SetMute(pid, AudioFlow.Render, true);
                    WaitUntil(() => SessionOf(engine, pid)?.Muted == true, 3000, "engine mute write");
                    engine.SetMute(pid, AudioFlow.Render, false);
                    WaitUntil(() => SessionOf(engine, pid)?.Muted == false, 3000, "engine unmute write");

                    // Restart: the persisted per-app route should put the new stream on target.
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(3000);
                    Thread.Sleep(400);

                    proc = StartToneGen(toneGen, "wasapi", seconds: 40);
                    pid = (uint)proc.Id;
                    WaitUntil(() => SessionOf(engine, pid) is not null, 8000, "restarted session visible");
                    var restarted = SessionOf(engine, pid)!;
                    TestRunner.Check(restarted.ActualDeviceId == target.ID, $"restarted session device {restarted.ActualDeviceId} != target");
                    WaitUntil(() => SessionOf(engine, pid)?.RuleId == rule.Id, 5000, "restarted session matched rule");

                    // Remove rule -> engine resets the process to the system default.
                    config.RemoveRule(rule.Id);
                    WaitUntil(() => PolicyGet(verifier, pid) is null, 8000, "engine reset after rule removal");
                    WaitUntil(() => SessionOf(engine, pid)?.RuleId is null, 5000, "session no longer matched");

                    // Pause / resume.
                    config.AddRule(rule);
                    WaitUntil(() => PolicyGet(verifier, pid) == target.ID, 8000, "rule re-applied");
                    engine.SetPaused(true);
                    WaitUntil(() => engine.GetSnapshot().Paused && PolicyGet(verifier, pid) is null, 8000, "pause resets policy");
                    engine.SetPaused(false);
                    WaitUntil(() => PolicyGet(verifier, pid) == target.ID, 8000, "resume re-applies policy");
                    config.RemoveRule(rule.Id);
                    WaitUntil(() => PolicyGet(verifier, pid) is null, 8000, "cleanup reset");
                }
                finally
                {
                    Kill(proc);
                }
            }
            finally
            {
                engine.Dispose();
            }
        }
        finally
        {
            ResetToneGenPolicy(toneGen);
            TestRunner.Cleanup(dir);
        }
    }

    public static void RunRuleVolume()
    {
        var (target, _) = PickDevices();
        var toneGen = FindToneGen();
        var dir = TestRunner.TempDir();

        try
        {
            ResetToneGenPolicy(toneGen);

            var config = new ConfigService(dir);
            var engine = new RoutingEngine(config);
            engine.Start();
            try
            {
                WaitUntil(() => engine.GetSnapshot().Devices.Count >= 2 && engine.GetSnapshot().PolicyAvailable, 6000, "engine ready");
                var rule = new RoutingRule
                {
                    Name = "ToneGen volume",
                    Apps = { new AppRef { ExeName = ToneGenExeName } },
                    OutputDeviceId = target.ID,
                    OutputDeviceName = target.FriendlyName,
                    Volume = 0.3f,
                };
                config.AddRule(rule);

                var proc = StartToneGen(toneGen, "waveout", seconds: 15);
                try
                {
                    var pid = (uint)proc.Id;
                    WaitUntil(() => SessionOf(engine, pid)?.RuleId == rule.Id, 8000, "session matched");
                    WaitUntil(() => Math.Abs((SessionOf(engine, pid)?.Volume ?? -1) - 0.3f) < 0.05f, 5000, "rule volume applied");
                }
                finally
                {
                    Kill(proc);
                }

                config.RemoveRule(rule.Id);
            }
            finally
            {
                engine.Dispose();
            }
        }
        finally
        {
            ResetToneGenPolicy(toneGen);
            TestRunner.Cleanup(dir);
        }
    }

    private static (MMDevice Target, string DefaultId) PickDevices()
    {
        using var enumerator = new MMDeviceEnumerator();
        var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).ToList();
        if (devices.Count < 2)
        {
            throw new Exception("Integration test needs at least 2 active render endpoints");
        }

        var defaultId = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia).ID;
        return (devices.First(d => d.ID != defaultId), defaultId);
    }

    private static AppSessionView? SessionOf(RoutingEngine engine, uint pid)
    {
        return engine.GetSnapshot().Sessions.FirstOrDefault(s => s.Pid == pid && s.Flow == AudioFlow.Render);
    }

    private static string? PolicyGet(AudioPolicyService policy, uint pid)
    {
        return policy.GetEndpoint(pid, AudioFlow.Render);
    }

    private static void ResetToneGenPolicy(string toneGen)
    {
        using var policy = new AudioPolicyService();
        if (!policy.IsAvailable)
        {
            return;
        }

        var proc = StartToneGen(toneGen, "wasapi", seconds: 8);
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(6);
            while (DateTime.UtcNow < deadline)
            {
                var rows = AudioProbe.EnumerateSessions(enumerator, DataFlow.Render);
                if (rows.Any(r => r.Pid == (uint)proc.Id))
                {
                    policy.SetEndpoint((uint)proc.Id, AudioFlow.Render, null);
                    return;
                }

                Thread.Sleep(100);
            }
        }
        catch
        {
            // best effort
        }
        finally
        {
            Kill(proc);
        }
    }

    private static Process StartToneGen(string exe, string api, int seconds)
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
        psi.ArgumentList.Add("--seconds");
        psi.ArgumentList.Add(seconds.ToString());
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

    private static void WaitUntil(Func<bool> condition, int timeoutMs, string what)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            Thread.Sleep(100);
        }

        throw new Exception($"Timed out waiting for: {what}");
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

        throw new FileNotFoundException("AudioRouter.ToneGen.exe not found");
    }
}
