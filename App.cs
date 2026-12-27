using System.Windows;
using System.Windows.Threading;

namespace T3Widget;

public static class App
{
    [STAThread]
    public static void Main()
    {
        using var once = new Mutex(true, "T3Widget.SingleInstance", out var first);
        if (!first) return;

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var data = new T3Data(T3Data.DefaultHome);
        var window = new WidgetWindow();
        window.Show();

        var reading = false;
        async Task Refresh()
        {
            if (reading) return;
            reading = true;
            try
            {
                // The widget is owned by the desktop, so an Explorer restart takes it down too.
                if (!window.IsAlive)
                {
                    window = new WidgetWindow();
                    window.Show();
                }
                window.Render(await Task.Run(data.Read));
            }
            catch (Exception e) { window.RenderProblem(e.Message); }
            finally { reading = false; }
        }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += async (_, _) => await Refresh();
        timer.Start();
        app.Dispatcher.InvokeAsync(Refresh);
        app.Run();
    }
}
