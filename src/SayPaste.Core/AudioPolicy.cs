namespace SayPaste.Core;

public static class AudioPolicy
{
    public const int SampleRate = 16000;
    public const int MaximumSeconds = 30;
    public const int MaximumSamples = SampleRate * MaximumSeconds;

    public static bool ContainsSignal(ReadOnlySpan<float> samples)
    {
        if (samples.Length < SampleRate / 10)
            return false;
        double energy = 0;
        foreach (var sample in samples)
        {
            if (!float.IsFinite(sample))
                throw new InvalidDataException("Audio contains invalid samples.");
            energy += sample * sample;
        }
        return Math.Sqrt(energy / samples.Length) >= 0.001;
    }

    public static string CleanTranscript(IEnumerable<string> segments) =>
        string.Join(" ", string.Join(" ", segments).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
