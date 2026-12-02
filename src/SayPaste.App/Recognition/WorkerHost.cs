using System.IO.Pipes;
using SayPaste.Core;
using Whisper.net;
using Whisper.net.LibraryLoader;
using Whisper.net.Logger;

namespace SayPaste.App.Recognition;

internal static class WorkerHost
{
    public static async Task<int> RunAsync(string pipeName, string backend, string modelPath, string language)
    {
        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var startup = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        await pipe.ConnectAsync(startup.Token);
        try
        {
            if (!Languages.Codes.Contains(language))
                throw new InvalidDataException("Unsupported recognition language.");
            RuntimeOptions.RuntimeLibraryOrder = backend switch
            {
                "vulkan" => [RuntimeLibrary.Vulkan],
                "cpu" => [RuntimeLibrary.Cpu],
                "noavx" => [RuntimeLibrary.CpuNoAvx],
                _ => throw new InvalidDataException("Unsupported recognition backend.")
            };
            string? adapter = null;
            var gpuActive = false;
            using var logging = LogProvider.AddLogger((_, message) =>
            {
                if (message is null)
                    return;
                // These diagnostic markers belong to the pinned 1.8.1 native runtime.
                const string deviceMarker = "ggml_vulkan: 0 = ";
                var deviceStart = message.IndexOf(deviceMarker, StringComparison.Ordinal);
                if (deviceStart >= 0)
                    adapter = message[(deviceStart + deviceMarker.Length)..].Split('|')[0].Trim();
                if (message.Contains("whisper_backend_init_gpu: using Vulkan0 backend", StringComparison.Ordinal))
                    gpuActive = true;
            });
            using var factory = WhisperFactory.FromPath(modelPath, new WhisperFactoryOptions { UseGpu = backend == "vulkan" });
            using var processor = factory.CreateBuilder()
                .WithLanguage(language)
                .WithThreads(Math.Clamp(Environment.ProcessorCount / 2, 1, 4))
                .WithNoContext()
                .WithTemperature(0)
                .WithTemperatureInc(0)
                .WithNoSpeechThreshold(0.6f)
                .Build();
            await foreach (var _ in processor.ProcessAsync(new float[AudioPolicy.SampleRate], startup.Token)) { }
            if (backend == "vulkan" && !gpuActive)
                throw new NotSupportedException("Vulkan initialized without GPU offload.");
            var description = backend == "vulkan"
                ? $"Vulkan GPU: {adapter ?? "device 0"}"
                : backend == "noavx" ? "CPU compatibility mode" : "CPU";
            await WorkerProtocol.WriteAsync(pipe, new WorkerResponse("ready", Guid.Empty, Backend: description), startup.Token);

            while (pipe.IsConnected)
            {
                WorkerRequest request;
                try { request = await WorkerProtocol.ReadAsync<WorkerRequest>(pipe, CancellationToken.None); }
                catch (EndOfStreamException) { return 0; }
                if (request.Id == Guid.Empty || request.Audio is null || request.Audio.Length > AudioPolicy.MaximumSamples)
                    throw new InvalidDataException("Invalid audio request.");
                if (!AudioPolicy.ContainsSignal(request.Audio))
                {
                    await WorkerProtocol.WriteAsync(pipe, new WorkerResponse("result", request.Id, Text: ""), CancellationToken.None);
                    continue;
                }
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var text = new List<string>();
                await foreach (var segment in processor.ProcessAsync(request.Audio, deadline.Token))
                {
                    if (segment.NoSpeechProbability < 0.6f)
                        text.Add(segment.Text);
                }
                await WorkerProtocol.WriteAsync(pipe,
                    new WorkerResponse("result", request.Id, Text: AudioPolicy.CleanTranscript(text)),
                    deadline.Token);
            }
            return 0;
        }
        catch (Exception ex) when (DictationController.IsExpected(ex) || ex is OperationCanceledException)
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            try
            {
                await WorkerProtocol.WriteAsync(pipe, new WorkerResponse("error", Guid.Empty,
                    Error: $"Recognition could not continue: {ex.Message}"), deadline.Token);
            }
            catch (Exception transportError) when (transportError is IOException or OperationCanceledException)
            {
                Console.Error.WriteLine($"Recognition worker connection closed: {transportError.Message}");
            }
            return 1;
        }
    }
}
