using System.Drawing;
using System.Windows.Forms;
using System.Windows.Threading;
using PitChief.UI;

namespace PitChief.Host;

/// <summary>Notification-area icon with the "Show" / "Exit" menu; texts follow the UI language.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly AppState _state;
    private readonly Dispatcher _dispatcher;
    private readonly NotifyIcon _notifyIcon;
    private readonly Icon _icon;
    private readonly ToolStripMenuItem _showItem;
    private readonly ToolStripMenuItem _exitItem;
    private bool _disposed;

    public TrayIcon(AppState state, Dispatcher dispatcher)
    {
        _state = state;
        _dispatcher = dispatcher;
        _icon = AppIcon.CreateIcon();

        _showItem = new ToolStripMenuItem();
        _showItem.Click += (_, _) => ShowRequested?.Invoke(this, EventArgs.Empty);
        _exitItem = new ToolStripMenuItem();
        _exitItem.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);

        var menu = new ContextMenuStrip();
        menu.Items.Add(_showItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_exitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = _icon,
            Text = "PitChief",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _notifyIcon.DoubleClick += (_, _) => ShowRequested?.Invoke(this, EventArgs.Empty);

        UpdateTexts();
        _state.Changed += OnStateChanged;
    }

    public event EventHandler? ShowRequested;

    public event EventHandler? ExitRequested;

    public void ShowBalloon(string text) => _notifyIcon.ShowBalloonTip(3000, "PitChief", text, ToolTipIcon.Info);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _state.Changed -= OnStateChanged;
        _notifyIcon.Visible = false;
        _notifyIcon.ContextMenuStrip?.Dispose();
        _notifyIcon.Dispose();
        _icon.Dispose();
    }

    // AppState.Changed may arrive on a thread-pool thread (supervisor status changes).
    private void OnStateChanged() => _dispatcher.BeginInvoke(UpdateTexts);

    private void UpdateTexts()
    {
        if (_disposed) return;

        _showItem.Text = Texts.Get("TrayShow", _state.Culture);
        _exitItem.Text = Texts.Get("TrayExit", _state.Culture);
    }
}

/// <summary>
/// PitChief's mark (voice wave, racing line, car) from <c>assets/brand/pitchief.ico</c>, embedded in the exe; the file
/// holds 16-256 px, so each place picks the size it needs (the 16-24 px frames show the wave only).
/// </summary>
public static class AppIcon
{
    private const string Resource = "PitChief.Host.pitchief.ico";

    public static Stream OpenIco()
        => typeof(AppIcon).Assembly.GetManifestResourceStream(Resource)
           ?? throw new InvalidOperationException($"Embedded icon {Resource} is missing.");

    /// <summary>The tray's size (16 px at 100 %, more at higher scaling).</summary>
    public static Icon CreateIcon()
    {
        using var stream = OpenIco();
        return new Icon(stream, SystemInformation.SmallIconSize);
    }
}
