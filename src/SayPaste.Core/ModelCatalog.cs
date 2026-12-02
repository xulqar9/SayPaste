namespace SayPaste.Core;

public sealed record ModelArtifact(ModelChoice Choice, string FileName, long Size, string Sha256)
{
    public Uri DownloadUri => new($"https://huggingface.co/ggerganov/whisper.cpp/resolve/5359861c739e955e79d9a303bcbc70fb988958b1/{FileName}");
}

public static class ModelCatalog
{
    public static ModelArtifact Get(ModelChoice choice) => choice switch
    {
        ModelChoice.Base => new(choice, "ggml-base.bin", 147951465, "60ed5bc3dd14eea856493d334349b405782ddcaf0028d4b5df4088345fba2efe"),
        ModelChoice.Tiny => new(choice, "ggml-tiny.bin", 77691713, "be07e048e1e599ad46341c8d2a135645097a538221678b7acdd1b1919c6e1b21"),
        _ => throw new ArgumentOutOfRangeException(nameof(choice))
    };
}
