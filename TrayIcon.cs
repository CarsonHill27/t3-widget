using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

namespace T3Widget;

/// <summary>The dog by the clock: hover for a summary, left-click to peek at the widget, right-click for the menu.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon = new();
    private string _drawn = "";
    private IntPtr _handle;

    public TrayIcon(Action peek, Action menu) =>
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) peek();
            else if (e.Button == Forms.MouseButtons.Right) menu();
        };

    public void Update(Snapshot s, Theme theme)
    {
        var now = DateTimeOffset.Now;
        var badge = Badge(s, theme);
        var awake = s.T3Running && (s.Agents.Any(a => a.State is AgentState.Working or AgentState.Background or AgentState.NeedsYou) || s.LocalQwen?.InUse == true);
        var size = Forms.SystemInformation.SmallIconSize.Width;
        var key = $"{theme.Name} {badge} {awake} {size}";
        if (key != _drawn)
        {
            _drawn = key;
            SetImage(Draw(theme, awake, badge, size));
        }
        var text = Tooltip(s, now);
        if (_icon.Text != text) _icon.Text = text;
        _icon.Visible = Settings.Current.TrayIcon;
    }

    public void Hide() => _icon.Visible = false;

    public static Color? Badge(Snapshot s, Theme theme) =>
        !s.T3Running ? null
        : s.Agents.Any(a => a.State == AgentState.NeedsYou) || s.LocalQwen?.NeedsYou > 0 ? Theme.Alert
        : s.Agents.Any(a => a is { State: AgentState.Failed, Unseen: true }) ? theme.Bad
        : s.Agents.Any(a => a.State is AgentState.Working or AgentState.Background) || s.LocalQwen is { ActiveRuns: > 0 } or { BackgroundTasks: > 0 } ? theme.Working
        : s.Agents.Any(a => a is { State: AgentState.Finished, Unseen: true }) ? theme.Done
        : null;

    public static string Tooltip(Snapshot s, DateTimeOffset now)
    {
        var lines = new[] { WidgetWindow.Summary(s, now).Headline }
            .Concat(s.Usage.Select(p => $"{p.Name}: {Format.Usage(p, now)}"))
            .Concat(s.LocalQwen is { } qwen ? new[] { $"{qwen.Name}: {Format.LocalSummary(qwen, now)}" } : []);
        var text = "";
        // Windows allows 127 characters, so stop at the last whole line that fits.
        foreach (var line in lines)
        {
            if (text.Length + line.Length + 1 > 127) break;
            text += (text.Length > 0 ? "\n" : "") + line;
        }
        return text;
    }

    public static BitmapSource Draw(Theme theme, bool awake, Color? badge, int size)
    {
        var visual = new DrawingVisual();
        RenderOptions.SetEdgeMode(visual, EdgeMode.Aliased);
        using (var dc = visual.RenderOpen())
        {
            var scale = size / 16.0;
            // The face moves up to leave room for the dot under its chin.
            Dog.DrawHead(dc, theme, awake, 0, (badge is null ? 2 : -1) * scale, scale);
            if (badge is { } color)
                dc.DrawRectangle(new SolidColorBrush(color), null, new Rect(10 * scale, 11 * scale, 5 * scale, 5 * scale));
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }

    private void SetImage(BitmapSource source)
    {
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(source));
        using var stream = new System.IO.MemoryStream();
        png.Save(stream);
        using var bitmap = new System.Drawing.Bitmap(stream);
        var handle = bitmap.GetHicon();
        _icon.Icon = System.Drawing.Icon.FromHandle(handle);
        if (_handle != IntPtr.Zero) DestroyIcon(_handle);
        _handle = handle;
    }

    public void Dispose()
    {
        _icon.Dispose();
        if (_handle != IntPtr.Zero) DestroyIcon(_handle);
        _handle = IntPtr.Zero;
    }

    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
}
