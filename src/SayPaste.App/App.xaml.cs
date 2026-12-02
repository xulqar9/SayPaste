using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using SayPaste.App.Infrastructure;
using SayPaste.App.Windows;
using SayPaste.Core;

namespace SayPaste.App;

public partial class App : Application
{
    private RawKeyboard? keyboard;
    private MainViewModel? viewModel;
    private TrayIcon? tray;
    public bool IsExiting { get; private set; }

    protected override async void OnStartup(StartupEventArgs args)
    {
        base.OnStartup(args);
        DispatcherUnhandledException += OnUnhandledException;
        keyboard = new RawKeyboard();
        viewModel = new MainViewModel(new ClipboardWriter(keyboard.Handle));
        var window = new MainWindow(viewModel);
        MainWindow = window;
        tray = new TrayIcon(ShowSettings,
            () => { viewModel.TogglePauseCommand.Execute(null); return Task.CompletedTask; },
            () => viewModel.CancelCommand.ExecuteAsync(null),
            () => viewModel.CopyLastCommand.ExecuteAsync(null),
            () => viewModel.ClearLastCommand.Execute(null),
            () => viewModel.CanCopy,
            ExitAsync);
        window.Icon = Imaging.CreateBitmapSourceFromHIcon(tray.GetIcon(DictationState.Ready).Handle,
            Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        viewModel.SettingsApplied += settings =>
        {
            keyboard.SetBinding(settings.Hotkey);
            tray.Sounds = settings.Sounds;
        };
        viewModel.RequireKeyRelease += keyboard.Rearm;
        viewModel.FeedbackRaised += tray.Update;
        keyboard.Transition += async transition =>
        {
            if (viewModel.IsTesting)
                return;
            if (transition == KeyTransition.Pressed)
                await viewModel.PressAsync();
            else
                viewModel.Release();
        };
        keyboard.DeviceRemoved += async () => await viewModel.SuspendAsync("Keyboard disconnected.");
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        if (!File.Exists(Path.Combine(AppLog.DataDirectory, "settings.json")))
            ShowSettings();
        await viewModel.InitializeAsync();
        if (viewModel.State is DictationState.NeedsSetup or DictationState.Error)
            ShowSettings();
    }

    private void ShowSettings()
    {
        MainWindow.Show();
        MainWindow.WindowState = WindowState.Normal;
        MainWindow.Activate();
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs args)
    {
        if (args.Reason == SessionSwitchReason.SessionLock)
            Dispatcher.InvokeAsync(async () => { if (viewModel is not null) await viewModel.SuspendAsync("Windows session locked."); });
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs args)
    {
        if (args.Mode == PowerModes.Suspend)
            Dispatcher.InvokeAsync(async () => { if (viewModel is not null) await viewModel.SuspendAsync("Windows is suspending."); });
    }

    private async void OnUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs args)
    {
        args.Handled = true;
        AppLog.Write($"Fatal application error: {args.Exception.GetType().Name}: {args.Exception.Message}");
        if (IsExiting)
        {
            Shutdown(1);
            return;
        }
        tray?.Update(DictationState.Error, "An unexpected error occurred. SayPaste is stopping capture and closing; see application.log for details.", Feedback.Error);
        try { await ExitAsync(); }
        finally { Shutdown(1); }
    }

    private async Task ExitAsync()
    {
        if (IsExiting)
            return;
        IsExiting = true;
        if (viewModel is not null)
            await viewModel.DisposeAsync();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs args)
    {
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        tray?.Dispose();
        keyboard?.Dispose();
        base.OnExit(args);
    }
}

