using DndTray.Core;
using DndTray.Device;

namespace DndTray.Ui;

/// <summary>
/// The tray icon and its menu. Construct and use on the UI thread; the public setters may be called from any thread.
/// All decisions about what to show come from <see cref="TrayPresentation"/>.
/// </summary>
public sealed class TrayApp : ApplicationContext
{
    private readonly HubConnection _hub;
    private readonly WindowsFormsSynchronizationContext _ui;
    private readonly int _uiThreadId;

    private readonly NotifyIcon _icon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _toggle;
    private readonly ToolStripMenuItem _followTeams;
    private readonly ToolStripMenuItem _teamsStatus;
    private readonly ToolStripMenuItem _startWithWindows;

    private TrayPresentation _shown = TrayPresentation.For(false, null);
    private bool _setting; // true while a setter changes a check, so it does not raise the event
    private volatile bool _closed;

    public TrayApp(HubConnection hub)
    {
        _hub = hub;
        _uiThreadId = Environment.CurrentManagedThreadId;
        _ui = new WindowsFormsSynchronizationContext();

        _toggle = new ToolStripMenuItem(_shown.ToggleLabel, null, (_, _) => Toggle()) { Enabled = false };
        _followTeams = new ToolStripMenuItem("Follow Teams") { CheckOnClick = true, Checked = true };
        _followTeams.CheckedChanged += (_, _) => RaiseUnlessSetting(FollowTeamsChanged, _followTeams.Checked);
        _teamsStatus = new ToolStripMenuItem("Teams: not signed in") { Enabled = false };
        var signIn = new ToolStripMenuItem("Sign in to Teams", null, (_, _) => Raise(SignInRequested));
        _startWithWindows = new ToolStripMenuItem("Start with Windows") { CheckOnClick = true, Checked = true };
        _startWithWindows.CheckedChanged += (_, _) => RaiseUnlessSetting(StartWithWindowsChanged, _startWithWindows.Checked);
        var exit = new ToolStripMenuItem("Exit", null, (_, _) => ExitThread());

        _menu = new ContextMenuStrip();
        _menu.Items.AddRange(
        [
            _toggle,
            new ToolStripSeparator(),
            _followTeams,
            _teamsStatus,
            signIn,
            new ToolStripSeparator(),
            _startWithWindows,
            exit,
        ]);

        _icon = new NotifyIcon
        {
            ContextMenuStrip = _menu,
            Icon = Icons.For(_shown.Status),
            Text = _shown.Tooltip,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                Toggle();
            }
        };

        _hub.ConnectedChanged += OnHubChanged;
        _hub.StateReceived += OnHubChanged;
        Refresh();
        _icon.Visible = true;
    }

    /// <summary>Raised on the UI thread when the user ticks or unticks Follow Teams.</summary>
    public event Action<bool>? FollowTeamsChanged;

    /// <summary>Raised on the UI thread when the user clicks Sign in to Teams.</summary>
    public event Action? SignInRequested;

    /// <summary>Raised on the UI thread when the user ticks or unticks Start with Windows.</summary>
    public event Action<bool>? StartWithWindowsChanged;

    /// <summary>Replaces the whole Teams status line, e.g. <c>Teams: Busy</c>.</summary>
    public void SetTeamsStatusText(string text) => OnUi(() => _teamsStatus.Text = text);

    /// <summary>Sets the Follow Teams tick without raising <see cref="FollowTeamsChanged"/>.</summary>
    public void SetFollowTeams(bool on) => OnUi(() => SetCheck(_followTeams, on));

    /// <summary>Sets the Start with Windows tick without raising <see cref="StartWithWindowsChanged"/>.</summary>
    public void SetStartWithWindows(bool on) => OnUi(() => SetCheck(_startWithWindows, on));

    protected override void ExitThreadCore()
    {
        Close();
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Close();
            _menu.Dispose();
            _ui.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>Stops listening to the hub and removes the icon, so no ghost icon is left behind.</summary>
    private void Close()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        _hub.ConnectedChanged -= OnHubChanged;
        _hub.StateReceived -= OnHubChanged;
        _icon.Visible = false;
        _icon.Dispose();
    }

    // Called on HubConnection's worker thread.
    private void OnHubChanged<T>(T _) => OnUi(Refresh);

    /// <summary>Re-reads the hub's current state, so a burst of events always ends on the latest one.</summary>
    private void Refresh()
    {
        _shown = TrayPresentation.For(_hub.IsConnected, _hub.LastState);
        _icon.Icon = Icons.For(_shown.Status);
        _icon.Text = _shown.Tooltip;
        _toggle.Text = _shown.ToggleLabel;
        _toggle.Enabled = _shown.ToggleEnabled;
    }

    private async void Toggle()
    {
        // Decide from the hub's state now, not the possibly older menu, so a double click toggles twice.
        var target = TrayPresentation.For(_hub.IsConnected, _hub.LastState).ToggleTarget;
        if (target is null)
        {
            return; // hub missing
        }

        try
        {
            // The resulting STATE line updates the icon; a failed write leaves it as it was.
            await _hub.SetAsync(target.Value);
        }
        catch (Exception)
        {
            // SetAsync reports failure by returning false; never let an async void handler crash the app.
        }
    }

    private void SetCheck(ToolStripMenuItem item, bool on)
    {
        _setting = true;
        try
        {
            item.Checked = on;
        }
        finally
        {
            _setting = false;
        }
    }

    private void RaiseUnlessSetting(Action<bool>? handler, bool value)
    {
        if (!_setting)
        {
            handler?.Invoke(value);
        }
    }

    private static void Raise(Action? handler) => handler?.Invoke();

    /// <summary>Runs <paramref name="action"/> on the UI thread; dropped once the tray has closed.</summary>
    private void OnUi(Action action)
    {
        if (_closed)
        {
            return;
        }

        if (Environment.CurrentManagedThreadId == _uiThreadId)
        {
            action();
            return;
        }

        try
        {
            _ui.Post(_ => { if (!_closed) action(); }, null);
        }
        catch (Exception)
        {
            // The UI thread is shutting down; nothing left to update.
        }
    }
}
