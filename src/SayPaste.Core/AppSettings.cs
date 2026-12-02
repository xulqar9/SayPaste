namespace SayPaste.Core;

public enum ModelChoice { Base, Tiny }
public enum BackendPreference { Auto, Cpu }

[Flags]
public enum HotkeyModifiers { None = 0, Control = 1, Alt = 2, Shift = 4 }

public sealed record HotkeyBinding(int Key = 0x77, HotkeyModifiers Modifiers = HotkeyModifiers.None)
{
    public static IReadOnlyDictionary<int, string> Keys { get; } =
        Enumerable.Range(0x70, 24).Where(key => key != 0x7B)
            .ToDictionary(key => key, key => $"F{key - 0x6F}")
            .Concat(Enumerable.Range(0x41, 26).Select(key => new KeyValuePair<int, string>(key, ((char)key).ToString())))
            .Concat(Enumerable.Range(0x30, 10).Select(key => new KeyValuePair<int, string>(key, ((char)key).ToString())))
            .Append(new KeyValuePair<int, string>(0x20, "Space"))
            .ToDictionary();

    public void Validate()
    {
        if (!Keys.ContainsKey(Key) || (Modifiers & ~(HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift)) != 0)
            throw new InvalidDataException("Choose a supported keyboard binding.");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt) && (Key == 0x73 || Key == 0x20))
            throw new InvalidDataException("Alt+F4 and Alt+Space are reserved Windows shortcuts.");
    }

    public override string ToString() =>
        (Modifiers.HasFlag(HotkeyModifiers.Control) ? "Ctrl+" : "") +
        (Modifiers.HasFlag(HotkeyModifiers.Alt) ? "Alt+" : "") +
        (Modifiers.HasFlag(HotkeyModifiers.Shift) ? "Shift+" : "") +
        (Keys.TryGetValue(Key, out var label) ? label : "?");
}

public sealed record AppSettings
{
    public int Version { get; init; } = 1;
    public HotkeyBinding Hotkey { get; init; } = new();
    public string? MicrophoneId { get; init; }
    public ModelChoice Model { get; init; } = ModelChoice.Base;
    public BackendPreference Backend { get; init; } = BackendPreference.Auto;
    public string Language { get; init; } = "en";
    public bool Sounds { get; init; } = true;
    public bool SetupComplete { get; init; }

    public void Validate()
    {
        if (Version != 1 || Hotkey is null || !Enum.IsDefined(Model) || !Enum.IsDefined(Backend))
            throw new InvalidDataException("These settings are invalid or belong to an unsupported version.");
        Hotkey.Validate();
        if (!Languages.Codes.Contains(Language))
            throw new InvalidDataException("Choose a supported recognition language.");
        if (MicrophoneId is { Length: > 1024 })
            throw new InvalidDataException("The selected microphone identifier is invalid.");
    }
}

public static class Languages
{
    public static IReadOnlySet<string> Codes { get; } = (
        "auto en zh de es ru ko fr ja pt tr pl ca nl ar sv it id hi fi vi he uk el ms cs ro da hu ta no th ur hr bg lt la mi ml cy sk te fa lv bn sr az sl kn et mk br eu is hy ne mn bs kk sq sw gl mr pa si km sn yo so af oc ka be tg sd gu am yi lo uz fo ht ps tk nn mt sa lb my bo tl mg as tt haw ln ha ba jw su"
    ).Split(' ').ToHashSet(StringComparer.Ordinal);
}
