using System.Runtime.InteropServices;

namespace ParallaxSignature;

/// <summary>
/// Touches globales (fonctionnent pendant que le jeu a le focus).
/// Le programme écoute seulement la touche choisie : il n'envoie rien au jeu.
///
/// Les chiffres du pavé numérique (et sa virgule) changent de code selon le Verr. Num :
/// Pavé 7 = « NumPad7 » avec Verr. Num, « Début » sans. Pour eux, on reconnaît la touche
/// physique (code de position du clavier) avec un crochet clavier Windows standard,
/// qui laisse passer la touche normalement : elle marche quel que soit le Verr. Num,
/// sans bloquer les vraies touches Début, flèches, etc.
/// </summary>
public sealed class HotkeyWindow : NativeWindow, IDisposable
{
    public const int MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4;
    private const int MOD_NOREPEAT = 0x4000;
    private const int WM_HOTKEY = 0x0312;
    public const int ReadId = 1, ZoneId = 2, RefineryId = 3, ValueId = 4, ValueZoneId = 5;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    // ---- crochet clavier (pavé numérique seulement) ----
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;
    private const int LLKHF_EXTENDED = 0x01, LLKHF_INJECTED = 0x10;

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr extra; }
    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc fn, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vk);

    /// <summary>Code de position (scan code) des chiffres du pavé et de sa virgule, touches non étendues.</summary>
    private static readonly Dictionary<int, uint> PadScan = new()
    {
        [0x60] = 0x52, [0x61] = 0x4F, [0x62] = 0x50, [0x63] = 0x51, [0x64] = 0x4B,
        [0x65] = 0x4C, [0x66] = 0x4D, [0x67] = 0x47, [0x68] = 0x48, [0x69] = 0x49, [0x6E] = 0x53
    };
    public static bool IsPadKey(int vk) => PadScan.ContainsKey(vk);

    private readonly Dictionary<int, (uint scan, int mods)> _padBindings = new();
    private readonly HashSet<uint> _down = new();
    private IntPtr _hook;
    private HookProc? _proc;   // gardé en vie tant que le crochet existe

    public event Action<int>? Pressed;

    public HotkeyWindow() => CreateHandle(new CreateParams());

    /// <summary>Associe une touche à une action. key = 0 libère l'action.</summary>
    public bool Register(int id, int modifiers, int key)
    {
        UnregisterHotKey(Handle, id);
        _padBindings.Remove(id);
        bool ok = true;
        if (key == 0) { }
        else if (PadScan.TryGetValue(key, out var scan))
        {
            _padBindings[id] = (scan, modifiers);
            ok = EnsureHook();
        }
        else ok = RegisterHotKey(Handle, id, (uint)(modifiers | MOD_NOREPEAT), (uint)key);
        if (_padBindings.Count == 0) RemoveHook();
        return ok;
    }

    private bool EnsureHook()
    {
        if (_hook != IntPtr.Zero) return true;
        _proc = HookCallback;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        return _hook != IntPtr.Zero;
    }

    private void RemoveHook()
    {
        if (_hook == IntPtr.Zero) return;
        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _down.Clear();
    }

    private static bool Held(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            int msg = wParam.ToInt32();
            bool pad = (k.flags & LLKHF_EXTENDED) == 0 && (k.flags & LLKHF_INJECTED) == 0;
            if (pad && (msg == WM_KEYUP || msg == WM_SYSKEYUP)) _down.Remove(k.scanCode);
            else if (pad && (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN) && _down.Add(k.scanCode))
            {
                int mods = (Held(0x11) ? MOD_CONTROL : 0) | (Held(0x12) ? MOD_ALT : 0) | (Held(0x10) ? MOD_SHIFT : 0);
                foreach (var (id, b) in _padBindings)
                    if (b.scan == k.scanCode && b.mods == mods)
                    {
                        // Hors du crochet : il doit rendre la main tout de suite
                        BeginInvokeOnUi(id);
                        break;
                    }
            }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private const int WM_APP_PAD = 0x8000 + 41;
    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    private void BeginInvokeOnUi(int id) => PostMessage(Handle, WM_APP_PAD, (IntPtr)id, IntPtr.Zero);

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY || m.Msg == WM_APP_PAD) Pressed?.Invoke(m.WParam.ToInt32());
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        UnregisterHotKey(Handle, ReadId);
        UnregisterHotKey(Handle, ZoneId);
        UnregisterHotKey(Handle, RefineryId);
        UnregisterHotKey(Handle, ValueId);
        UnregisterHotKey(Handle, ValueZoneId);
        RemoveHook();
        DestroyHandle();
    }
}
