using System.Windows;
using System.Windows.Media;

namespace T3Widget;

public enum Mood { Asleep, Working, Alert, Happy, Treat }

public enum Breed { Shiba, Samoyed, Beagle, Bernese }

/// <summary>The pixel dog. It acts out what the agents are doing.</summary>
public sealed class Dog : FrameworkElement
{
    private const int Columns = 22, Rows = 17, Pixel = 3;

    // f fur, d ears and shading, w white, t tan, p pink, e eye, n nose, c collar,
    // L laptop, l its logo, b bone, ! alert, h heart, z snore
    private static readonly string[] PointyHead =
    [
        "......................",
        "...f........f.........",
        "...ff......ff.........",
        "...fpf....fpf.........",
        "...ffffffffff.........",
        "..ffffffffffff........",
        "..ffffffffffff........",
        "..ffffffffffff........",
        "..fffwwnnwwfff........",
        "..ffwwwnnwwwff........",
        "...ffwwwwwwff.........",
    ];
    private static readonly string[] FloppyHead =
    [
        "......................",
        "......................",
        "....ffffffff..........",
        "..ddffffffffdd........",
        ".dddffffffffddd.......",
        ".dddffffffffddd.......",
        ".dddffffffffddd.......",
        ".dddffffffffddd.......",
        ".dddfwwnnwwfddd.......",
        "..ddfwwnnwwfdd........",
        "....ffwwwwff..........",
    ];
    private static readonly string[] Body =
    [
        "....cccccccc..........",
        "....ffwwwwff..........",
        "...fffwwwwfff.........",
        "...fffwwwwfff.........",
        "...fffwwwwfff.........",
        "...wwwffffwww.........",
    ];
    private static readonly string[] PointyNap =
    [
        "..f......f............",
        "..ff....ff............",
        "..fpffffpfffff........",
        ".ffffffffffffffff.....",
        ".ffffffffffffffffff...",
        ".feefffeefffffffffff..",
        ".fwwnnnwwfffffffffff..",
        ".wwwwnwwwwffffffdddf..",
        "..wwwwwwwffffffdddd...",
    ];
    private static readonly string[] FloppyNap =
    [
        "......................",
        "...fffffff............",
        ".ddfffffffdd..........",
        ".ddfffffffddfffff.....",
        ".ddfffffffddffffffff..",
        ".ddeefffeeddffffffff..",
        ".ddfwnnnwfddffffffff..",
        "..dwwwnwwwdfffffdddf..",
        "...wwwwwwwffffffddd...",
    ];

    private readonly Dictionary<char, Brush?> _brushes = [];
    private Theme _theme = Theme.All[0];
    private Mood _mood = Mood.Asleep;
    private int _tick;

    public Dog()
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

        var pointy = Pointy(_theme);
        var nap = pointy ? PointyNap : FloppyNap;
        var art = (_mood == Mood.Asleep
                ? Enumerable.Repeat(new string('.', Columns), Rows - nap.Length).Concat(nap)
                : (pointy ? PointyHead : FloppyHead).Concat(Body))
            .Select(row => row.ToCharArray()).ToArray();
        void Put(int x, int y, string pixels)
        {
            for (var i = 0; i < pixels.Length; i++)
                if (pixels[i] != ' ') art[y][x + i] = pixels[i];
        }

        var lift = 0;
        if (_mood == Mood.Asleep)
        {
            if (_theme.Dog is Breed.Beagle or Breed.Bernese)
                for (var y = 9; y < 14; y++) Put(6, y, "w");
            var snore = _tick / 4 % 3;
            if (snore > 0) { Put(13, 6, "zz"); Put(13, 7, "zz"); }
            if (snore > 1) { Put(17, 2, "zzz"); Put(18, 3, "z"); Put(17, 4, "zzz"); }
        }
        else
        {
            Markings(_theme, Put);
            Tail(up: _mood == Mood.Working ? _tick / 2 % 2 == 0 : _tick % 2 == 0);
        }

        switch (_mood)
        {
            case Mood.Working:
                Eyes(_theme, Put, open: _tick % 12 != 0);
                for (var y = 13; y < 17; y++) Put(2, y, "LLLLLLLLLLLL");
                Put(7, 14, "ll"); Put(7, 15, "ll");
                // Paws take turns on the keys.
                Put(4, 12, "ww"); Put(10, 12, "ww");
                Put(_tick % 2 == 0 ? 4 : 10, 13, "ww");
                break;

            case Mood.Alert:
                Eyes(_theme, Put, open: true);
                // Barking: mouth open on every other beat.
                if (_tick % 2 == 0) { Put(6, 10, "nnnn"); Put(7, 11, "pp"); }
                for (var y = 1; y < 6; y++) Put(18, y, "!!");
                Put(18, 7, "!!"); Put(18, 8, "!!");
                lift = _tick % 2 == 0 ? 1 : 0;
                break;

            case Mood.Happy:
                Smile();
                Put(7, 10, "pp"); Put(7, 11, "pp");
                if (_tick % 2 == 0) Put(7, 12, "pp");
                Heart();
                break;

            case Mood.Treat:
                Smile();
                Put(2, 10, "bbnnnnnnnnbb");
                Put(2, 11, "bbbbbbbbbbbb");
                Put(2, 12, "bbnnnnnnnnbb");
                Heart();
                break;
        }

