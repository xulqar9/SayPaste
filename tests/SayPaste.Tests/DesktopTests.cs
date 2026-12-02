using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NAudio.Wave;
using SayPaste.App;
using SayPaste.App.Audio;
using SayPaste.App.Recognition;
using SayPaste.App.Windows;
using SayPaste.Core;
using Xunit.Abstractions;

namespace SayPaste.Tests;

public sealed class DesktopTests(DesktopThread desktop, ITestOutputHelper output) : IClassFixture<DesktopThread>
{
    [Fact]
    public Task SettingsViewLaysOutWithoutBindingErrors() => desktop.RunAsync(async () =>
    {
        using var errors = new StringWriter();
        using var listener = new TextWriterTraceListener(errors);
        PresentationTraceSources.DataBindingSource.Listeners.Add(listener);
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
        try
        {
            await using var model = new MainViewModel(new UnusedClipboard());
            model.Microphones.Add(new(null, "Windows default microphone"));
            model.SelectedMicrophone = model.Microphones[0];
            var window = new MainWindow(model);
            _ = new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
            var content = Assert.IsType<ScrollViewer>(window.Content);
            content.Measure(new Size(650, 1080));
            content.Arrange(new Rect(0, 0, 650, 1080));
            content.UpdateLayout();
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
            listener.Flush();
            Assert.Equal("", errors.ToString());
            Assert.True(content.DesiredSize.Width > 0);
            Assert.False(window.IsVisible);
            var iconDestination = Environment.GetEnvironmentVariable("SAYPASTE_ICON_PATH");
            if (!string.IsNullOrEmpty(iconDestination))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(iconDestination)!);
                using var icon = TrayIcon.CreateIcon(DictationState.Ready);
                using var iconStream = File.Create(iconDestination);
                icon.Save(iconStream);
            }
            var destination = Environment.GetEnvironmentVariable("SAYPASTE_RENDER_PATH");
            if (!string.IsNullOrEmpty(destination))
            {
                var target = new RenderTargetBitmap(650, 1080, 96, 96, PixelFormats.Pbgra32);
                var background = new DrawingVisual();
                using (var context = background.RenderOpen())
                    context.DrawRectangle((Brush)window.FindResource("ApplicationBackgroundBrush"), null, new Rect(0, 0, 650, 1080));
                target.Render(background);
                target.Render(content);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(target));
                using var stream = File.Create(destination);
                encoder.Save(stream);
            }
        }
        finally { PresentationTraceSources.DataBindingSource.Listeners.Remove(listener); }
    });

    [ClipboardIntegrationFact]
    public Task NativeWorkerCopiesSyntheticTranscriptThroughRealWindowsClipboard() => desktop.RunAsync(async () =>
    {
        var modelDirectory = RequiredEnvironment("SAYPASTE_TEST_MODELS");
        var audioPath = RequiredEnvironment("SAYPASTE_TEST_AUDIO");
        var appPath = RequiredEnvironment("SAYPASTE_TEST_APP");
        using var http = new HttpClient();
        using var inputWindow = new RawKeyboard();
        var clipboard = new ClipboardWriter(inputWindow.Handle);
        string? committedText = null;
        clipboard.Committed += () => committedText = ReadOwnClipboardTextUnderLock();
        await using var worker = new WorkerClient(new ModelStore(modelDirectory, http), appPath);
        using var wave = new WaveFileReader(audioPath);
        var bytes = new byte[checked((int)wave.Length)];
        wave.ReadExactly(bytes);
        var audio = new FixtureCapture(MicrophoneCapture.ConvertAudio(bytes, wave.WaveFormat));
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var controller = new DictationController(audio, worker, clipboard, deadline.Token);
        await controller.ConfigureAsync(new() { SetupComplete = true });
        Assert.Equal(DictationState.Ready, controller.State);
        var latencies = new List<double>();
        for (var run = 0; run < 30; run++)
        {
            committedText = null;
            var operation = controller.PressAsync();
            controller.Release();
            await operation;
            Assert.Equal("Team, regroup at the West Gate. I will cover the entrance.", controller.LastTranscript);
            Assert.NotNull(controller.LastLatencyMilliseconds);
            latencies.Add(controller.LastLatencyMilliseconds.Value);
            Assert.Equal(controller.LastTranscript, committedText);
        }
        latencies.Sort();
        output.WriteLine($"Backend: {worker.BackendDescription}");
        output.WriteLine($"Fixture-release-to-clipboard median: {latencies[14]:F0} ms; p95: {latencies[28]:F0} ms; runs: {latencies.Count}");
        output.WriteLine("Real IPC, inference, and clipboard; synthetic capture excludes microphone stop/flush latency.");
        Assert.True(latencies[28] < 2000, $"Synthetic-pipeline p95 was {latencies[28]:F0} ms.");
    });

    private static string RequiredEnvironment(string name) =>
        Environment.GetEnvironmentVariable(name) ?? throw new InvalidOperationException($"{name} must be set for this opt-in test.");

    private static string ReadOwnClipboardTextUnderLock()
    {
        var memory = GetClipboardData(13);
        Assert.NotEqual(IntPtr.Zero, memory);
        var pointer = GlobalLock(memory);
        Assert.NotEqual(IntPtr.Zero, pointer);
        try { return Marshal.PtrToStringUni(pointer) ?? ""; }
        finally { GlobalUnlock(memory); }
    }

    private sealed class FixtureCapture(float[] samples) : IAudioCapture
    {
        public Task Stopped { get; } = new TaskCompletionSource().Task;
        public Task StartAsync(string? deviceId, CancellationToken cancellationToken) => Task.CompletedTask;
        public void StopAccepting() { }
        public Task<float[]> StopAsync() => Task.FromResult(samples);
    }

    private sealed class UnusedClipboard : IClipboardWriter
    {
        public uint SequenceNumber => throw new InvalidOperationException("The view must not access the clipboard.");
        public Task<CopyResult> CopyAsync(string text, uint? expectedSequence, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The view must not access the clipboard.");
    }

    [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint format);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool GlobalUnlock(IntPtr memory);
}

public sealed class ClipboardIntegrationFactAttribute : FactAttribute
{
    public ClipboardIntegrationFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("SAYPASTE_ALLOW_CLIPBOARD_TEST") != "1")
            Skip = "Opt-in test writes to the real clipboard. See docs/validation.md.";
    }
}

public sealed class DesktopThread : IAsyncLifetime
{
    private readonly TaskCompletionSource<Dispatcher> ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Thread? thread;

    public async Task InitializeAsync()
    {
        thread = new Thread(() =>
        {
            try
            {
                var application = new SayPaste.App.App();
                application.InitializeComponent();
                var dispatcher = Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
                ready.SetResult(dispatcher);
                Dispatcher.Run();
            }
            catch (Exception ex)
            {
                ready.TrySetException(ex);
                throw;
            }
        })
        { IsBackground = true, Name = "SayPaste desktop test" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await ready.Task;
    }

    public async Task RunAsync(Func<Task> action)
    {
        var dispatcher = await ready.Task;
        await dispatcher.InvokeAsync(action).Task.Unwrap();
    }

    public async Task DisposeAsync()
    {
        var dispatcher = await ready.Task;
        await dispatcher.InvokeAsync(() =>
        {
            Application.Current.Shutdown();
            dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
        });
        Assert.True(await Task.Run(() => thread!.Join(TimeSpan.FromSeconds(10))), "Desktop test thread did not stop.");
    }
}
