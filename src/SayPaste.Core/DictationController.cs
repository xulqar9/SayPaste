using System.Diagnostics;

namespace SayPaste.Core;

public enum DictationState { NeedsSetup, Loading, Ready, StartingCapture, Recording, StoppingCapture, Transcribing, Copying, Paused, Error }
public enum Feedback { Status, Copied, Busy, Error, Limit }
public enum CopyResult { Copied, Changed }

public interface IAudioCapture
{
    Task Stopped { get; }
    Task StartAsync(string? deviceId, CancellationToken cancellationToken);
    void StopAccepting();
    Task<float[]> StopAsync();
}

public interface ITranscriber
{
    Task PrepareAsync(AppSettings settings, CancellationToken cancellationToken);
    Task<string> TranscribeAsync(float[] samples, CancellationToken cancellationToken);
}

public interface IClipboardWriter
{
    uint SequenceNumber { get; }
    Task<CopyResult> CopyAsync(string text, uint? expectedSequence, CancellationToken cancellationToken);
}

public sealed class DictationController(
    IAudioCapture audio,
    ITranscriber transcriber,
    IClipboardWriter clipboard,
    CancellationToken lifetime,
    TimeSpan? recordingLimit = null)
{
    private CancellationTokenSource? operation;
    private TaskCompletionSource? released;
    private long releaseTimestamp;
    private bool paused;
    private AppSettings settings = new();
    private Task running = Task.CompletedTask;

    public DictationState State { get; private set; } = DictationState.NeedsSetup;
    public string? LastTranscript { get; private set; }
    public double? LastLatencyMilliseconds { get; private set; }
    public bool IsBusy => State is DictationState.Loading or DictationState.StartingCapture or DictationState.Recording
        or DictationState.StoppingCapture or DictationState.Transcribing or DictationState.Copying;
    public event Action<DictationState, string, Feedback>? Changed;
    public event Action? RequireKeyRelease;

    public async Task ConfigureAsync(AppSettings value)
    {
        if (IsBusy)
            throw new InvalidOperationException("Finish or cancel the current operation before changing settings.");
        value.Validate();
        settings = value;
        if (!value.SetupComplete)
        {
            SetState(DictationState.NeedsSetup, "Download or import a model to get started.");
            return;
        }
        SetState(DictationState.Loading, "Loading recognition. Your microphone is off.");
        try
        {
            await transcriber.PrepareAsync(settings, lifetime);
            Ready();
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            SetState(DictationState.Error, ex.Message, Feedback.Error);
        }
        RequireKeyRelease?.Invoke();
    }

    public Task PressAsync()
    {
        if (State == DictationState.Paused)
            return Task.CompletedTask;
        if (State != DictationState.Ready)
        {
            Changed?.Invoke(State, IsBusy ? "Still working. Release the key and try again when ready." : "Open settings to enable dictation.", Feedback.Busy);
            RequireKeyRelease?.Invoke();
            return Task.CompletedTask;
        }
        running = RunAsync();
        return running;
    }

    public void Release()
    {
        if (released is null || released.Task.IsCompleted)
            return;
        releaseTimestamp = Stopwatch.GetTimestamp();
        audio.StopAccepting();
        released.TrySetResult();
    }

    public async Task CancelAsync()
    {
        operation?.Cancel();
        Release();
        await running;
        RequireKeyRelease?.Invoke();
    }

    public void SetPaused(bool value)
    {
        if (IsBusy && State != DictationState.Loading)
            throw new InvalidOperationException("Cancel the current operation before pausing.");
        paused = value;
        if (State is DictationState.Ready or DictationState.Paused)
            Ready();
        RequireKeyRelease?.Invoke();
    }

    public async Task CopyLastAsync()
    {
        if (string.IsNullOrWhiteSpace(LastTranscript))
            throw new InvalidOperationException("There is no transcript to copy.");
        await clipboard.CopyAsync(LastTranscript, null, lifetime);
        Changed?.Invoke(State, "Copied to clipboard.", Feedback.Copied);
    }

    public void ClearLast()
    {
        LastTranscript = null;
        Changed?.Invoke(State, "Last transcript cleared.", Feedback.Status);
    }

    private async Task RunAsync()
    {
        operation = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        var token = operation.Token;
        released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var sequence = clipboard.SequenceNumber;
        var capturing = false;
        var message = "Ready";
        var feedback = Feedback.Status;
        try
        {
            SetState(DictationState.StartingCapture, "Opening microphone...");
            capturing = true;
            await audio.StartAsync(settings.MicrophoneId, token);
            if (!released.Task.IsCompleted)
                SetState(DictationState.Recording, "Recording. Release to copy.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            var limit = Task.Delay(recordingLimit ?? TimeSpan.FromSeconds(AudioPolicy.MaximumSeconds), timeout.Token);
            var completed = await Task.WhenAny(released.Task, limit, audio.Stopped);
            token.ThrowIfCancellationRequested();
            if (completed == audio.Stopped && !released.Task.IsCompleted)
            {
                await audio.Stopped;
                throw new IOException("The microphone stopped unexpectedly. Check the device and try again.");
            }
            if (completed == limit)
            {
                Release();
                RequireKeyRelease?.Invoke();
                Changed?.Invoke(State, "Recording limit reached. Release the key before speaking again.", Feedback.Limit);
            }
            await timeout.CancelAsync();
            SetState(DictationState.StoppingCapture, "Finishing recording...");
            audio.StopAccepting();
            var samples = await audio.StopAsync();
            capturing = false;
            token.ThrowIfCancellationRequested();
            if (!AudioPolicy.ContainsSignal(samples))
            {
                message = "No speech detected. Clipboard unchanged.";
                return;
            }
            SetState(DictationState.Transcribing, "Transcribing locally. Microphone off.");
            var text = await transcriber.TranscribeAsync(samples, token);
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(text))
            {
                message = "No speech detected. Clipboard unchanged.";
                return;
            }
            LastTranscript = text;
            SetState(DictationState.Copying, "Copying...");
            var result = await clipboard.CopyAsync(text, sequence, token);
            if (result == CopyResult.Copied)
            {
                LastLatencyMilliseconds = Stopwatch.GetElapsedTime(releaseTimestamp).TotalMilliseconds;
                message = "Copied. Open chat and paste when you're ready.";
                feedback = Feedback.Copied;
            }
            else
                message = "Your newer clipboard content was kept. Use Copy last transcript when ready.";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            message = "Cancelled. Clipboard unchanged.";
        }
        catch (OperationCanceledException) when (released.Task.IsCompleted)
        {
            message = "Recording was too short. Clipboard unchanged.";
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            message = ex.Message;
            feedback = Feedback.Error;
        }
        finally
        {
            released = null;
            if (capturing)
            {
                audio.StopAccepting();
                try { await audio.StopAsync(); }
                catch (Exception ex) when (IsExpected(ex))
                {
                    message = $"Microphone cleanup failed: {ex.Message}";
                    feedback = Feedback.Error;
                }
            }
            operation.Dispose();
            operation = null;
            if (!lifetime.IsCancellationRequested)
            {
                try
                {
                    SetState(DictationState.Loading, "Preparing recognition. Microphone off.");
                    await transcriber.PrepareAsync(settings, lifetime);
                    SetState(paused ? DictationState.Paused : DictationState.Ready, message, feedback);
                }
                catch (Exception ex) when (IsExpected(ex))
                {
                    SetState(DictationState.Error, ex.Message, Feedback.Error);
                }
            }
        }
    }

    private void Ready() => SetState(paused ? DictationState.Paused : DictationState.Ready,
        paused ? "Dictation paused." : $"Ready. Hold {settings.Hotkey} to speak.");

    private void SetState(DictationState state, string message, Feedback feedback = Feedback.Status)
    {
        State = state;
        Changed?.Invoke(state, message, feedback);
    }

    public static bool IsExpected(Exception ex) => ex is IOException or UnauthorizedAccessException
        or InvalidOperationException or ArgumentException or NotSupportedException
        or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.COMException
        or System.Text.Json.JsonException or System.Net.Http.HttpRequestException or TimeoutException;
}
