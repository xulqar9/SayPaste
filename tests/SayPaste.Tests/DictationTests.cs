using SayPaste.Core;

namespace SayPaste.Tests;

public sealed class DictationTests
{
    [Fact]
    public async Task PauseDuringModelLoadingIsPreservedWhenRecognitionBecomesReady()
    {
        var fixture = await Fixture.CreateAsync();
        fixture.Transcriber.PrepareGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var initialization = fixture.Controller.ConfigureAsync(new() { SetupComplete = true });
        Assert.Equal(DictationState.Loading, fixture.Controller.State);
        fixture.Controller.SetPaused(true);
        fixture.Transcriber.PrepareGate.SetResult();
        await initialization;
        Assert.Equal(DictationState.Paused, fixture.Controller.State);
        var feedbackCount = 0;
        fixture.Controller.Changed += (_, _, _) => feedbackCount++;
        await fixture.Controller.PressAsync();
        Assert.Equal(0, fixture.Capture.Starts);
        Assert.Equal(0, feedbackCount);
    }

    [Fact]
    public async Task ReleaseStopsCaptureBeforeTranscribingAndCopiesUnicode()
    {
        var fixture = await Fixture.CreateAsync();
        fixture.Transcriber.Text = "Réunion à l'entrée";
        var operation = fixture.Controller.PressAsync();
        Assert.Equal(DictationState.Recording, fixture.Controller.State);
        Assert.Equal(0, fixture.Transcriber.Calls);
        fixture.Controller.Release();
        Assert.False(fixture.Capture.Accepting);
        await operation;
        Assert.Equal("Réunion à l'entrée", fixture.Clipboard.Text);
        Assert.Equal(1, fixture.Capture.Stops);
        Assert.True(fixture.Transcriber.SawStoppedMicrophone);
        Assert.Equal(DictationState.Ready, fixture.Controller.State);
        Assert.NotNull(fixture.Controller.LastLatencyMilliseconds);
    }

    [Fact]
    public async Task BusyPressDoesNotQueueOrRestartCapture()
    {
        var fixture = await Fixture.CreateAsync();
        var operation = fixture.Controller.PressAsync();
        await fixture.Controller.PressAsync();
        fixture.Controller.Release();
        await operation;
        Assert.Equal(1, fixture.Capture.Starts);
        Assert.Equal(1, fixture.Transcriber.Calls);
        Assert.Equal(1, fixture.Clipboard.Writes);
    }

    [Fact]
    public async Task NewerClipboardContentWinsAndTranscriptRemainsRecoverable()
    {
        var fixture = await Fixture.CreateAsync();
        var operation = fixture.Controller.PressAsync();
        fixture.Clipboard.SequenceNumber++;
        fixture.Clipboard.Text = "Something else";
        fixture.Controller.Release();
        await operation;
        Assert.Equal("Something else", fixture.Clipboard.Text);
        Assert.Equal("Meet at the gate.", fixture.Controller.LastTranscript);
        await fixture.Controller.CopyLastAsync();
        Assert.Equal("Meet at the gate.", fixture.Clipboard.Text);
    }

    [Fact]
    public async Task SilenceNeverInvokesRecognitionOrClipboard()
    {
        var fixture = await Fixture.CreateAsync();
        fixture.Capture.Samples = new float[16000];
        var operation = fixture.Controller.PressAsync();
        fixture.Controller.Release();
        await operation;
        Assert.Equal(0, fixture.Transcriber.Calls);
        Assert.Equal(0, fixture.Clipboard.Writes);
    }

    [Fact]
    public async Task CancellationDiscardsAnInFlightTranscript()
    {
        var fixture = await Fixture.CreateAsync();
        fixture.Transcriber.Block = true;
        var operation = fixture.Controller.PressAsync();
        fixture.Controller.Release();
        await fixture.Transcriber.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await fixture.Controller.CancelAsync();
        await operation;
        Assert.Equal(0, fixture.Clipboard.Writes);
        Assert.Null(fixture.Controller.LastTranscript);
        Assert.Equal(DictationState.Ready, fixture.Controller.State);
    }

    [Fact]
    public async Task ReleaseDuringStartupDiscardsTheShortTap()
    {
        var fixture = await Fixture.CreateAsync();
        fixture.Capture.StartGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var operation = fixture.Controller.PressAsync();
        fixture.Controller.Release();
        fixture.Capture.StartGate.SetCanceled();
        await operation;
        Assert.Equal(1, fixture.Capture.Stops);
        Assert.Equal(0, fixture.Transcriber.Calls);
        Assert.Equal(0, fixture.Clipboard.Writes);
        Assert.Equal(DictationState.Ready, fixture.Controller.State);
    }

