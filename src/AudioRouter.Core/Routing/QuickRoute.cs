using AudioRouter.Core.Audio;
using AudioRouter.Core.Models;
using AudioRouter.Core.Storage;

namespace AudioRouter.Core.Routing;

// Shared helper used by the mixer dropdown and tray menu: changing an app's device creates or
// updates the rule that owns that app.
public static class QuickRoute
{
    public static RoutingRule? FindRuleForApp(ConfigService config, string exeName, string exePath)
    {
        var rules = config.GetRulesSnapshot();
        return rules.FirstOrDefault(r => r.Enabled && r.Apps.Any(a => RuleMatcher.MatchesApp(a, exeName, exePath)))
               ?? rules.FirstOrDefault(r => r.Apps.Any(a => RuleMatcher.MatchesApp(a, exeName, exePath)));
    }

    public static void SetDevice(ConfigService config, AppSessionView app, AudioFlow flow, string? deviceId, string? deviceName)
    {
        if (app.IsSystem)
        {
            return;
        }

        var existing = FindRuleForApp(config, app.ExeName, app.ExePath);
        if (existing is null)
        {
            if (deviceId is null)
            {
                return;
            }

            var rule = new RoutingRule
            {
                Name = string.IsNullOrWhiteSpace(app.DisplayName) ? app.ExeName : app.DisplayName,
                Apps =
                {
                    new AppRef
                    {
                        ExeName = app.ExeName,
                        ExePath = app.ExePath,
                        DisplayName = app.DisplayName,
                    },
                },
            };
            SetTarget(rule, flow, deviceId, deviceName);
            config.AddRule(rule);
            return;
        }

        var updated = existing.Clone();
        SetTarget(updated, flow, deviceId, deviceName);
        config.UpdateRule(updated);
    }

    public static void SetTarget(RoutingRule rule, AudioFlow flow, string? deviceId, string? deviceName)
    {
        if (flow == AudioFlow.Render)
        {
            rule.OutputDeviceId = deviceId;
            rule.OutputDeviceName = deviceName ?? string.Empty;
        }
        else
        {
            rule.InputDeviceId = deviceId;
            rule.InputDeviceName = deviceName ?? string.Empty;
        }
    }
}
