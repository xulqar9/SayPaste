using System.Net;
using System.Security.Cryptography;
using SayPaste.Core;

namespace SayPaste.Tests;

public sealed class PersistenceTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "SayPaste.Tests", Guid.NewGuid().ToString("N"));

    public PersistenceTests() => Directory.CreateDirectory(directory);

    [Fact]
    public async Task SettingsRoundTripAndInvalidSaveKeepsThePreviousFile()
    {
        var store = new SettingsStore(directory);
        var settings = new AppSettings { Language = "ja", Hotkey = new(0x77, HotkeyModifiers.Shift), SetupComplete = true };
        await store.SaveAsync(settings);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync(settings with { Language = "not-a-language" }));
        Assert.Equal(settings, await store.LoadAsync());
        Assert.Empty(Directory.GetFiles(directory, "*.partial"));
    }

    [Fact]
    public async Task CorruptSettingsAreReportedAndNotReset()
    {
        var path = Path.Combine(directory, "settings.json");
        await File.WriteAllTextAsync(path, "{broken");
        await Assert.ThrowsAsync<System.Text.Json.JsonException>(() => new SettingsStore(directory).LoadAsync());
        Assert.Equal("{broken", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task FailedModelDownloadPreservesTheExistingModelAndRemovesPartialFile()
    {
        var path = Path.Combine(directory, "ggml-tiny.bin");
        await File.WriteAllTextAsync(path, "existing");
        using var http = new HttpClient(new StubHandler());
        var store = new ModelStore(directory, http);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.DownloadAsync(ModelChoice.Tiny, new Progress<double>(), CancellationToken.None));
        Assert.Equal("existing", await File.ReadAllTextAsync(path));
        Assert.Empty(Directory.GetFiles(directory, "*.partial"));
    }

    [Fact]
    public async Task IntegrityCheckRejectsSameLengthCorruption()
    {
        var path = Path.Combine(directory, "model");
        var expected = new byte[] { 1, 2, 3 };
        var artifact = new ModelArtifact(ModelChoice.Tiny, "model", expected.Length, Convert.ToHexString(SHA256.HashData(expected)));
        await File.WriteAllBytesAsync(path, expected);
        await ModelStore.VerifyAsync(path, artifact, CancellationToken.None);
        await File.WriteAllBytesAsync(path, [1, 2, 4]);
        await Assert.ThrowsAsync<InvalidDataException>(() => ModelStore.VerifyAsync(path, artifact, CancellationToken.None));
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new StringContent("incomplete model")
            });
    }

    public void Dispose() => Directory.Delete(directory, recursive: true);
}
