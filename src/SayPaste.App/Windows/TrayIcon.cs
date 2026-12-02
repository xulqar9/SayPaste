using System.Drawing;
using System.Drawing.Drawing2D;
using System.Media;
using System.Runtime.InteropServices;
using SayPaste.Core;
using Forms = System.Windows.Forms;

namespace SayPaste.App.Windows;

internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon icon;
    private readonly Forms.ContextMenuStrip menu = new();
    private readonly Dictionary<DictationState, Icon> icons = [];
    private readonly Forms.ToolStripMenuItem pause;
    private readonly Forms.ToolStripMenuItem cancel;
    public bool Sounds { get; set; } = true;

    public TrayIcon(Action show, Func<Task> togglePause, Func<Task> cancelOperation, Func<Task> copy, Action clear, Func<bool> canCopy, Func<Task> exit)
    {
        menu.Items.Add("Settings", null, (_, _) => show());
        pause = new("Pause dictation", null, async (_, _) => await togglePause());
        cancel = new("Cancel current message", null, async (_, _) => await cancelOperation());
        menu.Items.Add(pause);
        menu.Items.Add(cancel);
        menu.Items.Add(new Forms.ToolStripSeparator());
        var copyItem = menu.Items.Add("Copy last transcript", null, async (_, _) => await copy());
        var clearItem = menu.Items.Add("Clear last transcript", null, (_, _) => clear());
        menu.Opening += (_, _) => copyItem.Enabled = clearItem.Enabled = canCopy();
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, async (_, _) => await exit());
        icon = new Forms.NotifyIcon { ContextMenuStrip = menu, Text = "SayPaste", Visible = true, Icon = GetIcon(DictationState.NeedsSetup) };
        icon.DoubleClick += (_, _) => show();
    }

    public void Update(DictationState state, string message, Feedback feedback)
    {
        icon.Icon = GetIcon(feedback == Feedback.Error ? DictationState.Error : state);
        icon.Text = $"SayPaste - {state}";
        pause.Text = state == DictationState.Paused ? "Resume dictation" : "Pause dictation";
        pause.Enabled = state is DictationState.Ready or DictationState.Paused;
        cancel.Enabled = state is DictationState.StartingCapture or DictationState.Recording or DictationState.StoppingCapture
            or DictationState.Transcribing or DictationState.Copying;
        if (feedback == Feedback.Error)
            icon.ShowBalloonTip(5000, "SayPaste needs attention", message, Forms.ToolTipIcon.Warning);
        if (!Sounds)
            return;
        switch (feedback)
        {
            case Feedback.Copied: SystemSounds.Asterisk.Play(); break;
            case Feedback.Busy: SystemSounds.Beep.Play(); break;
            case Feedback.Error: SystemSounds.Hand.Play(); break;
            case Feedback.Limit: SystemSounds.Exclamation.Play(); break;
        }
    }

    internal Icon GetIcon(DictationState state)
    {
        if (icons.TryGetValue(state, out var cached))
            return cached;
        cached = CreateIcon(state);
        icons.Add(state, cached);
        return cached;
    }

    internal static Icon CreateIcon(DictationState state)
    {
        using var bitmap = new Bitmap(32, 32);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var color = state == DictationState.Recording ? Color.FromArgb(220, 52, 65)
            : state == DictationState.Error ? Color.FromArgb(170, 95, 10)
            : state == DictationState.Paused ? Color.FromArgb(90, 100, 115)
            : Color.FromArgb(32, 98, 210);
        using var fill = new SolidBrush(color);
        using var pen = new Pen(Color.White, 2.5f);
        graphics.FillEllipse(fill, 1, 1, 30, 30);
        if (state == DictationState.Paused)
        {
            graphics.DrawLine(pen, 12, 10, 12, 23);
            graphics.DrawLine(pen, 20, 10, 20, 23);
        }
        else if (state == DictationState.Error)
        {
            graphics.DrawLine(pen, 16, 8, 16, 19);
            graphics.DrawEllipse(pen, 15, 23, 2, 2);
        }
        else if (state is DictationState.Transcribing or DictationState.Loading or DictationState.Copying)
        {
            graphics.DrawEllipse(pen, 7, 14, 3, 3);
            graphics.DrawEllipse(pen, 14, 14, 3, 3);
            graphics.DrawEllipse(pen, 21, 14, 3, 3);
        }
        else
        {
            graphics.DrawEllipse(pen, 12, 6, 8, 14);
            graphics.DrawArc(pen, 8, 9, 16, 16, 0, 180);
            graphics.DrawLine(pen, 16, 25, 16, 28);
        }
        var handle = bitmap.GetHicon();
        try
        {
            using var borrowed = Icon.FromHandle(handle);
            return (Icon)borrowed.Clone();
        }
        finally { DestroyIcon(handle); }
    }

    public void Dispose()
    {
        icon.Visible = false;
        icon.Dispose();
        menu.Dispose();
        foreach (var value in icons.Values)
            value.Dispose();
    }

    [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool DestroyIcon(IntPtr icon);
}
