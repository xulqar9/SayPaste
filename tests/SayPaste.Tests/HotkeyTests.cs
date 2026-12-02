using SayPaste.Core;

namespace SayPaste.Tests;

public sealed class HotkeyTests
{
    [Fact]
    public void RepeatedDownAndUnrelatedKeysDoNotRestartRecording()
    {
        var tracker = new HotkeyTracker(new());
        Assert.Equal(KeyTransition.Pressed, tracker.Process(1, 0x77, true));
        Assert.Equal(KeyTransition.None, tracker.Process(1, 0x77, true));
        Assert.Equal(KeyTransition.None, tracker.Process(1, 0x41, true));
        Assert.Equal(KeyTransition.Released, tracker.Process(1, 0x77, false));
        Assert.Equal(KeyTransition.None, tracker.Process(1, 0x77, false));
    }

    [Fact]
    public void ChordStopsWhenEitherRequiredKeyIsReleased()
    {
        var tracker = new HotkeyTracker(new(0x77, HotkeyModifiers.Control));
        Assert.Equal(KeyTransition.None, tracker.Process(1, 0xA3, true));
        Assert.Equal(KeyTransition.Pressed, tracker.Process(1, 0x77, true));
        Assert.Equal(KeyTransition.Released, tracker.Process(1, 0xA3, false));
        Assert.Equal(KeyTransition.None, tracker.Process(1, 0x77, false));
    }

    [Fact]
    public void OneKeyboardReleaseDoesNotReleaseAnotherKeyboard()
    {
        var tracker = new HotkeyTracker(new());
        tracker.Process(1, 0x77, true);
        tracker.Process(2, 0x77, true);
        Assert.Equal(KeyTransition.None, tracker.Process(1, 0x77, false));
        Assert.Equal(KeyTransition.Released, tracker.Process(2, 0x77, false));
    }

    [Theory]
    [InlineData(0x73, HotkeyModifiers.Alt)]
    [InlineData(0x20, HotkeyModifiers.Alt)]
    [InlineData(0x7B, HotkeyModifiers.None)]
    public void ReservedBindingsAreRejected(int key, HotkeyModifiers modifiers) =>
        Assert.Throws<InvalidDataException>(() => new HotkeyBinding(key, modifiers).Validate());
}
