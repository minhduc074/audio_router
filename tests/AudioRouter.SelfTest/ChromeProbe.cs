using System.Diagnostics;
using AudioRouter.Core.Audio;
using AudioRouter.Core.Interop;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace AudioRouter.SelfTest;

// Real-world probe: does a Chromium browser move a live stream when its per-app endpoint changes,
// and does a fresh launch honor the persisted per-app endpoint?
internal static class ChromeProbe
{
    public static int Run(string[] args)
    {
        var browser = args.FirstOrDefault(a => a.StartsWith("--browser=", StringComparison.OrdinalIgnoreCase))?["--browser=".Length..];
        browser ??= File.Exists(@"C:\Program Files\Google\Chrome\Application\chrome.exe")
            ? @"C:\Program Files\Google\Chrome\Application\chrome.exe"
            : @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe";

        if (!File.Exists(browser))
        {
            Console.WriteLine($"Browser not found: {browser}");
            return 1;
        }

        Console.WriteLine($"Browser: {browser}");
        using var policy = new AudioPolicyService();
        if (!policy.IsAvailable)
        {
            Console.WriteLine($"Policy API unavailable: {policy.InitError}");
            return 1;
        }

        using var enumerator = new MMDeviceEnumerator();
        var devices = AudioProbe.ListDevices(enumerator, DataFlow.Render);
        var defaultDevice = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        var target = devices.First(d => d.ID != defaultDevice.ID);
        Console.WriteLine($"Default: {defaultDevice.FriendlyName}");
        Console.WriteLine($"Target:  {target.FriendlyName}");

        var work = Path.Combine(Path.GetTempPath(), "audiorouter_chrome_probe");
        Directory.CreateDirectory(work);
        var profile = Path.Combine(work, "profile");
        var page = Path.Combine(work, "tone.html");
        File.WriteAllText(page, """
            <!doctype html><html><body><h3>AudioRouter probe</h3>
            <script>
            const ctx = new AudioContext();
            const osc = ctx.createOscillator();
            const gain = ctx.createGain();
            gain.gain.value = 0.05;
            osc.frequency.value = 330;
            osc.connect(gain).connect(ctx.destination);
            osc.start();
            </script></body></html>
            """);

        var browserName = Path.GetFileNameWithoutExtension(browser);
        string? originalPersisted = null;

        try
        {
            Console.WriteLine();
            Console.WriteLine("=== Launch 1: play a WebAudio tone, then change the app endpoint live ===");
            var proc = Launch(browser, profile, page);
            var session = WaitForBrowserSession(enumerator, browserName, TimeSpan.FromSeconds(20));
            if (session is null)
            {
                Console.WriteLine("FAIL: no active browser audio session found");
                KillTree(proc);
                return 1;
            }

            Console.WriteLine($"Session pid={session.Pid} on {session.DeviceId} state={session.State} peak={session.Peak:F3}");
            originalPersisted = policy.GetPersistedRaw(session.Pid, AudioFlow.Render, ERole.Console);
            Console.WriteLine($"Persisted before: '{originalPersisted}'");

            if (session.DeviceId == target.ID)
            {
                Console.WriteLine("Browser already routed to target (from a previous run); skipping live move test.");
            }
            else
            {
                var changed = policy.SetEndpoint(session.Pid, AudioFlow.Render, target.ID);
                Console.WriteLine($"SetEndpoint(target) changed={changed}; GetEndpoint -> {policy.GetEndpoint(session.Pid, AudioFlow.Render)}");
                var moved = Watch(enumerator, session.Pid, target.ID, TimeSpan.FromSeconds(10));
                Console.WriteLine(moved ? "PASS: live session moved to target" : "NOTE: live session did not move within 10s");
            }

            Console.WriteLine();
            Console.WriteLine("=== Launch 2: restart browser, check first stream honors persisted endpoint ===");
            KillTree(proc);
            Thread.Sleep(1500);
            proc = Launch(browser, profile, page);
            var session2 = WaitForBrowserSession(enumerator, browserName, TimeSpan.FromSeconds(20));
            if (session2 is null)
            {
                Console.WriteLine("FAIL: no active browser session after relaunch");
                KillTree(proc);
                return 1;
            }

            Console.WriteLine($"Relaunched session pid={session2.Pid} on {session2.DeviceId} ({(session2.DeviceId == target.ID ? "target" : "NOT target")})");
            var persistedOk = session2.DeviceId == target.ID;

            Console.WriteLine();
            Console.WriteLine("=== Restore original persisted endpoint ===");
            var originalEndpoint = AudioPolicyService.ParseEndpointId(originalPersisted);
            var restored = policy.SetEndpoint(session2.Pid, AudioFlow.Render, originalEndpoint);
            Console.WriteLine($"Restore to '{originalEndpoint ?? "default"}' changed={restored}");
            Thread.Sleep(500);
            KillTree(proc);

            Console.WriteLine(persistedOk ? "CHROME PROBE: persisted route works" : "CHROME PROBE: persisted route NOT applied");
            return persistedOk ? 0 : 1;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Chrome probe failed: {ex}");
            return 1;
        }
    }

    private static Process Launch(string browser, string profile, string page)
    {
        var psi = new ProcessStartInfo(browser)
        {
            UseShellExecute = false,
            CreateNoWindow = false,
        };
        psi.ArgumentList.Add($"--user-data-dir={profile}");
        psi.ArgumentList.Add("--no-first-run");
        psi.ArgumentList.Add("--no-default-browser-check");
        psi.ArgumentList.Add("--autoplay-policy=no-user-gesture-required");
        psi.ArgumentList.Add("--disable-features=AudioServiceOutOfProcess");
        psi.ArgumentList.Add("--new-window");
        psi.ArgumentList.Add(new Uri(page).AbsoluteUri);
        return Process.Start(psi) ?? throw new InvalidOperationException("Failed to start browser");
    }

    private static void KillTree(Process proc)
    {
        try
        {
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
                proc.WaitForExit(5000);
            }
        }
        catch
        {
            // ignore
        }
    }

    private static SessionRow? WaitForBrowserSession(MMDeviceEnumerator enumerator, string browserName, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var rows = AudioProbe.EnumerateSessions(enumerator, DataFlow.Render);
            foreach (var row in rows)
            {
                if (row.State != AudioSessionState.AudioSessionStateActive || row.Pid == 0)
                {
                    continue;
                }

                var path = ProcessPath.TryGet(row.Pid);
                if (path.EndsWith("\\" + browserName + ".exe", StringComparison.OrdinalIgnoreCase))
                {
                    return row;
                }
            }

            Thread.Sleep(250);
        }

        return null;
    }

    private static bool Watch(MMDeviceEnumerator enumerator, uint pid, string targetDeviceId, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        string? last = null;
        while (DateTime.UtcNow < deadline)
        {
            var rows = AudioProbe.EnumerateSessions(enumerator, DataFlow.Render);
            var mine = rows.Where(r => r.Pid == pid).ToList();
            var key = mine.Count == 0 ? "none" : string.Join(",", mine.Select(r => $"{r.DeviceId}/{r.State}/peak={r.Peak:F2}"));
            if (key != last)
            {
                Console.WriteLine($"  {DateTime.UtcNow:HH:mm:ss.fff} -> {key}");
                last = key;
            }

            if (mine.Any(r => r.DeviceId == targetDeviceId && r.State == AudioSessionState.AudioSessionStateActive))
            {
                return true;
            }

            Thread.Sleep(200);
        }

        return false;
    }
}
