using NAudio.Wave;
using SayPaste.App.Audio;
using SayPaste.Core;

namespace SayPaste.Tests;

public sealed class AudioTests
{
    [Theory]
    [InlineData(44100, 1)]
    [InlineData(48000, 2)]
    [InlineData(48000, 4)]
    public void ConvertsNativeFloatAudioToBoundedMono16Khz(int sampleRate, int channels)
    {
        var input = new float[sampleRate * channels];
        for (var frame = 0; frame < sampleRate; frame++)
            for (var channel = 0; channel < channels; channel++)
                input[frame * channels + channel] = 0.1f * (channel + 1);
        var bytes = new byte[input.Length * sizeof(float)];
        Buffer.BlockCopy(input, 0, bytes, 0, bytes.Length);
        var output = MicrophoneCapture.ConvertAudio(bytes, WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels));
        Assert.InRange(output.Length, 15900, 16100);
        var average = output.Skip(100).Take(output.Length - 200).Average();
        Assert.InRange(average, 0.05f * (channels + 1) - 0.005f, 0.05f * (channels + 1) + 0.005f);
    }

    [Fact]
    public void RejectsSilenceButKeepsQuietAudio()
    {
        Assert.False(AudioPolicy.ContainsSignal(new float[16000]));
        Assert.False(AudioPolicy.ContainsSignal([0.5f]));
        Assert.True(AudioPolicy.ContainsSignal(Enumerable.Repeat(0.003f, 16000).ToArray()));
        Assert.Throws<InvalidDataException>(() => AudioPolicy.ContainsSignal(Enumerable.Repeat(float.NaN, 16000).ToArray()));
    }

    [Fact]
    public void CleansWhitespaceWithoutChangingUnicodeWords() =>
        Assert.Equal("héllo 世界", AudioPolicy.CleanTranscript(["  héllo\n", "\t世界  "]));
}
