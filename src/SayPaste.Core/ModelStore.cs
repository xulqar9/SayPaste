using System.Security.Cryptography;

namespace SayPaste.Core;

public sealed class ModelStore(string directory, HttpClient http)
{
    public string GetPath(ModelChoice choice) => Path.Combine(directory, ModelCatalog.Get(choice).FileName);

    public async Task<bool> IsAvailableAsync(ModelChoice choice, CancellationToken cancellationToken)
    {
        var path = GetPath(choice);
        if (!File.Exists(path))
            return false;
        await VerifyAsync(path, ModelCatalog.Get(choice), cancellationToken);
        return true;
    }

    public async Task DownloadAsync(ModelChoice choice, IProgress<double> progress, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(10));
        var artifact = ModelCatalog.Get(choice);
        try
        {
            using var response = await http.GetAsync(artifact.DownloadUri, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            response.EnsureSuccessStatusCode();
            if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps)
                throw new IOException("The model server redirected to an insecure address.");
            await using var source = await response.Content.ReadAsStreamAsync(deadline.Token);
            await InstallAsync(source, artifact, progress, deadline.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The model download timed out. Check your connection and try again.");
        }
    }

    public async Task ImportAsync(string sourcePath, ModelChoice choice, IProgress<double> progress, CancellationToken cancellationToken)
    {
        if (Path.GetFullPath(sourcePath).Equals(Path.GetFullPath(GetPath(choice)), StringComparison.OrdinalIgnoreCase))
        {
            await VerifyAsync(sourcePath, ModelCatalog.Get(choice), cancellationToken);
            progress.Report(100);
            return;
        }
        await using var source = File.OpenRead(sourcePath);
        await InstallAsync(source, ModelCatalog.Get(choice), progress, cancellationToken);
    }

    private async Task InstallAsync(Stream source, ModelArtifact artifact, IProgress<double> progress, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $"{artifact.FileName}.{Guid.NewGuid():N}.partial");
        try
        {
            await using (var destination = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                long total = 0;
                int count;
                while ((count = await source.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    total += count;
                    if (total > artifact.Size)
                        throw new InvalidDataException("The model is larger than expected. The existing model was kept.");
                    await destination.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                    progress.Report(total * 100.0 / artifact.Size);
                }
            }
            await VerifyAsync(temporary, artifact, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, GetPath(artifact.Choice), overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    public static async Task VerifyAsync(string path, ModelArtifact artifact, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        if (stream.Length != artifact.Size)
            throw new InvalidDataException("The model is incomplete or has the wrong size. Download or import it again.");
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken));
        if (!hash.Equals(artifact.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The model checksum does not match. Download or import it again.");
    }
}
