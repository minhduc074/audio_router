using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using AudioRouter.Core.Models;
using AudioRouter.Core.Routing;
using AudioRouter.Core.Storage;
using AudioRouter.Localization;
using AudioRouter.ViewModels;

namespace AudioRouter.Views;

public partial class RulesPage : UserControl, IPage
{
    private readonly ConfigService _config;
    private readonly RoutingEngine _engine;
    private readonly ObservableCollection<RuleItemViewModel> _items = new();
    private readonly DispatcherTimer _timer;
    private bool _active;

    public RulesPage(ConfigService config, RoutingEngine engine)
    {
        _config = config;
        _engine = engine;
        InitializeComponent();
        RulesList.ItemsSource = _items;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _timer.Tick += (_, _) => UpdateLive();

        _config.RulesChanged += OnRulesChanged;
        Loc.Instance.PropertyChanged += OnLocChanged;
        Reload();
    }

    public void Activate()
    {
        _active = true;
        Reload();
        _timer.Start();
    }

    public void Deactivate()
    {
        _active = false;
        _timer.Stop();
    }

    private void OnRulesChanged() => Dispatcher.BeginInvoke(new Action(Reload));

    private void OnLocChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_active)
        {
            Dispatcher.BeginInvoke(new Action(Reload));
        }
    }

    private void Reload()
    {
        var rules = _config.GetRulesSnapshot();
        _items.Clear();
        foreach (var rule in rules)
        {
            _items.Add(new RuleItemViewModel(rule));
        }

        EmptyState.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateLive();
    }

    private void UpdateLive()
    {
        var snapshot = _engine.GetSnapshot();
        var statuses = snapshot.Rules.ToDictionary(r => r.RuleId, StringComparer.Ordinal);
        foreach (var item in _items)
        {
            statuses.TryGetValue(item.Rule.Id, out var status);
            item.UpdateLive(status);
        }
    }

    private void AddRule_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new RuleEditorDialog(_config, _engine, null)
        {
            Owner = Window.GetWindow(this),
        };
        dialog.ShowDialog();
    }

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is RuleItemViewModel item)
        {
            var dialog = new RuleEditorDialog(_config, _engine, item.Rule.Clone())
            {
                Owner = Window.GetWindow(this),
            };
            dialog.ShowDialog();
        }
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not RuleItemViewModel item)
        {
            return;
        }

        var owner = Window.GetWindow(this);
        var result = MessageBox.Show(
            owner,
            Loc.Instance.Format("Rules_DeleteConfirm", item.Title),
            Loc.Instance["Rules_DeleteConfirmTitle"],
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (result == MessageBoxResult.Yes)
        {
            _config.RemoveRule(item.Rule.Id);
        }
    }

    private void RuleToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton toggle && toggle.Tag is RuleItemViewModel item)
        {
            _config.SetRuleEnabled(item.Rule.Id, toggle.IsChecked == true);
        }
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is RuleItemViewModel item)
        {
            _config.MoveRule(item.Rule.Id, -1);
        }
    }

    private void MoveDown_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is RuleItemViewModel item)
        {
            _config.MoveRule(item.Rule.Id, +1);
        }
    }
}
