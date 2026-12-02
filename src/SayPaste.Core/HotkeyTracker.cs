namespace SayPaste.Core;

public enum KeyTransition { None, Pressed, Released }

public sealed class HotkeyTracker(HotkeyBinding binding)
{
    private readonly HashSet<(long Device, int Key)> pressed = [];
    private bool active;

    public KeyTransition Process(long device, int key, bool down)
    {
        if (down)
            pressed.Add((device, key));
        else
            pressed.Remove((device, key));
        var held = IsDown(binding.Key)
            && (!binding.Modifiers.HasFlag(HotkeyModifiers.Control) || IsDown(0x11) || IsDown(0xA2) || IsDown(0xA3))
            && (!binding.Modifiers.HasFlag(HotkeyModifiers.Alt) || IsDown(0x12) || IsDown(0xA4) || IsDown(0xA5))
            && (!binding.Modifiers.HasFlag(HotkeyModifiers.Shift) || IsDown(0x10) || IsDown(0xA0) || IsDown(0xA1));
        var transition = held == active ? KeyTransition.None : held ? KeyTransition.Pressed : KeyTransition.Released;
        active = held;
        return transition;
    }

    public void Reset()
    {
        pressed.Clear();
        active = false;
    }

    private bool IsDown(int key) => pressed.Any(entry => entry.Key == key);
}
