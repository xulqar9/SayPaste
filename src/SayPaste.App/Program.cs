using System.Windows;
using SayPaste.App.Infrastructure;
using SayPaste.App.Recognition;

namespace SayPaste.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length == 5 && args[0] == "--worker")
            return WorkerHost.RunAsync(args[1], args[2], args[3], args[4]).GetAwaiter().GetResult();
        if (args.Length > 0 && args[0] == "--benchmark")
            return Benchmark.RunAsync(args[1..]).GetAwaiter().GetResult();
        if (args.Length != 0)
        {
            MessageBox.Show("Unknown command-line arguments.", "SayPaste", MessageBoxButton.OK, MessageBoxImage.Error);
            return 2;
        }
        using var mutex = new Mutex(true, @"Local\SayPaste.Desktop", out var created);
        if (!created)
        {
            MessageBox.Show("SayPaste is already running. Open Settings from its system tray icon.", "SayPaste");
            return 0;
        }
        try
        {
            var app = new App();
            app.InitializeComponent();
            return app.Run();
        }
        catch (Exception ex) when (Core.DictationController.IsExpected(ex))
        {
            AppLog.Write($"Startup failed: {ex.Message}");
            MessageBox.Show($"SayPaste could not start.\n\n{ex.Message}", "SayPaste", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
        finally { mutex.ReleaseMutex(); }
    }
}
