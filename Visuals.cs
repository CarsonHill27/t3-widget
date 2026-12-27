using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace T3Widget;

/// <summary>A row of blocks that fills up, with a notch for how much of the window's time has passed.</summary>
public sealed class Gauge(Theme theme, bool danger, double? elapsed) : FrameworkElement
{
    private const int Cells = 24;
    private const double Gap = 2, Bar = 9;

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double),
        typeof(Gauge), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    public void Fill(double from, double to, bool animate)
    {
        Value = to;
        if (animate && Math.Abs(from - to) > 0.5)
            BeginAnimation(ValueProperty, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(700))
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }

    protected override Size MeasureOverride(Size available) => new(0, Bar + 7);

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // so the tooltip works between blocks
        var cell = (ActualWidth - Gap * (Cells - 1)) / Cells;
        var lit = Math.Clamp(Value, 0, 100) / 100 * Cells;
        for (var i = 0; i < Cells; i++)
        {
            var box = new Rect(i * (cell + Gap), 0, cell, Bar);
            dc.DrawRoundedRectangle(new SolidColorBrush(theme.Track), null, box, 2, 2);
            var share = Math.Clamp(lit - i, 0, 1);
            if (share <= 0) continue;
            var color = danger ? theme.Bad : Mix(theme.GaugeFrom, theme.GaugeTo, i / (Cells - 1d));
            // The last block fades in, so small changes still show.
            dc.DrawRoundedRectangle(new SolidColorBrush(color) { Opacity = 0.25 + 0.75 * share }, null, box, 2, 2);
        }
        if (elapsed is { } e)
            dc.DrawRoundedRectangle(new SolidColorBrush(theme.Soft), null,
                new Rect(Math.Clamp(e, 0, 1) * (ActualWidth - 3), Bar + 2, 3, 5), 1, 1);
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
}

/// <summary>Three little blocks that take turns lighting up while an agent works.</summary>
public sealed class WorkingDots : FrameworkElement
{
    private readonly Brush _brush;
    private int _tick;

    public WorkingDots(Color color)
    {
        _brush = new SolidColorBrush(color);
        Width = 16;
        Height = 4;
        VerticalAlignment = VerticalAlignment.Center;
        Margin = new Thickness(0, 1, 6, 0);
    }

    public void Tick() { _tick++; InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        for (var i = 0; i < 3; i++)
        {
            dc.PushOpacity(_tick % 3 == i ? 1 : 0.35);
            dc.DrawRoundedRectangle(_brush, null, new Rect(i * 6, 0, 4, 4), 1, 1);
            dc.Pop();
        }
    }
}

/// <summary>A short burst over the whole widget when a thread finishes.</summary>
public sealed class Confetti : FrameworkElement
{
    private const double Seconds = 1.8;
    private readonly List<(double X, double Vx, double Vy, double Size, Brush Brush)> _bits = [];

    public static readonly DependencyProperty TimeProperty = DependencyProperty.Register("Time", typeof(double),
        typeof(Confetti), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public Confetti() => IsHitTestVisible = false;

    public void Burst(Theme theme)
    {
        Color[] colors = [theme.GaugeFrom, theme.GaugeTo, theme.Done, Theme.Alert, Theme.Pink];
        _bits.Clear();
        for (var i = 0; i < 46; i++)
            _bits.Add((46, Random.Shared.NextDouble() * 300 - 60, -60 - Random.Shared.NextDouble() * 190,
                Random.Shared.Next(1, 3) * 3, new SolidColorBrush(colors[i % colors.Length])));
        var play = new DoubleAnimation(0, Seconds, TimeSpan.FromSeconds(Seconds)) { FillBehavior = FillBehavior.Stop };
        Timeline.SetDesiredFrameRate(play, 30);
        play.Completed += (_, _) => { _bits.Clear(); InvalidateVisual(); };
        BeginAnimation(TimeProperty, play);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var t = (double)GetValue(TimeProperty);
        if (_bits.Count == 0) return;
        dc.PushOpacity(Math.Clamp((Seconds - t) * 2, 0, 1));
        foreach (var b in _bits)
            dc.DrawRectangle(b.Brush, null, new Rect(b.X + b.Vx * t, 50 + b.Vy * t + 260 * t * t, b.Size, b.Size));
        dc.Pop();
    }
}
