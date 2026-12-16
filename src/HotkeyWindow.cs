using System.Runtime.InteropServices;

namespace ParallaxSignature;

/// <summary>
/// Touches globales (fonctionnent pendant que le jeu a le focus).
/// Le programme écoute seulement la touche choisie : il n'envoie rien au jeu.
/// </summary>
public sealed class HotkeyWindow : NativeWindow, IDisposable
{
    public const int MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4;
    private const int MOD_NOREPEAT = 0x4000;
    private const int WM_HOTKEY = 0x0312;
    public const int ReadId = 1, ZoneId = 2, RefineryId = 3;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public event Action<int>? Pressed;

    public HotkeyWindow() => CreateHandle(new CreateParams());

    public bool Register(int id, int modifiers, int key)
    {
        UnregisterHotKey(Handle, id);
        return RegisterHotKey(Handle, id, (uint)(modifiers | MOD_NOREPEAT), (uint)key);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY) Pressed?.Invoke(m.WParam.ToInt32());
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        UnregisterHotKey(Handle, ReadId);
        UnregisterHotKey(Handle, ZoneId);
        UnregisterHotKey(Handle, RefineryId);
        DestroyHandle();
    }
}
