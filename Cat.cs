using System.Windows;
using System.Windows.Media;

namespace T3Widget;

public enum Mood { Asleep, Working, Alert, Happy }

/// <summary>The pixel cat. It acts out what the agents are doing.</summary>
public sealed class Cat : FrameworkElement
{
    private const int Columns = 22, Rows = 17, Pixel = 3;

    // f fur, d stripe, w belly, p pink, e eye, L laptop, l its logo, ! alert, h heart, z snore
    private static readonly string[] Sitting =
    [
        "......................",
        "...f........f.........",
        "...ff......ff.........",
        "...fpf....fpf.........",
        "...ffffddffff.........",
        "..fffffddfffff........",
        "..ffffffffffff........",
        "..ffffffffffff........",
        "..ffffffffffff........",
        "..dfffwppwfffd........",
        "..fffwwwwwwfff........",
        "...ffffffffff.........",
        "....ffwwwwff..........",
        "...fffwwwwfff.........",
        "...fffwwwwfff.........",
        "...fffwwwwfff.........",
        "...fwwffffwwf.........",
    ];
    private static readonly string[] Curled =
    [
        "......................",
        "......................",
        "......................",
        "......................",
        "......................",
        "......................",
        "......................",
        "......................",
        "..f......f............",
        "..ff....ff............",
        "..fpfddfpfffdfd.......",
        ".ffffddfffffdfdff.....",
        ".fffffffffffffffff....",
        ".feefffeeffffffffff...",
        ".fffwppwfffffffffff...",
        ".ffwwwwwwffffffffdd...",
        "..fffffffddddddddd....",
    ];

    private Theme _theme = Theme.All[0];
    private Mood _mood = Mood.Asleep;
    private int _tick;
    private readonly Dictionary<char, Brush?> _brushes = [];

    public Cat()
    {
        Width = Columns * Pixel;
        Height = Rows * Pixel;
        RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
    }

    public void Show(Theme theme, Mood mood)
    {
        if (theme == _theme && mood == _mood) return;
        if (theme != _theme) _brushes.Clear();
        (_theme, _mood) = (theme, mood);
        InvalidateVisual();
    }

    public void Tick()
    {
        _tick++;
        if (_mood != Mood.Asleep || _tick % 4 == 0) InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        // Transparent backing, so the whole box can be petted.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, Width, Height));
        var art = (_mood == Mood.Asleep ? Curled : Sitting).Select(row => row.ToCharArray()).ToArray();
        void Put(int x, int y, string pixels)
        {
            for (var i = 0; i < pixels.Length; i++)
                if (pixels[i] != ' ') art[y][x + i] = pixels[i];
        }

        var lift = 0;
        switch (_mood)
        {
            case Mood.Asleep:
                var snore = _tick / 4 % 3;
                if (snore > 0) { Put(13, 6, "zz"); Put(13, 7, "zz"); }
                if (snore > 1) { Put(17, 2, "zzz"); Put(18, 3, "z"); Put(17, 4, "zzz"); }
                break;

            case Mood.Working:
                var blink = _tick % 14 == 0;
                if (!blink) { Put(4, 7, "ee"); Put(10, 7, "ee"); }
                Put(4, 8, "ee"); Put(10, 8, "ee");
                Tail(_tick / 3 % 2 == 0);
                for (var y = 13; y < 17; y++) Put(2, y, "LLLLLLLLLLLL");
                Put(7, 14, "ll"); Put(7, 15, "ll");
                // Paws take turns on the keys.
                var left = _tick % 2 == 0;
                Put(4, 12, "ww"); Put(10, 12, "ww");
                Put(left ? 4 : 10, 13, "ww");
                break;

            case Mood.Alert:
                Put(4, 6, "ee"); Put(10, 6, "ee"); Put(4, 7, "ee"); Put(10, 7, "ee"); Put(4, 8, "ee"); Put(10, 8, "ee");
                for (var y = 1; y < 6; y++) Put(17, y, "!!");
                Put(17, 7, "!!"); Put(17, 8, "!!");
                Tail(_tick % 2 == 0);
                lift = _tick % 4 == 1 ? 1 : 0;
                break;

            case Mood.Happy:
                Put(4, 7, "ee"); Put(3, 8, "e  e"); Put(10, 7, "ee"); Put(9, 8, "e  e");
                var float_ = _tick % 3;
                Put(16, 3 - float_, "h h"); Put(16, 4 - float_, "hhh"); Put(17, 5 - float_, "h");
                Tail(_tick % 2 == 0);
                break;
        }

        void Tail(bool up)
        {
            if (up) { Put(15, 11, "ff"); Put(15, 12, "ff"); Put(14, 13, "ff"); Put(13, 14, "fff"); Put(13, 15, "ff"); }
            else { Put(16, 13, "ff"); Put(15, 14, "fff"); Put(13, 15, "ffff"); }
        }

        for (var y = 0; y < Rows; y++)
            for (int x = 0, run; x < Columns; x += run)
            {
                // Draw neighbours of the same colour as one block.
                var c = art[y][x];
                for (run = 1; x + run < Columns && art[y][x + run] == c;) run++;
                var top = (y - (c == '!' ? 0 : lift)) * Pixel;
                if (top >= 0 && BrushFor(c) is { } brush) dc.DrawRectangle(brush, null, new Rect(x * Pixel, top, run * Pixel, Pixel));
            }
    }

    private Brush? BrushFor(char c)
    {
        if (_brushes.TryGetValue(c, out var known)) return known;
        var brush = Paint(c) is { } color ? new SolidColorBrush(color) : null;
        brush?.Freeze();
        return _brushes[c] = brush;
    }

    private Color? Paint(char c) => c switch
    {
        'f' => _theme.Fur, 'd' => _theme.Stripe, 'w' => _theme.Belly, 'e' => _theme.Eye,
        'p' or 'h' => Theme.Pink, 'L' => Theme.Screen, 'l' => Theme.ScreenLogo,
        '!' => _theme.Warn, 'z' => _theme.Soft, _ => null,
    };
}
