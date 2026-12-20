using System.ComponentModel;
using AudioRouter.Core.Audio;
using AudioRouter.Core.Models;
using AudioRouter.Core.Routing;
using AudioRouter.Core.Storage;
using AudioRouter.Localization;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace AudioRouter.Services;

public sealed class TrayService : IDisposable
{
    private readonly ConfigService _config;
    private readonly RoutingEngine _engine;
    private readonly Action _showWindow;
    private readonly Action _exit;
    private readonly WinForms.NotifyIcon _icon;
    private readonly WinForms.ContextMenuStrip _menu;
    private readonly WinForms.ToolStripMenuItem _openItem;
    private readonly WinForms.ToolStripMenuItem _pauseItem;
    private readonly WinForms.ToolStripMenuItem _appsItem;
    private readonly WinForms.ToolStripMenuItem _exitItem;
    private readonly WinForms.Timer _timer;
    private readonly Drawing.Icon _ownIcon;
    private bool _disposed;

    public TrayService(ConfigService config, RoutingEngine engine, Action showWindow, Action exit)
    {
        _config = config;
        _engine = engine;
        _showWindow = showWindow;
        _exit = exit;

        _menu = new WinForms.ContextMenuStrip();
        _openItem = new WinForms.ToolStripMenuItem
        {
            Font = new Drawing.Font(Drawing.SystemFonts.MenuFont ?? new Drawing.Font("Segoe UI", 9f), Drawing.FontStyle.Bold),
        };
        _openItem.Click += (_, _) => _showWindow();

        _pauseItem = new WinForms.ToolStripMenuItem();
        _pauseItem.Click += (_, _) =>
        {
            _engine.SetPaused(!_engine.IsPaused);
            UpdateLabels();
        };

        _appsItem = new WinForms.ToolStripMenuItem();
        _appsItem.DropDownOpening += (_, _) => BuildAppsMenu();

        _exitItem = new WinForms.ToolStripMenuItem();
        _exitItem.Click += (_, _) => _exit();

        _menu.Items.Add(_openItem);
        _menu.Items.Add(_pauseItem);
        _menu.Items.Add(new WinForms.ToolStripSeparator());
        _menu.Items.Add(_appsItem);
        _menu.Items.Add(new WinForms.ToolStripSeparator());
        _menu.Items.Add(_exitItem);
        _menu.Opening += (_, _) => UpdateLabels();

        _ownIcon = IconService.GetAppDrawingIcon() ?? Drawing.SystemIcons.Application;
        _icon = new WinForms.NotifyIcon
        {
            Icon = _ownIcon,
            Visible = true,
            Text = Loc.Instance["AppName"],
            ContextMenuStrip = _menu,
        };
        _icon.DoubleClick += (_, _) => _showWindow();
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Left)
            {
                _showWindow();
            }
        };

        Loc.Instance.PropertyChanged += OnLocChanged;

        _timer = new WinForms.Timer { Interval = 1000 };
        _timer.Tick += (_, _) => UpdateLabels();
        _timer.Start();
        UpdateLabels();
    }

    private void OnLocChanged(object? sender, PropertyChangedEventArgs e) => UpdateLabels();

    private void UpdateLabels()
    {
        if (_disposed)
        {
            return;
        }

        _openItem.Text = Loc.Instance["Tray_Open"];
        _pauseItem.Text = _engine.IsPaused ? Loc.Instance["Tray_Resume"] : Loc.Instance["Tray_Pause"];
        _appsItem.Text = Loc.Instance["Tray_Apps"];
        _exitItem.Text = Loc.Instance["Tray_Exit"];

        var tip = _engine.IsPaused
            ? $"{Loc.Instance["AppName"]} - {Loc.Instance["Status_Paused"]}"
            : Loc.Instance["AppName"];
        _icon.Text = tip.Length > 63 ? tip[..63] : tip;
    }

    private void BuildAppsMenu()
    {
        _appsItem.DropDownItems.Clear();
        var snapshot = _engine.GetSnapshot();
        var apps = snapshot.Sessions
            .Where(s => s.Flow == AudioFlow.Render && !s.IsSystem)
            .GroupBy(s => s.ExeName, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(x => x.IsActive).First())
            .OrderByDescending(a => a.IsActive)
            .ThenBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .Take(10)
            .ToList();

        if (apps.Count == 0)
        {
            _appsItem.DropDownItems.Add(new WinForms.ToolStripMenuItem(Loc.Instance["Tray_NoApps"]) { Enabled = false });
            return;
        }

        var renderDevices = snapshot.Devices.Where(d => d.Flow == AudioFlow.Render).ToList();

        foreach (var app in apps)
        {
            var label = Shorten(app.DisplayName, 34);
            if (!app.IsActive)
            {
                label += "  ·  " + Loc.Instance["Mixer_Idle"];
            }

            var appItem = new WinForms.ToolStripMenuItem(label);

            var defaultItem = new WinForms.ToolStripMenuItem(Loc.Instance["Tray_DeviceDefault"])
            {
                Checked = app.RuleId is null || app.TargetDeviceId is null,
            };
            defaultItem.Click += (_, _) =>
            {
                QuickRoute.SetDevice(_config, app, AudioFlow.Render, null, null);
                _engine.RequestRefresh();
            };
            appItem.DropDownItems.Add(defaultItem);
            appItem.DropDownItems.Add(new WinForms.ToolStripSeparator());

            foreach (var device in renderDevices)
            {
                var item = new WinForms.ToolStripMenuItem(Shorten(device.Name, 40))
                {
                    Checked = string.Equals(app.TargetDeviceId, device.Id, StringComparison.OrdinalIgnoreCase),
                };
                var capturedApp = app;
                var capturedDevice = device;
                item.Click += (_, _) =>
                {
                    QuickRoute.SetDevice(_config, capturedApp, AudioFlow.Render, capturedDevice.Id, capturedDevice.Name);
                    _engine.RequestRefresh();
                };
                appItem.DropDownItems.Add(item);
            }

            _appsItem.DropDownItems.Add(appItem);
        }
    }

    private static string Shorten(string value, int max)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= max)
        {
            return value;
        }

        return value[..(max - 1)] + "…";
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Loc.Instance.PropertyChanged -= OnLocChanged;
        _timer.Stop();
        _timer.Dispose();
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
        _ownIcon.Dispose();
    }
}
