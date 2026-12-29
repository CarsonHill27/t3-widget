using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace T3Widget;

/// <summary>Colours for the five token categories, used by the stacked bars, the legend and the
/// per-agent breakdowns. Fixed pastels that stay distinct on every dark theme.</summary>
internal static class TokenPalette
{
    public static readonly Color Input = C("#7DA2F8");
    public static readonly Color CacheWrite = C("#B98CF0");
    public static readonly Color CacheRead = C("#57D9C6");
    public static readonly Color Output = C("#6FCF97");
    public static readonly Color Thinking = C("#EE9BC0");

    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    public static IEnumerable<(string Label, string Short, long Value, Color Color)> Parts(TokenBucket b)
    {
        yield return ("Input", "in", b.Input, Input);
        yield return ("Cache write", "write", b.CacheWrite, CacheWrite);
        yield return ("Cache read", "read", b.CacheRead, CacheRead);
        yield return ("Output", "out", b.Output, Output);
        yield return ("Thinking", "think", b.Thinking, Thinking);
    }
}

/// <summary>A horizontal bar split into the five token categories, proportional to each one's share.</summary>
public sealed class TokenBar : FrameworkElement
{
    private TokenBucket _bucket;
    private readonly Brush _track;
    private readonly double _height;

    public TokenBar(TokenBucket bucket, Theme theme, double height = 8)
    {
        _bucket = bucket;
        _height = height;
        var brush = new SolidColorBrush(theme.Track);
        brush.Freeze();
        _track = brush;
    }

    public void Set(TokenBucket bucket) { _bucket = bucket; InvalidateVisual(); }

    protected override Size MeasureOverride(Size available) => new(available.Width, _height);

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        if (w <= 0) return;
        var radius = Math.Min(_height / 2, w / 2);
        dc.DrawRoundedRectangle(_track, null, new Rect(0, 0, w, _height), radius, radius);
        var total = _bucket.Total;
        if (total <= 0) return;
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, _height), radius, radius));
        var x = 0.0;
        foreach (var (value, color) in TokenPalette.Parts(_bucket).Select(p => (p.Value, p.Color)))
        {
            if (value <= 0) continue;
            var segW = value / (double)total * w;
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            dc.DrawRectangle(brush, null, new Rect(x, 0, segW, _height));
            x += segW;
        }
        dc.Pop();
    }
}

/// <summary>Fourteen small vertical bars, one per day, tallest day filling the height. Hovering a bar
/// names that day and its total.</summary>
public sealed class TrendChart : FrameworkElement
{
    private const double ChartHeight = 44;
    private const double Gap = 3;
    private readonly Theme _theme;
    private readonly int _span;
    private readonly Brush _bar, _today, _baseline;
    private string _todayKey = "";
    private IReadOnlyDictionary<string, TokenBucket> _days = new Dictionary<string, TokenBucket>();

    public TrendChart(Theme theme, int span)
    {
        _theme = theme;
        _span = span;
        _bar = Frozen(theme.GaugeFrom);
        _today = Frozen(theme.GaugeTo);
        _baseline = Frozen(theme.Track);
        MouseLeave += (_, _) => ToolTip = null;
    }

    public void Set(string todayKey, IReadOnlyDictionary<string, TokenBucket> days)
    {
        _todayKey = todayKey;
        _days = days;
        InvalidateVisual();
    }

    private static Brush Frozen(Color color) { var b = new SolidColorBrush(color); b.Freeze(); return b; }

    protected override Size MeasureOverride(Size available) => new(available.Width, ChartHeight);

    private double Totals(double[] into, out double max)
    {
        Array.Clear(into);
        max = 0;
        if (!DateTime.TryParse(_todayKey, out var today)) return 0;
        for (var i = 0; i < _span; i++)
        {
            var key = today.AddDays(-( _span - 1 - i)).ToString("yyyy-MM-dd");
            var total = _days.TryGetValue(key, out var bucket) ? bucket.Total : 0;
            into[i] = total;
            if (total > max) max = total;
        }
        return max;
    }

