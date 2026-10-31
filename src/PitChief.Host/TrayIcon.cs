using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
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

/// <summary>PitChief's icon, drawn at runtime: an accent-yellow disc with a dark "P".</summary>
public static class AppIcon
{
    public static Icon CreateIcon()
    {
        var png = CreatePng(32);
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            // ICONDIR + one ICONDIRENTRY pointing at PNG data (supported since Windows Vista).
            writer.Write((short)0);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write((byte)32);
            writer.Write((byte)32);
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((short)1);
            writer.Write((short)32);
            writer.Write(png.Length);
            writer.Write(6 + 16);
            writer.Write(png);
        }

        stream.Position = 0;
        return new Icon(stream);
    }

    public static byte[] CreatePng(int size)
    {
        using var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            graphics.Clear(Color.Transparent);

            using var disc = new SolidBrush(ColorTranslator.FromHtml(Theme.Accent));
            graphics.FillEllipse(disc, 1, 1, size - 2, size - 2);

            using var font = new Font("Segoe UI", size * 0.5f, System.Drawing.FontStyle.Bold, GraphicsUnit.Pixel);
            using var text = new SolidBrush(ColorTranslator.FromHtml(Theme.Background));
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            graphics.DrawString("P", font, text, new RectangleF(0, 0, size, size + 1), format);
        }

        using var output = new MemoryStream();
        bitmap.Save(output, ImageFormat.Png);
        return output.ToArray();
    }
}
