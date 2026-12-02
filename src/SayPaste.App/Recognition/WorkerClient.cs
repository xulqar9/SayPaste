using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.Intrinsics.X86;
using SayPaste.App.Infrastructure;
using SayPaste.Core;

namespace SayPaste.App.Recognition;

internal sealed class WorkerClient(ModelStore models, string? executablePath = null) : ITranscriber, IAsyncDisposable
{
    private NamedPipeServerStream? pipe;
    private Process? process;
    private WorkerJob? job;
    private AppSettings? configuration;
    private bool gpuFailed;
    private bool usingGpu;
    private Task<string>? stderr;
    public string BackendDescription { get; private set; } = "Not loaded";
    public event Action<string>? Status;

    public async Task PrepareAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        if (configuration is not null && configuration.Model == settings.Model
            && configuration.Language == settings.Language && configuration.Backend == settings.Backend
            && process is { HasExited: false } && pipe is { IsConnected: true })
            return;
        await StopAsync();
        configuration = settings;
        if (!await models.IsAvailableAsync(settings.Model, cancellationToken))
            throw new FileNotFoundException("Download or import the selected model in Settings first.");
        var modernCpu = Avx.IsSupported && Avx2.IsSupported && Fma.IsSupported
            && X86Base.IsSupported && (X86Base.CpuId(1, 0).Ecx & (1 << 29)) != 0;
        if (settings.Backend == BackendPreference.Auto && modernCpu && !gpuFailed)
        {
            try
            {
                await StartAsync("vulkan", settings, cancellationToken);
                return;
            }
            catch (Exception ex) when (DictationController.IsExpected(ex))
            {
                gpuFailed = true;
                AppLog.Write($"Vulkan initialization unavailable: {ex.Message}");
                Status?.Invoke("GPU acceleration unavailable. Trying CPU.");
                await StopAsync();
            }
        }
        await StartAsync(modernCpu ? "cpu" : "noavx", settings, cancellationToken);
        if (settings.Backend == BackendPreference.Auto)
        {
            BackendDescription += gpuFailed ? " (GPU unavailable)" : " (GPU instruction requirements unavailable)";
            Status?.Invoke(BackendDescription);
        }
    }

    private async Task StartAsync(string backend, AppSettings settings, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(120));
        var pipeName = "SayPaste-" + Guid.NewGuid().ToString("N");
        pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var start = new ProcessStartInfo(executablePath ?? Environment.ProcessPath ?? throw new InvalidOperationException("Application path is unavailable."))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true
        };
        foreach (var argument in new[] { "--worker", pipeName, backend, models.GetPath(settings.Model), settings.Language })
            start.ArgumentList.Add(argument);
        try
        {
            process = Process.Start(start) ?? throw new IOException("Could not start the recognition worker.");
            stderr = ReadDiagnosticsAsync(process.StandardError);
            job = new WorkerJob(process);
            var connected = pipe.WaitForConnectionAsync(deadline.Token);
            var exited = process.WaitForExitAsync(deadline.Token);
            if (await Task.WhenAny(connected, exited) == exited)
                throw new IOException($"Recognition worker exited during startup. {await stderr}");
            await connected;
            var ready = await WorkerProtocol.ReadAsync<WorkerResponse>(pipe, deadline.Token);
            if (ready.Kind != "ready" || ready.Id != Guid.Empty || string.IsNullOrWhiteSpace(ready.Backend))
                throw new IOException(ready.Error ?? "Recognition worker did not become ready.");
            usingGpu = backend == "vulkan";
            BackendDescription = ready.Backend;
            Status?.Invoke(BackendDescription);
            AppLog.Write($"Recognition initialized: {BackendDescription}; model={settings.Model}; language={settings.Language}");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            await StopAsync();
            throw new TimeoutException("Recognition initialization timed out. Try CPU mode or update your graphics driver.");
        }
        catch (Exception ex) when (DictationController.IsExpected(ex) || ex is OperationCanceledException)
        {
            await StopAsync();
            throw;
        }
    }

    public async Task<string> TranscribeAsync(float[] samples, CancellationToken cancellationToken)
    {
        try
        {
            return await SendAsync(samples, cancellationToken);
        }
        catch (Exception ex) when (DictationController.IsExpected(ex) && usingGpu && configuration?.Backend == BackendPreference.Auto)
        {
            gpuFailed = true;
            AppLog.Write($"GPU recognition failed; attempting CPU once: {ex.Message}");
            Status?.Invoke("GPU recognition failed. Retrying this message on CPU.");
            await StopAsync();
            await PrepareAsync(configuration, cancellationToken);
            return await SendAsync(samples, cancellationToken);
        }
    }

    private async Task<string> SendAsync(float[] samples, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            if (pipe is null || process is null || process.HasExited)
                throw new IOException("Recognition worker is not running.");
            var id = Guid.NewGuid();
            await WorkerProtocol.WriteAsync(pipe, new WorkerRequest(id, samples), deadline.Token);
            var response = await WorkerProtocol.ReadAsync<WorkerResponse>(pipe, deadline.Token);
            if (response.Kind == "error")
                throw new IOException(response.Error ?? "Recognition failed.");
            if (response.Kind != "result" || response.Id != id || response.Text is null)
                throw new InvalidDataException("Recognition returned a stale or invalid result.");
            return response.Text;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            await StopAsync();
            throw new TimeoutException("Recognition timed out. Try Tiny or CPU mode.");
        }
        catch (Exception ex) when (DictationController.IsExpected(ex) || ex is OperationCanceledException)
        {
            await StopAsync();
            throw;
        }
    }

    public async Task ResetAsync()
    {
        await StopAsync();
        gpuFailed = false;
    }

    private async Task StopAsync()
    {
        pipe?.Dispose();
        pipe = null;
        var ownedByJob = job is not null;
        job?.Dispose();
        job = null;
        if (process is not null)
        {
            if (!ownedByJob && !process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) when (process.HasExited)
                {
                    AppLog.Write("Recognition worker exited before termination was needed.");
                }
            }
            await process.WaitForExitAsync();
            process.Dispose();
            process = null;
        }
        if (stderr is not null)
        {
            var diagnostics = await stderr;
            if (!string.IsNullOrWhiteSpace(diagnostics))
                AppLog.Write($"Recognition worker diagnostics: {diagnostics}");
            stderr = null;
        }
    }

    private static async Task<string> ReadDiagnosticsAsync(StreamReader reader)
    {
        var tail = "";
        var buffer = new char[1024];
        int read;
        while ((read = await reader.ReadAsync(buffer)) > 0)
        {
            tail += new string(buffer, 0, read);
            if (tail.Length > 4096)
                tail = tail[^4096..];
        }
        return tail.Trim();
    }

    public ValueTask DisposeAsync() => new(StopAsync());
}
