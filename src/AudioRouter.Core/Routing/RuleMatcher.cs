using AudioRouter.Core.Models;

namespace AudioRouter.Core.Routing;

public static class RuleMatcher
{
    // First enabled rule (in list order) with an app entry matching the process wins.
    public static RoutingRule? FindMatch(IReadOnlyList<RoutingRule> rules, string exeName, string exePath)
    {
        foreach (var rule in rules)
        {
            if (!rule.Enabled)
            {
                continue;
            }

            if (Matches(rule, exeName, exePath))
            {
                return rule;
            }
        }

        return null;
    }

    public static bool Matches(RoutingRule rule, string exeName, string exePath)
    {
        foreach (var app in rule.Apps)
        {
            if (!string.IsNullOrEmpty(app.ExeName) &&
                string.Equals(app.ExeName, exeName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (!string.IsNullOrEmpty(app.ExePath) && !string.IsNullOrEmpty(exePath) &&
                string.Equals(app.ExePath, exePath, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static bool MatchesApp(AppRef app, string exeName, string exePath)
    {
        if (!string.IsNullOrEmpty(app.ExeName) &&
            string.Equals(app.ExeName, exeName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return !string.IsNullOrEmpty(app.ExePath) && !string.IsNullOrEmpty(exePath) &&
               string.Equals(app.ExePath, exePath, StringComparison.OrdinalIgnoreCase);
    }
}
