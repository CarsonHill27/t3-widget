using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace T3Widget;

public sealed class WidgetWindow : Window
{
    private const int MaxAgents = 8;
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private readonly StackPanel _body = new() { Margin = new Thickness(16, 10, 16, 12) };
    private readonly StackPanel _usage = new(), _agents = new();
    private readonly TextBlock _headline = new() { FontSize = 18, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _subline = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
    private readonly Border _ledge = new() { Height = 3, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 0, 0, 12) };
    private readonly Border _divider = new() { Height = 3, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 2, 0, 8) };
    private readonly Border _sectionLine = new() { Height = 2, CornerRadius = new CornerRadius(1), Margin = new Thickness(0, 0, 0, 10) };
    private readonly Dog _dog = new();
    private readonly Border _dogBox;
    private readonly Confetti _confetti = new();
    private readonly DispatcherTimer _ticker = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly DispatcherTimer _peek = new() { Interval = TimeSpan.FromSeconds(6) };
    private readonly List<WorkingDots> _dots = [];
    private readonly Dictionary<string, double> _shown = [];

    private Theme _theme = Theme.Named(Settings.Current.Theme);
    private Snapshot? _last;
    private DateTime _happyUntil, _treatUntil;
    private string _drawn = "";
    private IntPtr _handle;
    private UsageWindow? _usageWindow;

    public bool IsAlive => IsWindow(_handle);

    // Windows' "Animation effects" setting.
    private static bool Animate => SystemParameters.ClientAreaAnimation;

    public WidgetWindow()
    {
        Title = "T3 Code widget";
        Width = 320;
        SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        FontFamily = new FontFamily("Bahnschrift, Segoe UI");
        FontSize = 13;
        Topmost = Settings.Current.OnTop;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        _dogBox = new Border { Child = _dog, Tag = "dog", Cursor = Cursors.Hand, Margin = new Thickness(-3, 0, 9, 0), ToolTip = "Pet the dog" };
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(_headline);
        words.Children.Add(_subline);
        var header = new Grid { MinHeight = 51 };
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(words, 1);
        header.Children.Add(_dogBox);
        header.Children.Add(words);
        var usageBox = new Border
        {
            Child = _usage, Tag = "usage", Cursor = Cursors.Hand,
            ToolTip = "Click for token usage details", CornerRadius = new CornerRadius(8),
        };
        foreach (var part in new UIElement[] { header, _ledge, usageBox, _divider, _agents }) _body.Children.Add(part);
        var root = new Grid();
        root.Children.Add(_body);
        root.Children.Add(_confetti);
        Content = root;

        WindowStartupLocation = WindowStartupLocation.Manual;
        PlaceOnScreen();
        MouseLeftButtonDown += DragOrOpen;
        MouseRightButtonUp += (_, _) => OpenMenu(quickInfo: false);
        _peek.Tick += (_, _) => { if (!IsMouseOver) EndPeek(); };
        SourceInitialized += (_, _) => AttachToDesktop();
        _ticker.Tick += (_, _) => Tick();
        if (Animate) _ticker.Start();
        Closed += (_, _) => { _ticker.Stop(); _peek.Stop(); };
        ApplyTheme(_theme);
    }

    // ---- Drawing ----

    public void ApplyTheme(Theme theme)
    {
        _theme = theme;
        Background = Paint(theme.Surface);
        Foreground = _headline.Foreground = Paint(theme.Ink);
        _subline.Foreground = Paint(theme.Soft);
        _ledge.Background = _divider.Background = _sectionLine.Background = Paint(theme.Track);
        _usageWindow?.ApplyTheme(theme);
        _drawn = "";
        if (_last is { } last) Render(last);
    }

    public void Render(Snapshot s)
    {
        var now = DateTimeOffset.Now;
        if (_last is { } before && JustFinished(before, s)) Celebrate();
        _last = s;

        // Redraw only when something visible changed, so tooltips and CPU are left alone.
        var key = JsonSerializer.Serialize(new
        {
            s.Usage, s.T3Running, s.LocalQwen, Minute = now.ToString("HHmm"),
            Agents = s.Agents.Select(a => new { a, Text = Format.Status(a, now) }),
        });
        UpdateDog();
        if (key == _drawn) return;
        _drawn = key;
        _usage.Children.Clear();
        _agents.Children.Clear();
        _dots.Clear();

        (_headline.Text, _subline.Text) = Summary(s, now);
        foreach (var provider in s.Usage) AddProvider(provider, now);
        if (s.Usage.Count > 0 && s.LocalQwen is not null) _usage.Children.Add(_sectionLine);
        if (s.LocalQwen is { } qwen) AddLocalModel(qwen, now);
        if (s.Usage.Count == 0 && s.LocalQwen is null) _usage.Children.Add(Label("No usage limits found. Open T3 Code to load them.", _theme.Soft, wrap: true, bottom: 10));

        foreach (var agent in s.Agents.Take(MaxAgents)) _agents.Children.Add(AgentRow(agent, now));
        if (s.Agents.Count == 0) _agents.Children.Add(Label("No open threads. Start one in T3 Code and it shows up here.", _theme.Soft, wrap: true));
        if (s.Agents.Count > MaxAgents) _agents.Children.Add(Label($"{s.Agents.Count - MaxAgents} more in T3 Code", _theme.Soft, 12, top: 4));
        if (s.Usage.Max(u => u.CheckedAt) is { } at)
            _agents.Children.Add(Label($"Usage checked {Format.Span(now - at)} ago", _theme.Soft, 11, top: 8));
    }

    public void RenderProblem(string message)
    {
        if (_drawn == message) return;
        _drawn = message;
        _usage.Children.Clear();
        _agents.Children.Clear();
        _dots.Clear();
        _headline.Text = "Can't read T3 Code's data";
        _subline.Text = "Trying again every 2 seconds.";
        _agents.Children.Add(Label(message, _theme.Soft, 11, wrap: true));
    }

    public static bool JustFinished(Snapshot before, Snapshot after)
    {
        var busy = before.Agents.Where(a => a.State is AgentState.Working or AgentState.Background or AgentState.NeedsYou)
            .Select(a => a.Id).ToHashSet();
        return after.Agents.Any(a => a.State == AgentState.Finished && busy.Contains(a.Id));
    }

    public static (string Headline, string Detail) Summary(Snapshot s, DateTimeOffset now)
    {
        if (!s.T3Running) return ("T3 Code is closed", "This is the last known state.");
        var asking = s.Agents.Count(a => a.State == AgentState.NeedsYou);
        var working = s.Agents.Count(a => a.State is AgentState.Working or AgentState.Background);
        var failed = s.Agents.Count(a => a is { State: AgentState.Failed, Unseen: true });
        var done = s.Agents.Count(a => a is { State: AgentState.Finished, Unseen: true });
        var headline =
            asking > 0 ? asking == 1 ? "1 agent needs you" : $"{asking} agents need you"
            : s.LocalQwen is { NeedsYou: > 0 } qAsk
                ? qAsk.NeedsYou == 1 ? "Qwen needs you" : $"{qAsk.NeedsYou} Qwen need you"
            : working > 0 ? working == 1 ? "1 agent working" : $"{working} agents working"
            : s.LocalQwen is { ActiveRuns: > 0 } qwen
                ? qwen.ActiveRuns == 1 ? "Qwen running" : $"{qwen.ActiveRuns} Qwen running"
            : failed > 0 ? failed == 1 ? "1 thread failed" : $"{failed} threads failed"
            : done > 0 ? done == 1 ? "1 thread finished" : $"{done} threads finished"
            : "All quiet";

        var limits = s.Usage.SelectMany(p => p.Limits.Where(l => !(l.ResetsAt <= now)).Select(l => (Provider: p, Limit: l))).ToList();
        // A provider is out until the last of its used-up limits resets.
        var spent = limits.Where(x => x.Limit.UsedPercent >= 100).GroupBy(x => x.Provider.Name)
            .Select(g => (Name: g.Key, Until: g.Max(x => x.Limit.ResetsAt))).OrderBy(x => x.Until).ToList();
        if (spent.Count > 0)
            return (headline, spent[0].Until is { } until ? $"{spent[0].Name} is out until {Format.Clock(until, now)}." : $"{spent[0].Name} has hit its limit.");
        var hurry = limits.Select(x => (x.Provider.Name, At: x.Limit.RunsOut(x.Provider.CheckedAt ?? now)))
            .Where(x => x.At > now).OrderBy(x => x.At).FirstOrDefault();
        if (hurry.At is { } at) return (headline, $"{hurry.Name} may run out around {Format.Clock(at, now)}.");
        return (headline, limits.Count == 0 ? "" : "Usage is on track.");
    }

    private Mood CurrentMood()
    {
        if (DateTime.UtcNow < _treatUntil) return Mood.Treat;
        if (DateTime.UtcNow < _happyUntil) return Mood.Happy;
        if (_last is not { T3Running: true } s) return Mood.Asleep;
        return s.Agents.Any(a => a.State == AgentState.NeedsYou) || s.LocalQwen?.NeedsYou > 0 ? Mood.Alert
            : s.Agents.Any(a => a.State is AgentState.Working or AgentState.Background) || s.LocalQwen?.InUse == true ? Mood.Working : Mood.Asleep;
    }

    private void UpdateDog()
    {
        _dogBox.Visibility = Settings.Current.ShowDog ? Visibility.Visible : Visibility.Collapsed;
        _dog.Show(_theme, CurrentMood());
    }

    public void Tick()
    {
        UpdateDog();
        if (Settings.Current.ShowDog) _dog.Tick();
        foreach (var dots in _dots) dots.Tick();
    }

    private void Pet()
    {
        _happyUntil = DateTime.UtcNow.AddSeconds(3);
        UpdateDog();
    }

    public void Celebrate()
    {
        _treatUntil = DateTime.UtcNow.AddSeconds(6);
        if (Animate) _confetti.Burst(_theme);
    }

    private void AddProvider(ProviderUsage provider, DateTimeOffset now)
    {
        _usage.Children.Add(Label(provider.Name, _theme.Ink, 15, weight: FontWeights.SemiBold));
        var limits = provider.ShownLimits(now);
        var holding = provider.SpentLimit(now);
        for (var i = 0; i < limits.Count; i++)
        {
            var limit = limits[i];
            var isReset = limit.ResetsAt <= now;
            // A rolled-over window reads as 0% only while nothing caps this provider; while a
            // window is used up, every gauge shows as reached, reset or not.
            var used = isReset && holding is null ? 0 : Math.Clamp(limit.UsedPercent, 0, 100);
            var danger = used >= 90;
            var elapsed = isReset ? null : limit.Elapsed(now);
            var runsOut = isReset ? null : limit.RunsOut(provider.CheckedAt ?? now);

            var top = Columns(
                Label(limit.Label, _theme.Soft),
                Label(used >= 100 ? "Limit reached" : $"{used:0}% used", danger ? _theme.Bad : _theme.Ink));
            top.Margin = new Thickness(0, i == 0 ? 4 : 9, 0, 5);
            _usage.Children.Add(top);

            var gauge = new Gauge(_theme, danger, elapsed)
            {
                ToolTip = elapsed is null ? null : $"The small mark shows how much of this limit's time has passed ({elapsed:P0}).\nIf the blocks are past it, you're using it faster than an even pace.",
            };
            // ShownLimits raised this gauge because another window is used up; name that window and when tokens come back.
            if (used >= 100 && provider.Limits[i].UsedPercent < 100 && holding is not null)
            {
                var extra = holding.ResetsAt is { } back
                    ? $"The {holding.Label.ToLowerInvariant()} window is used up until {Format.Clock(back, now)}, so this shows as reached too."
                    : $"The {holding.Label.ToLowerInvariant()} window is used up, so this shows as reached too.";
                gauge.ToolTip = gauge.ToolTip is null ? extra : $"{gauge.ToolTip}\n{extra}";
            }
            var id = provider.Name + limit.Label;
            gauge.Fill(_shown.GetValueOrDefault(id), used, Animate);
            _shown[id] = used;
            _usage.Children.Add(gauge);

            var bottom = Columns(
                Label(Format.Reset(limit.ResetsAt, now), _theme.Soft, 12),
                Label(runsOut > now ? $"Out by {Format.Clock(runsOut.Value, now)}?" : "", _theme.Warn, 12));
            bottom.Margin = new Thickness(0, 2, 0, 0);
            if (runsOut > now) bottom.ToolTip = "A guess, if you keep using it at the same average rate.";
            _usage.Children.Add(bottom);
        }
        _usage.Children.Add(new Border { Height = 12 });
    }

    private void AddLocalModel(LocalModelStatus qwen, DateTimeOffset now)
    {
        var tone = qwen.NeedsYou > 0 ? _theme.Warn
            : qwen.ActiveRuns > 0 || qwen.BackgroundTasks > 0 ? _theme.Working
            : qwen.ServerRunning ? _theme.Done : _theme.Soft;

        var titleRow = new Grid { Background = Brushes.Transparent };
        titleRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        titleRow.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });

        var nameLabel = Label(qwen.Name, _theme.Ink, 15, weight: FontWeights.SemiBold);
        Grid.SetColumn(nameLabel, 0);
        titleRow.Children.Add(nameLabel);

        var rightPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
        };
        if (qwen.ActiveRuns > 0 || qwen.BackgroundTasks > 0)
        {
            var dots = new WorkingDots(tone);
            _dots.Add(dots);
            rightPanel.Children.Add(dots);
        }
        rightPanel.Children.Add(Label(Format.LocalStatus(qwen), tone, 13));
        Grid.SetColumn(rightPanel, 1);
        titleRow.Children.Add(rightPanel);

        _usage.Children.Add(titleRow);

        if (qwen.ModelName is { Length: > 0 } model)
            _usage.Children.Add(Label(model, _theme.Soft, 12, top: 1));

        if (qwen.InUse && qwen.ContextUsedTokens is { } used && qwen.ContextMaxTokens is > 0 and { } max)
        {
            var pct = Math.Clamp(used * 100.0 / max, 0, 100);
            var contextRow = Columns(
                Label("Context", _theme.Soft, 12),
                Label($"{Format.Tokens(used)} / {Format.Tokens(max)}", _theme.Ink, 12));
            contextRow.Margin = new Thickness(0, 5, 0, 4);
            _usage.Children.Add(contextRow);

            var gauge = new Gauge(_theme, danger: pct >= 90, elapsed: null);
            var id = qwen.Name + "Context";
            gauge.Fill(_shown.GetValueOrDefault(id), pct, Animate);
            _shown[id] = pct;
            _usage.Children.Add(gauge);
        }

        var stats = Columns(
            Label(Format.LocalRuns(qwen), _theme.Soft, 12),
            Label(qwen.LastRunAt is { } last ? (qwen.ActiveRuns > 0 ? "Active now" : $"{Format.Span(now - last)} ago") : "", _theme.Soft, 12));
        stats.Margin = new Thickness(0, 3, 0, 0);
        _usage.Children.Add(stats);

        if (qwen.Tokens is { AllTimeTotal: > 0 } t)
        {
            var burn = Columns(
                Label(t.TodayTotal > 0 ? $"{Format.Tokens(t.TodayTotal)} burned today" : "0 burned today", _theme.Soft, 12),
                Label($"{Format.Tokens(t.AllTimeTotal)} all time", _theme.Soft, 12));
            burn.Margin = new Thickness(0, 2, 0, 0);
            var tip = new List<string>
            {
                $"Today: {Format.Tokens(t.TodayTotal)} tokens ({t.TodayRequests} calls)",
                $"Input {Format.Tokens(t.TodayInput)} ({Format.Tokens(t.TodayCached)} cached), output {Format.Tokens(t.TodayOutput)} ({Format.Tokens(t.TodayThoughts)} thinking)",
            };
            if (t.TodayDurationMs > 0)
                tip.Add($"API time today: {Format.Span(TimeSpan.FromMilliseconds(t.TodayDurationMs))}");
            tip.Add($"All time: {Format.Tokens(t.AllTimeTotal)} tokens ({t.AllTimeRequests} calls)");
            burn.ToolTip = string.Join("\n", tip);
            _usage.Children.Add(burn);
        }

        _usage.Children.Add(new Border { Height = 12 });
    }

    private Border AgentRow(Agent agent, DateTimeOffset now)
    {
        var urgent = agent.State == AgentState.NeedsYou;
        var working = agent.State is AgentState.Working or AgentState.Background;
        var quiet = !agent.Unseen && agent.State is AgentState.Finished or AgentState.Stopped;
        var tone = agent.State switch
        {
            AgentState.NeedsYou => Theme.AlertInk,
            AgentState.Working or AgentState.Background => _theme.Working,
            AgentState.Failed => _theme.Bad,
            AgentState.Finished when !quiet => _theme.Done,
            _ => _theme.Soft,
        };
        var soft = urgent ? Theme.AlertInk : _theme.Soft;
        var status = Format.Status(agent, now);

        FrameworkElement state = Label(status, tone, 12);
        if (working)
        {
            var dots = new WorkingDots(tone);
            _dots.Add(dots);
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(dots);
            line.Children.Add(state);
            state = line;
        }
        var text = new StackPanel();
        text.Children.Add(Label(agent.Title, urgent ? Theme.AlertInk : quiet ? _theme.Soft : _theme.Ink,
            weight: urgent ? FontWeights.SemiBold : FontWeights.Normal));
        var details = Columns(state, Label(agent.Project, soft, 12));
        details.Margin = new Thickness(0, 1, 0, 0);
        text.Children.Add(details);

        var row = new Border
        {
            Child = text, Tag = "open", Cursor = Cursors.Hand, CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(-8, 0, -8, 2),
            Background = urgent ? Paint(Theme.Alert) : Brushes.Transparent,
            ToolTip = $"{agent.Title}\n{agent.Project}\nClick to open T3 Code",
        };
        AutomationProperties.SetName(row, $"{agent.Title}, {agent.Project}, {status}");
        if (!urgent)
        {
            row.MouseEnter += (_, _) => row.Background = Paint(_theme.Raised);
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        }
        return row;
    }

    private static Grid Columns(FrameworkElement left, TextBlock right)
    {
        var grid = new Grid { Background = Brushes.Transparent };
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        right.HorizontalAlignment = HorizontalAlignment.Right;
        right.Margin = new Thickness(12, 0, 0, 0);
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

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

    // ---- Moving, clicking, menu ----

    private void DragOrOpen(object sender, MouseButtonEventArgs e)
    {
        var (left, top) = (Left, Top);
        var (onRow, onDog, onUsage) = (false, false, false);
        for (var at = e.OriginalSource as DependencyObject; at is not null and not Window; at = VisualTreeHelper.GetParent(at))
        {
            onRow |= at is Border { Tag: "open" };
            onDog |= at is Border { Tag: "dog" };
            onUsage |= at is Border { Tag: "usage" };
        }
        if (Mouse.LeftButton == MouseButtonState.Pressed) DragMove(); // returns when the button is released
        if (Left != left || Top != top) Settings.Save(Settings.Current with { Left = Left, Top = Top });
        else if (onDog) Pet();
        else if (onRow) OpenT3();
        else if (onUsage) OpenUsage();
    }

    private void OpenUsage()
    {
        _usageWindow ??= new UsageWindow(_theme);
        _usageWindow.Open();
    }

    /// <summary>Brings the widget in front of other windows for a few seconds, or longer while the mouse is on it.</summary>
    public void Peek()
    {
        if (Settings.Current.OnTop) return;
        if (_peek.IsEnabled) { EndPeek(); return; }
        _peek.Start();
        SetTopmost(true);
    }

    private void EndPeek()
    {
        _peek.Stop();
        SetTopmost(Settings.Current.OnTop);
        SendToBack();
    }

    public void OpenMenu(bool quickInfo)
    {
        var menu = BuildMenu(quickInfo);
        menu.Placement = PlacementMode.MousePoint;
        menu.IsOpen = true;
        // Without the focus, a click elsewhere wouldn't close it. Right-clicking the widget already
        // makes it active, and taking the focus again then would close the menu straight away.
        if (!IsActive && PresentationSource.FromVisual(menu) is HwndSource source) SetForegroundWindow(source.Handle);
    }

    private void AddQuickInfo(ContextMenu menu, Snapshot s)
    {
        var now = DateTimeOffset.Now;
        MenuItem Info(FrameworkElement content) => new() { Header = content, IsHitTestVisible = false, Focusable = false };
        menu.Items.Add(Info(Label(Summary(s, now).Headline, _theme.Ink, 15, weight: FontWeights.SemiBold)));
        foreach (var provider in s.Usage)
        {
            var spent = provider.Limits.Any(l => l.UsedPercent >= 100 && !(l.ResetsAt <= now));
            menu.Items.Add(Info(Columns(Label(provider.Name, _theme.Soft), Label(Format.Usage(provider, now), spent ? _theme.Bad : _theme.Ink))));
        }
        if (s.LocalQwen is { } qwen)
        {
            var tone = qwen.NeedsYou > 0 ? _theme.Warn
                : qwen.ActiveRuns > 0 || qwen.BackgroundTasks > 0 ? _theme.Working : _theme.Soft;
            menu.Items.Add(Info(Columns(Label(qwen.Name, _theme.Soft), Label(Format.LocalSummary(qwen, now), tone))));
        }
        if (s.Agents.Count > 0) menu.Items.Add(new Separator());
        foreach (var agent in s.Agents.Take(4))
        {
            var tone = agent.State switch
            {
                AgentState.NeedsYou => _theme.Warn,
                AgentState.Working or AgentState.Background => _theme.Working,
                AgentState.Failed => _theme.Bad,
                AgentState.Finished when agent.Unseen => _theme.Done,
                _ => _theme.Soft,
            };
            var title = Label(agent.Title, _theme.Ink);
            title.MaxWidth = 190;
            var item = new MenuItem { Header = Columns(title, Label(Format.Status(agent, now), tone)) };
            item.Click += (_, _) => OpenT3();
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
    }

    public ContextMenu BuildMenu(bool quickInfo)
    {
        MenuItem Item(string header, Action click, bool? isChecked = null)
        {
            var item = new MenuItem { Header = header, IsCheckable = isChecked is not null, IsChecked = isChecked ?? false };
            item.Click += (_, _) => click();
            return item;
        }
        var menu = new ContextMenu();
        MenuStyle.Apply(menu, _theme);
        TextOptions.SetTextFormattingMode(menu, TextFormattingMode.Display);
        menu.FontFamily = FontFamily;
        menu.FontSize = FontSize;
        if (quickInfo && _last is { } last) AddQuickInfo(menu, last);
        menu.Items.Add(Item("Open T3 Code", OpenT3));
        menu.Items.Add(Item("Token usage…", OpenUsage));
        menu.Items.Add(new Separator());
        var themes = new MenuItem { Header = "Theme" };
        foreach (var theme in Theme.All)
        {
            themes.Items.Add(Item($"{theme.Name} ({theme.Dog})", () =>
            {
                Settings.Save(Settings.Current with { Theme = theme.Name });
                ApplyTheme(theme);
            }, theme == _theme));
        }
        menu.Items.Add(themes);
        menu.Items.Add(Item("Show the dog", () =>
        {
            Settings.Save(Settings.Current with { ShowDog = !Settings.Current.ShowDog });
            UpdateDog();
        }, Settings.Current.ShowDog));
        menu.Items.Add(Item("Show the taskbar icon", () =>
            Settings.Save(Settings.Current with { TrayIcon = !Settings.Current.TrayIcon }), Settings.Current.TrayIcon));
        menu.Items.Add(Item("Keep on top of other windows", () =>
        {
            Settings.Save(Settings.Current with { OnTop = !Settings.Current.OnTop });
            SetTopmost(Settings.Current.OnTop);
            SendToBack();
        }, Settings.Current.OnTop));
        menu.Items.Add(Item("Start with Windows", ToggleStartup, StartsWithWindows()));
        menu.Items.Add(Item("Update automatically", () => Settings.Save(Settings.Current with { AutoUpdate = !Settings.Current.AutoUpdate }), Settings.Current.AutoUpdate));
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = $"Version {Updater.CurrentVersion}", IsEnabled = false });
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

    private void PlaceOnScreen()
    {
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (Settings.Current is { Left: { } x, Top: { } y } && screen.Contains(new Rect(x, y, 100, 40)))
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

    private void SetTopmost(bool on)
    {
        // Windows quietly refuses to bring a window forward while the desktop owns it, so let go of it for a moment.
        var desktop = SetWindowLongPtr(_handle, -8, IntPtr.Zero);
        Topmost = on;
        SetWindowLongPtr(_handle, -8, desktop);
    }

    private void SendToBack()
    {
        if (!Settings.Current.OnTop) SetWindowPos(_handle, 1, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
    }

    private IntPtr StayBehind(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int windowPosChanging = 0x0046, noZOrder = 0x0004;
        if (message == windowPosChanging && !Settings.Current.OnTop && !_peek.IsEnabled)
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
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
}
