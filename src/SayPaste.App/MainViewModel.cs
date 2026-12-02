using System.Collections.ObjectModel;
using System.Globalization;
using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SayPaste.App.Audio;
using SayPaste.App.Infrastructure;
using SayPaste.App.Recognition;
using SayPaste.Core;

namespace SayPaste.App;

internal sealed record LanguageOption(string Code, string Name);
internal sealed record ModelOption(ModelChoice Value, string Name);
internal sealed record BackendOption(BackendPreference Value, string Name);

internal sealed partial class MainViewModel : ObservableObject, IAsyncDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly HttpClient http = new() { Timeout = Timeout.InfiniteTimeSpan };
    private readonly SettingsStore store = new(AppLog.DataDirectory);
    private readonly ModelStore models;
    private readonly WorkerClient worker;
    private readonly DictationController controller;
    private CancellationTokenSource? download;
    private AppSettings current = new();
    private Task? initialization;
    private Task userAction = Task.CompletedTask;

    [ObservableProperty] private string status = "Welcome. Set up local dictation below.";
    [ObservableProperty] private string stateLabel = "Let's get ready";
    [ObservableProperty] private string backendDescription = "No microphone activity while idle";
    [ObservableProperty] private string lastTranscript = "";
    [ObservableProperty] private string latency = "";
    [ObservableProperty] private bool isWorking;
    [ObservableProperty] private bool isDownloading;
    [ObservableProperty] private double downloadProgress;
    [ObservableProperty] private int hotkeyKey = 0x77;
    [ObservableProperty] private bool controlKey;
    [ObservableProperty] private bool altKey;
    [ObservableProperty] private bool shiftKey;
    [ObservableProperty] private MicrophoneOption? selectedMicrophone;
    [ObservableProperty] private ModelChoice selectedModel = ModelChoice.Base;
    [ObservableProperty] private BackendPreference selectedBackend = BackendPreference.Auto;
    [ObservableProperty] private string selectedLanguage = "en";
    [ObservableProperty] private bool sounds = true;
    [ObservableProperty] private bool isTesting;

    public ObservableCollection<MicrophoneOption> Microphones { get; } = [];
    public IReadOnlyDictionary<int, string> Keys => HotkeyBinding.Keys;
    public IReadOnlyList<ModelOption> Models { get; } =
        [new(ModelChoice.Base, "Base - balanced (142 MiB)"), new(ModelChoice.Tiny, "Tiny - faster (75 MiB)")];
    public IReadOnlyList<BackendOption> Backends { get; } =
        [new(BackendPreference.Auto, "Auto - prefer Vulkan GPU"), new(BackendPreference.Cpu, "CPU - leave GPU available")];
    public IReadOnlyList<LanguageOption> RecognitionLanguages { get; } = Languages.Codes
        .Select(code => new LanguageOption(code, LanguageName(code)))
        .OrderBy(item => item.Code == "auto" ? "" : item.Name, StringComparer.CurrentCulture)
        .ToArray();
    public bool CanEdit => !IsWorking && !controller.IsBusy;
    public bool CanTest => !IsWorking && (controller.State == DictationState.Ready || IsTesting);
    public bool CanPause => !IsWorking && controller.State is DictationState.Ready or DictationState.Paused;
    public bool CanCancel => controller.IsBusy && controller.State != DictationState.Loading;
    public bool CanCopy => !string.IsNullOrEmpty(LastTranscript);
    public string PauseLabel => controller.State == DictationState.Paused ? "Resume dictation" : "Pause dictation";
    public bool NeedsSetup => !current.SetupComplete;
    public DictationState State => controller.State;
    public event Action<AppSettings>? SettingsApplied;
    public event Action<DictationState, string, Feedback>? FeedbackRaised;
    public event Action? RequireKeyRelease;

    public MainViewModel(IClipboardWriter clipboard)
    {
        models = new(Path.Combine(AppLog.DataDirectory, "models"), http);
        worker = new(models);
        worker.Status += message =>
        {
            BackendDescription = message;
            AppLog.Write(message);
        };
        controller = new(new MicrophoneCapture(), worker, clipboard, lifetime.Token);
        controller.RequireKeyRelease += () => RequireKeyRelease?.Invoke();
        controller.Changed += OnStateChanged;
    }

    public Task InitializeAsync() => initialization ??= InitializeCoreAsync();

    private async Task InitializeCoreAsync()
    {
        IsWorking = true;
        UpdateCommands();
        try
        {
            current = await store.LoadAsync(lifetime.Token);
            LoadSelections(current);
            await RefreshDevicesAsync();
            SettingsApplied?.Invoke(current);
            await controller.ConfigureAsync(current);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (DictationController.IsExpected(ex))
        {
            ReportError($"Setup could not finish: {ex.Message} Your existing settings have not been overwritten.");
        }
        finally
        {
            IsWorking = false;
            UpdateCommands();
        }
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task ApplyAsync() => RunUserActionAsync(ApplyCoreAsync);

    private async Task ApplyCoreAsync()
    {
        var value = ReadSelections();
        if (!await models.IsAvailableAsync(value.Model, lifetime.Token))
            throw new FileNotFoundException("Download or import the selected model first.");
        value = value with { SetupComplete = true };
        await store.SaveAsync(value, lifetime.Token);
        current = value;
        SettingsApplied?.Invoke(value);
        await worker.ResetAsync();
        await controller.ConfigureAsync(value);
        OnPropertyChanged(nameof(NeedsSetup));
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task DownloadModelAsync() => RunUserActionAsync(async () =>
    {
        download = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        IsDownloading = true;
        DownloadProgress = 0;
        Status = "Downloading the selected model. No audio or transcripts are sent.";
        try
        {
            await models.DownloadAsync(SelectedModel, new Progress<double>(value => DownloadProgress = value), download.Token);
            IsDownloading = false;
            await ApplyCoreAsync();
        }
        finally
        {
            IsDownloading = false;
            download.Dispose();
            download = null;
        }
    });

    [RelayCommand]
    private void CancelDownload() => download?.Cancel();

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task ImportModelAsync() => RunUserActionAsync(async () =>
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = $"Import verified Whisper {SelectedModel} model",
            Filter = "Whisper model (*.bin)|*.bin",
            CheckFileExists = true
        };
        if (dialog.ShowDialog() != true)
            return;
        Status = "Verifying and importing the model...";
        await models.ImportAsync(dialog.FileName, SelectedModel, new Progress<double>(value => DownloadProgress = value), lifetime.Token);
        await ApplyCoreAsync();
    });

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task RefreshMicrophonesAsync() => RunUserActionAsync(RefreshDevicesAsync);

    private async Task RefreshDevicesAsync()
    {
        var selectedId = SelectedMicrophone is null ? current.MicrophoneId : SelectedMicrophone.Id;
        var devices = await Task.Run(MicrophoneCapture.Enumerate, lifetime.Token);
        Microphones.Clear();
        foreach (var device in devices)
            Microphones.Add(device);
        if (selectedId is not null && Microphones.All(item => item.Id != selectedId))
            Microphones.Add(new(selectedId, "Unavailable saved microphone - reconnect or choose another"));
        SelectedMicrophone = Microphones.First(item => item.Id == selectedId);
    }

    [RelayCommand(CanExecute = nameof(CanPause))]
    private void TogglePause()
    {
        controller.SetPaused(controller.State != DictationState.Paused);
        UpdateCommands();
    }

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private async Task CancelAsync()
    {
        await controller.CancelAsync();
        UpdateCommands();
    }

    [RelayCommand(CanExecute = nameof(CanCopy))]
    private async Task CopyLastAsync()
    {
        try { await controller.CopyLastAsync(); }
        catch (Exception ex) when (DictationController.IsExpected(ex)) { ReportError(ex.Message); }
    }

    [RelayCommand(CanExecute = nameof(CanCopy))]
    private void ClearLast() => controller.ClearLast();

    public Task PressAsync()
    {
        if (!IsWorking)
            return controller.PressAsync();
        FeedbackRaised?.Invoke(controller.State, "Settings are being applied. Release the key and try again when ready.", Feedback.Busy);
        RequireKeyRelease?.Invoke();
        return Task.CompletedTask;
    }
    public void Release() => controller.Release();

    public async Task StartTestAsync()
    {
        if (!CanTest || IsTesting)
            return;
        IsTesting = true;
        UpdateCommands();
        try { await controller.PressAsync(); }
        finally
        {
            IsTesting = false;
            RequireKeyRelease?.Invoke();
            UpdateCommands();
        }
    }

    public void ReleaseTest()
    {
        if (IsTesting)
            controller.Release();
    }

    public async Task SuspendAsync(string reason)
    {
        await controller.CancelAsync();
        controller.SetPaused(true);
        Status = reason + " Dictation is paused; resume from the tray when ready.";
        RequireKeyRelease?.Invoke();
        UpdateCommands();
    }

    private Task RunUserActionAsync(Func<Task> action) => userAction = ExecuteUserActionAsync(action);

    private async Task ExecuteUserActionAsync(Func<Task> action)
    {
        IsWorking = true;
        UpdateCommands();
        try { await action(); }
        catch (OperationCanceledException) when (!lifetime.IsCancellationRequested) { Status = "Cancelled. Existing models and settings were kept."; }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (DictationController.IsExpected(ex)) { ReportError(ex.Message); }
        finally
        {
            IsWorking = false;
            UpdateCommands();
        }
    }

    private AppSettings ReadSelections()
    {
        var modifiers = (ControlKey ? HotkeyModifiers.Control : 0)
            | (AltKey ? HotkeyModifiers.Alt : 0)
            | (ShiftKey ? HotkeyModifiers.Shift : 0);
        var value = new AppSettings
        {
            Hotkey = new(HotkeyKey, modifiers),
            MicrophoneId = (SelectedMicrophone ?? throw new InvalidDataException("Refresh and select a microphone before saving.")).Id,
            Model = SelectedModel,
            Backend = SelectedBackend,
            Language = SelectedLanguage,
            Sounds = Sounds
        };
        value.Validate();
        return value;
    }

    private void LoadSelections(AppSettings value)
    {
        HotkeyKey = value.Hotkey.Key;
        ControlKey = value.Hotkey.Modifiers.HasFlag(HotkeyModifiers.Control);
        AltKey = value.Hotkey.Modifiers.HasFlag(HotkeyModifiers.Alt);
        ShiftKey = value.Hotkey.Modifiers.HasFlag(HotkeyModifiers.Shift);
        SelectedModel = value.Model;
        SelectedBackend = value.Backend;
        SelectedLanguage = value.Language;
        Sounds = value.Sounds;
    }

    private void OnStateChanged(DictationState state, string message, Feedback feedback)
    {
        StateLabel = state switch
        {
            DictationState.Ready => "Ready to dictate",
            DictationState.NeedsSetup => "Set up local recognition",
            DictationState.StartingCapture => "Opening microphone",
            DictationState.Recording => "Recording",
            DictationState.StoppingCapture => "Microphone stopping",
            DictationState.Transcribing => "Transcribing locally",
            DictationState.Copying => "Copying your message",
            DictationState.Loading => "Preparing recognition",
            DictationState.Paused => "Dictation paused",
            _ => "Action needed"
        };
        Status = message;
        LastTranscript = controller.LastTranscript ?? "";
        Latency = controller.LastLatencyMilliseconds is { } elapsed ? $"Last release-to-clipboard: {elapsed:F0} ms" : "";
        BackendDescription = worker.BackendDescription;
        if (feedback == Feedback.Error)
            AppLog.Write($"Operation error: {message}");
        if (feedback == Feedback.Copied && controller.LastLatencyMilliseconds is { } milliseconds)
            AppLog.Write($"Clipboard commit latency: {milliseconds:F0} ms; backend={worker.BackendDescription}");
        FeedbackRaised?.Invoke(state, message, feedback);
        UpdateCommands();
    }

    private void ReportError(string message)
    {
        Status = message;
        StateLabel = "Action needed";
        AppLog.Write($"Operation error: {message}");
        FeedbackRaised?.Invoke(controller.State, message, Feedback.Error);
    }

    private void UpdateCommands()
    {
        foreach (var name in new[] { nameof(CanEdit), nameof(CanTest), nameof(CanPause), nameof(CanCancel), nameof(CanCopy), nameof(PauseLabel), nameof(State) })
            OnPropertyChanged(name);
        ApplyCommand.NotifyCanExecuteChanged();
        DownloadModelCommand.NotifyCanExecuteChanged();
        ImportModelCommand.NotifyCanExecuteChanged();
        RefreshMicrophonesCommand.NotifyCanExecuteChanged();
        TogglePauseCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
        CopyLastCommand.NotifyCanExecuteChanged();
        ClearLastCommand.NotifyCanExecuteChanged();
    }

    private static string LanguageName(string code)
    {
        if (code == "auto")
            return "Auto detect (less reliable for short messages)";
        try { return $"{CultureInfo.GetCultureInfo(code).EnglishName} ({code})"; }
        catch (CultureNotFoundException) { return $"Whisper language: {code}"; }
    }

    public async ValueTask DisposeAsync()
    {
        await lifetime.CancelAsync();
        download?.Cancel();
        await controller.CancelAsync();
        if (initialization is not null)
            await initialization;
        await userAction;
        await worker.DisposeAsync();
        http.Dispose();
        lifetime.Dispose();
    }
}
