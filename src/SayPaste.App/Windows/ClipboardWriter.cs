using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using SayPaste.Core;

namespace SayPaste.App.Windows;

internal sealed class ClipboardWriter(IntPtr owner) : IClipboardWriter
{
    public uint SequenceNumber => GetClipboardSequenceNumber();
    // Observers run under the clipboard lock and must not reopen it or await.
    internal event Action? Committed;

    public async Task<CopyResult> CopyAsync(string text, uint? expectedSequence, CancellationToken cancellationToken)
    {
        System.Windows.Application.Current.Dispatcher.VerifyAccess();
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("Cannot copy an empty transcript.", nameof(text));
        var bytes = Encoding.Unicode.GetBytes(text + '\0');
        var memory = GlobalAlloc(0x42, (UIntPtr)bytes.Length);
        if (memory == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not allocate clipboard text.");
        try
        {
            var pointer = GlobalLock(memory);
            if (pointer == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not prepare clipboard text.");
            try { Marshal.Copy(bytes, 0, pointer, bytes.Length); }
            finally { GlobalUnlock(memory); }

            foreach (var delay in new[] { 0, 20, 40, 80, 160, 200 })
            {
                if (delay > 0)
                    await Task.Delay(delay, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (!OpenClipboard(owner))
                    continue;
                try
                {
                    if (expectedSequence.HasValue && GetClipboardSequenceNumber() != expectedSequence)
                        return CopyResult.Changed;
                    if (!EmptyClipboard() || SetClipboardData(13, memory) == IntPtr.Zero)
                        throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows could not copy the text. Use Copy last transcript to retry.");
                    memory = IntPtr.Zero;
                    Committed?.Invoke();
                    return CopyResult.Copied;
                }
                finally
                {
                    if (!CloseClipboard())
                        Infrastructure.AppLog.Write($"Clipboard close failed: {Marshal.GetLastWin32Error()}");
                }
            }
            throw new IOException("Another app is holding the clipboard. Use Copy last transcript to retry.");
        }
        finally
        {
            if (memory != IntPtr.Zero)
                GlobalFree(memory);
        }
    }

    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] private static extern bool EmptyClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetClipboardData(uint format, IntPtr memory);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] private static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalFree(IntPtr memory);
}
