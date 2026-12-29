using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Threading;

namespace T3Widget;

public static class App
{
    private static bool _updating;
    private const string MutexName = "T3Widget.SingleInstance";
    private static Mutex? _once;
    private static WidgetWindow _window = null!;
    private static TrayIcon _tray = null!;

    [STAThread]
    public static void Main()
    {
        _once = new Mutex(true, MutexName, out var first);
        if (!first) return;

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) => { LogCrash(e.Exception); e.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash(e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString() ?? "unknown"));
        TaskScheduler.UnobservedTaskException += (_, e) => { LogCrash(e.Exception); e.SetObserved(); };
        var data = new T3Data(T3Data.DefaultHome);
        _window = new WidgetWindow();
        _window.Show();
        _tray = new TrayIcon(() => _window.Peek(), () => _window.OpenMenu(quickInfo: true));
        app.Exit += (_, _) => _tray.Dispose();
        Snapshot? last = null;
        Settings.Changed += () => { if (last is not null) _tray.Update(last, Theme.Named(Settings.Current.Theme)); };

        var reading = false;
        async Task Refresh()
        {
            if (reading) return;
            reading = true;
            try
            {
                // The widget is owned by the desktop, so an Explorer restart takes it down too.
                if (!_window.IsAlive)
                {
                    _window = new WidgetWindow();
                    _window.Show();
                }
                last = await Task.Run(data.Read);
                _window.Render(last);
                if (!_updating) _tray.Update(last, Theme.Named(Settings.Current.Theme));
            }
            catch (Exception e) { _window.RenderProblem(e.Message); }
            finally { reading = false; }
        }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += async (_, _) => await Refresh();
        timer.Start();
        app.Dispatcher.InvokeAsync(async () =>
        {
            await Refresh();
            Updater.ReportReady();
        });

        // Soon after starting, then every six hours.
        var updates = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        updates.Tick += async (_, _) =>
        {
            updates.Interval = TimeSpan.FromHours(6);
            await UpdateIfNewer();
        };
        updates.Start();
        app.Run();
    }

    private static async Task UpdateIfNewer()
    {
        if (Environment.ProcessPath is not { } exe) return;
        try { Updater.CleanUp(exe); } catch (Exception e) { LogCrash(e); } // Clean-up runs even when updates are off; a failure here must not stop the widget.
        if (!Settings.Current.AutoUpdate) return;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("T3Widget");
            var update = await Updater.FindAsync(http, Updater.CurrentVersion);
            if (update is null || update.Version.ToString() == Settings.Current.SkipVersion) return;
            await Updater.DownloadAsync(http, update, exe + ".new");

            // Step aside so the new version can take over, and come back if it can't.
            _updating = true;
            _window.Hide();
            _tray.Hide();
            _once?.Dispose();
            var installed = false;
            try { installed = await Task.Run(() => Updater.Install(exe, exe + ".new", TimeSpan.FromSeconds(30))); }
            finally
            {
                if (installed) Application.Current.Shutdown();
                else
                {
                    _once = new Mutex(true, MutexName);
                    _window.Show();
                    _updating = false;
                }
            }
            if (!installed) Settings.Save(Settings.Current with { SkipVersion = update.Version.ToString() });
        }
        catch (Exception) { } // Offline, rate limited or a locked file: try again in six hours.
    }

    private static void LogCrash(Exception e)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "T3Widget");
            Directory.CreateDirectory(dir);
            var log = Path.Combine(dir, "crash.log");
            if (File.Exists(log) && new FileInfo(log).Length > 1_000_000) File.Delete(log);
            File.AppendAllText(log, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {Environment.ProcessPath ?? "T3Widget"}{Environment.NewLine}{e}{Environment.NewLine}{Environment.NewLine}");
        }
        catch { } // Recording a crash must never be what brings the widget down.
    }
}