        void Smile()
        {
            Put(5, 6, "ee"); Put(4, 7, "e  e");
            Put(9, 6, "ee"); Put(8, 7, "e  e");
        }

        void Heart()
        {
            var rise = _tick % 3;
            Put(17, 3 - rise, "h h"); Put(17, 4 - rise, "hhh"); Put(18, 5 - rise, "h");
        }

        void Tail(bool up)
        {
            if (up) { Put(15, 10, "ff"); Put(16, 11, "ff"); Put(15, 12, "fff"); Put(14, 13, "fff"); Put(13, 14, "ff"); }
            else { Put(17, 12, "ff"); Put(16, 13, "fff"); Put(13, 14, "fffff"); }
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

    private static bool Pointy(Theme theme) => theme.Dog is Breed.Shiba or Breed.Samoyed;

    /// <summary>Just the face, for icons. It takes up 16 by 11 pixels at a scale of 1.</summary>
    public static void DrawHead(DrawingContext dc, Theme theme, bool awake, double left, double top, double scale)
    {
        var art = (Pointy(theme) ? PointyHead : FloppyHead).Select(row => row.ToCharArray()).ToArray();
        void Put(int x, int y, string pixels)
        {
            for (var i = 0; i < pixels.Length && y < art.Length; i++)
                if (pixels[i] != ' ') art[y][x + i] = pixels[i];
        }
        Markings(theme, Put);
        Eyes(theme, Put, awake);
        for (var y = 0; y < art.Length; y++)
            for (var x = 0; x < 16; x++)
                if (Paint(theme, art[y][x]) is { } color)
                    // Whole-pixel edges, so no seams show at in-between sizes.
                    dc.DrawRectangle(new SolidColorBrush(color), null, new Rect(
                        new Point(Math.Round(left + x * scale), Math.Round(top + y * scale)),
                        new Point(Math.Round(left + (x + 1) * scale), Math.Round(top + (y + 1) * scale))));
    }

    private static void Markings(Theme theme, Action<int, int, string> Put)
    {
        switch (theme.Dog)
        {
            case Breed.Shiba:
                Put(5, 5, "w"); Put(10, 5, "w");
                Put(2, 8, "ww"); Put(12, 8, "ww"); Put(2, 9, "ww"); Put(12, 9, "ww");
                break;
            case Breed.Samoyed:
                // Rounder ears, extra fluff, and the smile.
                Put(3, 1, "."); Put(12, 1, ".");
                Put(1, 7, "f"); Put(14, 7, "f"); Put(1, 9, "f"); Put(14, 9, "f"); Put(2, 10, "f"); Put(13, 10, "f");
                Put(5, 9, "nwwwwn"); Put(6, 10, "nnnn");
                break;
            case Breed.Beagle:
                for (var y = 2; y < 8; y++) Put(7, y, "ww");
                break;
            case Breed.Bernese:
                for (var y = 2; y < 8; y++) Put(7, y, "ww");
                Put(5, 5, "t"); Put(10, 5, "t");
                Put(4, 9, "t"); Put(11, 9, "t"); Put(4, 10, "tt"); Put(10, 10, "tt");
                Put(3, 15, "t"); Put(12, 15, "t");
                break;
        }
    }

    private static void Eyes(Theme theme, Action<int, int, string> Put, bool open)
    {
        // Dark coats get light eyes with pupils.
        var (left, right) = open && theme.Dog == Breed.Bernese ? ("en", "ne") : ("ee", "ee");
        if (open) { Put(5, 6, left); Put(9, 6, right); }
        Put(5, 7, left); Put(9, 7, right);
    }

    private Brush? BrushFor(char c)
    {
        if (_brushes.TryGetValue(c, out var known)) return known;
        var brush = Paint(_theme, c) is { } color ? new SolidColorBrush(color) : null;
        brush?.Freeze();
        return _brushes[c] = brush;
    }

    private static Color? Paint(Theme theme, char c) => c switch
    {
        'f' => theme.Fur, 'd' => theme.Ears, 'w' => theme.White, 'e' => theme.Eye,
        't' => Theme.Tan, 'n' => Theme.Nose, 'b' => Theme.Bone, 'c' => theme.GaugeFrom,
        'p' or 'h' => Theme.Pink, 'L' => Theme.Screen, 'l' => Theme.ScreenLogo,
        '!' => theme.Warn, 'z' => theme.Soft, _ => null,
    };
}