    [Fact]
    public async Task SafetyLimitStopsAndRequiresAnotherPhysicalRelease()
    {
        var fixture = await Fixture.CreateAsync(TimeSpan.FromMilliseconds(10));
        var requiredRelease = 0;
        fixture.Controller.RequireKeyRelease += () => requiredRelease++;
        await fixture.Controller.PressAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, requiredRelease);
        Assert.False(fixture.Capture.Accepting);
        Assert.Equal(1, fixture.Clipboard.Writes);
    }

    [Fact]
    public async Task ClipboardFailurePreservesTranscriptAndDoesNotSignalSuccess()
    {
        var fixture = await Fixture.CreateAsync();
        fixture.Clipboard.Fail = true;
        var copied = false;
        fixture.Controller.Changed += (_, _, feedback) => copied |= feedback == Feedback.Copied;
        var operation = fixture.Controller.PressAsync();
        fixture.Controller.Release();
        await operation;
        Assert.False(copied);
        Assert.Equal("Meet at the gate.", fixture.Controller.LastTranscript);
        Assert.Equal(0, fixture.Clipboard.Writes);
    }

    [Fact]
    public async Task DeviceFailureStopsTheOperationWithoutClipboardOutput()
    {
        var fixture = await Fixture.CreateAsync();
        var operation = fixture.Controller.PressAsync();
        fixture.Capture.StoppedSource.SetException(new IOException("Microphone disconnected"));
        await operation;
        Assert.Equal(1, fixture.Capture.Stops);
        Assert.Equal(0, fixture.Transcriber.Calls);
        Assert.Equal(0, fixture.Clipboard.Writes);
    }

    private sealed record Fixture(DictationController Controller, Capture Capture, Transcriber Transcriber, Clipboard Clipboard)
    {
        public static async Task<Fixture> CreateAsync(TimeSpan? limit = null)
        {
            var capture = new Capture();
            var transcriber = new Transcriber(capture);
            var clipboard = new Clipboard();
            var controller = new DictationController(capture, transcriber, clipboard, CancellationToken.None, limit);
            await controller.ConfigureAsync(new() { SetupComplete = true });
            return new(controller, capture, transcriber, clipboard);
        }
    }

    private sealed class Capture : IAudioCapture
    {
        public TaskCompletionSource StoppedSource { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource? StartGate { get; set; }
        public Task Stopped => StoppedSource.Task;
        public float[] Samples { get; set; } = Enumerable.Repeat(0.05f, 1600).ToArray();
        public bool Accepting { get; private set; }
        public int Starts { get; private set; }
        public int Stops { get; private set; }
        public Task StartAsync(string? deviceId, CancellationToken cancellationToken)
        {
            Starts++;
            Accepting = true;
            return StartGate?.Task ?? Task.CompletedTask;
        }
        public void StopAccepting() => Accepting = false;
        public Task<float[]> StopAsync() { Stops++; Accepting = false; return Task.FromResult(Samples); }
    }

    private sealed class Transcriber(Capture capture) : ITranscriber
    {
        public string Text { get; set; } = "Meet at the gate.";
        public bool Block { get; set; }
        public int Calls { get; private set; }
        public bool SawStoppedMicrophone { get; private set; }
        public TaskCompletionSource? PrepareGate { get; set; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task PrepareAsync(AppSettings settings, CancellationToken cancellationToken) => PrepareGate?.Task ?? Task.CompletedTask;
        public async Task<string> TranscribeAsync(float[] samples, CancellationToken cancellationToken)
        {
            Calls++;
            SawStoppedMicrophone = !capture.Accepting && capture.Stops > 0;
            Entered.TrySetResult();
            if (Block)
                await Task.Delay(Timeout.Infinite, cancellationToken);
            return Text;
        }
    }

    private sealed class Clipboard : IClipboardWriter
    {
        public uint SequenceNumber { get; set; } = 1;
        public string Text { get; set; } = "Original clipboard";
        public int Writes { get; private set; }
        public bool Fail { get; set; }
        public Task<CopyResult> CopyAsync(string text, uint? expectedSequence, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Fail)
                throw new IOException("Clipboard unavailable");
            if (expectedSequence.HasValue && expectedSequence != SequenceNumber)
                return Task.FromResult(CopyResult.Changed);
            Text = text;
            Writes++;
            SequenceNumber++;
            return Task.FromResult(CopyResult.Copied);
        }
    }
}
