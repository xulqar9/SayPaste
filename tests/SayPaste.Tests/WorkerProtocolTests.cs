using System.Buffers.Binary;
using SayPaste.Core;

namespace SayPaste.Tests;

public sealed class WorkerProtocolTests
{
    [Fact]
    public async Task RoundTripPreservesOperationIdentityAndSamples()
    {
        using var stream = new MemoryStream();
        var request = new WorkerRequest(Guid.NewGuid(), [0.2f, -0.5f]);
        await WorkerProtocol.WriteAsync(stream, request, CancellationToken.None);
        stream.Position = 0;
        var read = await WorkerProtocol.ReadAsync<WorkerRequest>(stream, CancellationToken.None);
        Assert.Equal(request.Id, read.Id);
        Assert.Equal(request.Audio, read.Audio);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(9 * 1024 * 1024)]
    public async Task RefusesInvalidLengthsBeforeAllocatingTheBody(int length)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, length);
        using var stream = new MemoryStream(bytes);
        await Assert.ThrowsAsync<InvalidDataException>(() => WorkerProtocol.ReadAsync<WorkerRequest>(stream, CancellationToken.None));
    }

    [Fact]
    public async Task TruncatedBodyIsAnErrorRatherThanAnEmptyTranscript()
    {
        using var stream = new MemoryStream(new byte[] { 10, 0, 0, 0, 123 });
        await Assert.ThrowsAsync<EndOfStreamException>(() => WorkerProtocol.ReadAsync<WorkerResponse>(stream, CancellationToken.None));
    }
}