    private double BarWidth(double available) => Math.Max(2, (available - Gap * (_span - 1)) / _span);

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, ChartHeight)); // keeps the whole strip hoverable
        var totals = new double[_span];
        Totals(totals, out var max);
        if (max <= 0 || w <= 0)
        {
            dc.DrawRectangle(_baseline, null, new Rect(0, ChartHeight - 1, w, 1));
            return;
        }
        var barW = BarWidth(w);
        for (var i = 0; i < _span; i++)
        {
            var barH = totals[i] / max * (ChartHeight - 2);
            if (barH <= 0) continue;
            var x = i * (barW + Gap);
            var r = Math.Min(2, barW / 2);
            dc.DrawRoundedRectangle(i == _span - 1 ? _today : _bar, null, new Rect(x, ChartHeight - barH, barW, barH), r, r);
        }
        dc.DrawRectangle(_baseline, null, new Rect(0, ChartHeight - 1, w, 1));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!DateTime.TryParse(_todayKey, out var today)) { ToolTip = null; return; }
        var barW = BarWidth(ActualWidth);
        var i = (int)Math.Floor(e.GetPosition(this).X / (barW + Gap));
        if (i < 0 || i >= _span) { ToolTip = null; return; }
        var day = today.AddDays(-(_span - 1 - i));
        var total = _days.TryGetValue(day.ToString("yyyy-MM-dd"), out var bucket) ? bucket.Total : 0;
        ToolTip = $"{day:MMM d} · {Format.Tokens(total)} tokens";
    }
}

