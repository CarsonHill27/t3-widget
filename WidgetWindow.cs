using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace T3Widget;

public sealed class WidgetWindow : Window
{
    private const int MaxAgents = 8;
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "T3Widget", "settings.json");

    private static readonly Brush Surface = Hex("#1C1F2B"), Track = Hex("#313647"), Line = Hex("#2A2E3D");
    private static readonly Brush Ink = Hex("#E9EBF3"), Soft = Hex("#9BA2B8"), Gauge = Hex("#B9C3E6");
    private static readonly Brush Amber = Hex("#F5B83D"), AmberInk = Hex("#2B1D00");
    private static readonly Brush Sky = Hex("#5DB9F2"), Green = Hex("#4CCB92"), Red = Hex("#F2705F");

    private sealed record Settings(double? Left = null, double? Top = null, bool OnTop = false);

    private readonly StackPanel _body = new() { Margin = new Thickness(16, 14, 16, 12) };
    private Settings _settings = LoadSettings();
    private string _drawn = "";
    private IntPtr _handle;

    public bool IsAlive => IsWindow(_handle);

    public WidgetWindow()
    {
        Title = "T3 Code widget";
        Width = 320;
        SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Background = Surface;
        FontFamily = new FontFamily("Bahnschrift, Segoe UI");
        FontSize = 13;
        Foreground = Ink;
        Topmost = _settings.OnTop;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Content = _body;
        ContextMenu = BuildMenu();
        WindowStartupLocation = WindowStartupLocation.Manual;
        PlaceOnScreen();
        MouseLeftButtonDown += DragOrOpen;
        SourceInitialized += (_, _) => AttachToDesktop();
    }

    // ---- Drawing ----

    public void Render(Snapshot s)
    {
        var now = DateTimeOffset.Now;
        // Redraw only when something visible changed, so tooltips and CPU are left alone.
        var key = JsonSerializer.Serialize(new
        {
            s.Usage, s.T3Running, Minute = now.ToString("HHmm"),
            Agents = s.Agents.Select(a => new { a, Text = Format.Status(a, now) }),
        });
        if (key == _drawn) return;
        _drawn = key;
        _body.Children.Clear();

        foreach (var provider in s.Usage) AddProvider(provider, now);
        if (s.Usage.Count == 0) _body.Children.Add(Label("No usage limits found. Open T3 Code to load them.", Soft, wrap: true));

        _body.Children.Add(new Border { Height = 1, Background = Line, Margin = new Thickness(-16, 4, -16, 8) });

        foreach (var agent in s.Agents.Take(MaxAgents)) _body.Children.Add(AgentRow(agent, now));
        if (s.Agents.Count == 0) _body.Children.Add(Label("No open threads.", Soft));
        if (s.Agents.Count > MaxAgents) _body.Children.Add(Label($"{s.Agents.Count - MaxAgents} more in T3 Code", Soft, 12, top: 4));

        if (!s.T3Running)
            _body.Children.Add(Label("T3 Code is closed. This is the last known state.", Amber, 12, top: 8, wrap: true));
        else if (s.Usage.Max(u => u.CheckedAt) is { } at)
            _body.Children.Add(Label($"Usage checked {Format.Span(now - at)} ago", Soft, 11, top: 8));
    }

    public void RenderProblem(string message)
    {
        if (_drawn == message) return;
        _drawn = message;
        _body.Children.Clear();
        _body.Children.Add(Label("Can't read T3 Code's data. Trying again every 2 seconds.", Ink, wrap: true));
        _body.Children.Add(Label(message, Soft, 11, top: 4, wrap: true));
    }

    private void AddProvider(ProviderUsage provider, DateTimeOffset now)
    {
        _body.Children.Add(Label(provider.Name, Ink, 15, weight: FontWeights.SemiBold));
        foreach (var limit in provider.Limits)
        {
            var isReset = limit.ResetsAt <= now;
            var used = isReset ? 0 : Math.Clamp(limit.UsedPercent, 0, 100);
            var tone = used >= 90 ? Red : Gauge;

            var top = Columns(
                Label(limit.Label, Soft),
                Label(used >= 100 ? "Limit reached" : $"{used:0}% used", used >= 90 ? Red : Ink));
            top.Margin = new Thickness(0, limit == provider.Limits[0] ? 5 : 10, 0, 4);
            _body.Children.Add(top);

            var bar = new Grid { Height = 6 };
            bar.ColumnDefinitions.Add(new() { Width = new GridLength(used, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new() { Width = new GridLength(100 - used, GridUnitType.Star) });
            var track = new Border { Background = Track, CornerRadius = new CornerRadius(3) };
            Grid.SetColumnSpan(track, 2);
            bar.Children.Add(track);
            bar.Children.Add(new Border { Background = tone, CornerRadius = new CornerRadius(3) });
            _body.Children.Add(bar);
            _body.Children.Add(Label(Format.Reset(limit.ResetsAt, now), Soft, 12, top: 4));
        }
        _body.Children.Add(new Border { Height = 12 });
    }

    private static Border AgentRow(Agent agent, DateTimeOffset now)
    {
        var urgent = agent.State == AgentState.NeedsYou;
        var quiet = !urgent && !agent.Unseen && agent.State is AgentState.Finished or AgentState.Stopped;
        var tone = agent.State switch
        {
            AgentState.NeedsYou => AmberInk,
            AgentState.Working or AgentState.Background => Sky,
            AgentState.Failed => Red,
            AgentState.Finished => quiet ? Soft : Green,
            _ => Soft,
        };
        var status = Format.Status(agent, now);

        var text = new StackPanel();
        text.Children.Add(Label(agent.Title, urgent ? AmberInk : quiet ? Soft : Ink, weight: urgent ? FontWeights.SemiBold : FontWeights.Normal));
        text.Children.Add(Columns(Label(status, tone, 12), Label(agent.Project, urgent ? AmberInk : Soft, 12)));

        var row = new Border
        {
            Child = text, Tag = "open", Cursor = Cursors.Hand, CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(-8, 0, -8, 2),
            Background = urgent ? Amber : Brushes.Transparent,
            ToolTip = $"{agent.Title}\n{agent.Project}\nClick to open T3 Code",
        };
        AutomationProperties.SetName(row, $"{agent.Title}, {agent.Project}, {status}");
        if (!urgent)
        {
            row.MouseEnter += (_, _) => row.Background = Line;
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        }
        return row;
    }

    private static Grid Columns(TextBlock left, TextBlock right)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        right.HorizontalAlignment = HorizontalAlignment.Right;
        right.Margin = new Thickness(12, 0, 0, 0);
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

    private static TextBlock Label(string text, Brush color, double size = 13, double top = 0, bool wrap = false, FontWeight? weight = null) => new()
    {
        Text = text, Foreground = color, FontSize = size, Margin = new Thickness(0, top, 0, 0),
        FontWeight = weight ?? FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
    };

    private static SolidColorBrush Hex(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    // ---- Moving, clicking, menu ----

    private void DragOrOpen(object sender, MouseButtonEventArgs e)
    {
        var (left, top) = (Left, Top);
        var onRow = false;
        for (var at = e.OriginalSource as DependencyObject; at is not null and not Window; at = VisualTreeHelper.GetParent(at))
            onRow |= at is Border { Tag: "open" };
        if (Mouse.LeftButton == MouseButtonState.Pressed) DragMove(); // returns when the button is released
        if (Left != left || Top != top) Save(_settings with { Left = Left, Top = Top });
        else if (onRow) OpenT3();
    }

    private ContextMenu BuildMenu()
    {
        MenuItem Item(string header, Action click, bool? isChecked = null)
        {
            var item = new MenuItem { Header = header, IsCheckable = isChecked is not null, IsChecked = isChecked ?? false };
            item.Click += (_, _) => click();
            return item;
        }
        var menu = new ContextMenu();
        menu.Items.Add(Item("Open T3 Code", OpenT3));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Keep on top of other windows", () =>
        {
            Save(_settings with { OnTop = !_settings.OnTop });
            Topmost = _settings.OnTop;
            SendToBack();
        }, _settings.OnTop));
        menu.Items.Add(Item("Start with Windows", ToggleStartup, StartsWithWindows()));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Quit widget", () => Application.Current.Shutdown()));
        return menu;
    }

    private static void OpenT3()
    {
        // T3 Code registers itself for t3code:// links; starting it again just brings its window forward.
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Classes\t3code\shell\open\command");
        var exe = (key?.GetValue(null) as string)?.Split('"').ElementAtOrDefault(1);
        if (exe is not null && File.Exists(exe)) Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
    }

    private static bool StartsWithWindows()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue("T3Widget") is not null;
    }

    private static void ToggleStartup()
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (key.GetValue("T3Widget") is null) key.SetValue("T3Widget", $"\"{Environment.ProcessPath}\"");
        else key.DeleteValue("T3Widget");
    }

    private static Settings LoadSettings()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath)) ?? new(); }
        catch { return new(); }
    }

    private void Save(Settings settings)
    {
        _settings = settings;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(settings));
        }
        catch (IOException) { }
    }

    private void PlaceOnScreen()
    {
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (_settings is { Left: { } x, Top: { } y } && screen.Contains(new Rect(x, y, 100, 40)))
            (Left, Top) = (x, y);
        else
            (Left, Top) = (SystemParameters.WorkArea.Right - Width - 24, SystemParameters.WorkArea.Top + 24);
    }

    // ---- Living on the desktop ----

    private void AttachToDesktop()
    {
        _handle = new WindowInteropHelper(this).Handle;
        // Tool window: not in Alt+Tab. No-activate: clicking it doesn't steal focus.
        SetWindowLongPtr(_handle, -20, GetWindowLongPtr(_handle, -20) | 0x80 | 0x08000000);
        // Owned by the desktop, so Show desktop (Win+D) doesn't cover it.
        SetWindowLongPtr(_handle, -8, FindWindow("Progman", null));
        var round = 2;
        DwmSetWindowAttribute(_handle, 33, ref round, sizeof(int));
        HwndSource.FromHwnd(_handle)!.AddHook(StayBehind);
        SendToBack();
    }

    private void SendToBack()
    {
        if (!_settings.OnTop) SetWindowPos(_handle, 1, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
    }

    private IntPtr StayBehind(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int windowPosChanging = 0x0046, noZOrder = 0x0004;
        if (message == windowPosChanging && !_settings.OnTop)
        {
            var pos = Marshal.PtrToStructure<WindowPos>(lParam);
            pos.InsertAfter = 1; // HWND_BOTTOM
            pos.Flags &= ~noZOrder;
            Marshal.StructureToPtr(pos, lParam, false);
        }
        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos { public IntPtr Hwnd, InsertAfter; public int X, Y, Width, Height, Flags; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string? title);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, int flags);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
}
