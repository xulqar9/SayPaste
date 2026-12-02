using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using SayPaste.Core;

namespace SayPaste.App.Audio;

internal sealed record MicrophoneOption(string? Id, string Name);

internal sealed class MicrophoneCapture : IAudioCapture
{
    private readonly object gate = new();
    private WasapiCapture? capture;
    private MMDevice? device;
    private MemoryStream? buffer;
    private TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool accepting;
    private bool started;
    private int maximumBytes;
    public Task Stopped => stopped.Task;

    public static IReadOnlyList<MicrophoneOption> Enumerate()
    {
        using var enumerator = new MMDeviceEnumerator();
        var result = new List<MicrophoneOption> { new(null, "Windows default microphone") };
        foreach (var endpoint in enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
        {
            using (endpoint)
                result.Add(new(endpoint.ID, endpoint.FriendlyName));
        }
        return result;
    }

    public Task StartAsync(string? deviceId, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            if (capture is not null)
                throw new InvalidOperationException("The microphone is already in use by SayPaste.");
            accepting = true;
            started = false;
            stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        return Task.Run(() =>
        {
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                device = deviceId is null
                    ? enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia)
                    : enumerator.GetDevice(deviceId);
                if (device.State != DeviceState.Active)
                    throw new IOException("The selected microphone is unavailable. Reconnect it or choose another device.");
                capture = new WasapiCapture(device, useEventSync: true, audioBufferMillisecondsLength: 20);
                if (capture.WaveFormat.Channels > 8 || capture.WaveFormat.SampleRate > 192000)
                    throw new NotSupportedException("Choose a microphone format with at most eight channels and a 192 kHz sample rate.");
                maximumBytes = checked(capture.WaveFormat.AverageBytesPerSecond * AudioPolicy.MaximumSeconds);
                buffer = new MemoryStream(Math.Min(maximumBytes, 4 * 1024 * 1024));
                capture.DataAvailable += OnData;
                capture.RecordingStopped += OnStopped;
                lock (gate)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!accepting)
                        throw new OperationCanceledException("Key released before microphone startup.");
                    capture.StartRecording();
                    started = true;
                }
            }
            catch (System.Runtime.InteropServices.COMException ex)
            {
                var message = ex.HResult switch
                {
                    unchecked((int)0x80070490) => "No microphone was found. Connect a microphone, then refresh the device list.",
                    unchecked((int)0x80070005) => "Microphone access was denied. Enable microphone access for desktop apps in Windows privacy settings.",
                    _ => $"The microphone could not start (0x{ex.HResult:X8}). Check its connection, format, and Windows microphone permissions."
                };
                throw new IOException(message, ex);
            }
        }, CancellationToken.None);
    }

    public void StopAccepting()
    {
        lock (gate)
            accepting = false;
    }

    public async Task<float[]> StopAsync()
    {
        StopAccepting();
        return await Task.Run(async () =>
        {
            try
            {
                if (capture is null)
                    return [];
                if (started)
                {
                    capture.StopRecording();
                    await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5));
                }
                if (buffer is null || buffer.Length == 0)
                    return [];
                return ConvertAudio(buffer.ToArray(), capture.WaveFormat);
            }
            finally
            {
                if (capture is not null)
                {
                    capture.DataAvailable -= OnData;
                    capture.RecordingStopped -= OnStopped;
                    capture.Dispose();
                    capture = null;
                }
                device?.Dispose();
                device = null;
                buffer?.Dispose();
                buffer = null;
                started = false;
            }
        });
    }

    private void OnData(object? sender, WaveInEventArgs args)
    {
        lock (gate)
        {
            if (!accepting || buffer is null || capture is null)
                return;
            var count = (int)Math.Min(args.BytesRecorded, maximumBytes - buffer.Length);
            count -= count % capture.WaveFormat.BlockAlign;
            if (count > 0)
                buffer.Write(args.Buffer, 0, count);
        }
    }

    private void OnStopped(object? sender, StoppedEventArgs args)
    {
        StopAccepting();
        if (args.Exception is null)
            stopped.TrySetResult();
        else
            stopped.TrySetException(new IOException("Microphone capture failed. Check device access in Windows Settings.", args.Exception));
    }

    internal static float[] ConvertAudio(byte[] bytes, WaveFormat format)
    {
        if (format is WaveFormatExtensible extensible)
            format = extensible.ToStandardWaveFormat();
        using var source = new RawSourceWaveStream(new MemoryStream(bytes, writable: false), format);
        ISampleProvider provider = source.ToSampleProvider();
        if (provider.WaveFormat.Channels > 1)
            provider = new MonoSamples(provider);
        if (provider.WaveFormat.SampleRate != AudioPolicy.SampleRate)
            provider = new WdlResamplingSampleProvider(provider, AudioPolicy.SampleRate);
        var output = new List<float>();
        var chunk = new float[4096];
        int read;
        while ((read = provider.Read(chunk, 0, Math.Min(chunk.Length, AudioPolicy.MaximumSamples - output.Count))) > 0)
        {
            output.AddRange(chunk.AsSpan(0, read).ToArray());
            if (output.Count == AudioPolicy.MaximumSamples)
                break;
        }
        return output.ToArray();
    }

    private sealed class MonoSamples(ISampleProvider source) : ISampleProvider
    {
        private readonly float[] scratch = new float[4096 * source.WaveFormat.Channels];
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, 1);
        public int Read(float[] buffer, int offset, int count)
        {
            var channels = source.WaveFormat.Channels;
            var frames = source.Read(scratch, 0, Math.Min(count, 4096) * channels) / channels;
            for (var frame = 0; frame < frames; frame++)
            {
                float sum = 0;
                for (var channel = 0; channel < channels; channel++)
                    sum += scratch[frame * channels + channel];
                buffer[offset + frame] = sum / channels;
            }
            return frames;
        }
    }
}
