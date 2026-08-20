using System.Runtime.InteropServices;

namespace LanClipboard.App;

public sealed class GlobalHotkeys : NativeWindow, IDisposable
{
    public event Action<int>? Pressed;

    public GlobalHotkeys()
    {
        CreateHandle(new CreateParams());
    }

    public bool Register(int id, Keys key, HotkeyModifiers modifiers) =>
        RegisterHotKey(Handle, id, (uint)(modifiers | HotkeyModifiers.NoRepeat), (uint)key);

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312) Pressed?.Invoke(m.WParam.ToInt32());
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        for (var id = 1; id <= 3; id++) UnregisterHotKey(Handle, id);
        DestroyHandle();
    }

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr window, int id);
}

[Flags]
public enum HotkeyModifiers : uint
{
    Alt = 0x0001,
    Control = 0x0002,
    Shift = 0x0004,
    NoRepeat = 0x4000
}
