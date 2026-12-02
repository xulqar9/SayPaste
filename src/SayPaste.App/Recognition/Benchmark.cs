using System.Diagnostics;
using System.Net.Http;
using NAudio.Wave;
using SayPaste.App.Audio;
using SayPaste.Core;

namespace SayPaste.App.Recognition;

internal static class Benchmark
{
    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length != 5 || !Enum.TryParse<ModelChoice>(args[1], true, out var model)
            || !Enum.TryParse<BackendPreference>(args[2], true, out var backend)
            || !int.TryParse(args[4], out var runs) || runs is < 1 or > 100)
        {
            Console.Error.WriteLine("Usage: --benchmark <models directory> <base|tiny> <auto|cpu> <wav file> <runs 1-100>");
            return 2;
        }
        try
        {
            using var wave = new WaveFileReader(args[3]);
            if (wave.TotalTime.TotalSeconds > AudioPolicy.MaximumSeconds)
                throw new InvalidDataException("Benchmark audio must be at most 30 seconds.");
            var bytes = new byte[checked((int)wave.Length)];
            wave.ReadExactly(bytes);
            var samples = MicrophoneCapture.ConvertAudio(bytes, wave.WaveFormat);
            using var http = new HttpClient();
            var models = new ModelStore(args[0], http);
            await using var worker = new WorkerClient(models);
            var settings = new AppSettings { Model = model, Backend = backend, Language = "en", SetupComplete = true };
            using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(10));
            var clock = Stopwatch.StartNew();
            await worker.PrepareAsync(settings, deadline.Token);
            Console.WriteLine($"Initialization: {clock.Elapsed.TotalMilliseconds:F0} ms; backend: {worker.BackendDescription}; model: {model}");
            Console.WriteLine("Recognition timings include IPC, but exclude microphone and clipboard. Language: en.");
            var times = new List<double>();
            for (var run = 1; run <= runs; run++)
            {
                clock.Restart();
                var text = await worker.TranscribeAsync(samples, deadline.Token);
                var elapsed = clock.Elapsed.TotalMilliseconds;
                times.Add(elapsed);
                Console.WriteLine($"Run {run}: {elapsed:F0} ms; text: {text}");
            }
            times.Sort();
            Console.WriteLine($"Median: {times[(times.Count - 1) / 2]:F0} ms; p95: {times[(int)Math.Ceiling(times.Count * 0.95) - 1]:F0} ms; runs: {runs}");
            return 0;
        }
        catch (Exception ex) when (DictationController.IsExpected(ex) || ex is OperationCanceledException)
        {
            Console.Error.WriteLine($"Benchmark failed: {ex.Message}");
            return 1;
        }
    }
}
