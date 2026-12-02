using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using SayPaste.Core;

namespace SayPaste.App.Windows;

internal sealed class RawKeyboard : IDisposable
{
    private readonly HwndSource source;
    private HotkeyBinding binding = new();
    private HotkeyTracker tracker = new(new());
    private bool waitingForRelease;
    public IntPtr Handle => source.Handle;
    public event Action<KeyTransition>? Transition;
    public event Action? DeviceRemoved;

    public RawKeyboard()
    {
        source = new HwndSource(new HwndSourceParameters("SayPaste input")
        {
            ParentWindow = new IntPtr(-3),
            Width = 0,
            Height = 0,
            WindowStyle = 0
        });
        source.AddHook(WindowProcedure);
        var devices = new[] { new RawInputDevice { UsagePage = 1, Usage = 6, Flags = 0x100 | 0x2000, Target = Handle } };
        if (!RegisterRawInputDevices(devices, 1, (uint)Marshal.SizeOf<RawInputDevice>()))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not observe the push-to-talk keyboard binding.");
        Rearm();
    }

    public void SetBinding(HotkeyBinding value)
    {
        value.Validate();
        binding = value;
        tracker = new(value);
        Rearm();
    }

    public void Rearm()
    {
        tracker.Reset();
        waitingForRelease = AnyBindingKeyDown();
    }

    private bool AnyBindingKeyDown() => IsDown(binding.Key)
        || (binding.Modifiers.HasFlag(HotkeyModifiers.Control) && IsDown(0x11))
        || (binding.Modifiers.HasFlag(HotkeyModifiers.Alt) && IsDown(0x12))
        || (binding.Modifiers.HasFlag(HotkeyModifiers.Shift) && IsDown(0x10));

    private static bool IsDown(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

    private IntPtr WindowProcedure(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == 0xFE && wParam.ToInt64() == 2)
        {
            Rearm();
            DeviceRemoved?.Invoke();
        }
        if (message != 0xFF)
            return IntPtr.Zero;
        var size = (uint)Marshal.SizeOf<RawInput>();
        if (GetRawInputData(lParam, 0x10000003, out var input, ref size, (uint)Marshal.SizeOf<RawInputHeader>()) == uint.MaxValue)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not read the keyboard event.");
        if (input.Header.Type != 1 || input.Keyboard.VirtualKey == 255)
            return IntPtr.Zero;
        if (waitingForRelease)
        {
            if (!AnyBindingKeyDown())
                waitingForRelease = false;
            return IntPtr.Zero;
        }
        var key = (int)input.Keyboard.VirtualKey;
        var extended = (input.Keyboard.Flags & 2) != 0;
        key = key switch
        {
            0x10 => input.Keyboard.MakeCode == 0x36 ? 0xA1 : 0xA0,
            0x11 => extended ? 0xA3 : 0xA2,
            0x12 => extended ? 0xA5 : 0xA4,
            _ => key
        };
        if (key != binding.Key
            && !(binding.Modifiers.HasFlag(HotkeyModifiers.Control) && key is 0xA2 or 0xA3)
            && !(binding.Modifiers.HasFlag(HotkeyModifiers.Alt) && key is 0xA4 or 0xA5)
            && !(binding.Modifiers.HasFlag(HotkeyModifiers.Shift) && key is 0xA0 or 0xA1))
            return IntPtr.Zero;
        var transition = tracker.Process(input.Header.Device.ToInt64(), key, (input.Keyboard.Flags & 1) == 0);
        if (transition != KeyTransition.None)
            Transition?.Invoke(transition);
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        var devices = new[] { new RawInputDevice { UsagePage = 1, Usage = 6, Flags = 1 } };
        if (!RegisterRawInputDevices(devices, 1, (uint)Marshal.SizeOf<RawInputDevice>()))
            Infrastructure.AppLog.Write($"Raw Input cleanup failed: {Marshal.GetLastWin32Error()}");
        source.RemoveHook(WindowProcedure);
        source.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }
    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputHeader { public uint Type, Size; public IntPtr Device, WParam; }
    [StructLayout(LayoutKind.Sequential)]
    private struct RawKeyboardData { public ushort MakeCode, Flags, Reserved, VirtualKey; public uint Message, ExtraInformation; }
    [StructLayout(LayoutKind.Sequential)]
    private struct RawInput { public RawInputHeader Header; public RawKeyboardData Keyboard; }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterRawInputDevices([In] RawInputDevice[] devices, uint count, uint size);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputData(IntPtr rawInput, uint command, out RawInput data, ref uint size, uint headerSize);
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
}
