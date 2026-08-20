using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace LanClipboard.App;

public sealed class DesktopBridge : IDisposable
{
    private readonly Control _dispatcher = new();
    private readonly NotifyIcon _notifyIcon;
    private readonly Func<bool> _notificationsEnabled;

    public DesktopBridge(NotifyIcon notifyIcon, Func<bool> notificationsEnabled)
    {
        _notifyIcon = notifyIcon;
        _notificationsEnabled = notificationsEnabled;
        _dispatcher.CreateControl();
        _ = _dispatcher.Handle;
    }

    public void SetText(string text) => OnUi(() => RetryClipboard(() =>
        Clipboard.SetText(text, TextDataFormat.UnicodeText)));

    public void SetPng(byte[] bytes) => OnUi(() =>
    {
        using var input = new MemoryStream(bytes);
        using var image = Image.FromStream(input, true, true);
        using var bitmap = new Bitmap(image);
        RetryClipboard(() => Clipboard.SetImage(bitmap));
    });

    public ClipboardPayload? ReadClipboard() => OnUi(() =>
    {
        if (RetryClipboard(() => Clipboard.ContainsText(TextDataFormat.UnicodeText)))
            return new ClipboardPayload("text", RetryClipboard(() => Clipboard.GetText(TextDataFormat.UnicodeText)), null);
        if (!RetryClipboard(Clipboard.ContainsImage)) return null;
        using var image = RetryClipboard(Clipboard.GetImage);
        if (image is null) return null;
        using var output = new MemoryStream();
        image.Save(output, ImageFormat.Png);
        return new ClipboardPayload("image", null, output.ToArray());
    });

    public ClipboardPayload? CaptureSelectedText(int timeoutMs = 1000) => OnUi(() =>
    {
        var sequence = GetClipboardSequenceNumber();
        SendCopy();
        var until = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < until && GetClipboardSequenceNumber() == sequence)
        {
            Application.DoEvents();
            Thread.Sleep(25);
        }
        if (GetClipboardSequenceNumber() == sequence || !Clipboard.ContainsText(TextDataFormat.UnicodeText))
            return null;
        var value = Clipboard.GetText(TextDataFormat.UnicodeText);
        return string.IsNullOrEmpty(value) ? null : new ClipboardPayload("text", value, null);
    });

    public void Notify(string title, string message) => OnUi(() =>
    {
        if (!_notificationsEnabled()) return;
        _notifyIcon.BalloonTipTitle = title;
        _notifyIcon.BalloonTipText = message;
        _notifyIcon.ShowBalloonTip(4000);
    });

    private T OnUi<T>(Func<T> action) => _dispatcher.InvokeRequired
        ? (T)_dispatcher.Invoke(action)
        : action();

    private void OnUi(Action action)
    {
        if (_dispatcher.InvokeRequired) _dispatcher.Invoke(action);
        else action();
    }

    private static T RetryClipboard<T>(Func<T> action)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return action(); }
            catch (ExternalException) when (attempt < 9) { Thread.Sleep(100); }
        }
    }

    private static void RetryClipboard(Action action) => RetryClipboard(() =>
    {
        action();
        return true;
    });

    private static void SendCopy()
    {
        keybd_event(0x11, 0, 0, UIntPtr.Zero);
        keybd_event(0x43, 0, 0, UIntPtr.Zero);
        keybd_event(0x43, 0, 2, UIntPtr.Zero);
        keybd_event(0x11, 0, 2, UIntPtr.Zero);
    }

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte virtualKey, byte scanCode, uint flags, UIntPtr extraInfo);

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    public void Dispose() => _dispatcher.Dispose();
}

public sealed record ClipboardPayload(string Type, string? Text, byte[]? ImageBytes);
