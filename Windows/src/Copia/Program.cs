using System.Threading;
using System.Windows;
using Copia.UI;

namespace Copia;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // One Copia per user: a second launch just asks the first to open its window.
        using var mutex = new Mutex(true, @"Local\Copia.SingleInstance", out var first);
        using var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Copia.ShowMain");
        if (!first)
        {
            showSignal.Set();
            return 0;
        }

        var app = new App();
        var background = args.Contains("--background");
        app.Startup += (_, _) =>
        {
            var services = new AppServices();
            services.Start(background);
            var listener = new Thread(() =>
            {
                while (showSignal.WaitOne())
                    app.Dispatcher.BeginInvoke(() => services.OpenMain());
            }) { IsBackground = true, Name = "copia.show" };
            listener.Start();
        };
        app.Exit += (_, _) => AppServices.Current?.Shutdown();
        return app.Run();
    }
}

public sealed class App : Application
{
    public App()
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += (_, e) =>
        {
            Log(e.Exception);
            Toast.Show("Something went wrong: " + e.Exception.Message + " (details in error.log)", Ui.G.Warn, 3.5);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception ex) Log(ex); };
        TaskScheduler.UnobservedTaskException += (_, e) => { Log(e.Exception); e.SetObserved(); };
    }

    /// Full stack traces go to %APPDATA%\Copia\error.log (newest last, capped at ~200 KB).
    public static void Log(Exception ex)
    {
        try
        {
            var path = System.IO.Path.Combine(Copia.Core.AppPaths.Root, "error.log");
            if (System.IO.File.Exists(path) && new System.IO.FileInfo(path).Length > 200_000) System.IO.File.Delete(path);
            var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3);
            System.IO.File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] Copia {version}\n{ex}\n\n");
        }
        catch { /* logging must never crash the app */ }
    }
}