/// <summary>The optional popout that opens when the usage area is clicked: how every agent and provider
/// burned tokens, split into input, cache writes, cache reads, output and thinking, plus a two-week trend.
/// Hidden until asked for, re-scans while open, and remembers where it was put.</summary>
public sealed class UsageWindow : Window
{
    private readonly TokenData _tokenData = new(T3Data.DefaultHome);
    private readonly StackPanel _root = new() { Margin = new Thickness(16, 13, 16, 15) };
    private readonly TextBlock _title;
    private readonly TextBlock _status;
    private readonly TokenBar _totalBar;
    private readonly TextBlock _grandTotal;
    private readonly WrapPanel _legend = new();
    private readonly Border _trendHost;
    private readonly StackPanel _providerPanel = new();
    private readonly StackPanel _agentPanel = new();
    private readonly TextBlock _agentCount;
    private readonly ScrollViewer _agentScroll;
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(10) };
    private Theme _theme;
    private bool _open, _scanning;
    private int _gen;
    // Renders are numbered as they're queued. The dispatcher draws by priority, not queue order,
    // so an older partial report can overtake a newer one; only the newest is ever drawn.
    private int _renderSeq, _appliedSeq;
    private TokenReport? _report;

    public UsageWindow(Theme theme)
    {
        _theme = theme;

        Title = "Token usage";
        Width = 440;
        SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = true;
        ShowActivated = true;
        FontFamily = new FontFamily("Bahnschrift, Segoe UI");
        FontSize = 13;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Background = Paint(theme.Surface);

        _title = Label("Token usage", theme.Ink, 16, weight: FontWeights.SemiBold);
        _status = Label("", theme.Soft, 11, top: 1);
        _totalBar = new TokenBar(new TokenBucket(), theme, 10);
        _grandTotal = Label("0", theme.Ink, 21, weight: FontWeights.SemiBold);
        _grandTotal.HorizontalAlignment = HorizontalAlignment.Right;
        _trendHost = new Border();
        _agentCount = Label("", theme.Soft, 11);
        _agentCount.HorizontalAlignment = HorizontalAlignment.Right;
        _agentScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = 330,
            Margin = new Thickness(0, 6, 0, 0),
        };
        _agentScroll.Content = _agentPanel;

        BuildLayout();
        _refresh.Tick += (_, _) => Scan();
        SourceInitialized += (_, _) => RoundCorners();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Dismiss(); };
        Closed += (_, _) => { _open = false; _refresh.Stop(); };
    }

    private void BuildLayout()
    {
        var refresh = IconButton("↻", "Refresh now", Scan, "Segoe UI");
        var close = IconButton("×", "Close", Dismiss);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(refresh);
        buttons.Children.Add(close);

        var header = new Grid { Background = Brushes.Transparent };
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        Grid.SetColumn(_title, 0);
        Grid.SetColumn(buttons, 2);
        header.Children.Add(_title);
        header.Children.Add(buttons);
        header.MouseLeftButtonDown += HeaderDrag;

        _root.Children.Add(header);
        _root.Children.Add(_status);

        // Total card: the whole burn, one stacked bar, and the key.
        var totalRow = new Grid();
        totalRow.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        totalRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var allLabel = Label("All providers", _theme.Soft, 12);
        Grid.SetColumn(allLabel, 0);
        totalRow.Children.Add(allLabel);
        totalRow.Children.Add(_grandTotal);
        Grid.SetColumn(_grandTotal, 1);

        var cardStack = new StackPanel();
        cardStack.Children.Add(totalRow);
        _totalBar.Margin = new Thickness(0, 8, 0, 9);
        cardStack.Children.Add(_totalBar);
        cardStack.Children.Add(_legend);
        var card = new Border
        {
            Background = Paint(_theme.Raised),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 10, 12, 11),
            Margin = new Thickness(0, 8, 0, 0),
            Child = cardStack,
        };
        _root.Children.Add(card);

        _root.Children.Add(Section("Last 14 days", top: 15));
        _trendHost.Margin = new Thickness(0, 6, 0, 0);
        _root.Children.Add(_trendHost);

        _root.Children.Add(Section("By provider", top: 15));
        _providerPanel.Margin = new Thickness(0, 6, 0, 0);
        _root.Children.Add(_providerPanel);

        var agentHead = new Grid();
        agentHead.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        agentHead.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        var agentLabel = Section("By agent", top: 15);
        Grid.SetColumn(agentLabel, 0);
        Grid.SetColumn(_agentCount, 1);
        agentHead.Children.Add(agentLabel);
        agentHead.Children.Add(_agentCount);
        _root.Children.Add(agentHead);
        _root.Children.Add(_agentScroll);

        Content = _root;
    }

    private TextBlock Section(string text, double top) => new()
    {
        Text = text,
        Foreground = Paint(_theme.Soft),
        FontSize = 11,
        FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(0, top, 0, 0),
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private Border IconButton(string glyph, string tooltip, Action onClick, string? fontFamily = null)
    {
        var text = new TextBlock
        {
            Text = glyph,
            Foreground = Paint(_theme.Soft),
            FontSize = glyph == "×" ? 16 : 14,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (fontFamily is not null) text.FontFamily = new FontFamily(fontFamily);
        var button = new Border
        {
            Child = text,
            Width = 26,
            Height = 24,
            CornerRadius = new CornerRadius(5),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            ToolTip = tooltip,
        };
        button.MouseEnter += (_, _) => { button.Background = Paint(_theme.Raised); text.Foreground = Paint(_theme.Ink); };
        button.MouseLeave += (_, _) => { button.Background = Brushes.Transparent; text.Foreground = Paint(_theme.Soft); };
        button.MouseLeftButtonDown += (_, e) => { e.Handled = true; onClick(); };
        return button;
    }

    private void HeaderDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || Mouse.LeftButton != MouseButtonState.Pressed) return;
        DragMove();
        Settings.Save(Settings.Current with { UsageLeft = Left, UsageTop = Top });
    }

    // ---- Lifecycle ----

    public void Open()
    {
        _open = true;
        _gen++;
        PlaceOnScreen();
        Show();
        Activate();
        _status.Text = "Reading token logs…";
        _refresh.Start();
        Scan();
    }

    private void Dismiss()
    {
        _open = false;
        _refresh.Stop();
        Hide();
    }

    private void PlaceOnScreen()
    {
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (Settings.Current is { UsageLeft: { } x, UsageTop: { } y } && screen.Contains(new Rect(x, y, 120, 40)))
            (Left, Top) = (x, y);
        else
        {
            var work = SystemParameters.WorkArea;
            (Left, Top) = (work.Right - Width - 24, work.Top + 24);
        }
    }

    private void Scan()
    {
        if (_scanning) return;
        _scanning = true;
        var gen = _gen;
        var data = _tokenData;
        var now = DateTimeOffset.Now;
        var lastRender = DateTime.MinValue;
        Task.Run(() =>
        {
            try
            {
                TokenReport final = data.Read(now, report =>
                {
                    if (gen != _gen) return;
                    var at = DateTime.UtcNow;
                    if (at - lastRender < TimeSpan.FromMilliseconds(180)) return;
                    lastRender = at;
                    var seq = Interlocked.Increment(ref _renderSeq);
                    Dispatcher.BeginInvoke(DispatcherPriority.Background,
                        () => { if (gen == _gen && _open && seq > _appliedSeq) { _appliedSeq = seq; Render(report); } });
                });
                if (gen != _gen) return;
                var seq = Interlocked.Increment(ref _renderSeq);
                Dispatcher.BeginInvoke(() => { if (gen == _gen && _open && seq > _appliedSeq) { _appliedSeq = seq; Render(final); } });
            }
            catch (Exception e)
            {
                if (gen != _gen) return;
                var seq = Interlocked.Increment(ref _renderSeq);
                Dispatcher.BeginInvoke(() => { if (gen == _gen && _open && seq > _appliedSeq) { _appliedSeq = seq; _status.Text = e.Message; } });
            }
            finally { _scanning = false; }
        });
    }

    // ---- Rendering ----

    public void ApplyTheme(Theme theme)
    {
        _theme = theme;
        Background = Paint(theme.Surface);
        _title.Foreground = Paint(theme.Ink);
        _status.Foreground = Paint(theme.Soft);
        if (_report is { } report) Render(report);
    }

    private void Render(TokenReport report)
    {
        _report = report;
        var agents = report.Threads.Count(t => t.AllTime.Total > 0);
        _status.Text = !report.Done
            ? $"Reading token logs… {report.Scanned} / {report.Files}"
            : report.Error is { } error ? error
            : $"Updated {DateTime.Now:h:mm tt}" + (agents > 0 ? $" · {agents} agent{(agents == 1 ? "" : "s")}" : "");

        var grand = new TokenBucket();
        foreach (var bucket in report.ProviderTotals.Values) grand += bucket;
        _grandTotal.Text = Format.Tokens(grand.Total);
        _totalBar.Set(grand);
        BuildLegend(grand);
        BuildTrend(report);
        BuildProviders(report, grand);
        BuildAgents(report);
    }

    private void BuildLegend(TokenBucket grand)
    {
        _legend.Children.Clear();
        foreach (var (label, _, value, color) in TokenPalette.Parts(grand))
        {
            var dot = new Border
            {
                Width = 8, Height = 8, CornerRadius = new CornerRadius(2),
                Background = Paint(color), VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0),
            };
            var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 13, 2) };
            item.Children.Add(dot);
            item.Children.Add(Label($"{label} {Format.Tokens(value)}", _theme.Soft, 11));
            _legend.Children.Add(item);
        }
    }

    private void BuildTrend(TokenReport report)
    {
        var chart = new TrendChart(_theme, TokenData.TrendDays);
        chart.Set(report.TodayKey, report.Days);
        _trendHost.Child = chart;
    }

    private void BuildProviders(TokenReport report, TokenBucket grand)
    {
        _providerPanel.Children.Clear();
        var grandTotal = grand.Total;
        var any = false;
        foreach (var (name, bucket) in report.ProviderTotals.OrderByDescending(p => p.Value.Total))
        {
            if (bucket.Total <= 0) continue;
            any = true;
            var row = new Grid();
            row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            var nameLabel = Label(name, _theme.Ink, 13, weight: FontWeights.SemiBold);
            var totalLabel = Label(Format.Tokens(bucket.Total), _theme.Soft, 12);
            totalLabel.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(nameLabel, 0);
            Grid.SetColumn(totalLabel, 1);
            row.Children.Add(nameLabel);
            row.Children.Add(totalLabel);
            _providerPanel.Children.Add(row);
            var bar = MagnitudeBar(grandTotal > 0 ? bucket.Total / (double)grandTotal : 0);
            bar.Margin = new Thickness(0, 4, 0, 11);
            _providerPanel.Children.Add(bar);
        }
        if (!any) _providerPanel.Children.Add(Label("No provider data yet.", _theme.Soft, 12));
    }

    private FrameworkElement MagnitudeBar(double share)
    {
        share = Math.Clamp(share, 0, 1);
        var full = share >= 0.999;
        var fill = new Border
        {
            Background = Paint(_theme.GaugeFrom),
            CornerRadius = full ? new CornerRadius(3) : new CornerRadius(3, 0, 0, 3),
        };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(Math.Max(share, 0.001), GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(Math.Max(1 - share, 0.001), GridUnitType.Star) });
        Grid.SetColumn(fill, 0);
        grid.Children.Add(fill);
        return new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Paint(_theme.Track), Child = grid };
    }

    private void BuildAgents(TokenReport report)
    {
        _agentPanel.Children.Clear();
        var rows = report.Threads.Where(t => t.AllTime.Total > 0)
            .OrderByDescending(t => t.AllTime.Total)
            .ThenByDescending(t => t.Today.Total)
            .ToList();
        _agentCount.Text = rows.Count > 0 ? $"{rows.Count} tracked" : "";
        foreach (var thread in rows) _agentPanel.Children.Add(AgentTokenRow(thread));
        if (rows.Count == 0)
            _agentPanel.Children.Add(Label("No token usage recorded for these threads yet.", _theme.Soft, 12, wrap: true));
    }

    private Border AgentTokenRow(ThreadTokens thread)
    {
        var bucket = thread.AllTime;
        var title = Label(thread.Title, _theme.Ink, weight: FontWeights.SemiBold);
        var allTime = Label(Format.Tokens(bucket.Total), _theme.Ink, weight: FontWeights.SemiBold);
        allTime.HorizontalAlignment = HorizontalAlignment.Right;
        var line1 = new Grid();
        line1.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        line1.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        Grid.SetColumn(title, 0);
        Grid.SetColumn(allTime, 1);
        line1.Children.Add(title);
        line1.Children.Add(allTime);

        var stack = new StackPanel();
        stack.Children.Add(line1);
        stack.Children.Add(Label($"{thread.Provider} · today {Format.Tokens(thread.Today.Total)}", _theme.Soft, 11, top: 1));

        var bar = new TokenBar(bucket, _theme, 6);
        bar.Margin = new Thickness(0, 5, 0, 5);
        stack.Children.Add(bar);

        var details = string.Join("   ·   ", TokenPalette.Parts(bucket)
            .Where(p => p.Value > 0)
            .Select(p => $"{p.Short} {Format.Tokens(p.Value)}"));
        if (details.Length > 0) stack.Children.Add(Label(details, _theme.Soft, 11));

        var row = new Border
        {
            Child = stack,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 6, 8, 7),
            Margin = new Thickness(0, 0, 0, 5),
            Background = Brushes.Transparent,
            ToolTip = AgentTip(thread),
        };
        row.MouseEnter += (_, _) => row.Background = Paint(_theme.Raised);
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        return row;
    }

    private static string AgentTip(ThreadTokens thread)
    {
        var bucket = thread.AllTime;
        var lines = new List<string> { thread.Title, thread.Provider };
        foreach (var (label, _, value, _) in TokenPalette.Parts(bucket))
            lines.Add($"{label}  {value.ToString("N0", CultureInfo.InvariantCulture)}");
        if (bucket.Calls > 0) lines.Add($"{bucket.Calls} calls");
        if (bucket.DurationMs > 0) lines.Add($"{Format.Span(TimeSpan.FromMilliseconds(bucket.DurationMs))} API time");
        lines.Add($"Today {Format.Tokens(thread.Today.Total)} · all time {Format.Tokens(bucket.Total)}");
        return string.Join("\n", lines);
    }

    // ---- Helpers ----

    private static TextBlock Label(string text, Color color, double size = 13, double top = 0, double bottom = 0, bool wrap = false, FontWeight? weight = null) => new()
    {
        Text = text, Foreground = Paint(color), FontSize = size, Margin = new Thickness(0, top, 0, bottom),
        FontWeight = weight ?? FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
    };

    private static SolidColorBrush Paint(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private void RoundCorners()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var round = 2;
        DwmSetWindowAttribute(handle, 33, ref round, sizeof(int));
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr handle, int attr, ref int value, int size);
}