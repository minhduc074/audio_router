using AudioRouter.Core.Audio;
using AudioRouter.Core.Models;
using AudioRouter.Core.Routing;
using AudioRouter.Core.Storage;

namespace AudioRouter.SelfTest;

internal static class TestRunner
{
    private static int _passed;
    private static int _failed;

    public static int Run(string[] args)
    {
        var integration = args.Contains("--integration");
        _passed = 0;
        _failed = 0;

        Console.WriteLine("=== Unit tests ===");
        Run("RuleMatcher: matches exe name case-insensitively", () =>
        {
            var rule = Rule(("chrome.exe", @"C:\Program Files\Google\Chrome\chrome.exe"));
            Check(RuleMatcher.Matches(rule, "CHROME.EXE", @"D:\other\chrome.exe"), "name match");
            Check(!RuleMatcher.Matches(rule, "msedge.exe", @"C:\msedge.exe"), "no match");
        });

        Run("RuleMatcher: matches full exe path", () =>
        {
            var rule = Rule(("", @"C:\Games\A\game.exe"));
            Check(RuleMatcher.Matches(rule, "game.exe", @"c:\games\a\GAME.EXE"), "path match");
            Check(!RuleMatcher.Matches(rule, "game.exe", @"C:\Games\B\game.exe"), "different path");
        });

        Run("RuleMatcher: skips disabled rules and respects order", () =>
        {
            var first = Rule(("chrome.exe", ""));
            first.Enabled = false;
            var second = Rule(("chrome.exe", ""));
            second.Id = "second";
            var third = Rule(("chrome.exe", ""));
            third.Id = "third";
            var match = RuleMatcher.FindMatch(new[] { first, second, third }, "chrome.exe", "");
            Check(match?.Id == "second", $"expected second, got {match?.Id}");
        });

        Run("RuleMatcher: multi-app rule matches any listed exe", () =>
        {
            var rule = Rule(("chrome.exe", ""), ("msedge.exe", ""), ("firefox.exe", ""));
            Check(RuleMatcher.FindMatch(new[] { rule }, "firefox.exe", "") is not null, "firefox");
            Check(RuleMatcher.FindMatch(new[] { rule }, "notepad.exe", "") is null, "notepad");
        });

        Run("AudioPolicyService: persisted id build/parse roundtrip", () =>
        {
            const string endpoint = "{0.0.0.00000000}.{A5D09824-3ABB-41B9-AF5F-B54B80DB90E8}";
            var render = AudioPolicyService.BuildPersistedId(endpoint, AudioFlow.Render);
            Check(render == @"\\?\SWD#MMDEVAPI#" + endpoint + "#{e6327cad-dcec-4949-ae8a-991e976a79d2}", "render id format");
            Check(AudioPolicyService.ParseEndpointId(render) == endpoint, "render parse");

            var capture = AudioPolicyService.BuildPersistedId(endpoint, AudioFlow.Capture);
            Check(capture.EndsWith("#{2eef81be-33fa-4800-9670-1cd474972c3f}"), "capture suffix");
            Check(AudioPolicyService.ParseEndpointId(capture) == endpoint, "capture parse");

            Check(AudioPolicyService.ParseEndpointId("") is null, "empty");
            Check(AudioPolicyService.ParseEndpointId(null) is null, "null");
            Check(AudioPolicyService.ParseEndpointId(@"{2}.\\?\SWD#MMDEVAPI#" + endpoint + @"#{e6327cad-dcec-4949-ae8a-991e976a79d2}|C:\x.exe") == endpoint, "legacy format");
        });

        Run("JsonStore: save/load roundtrip and corrupt backup", () =>
        {
            var dir = TempDir();
            try
            {
                var path = Path.Combine(dir, "test.json");
                JsonStore.Save(path, new AppSettings { Language = "vi", StartWithWindows = true, SafetySweepMinutes = 7 });
                var loaded = JsonStore.Load(path, () => new AppSettings());
                Check(loaded.Language == "vi" && loaded.StartWithWindows && loaded.SafetySweepMinutes == 7, "roundtrip");

                File.WriteAllText(path, "{ this is not json");
                var fallback = JsonStore.Load(path, () => new AppSettings { Language = "en" });
                Check(fallback.Language == "en", "default on corrupt");
                Check(Directory.GetFiles(dir, "test.json.corrupt-*.json").Length == 1, "corrupt backup created");
            }
            finally
            {
                Cleanup(dir);
            }
        });

        Run("ConfigService: CRUD, ordering, persistence", () =>
        {
            var dir = TempDir();
            try
            {
                var config = new ConfigService(dir);
                var ruleEvents = 0;
                config.RulesChanged += () => ruleEvents++;

                var r1 = new RoutingRule { Name = "A", Apps = { new AppRef { ExeName = "a.exe" } }, OutputDeviceId = "dev1" };
                var r2 = new RoutingRule { Name = "B", Apps = { new AppRef { ExeName = "b.exe" } }, OutputDeviceId = "dev2" };
                config.AddRule(r1);
                config.AddRule(r2);
                Check(config.GetRulesSnapshot().Count == 2, "two rules");
                Check(config.GetRulesSnapshot()[0].Name == "B", "new rules inserted on top");

                config.MoveRule(r2.Id, +1);
                Check(config.GetRulesSnapshot()[0].Name == "A", "move down");

                var updated = config.FindRule(r1.Id)!.Clone();
                updated.OutputDeviceId = "dev3";
                updated.Volume = 0.5f;
                config.UpdateRule(updated);
                Check(config.FindRule(r1.Id)!.OutputDeviceId == "dev3", "update");

                config.SetRuleEnabled(r2.Id, false);
                Check(!config.FindRule(r2.Id)!.Enabled, "disable");

                config.UpdateSettings(s => { s.Language = "vi"; s.StartWithWindows = true; });
                Check(ruleEvents == 5, $"rule events {ruleEvents}");

                var reloaded = new ConfigService(dir);
                Check(reloaded.GetRulesSnapshot().Count == 2, "rules persisted");
                Check(reloaded.FindRule(r1.Id)!.Volume == 0.5f, "volume persisted");
                Check(!reloaded.FindRule(r2.Id)!.Enabled, "enabled persisted");
                Check(reloaded.GetSettingsSnapshot().Language == "vi", "settings persisted");

                reloaded.RemoveRule(r1.Id);
                Check(reloaded.GetRulesSnapshot().Count == 1, "remove");
            }
            finally
            {
                Cleanup(dir);
            }
        });

        if (integration)
        {
            Console.WriteLine("=== Integration tests ===");
            Run("Engine: routes ToneGen, volume/mute, restart, remove rule, pause", IntegrationTests.RunEngineRouting);
            Run("Engine: rule volume applied to new session", IntegrationTests.RunRuleVolume);
        }

        Console.WriteLine();
        Console.WriteLine($"RESULT: {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    internal static RoutingRule Rule(params (string ExeName, string ExePath)[] apps)
    {
        var rule = new RoutingRule();
        foreach (var (exeName, exePath) in apps)
        {
            rule.Apps.Add(new AppRef { ExeName = exeName, ExePath = exePath });
        }

        return rule;
    }

    internal static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception(message);
        }
    }

    internal static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine($"PASS  {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"FAIL  {name}: {ex.Message}");
        }
    }

    internal static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "audiorouter_selftest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    internal static void Cleanup(string dir)
    {
        try
        {
            Directory.Delete(dir, recursive: true);
        }
        catch
        {
            // ignore
        }
    }
}
