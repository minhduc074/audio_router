using AudioRouter.Core.Models;

namespace AudioRouter.Core.Storage;

// Owns rules.json / settings.json. UI thread mutates; the routing engine reads lock-free snapshots.
public sealed class ConfigService
{
    private readonly object _lock = new();
    private readonly string _rulesPath;
    private readonly string _settingsPath;
    private RoutingRule[] _rulesSnapshot = Array.Empty<RoutingRule>();
    private AppSettings _settingsSnapshot = new();

    public ConfigService(string? dataDirectory = null)
    {
        DataDirectory = dataDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AudioRouter");
        _rulesPath = Path.Combine(DataDirectory, "rules.json");
        _settingsPath = Path.Combine(DataDirectory, "settings.json");
        Load();
    }

    public string DataDirectory { get; }

    public string RulesPath => _rulesPath;

    public string SettingsPath => _settingsPath;

    public event Action? RulesChanged;

    public event Action? SettingsChanged;

    public IReadOnlyList<RoutingRule> GetRulesSnapshot() => Volatile.Read(ref _rulesSnapshot);

    public AppSettings GetSettingsSnapshot() => Volatile.Read(ref _settingsSnapshot);

    public RoutingRule? FindRule(string id) => GetRulesSnapshot().FirstOrDefault(r => r.Id == id);

    public void AddRule(RoutingRule rule)
    {
        lock (_lock)
        {
            var list = GetRulesSnapshot().Select(r => r.Clone()).ToList();
            list.Insert(0, rule.Clone());
            CommitRules(list);
        }

        RulesChanged?.Invoke();
    }

    public void UpdateRule(RoutingRule rule)
    {
        lock (_lock)
        {
            var list = GetRulesSnapshot().Select(r => r.Clone()).ToList();
            var index = list.FindIndex(r => r.Id == rule.Id);
            if (index < 0)
            {
                return;
            }

            list[index] = rule.Clone();
            CommitRules(list);
        }

        RulesChanged?.Invoke();
    }

    public void RemoveRule(string id)
    {
        bool removed;
        lock (_lock)
        {
            var list = GetRulesSnapshot().Select(r => r.Clone()).ToList();
            removed = list.RemoveAll(r => r.Id == id) > 0;
            if (removed)
            {
                CommitRules(list);
            }
        }

        if (removed)
        {
            RulesChanged?.Invoke();
        }
    }

    public void SetRuleEnabled(string id, bool enabled)
    {
        bool changed;
        lock (_lock)
        {
            var list = GetRulesSnapshot().Select(r => r.Clone()).ToList();
            var rule = list.FirstOrDefault(r => r.Id == id);
            changed = rule is not null && rule.Enabled != enabled;
            if (changed)
            {
                rule!.Enabled = enabled;
                CommitRules(list);
            }
        }

        if (changed)
        {
            RulesChanged?.Invoke();
        }
    }

    public void MoveRule(string id, int delta)
    {
        bool moved;
        lock (_lock)
        {
            var list = GetRulesSnapshot().Select(r => r.Clone()).ToList();
            var index = list.FindIndex(r => r.Id == id);
            var target = index + delta;
            moved = index >= 0 && target >= 0 && target < list.Count && target != index;
            if (moved)
            {
                var rule = list[index];
                list.RemoveAt(index);
                list.Insert(target, rule);
                CommitRules(list);
            }
        }

        if (moved)
        {
            RulesChanged?.Invoke();
        }
    }

    public void UpdateSettings(Action<AppSettings> mutate)
    {
        lock (_lock)
        {
            var settings = GetSettingsSnapshot().Clone();
            mutate(settings);
            JsonStore.Save(_settingsPath, settings);
            Volatile.Write(ref _settingsSnapshot, settings);
        }

        SettingsChanged?.Invoke();
    }

    private void Load()
    {
        var rules = JsonStore.Load<RoutingRule[]>(_rulesPath, Array.Empty<RoutingRule>);
        var cleaned = rules.Where(r => r is not null).Select(r =>
        {
            var clone = r.Clone();
            clone.Apps ??= new List<AppRef>();
            return clone;
        }).ToArray();
        Volatile.Write(ref _rulesSnapshot, cleaned);

        var settings = JsonStore.Load(_settingsPath, () => new AppSettings());
        if (settings.SafetySweepMinutes < 1)
        {
            settings.SafetySweepMinutes = 5;
        }

        Volatile.Write(ref _settingsSnapshot, settings);
    }

    private void CommitRules(List<RoutingRule> list)
    {
        JsonStore.Save(_rulesPath, list);
        Volatile.Write(ref _rulesSnapshot, list.ToArray());
    }
}
