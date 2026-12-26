using System.Runtime.InteropServices;

namespace ParallaxSignature;

/// <summary>
/// Touches globales (fonctionnent pendant que le jeu a le focus).
/// Crochet clavier Windows standard (comme le « appuyer pour parler » de Discord) : le programme
/// regarde seulement si la touche choisie est appuyée, n'envoie rien au jeu et laisse passer la touche.
/// Les chiffres du pavé numérique sont reconnus par leur position (avec ou sans Verr. Num).
/// </summary>
public sealed class HotkeyWindow : NativeWindow, IDisposable
{
    public const int MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4;
    private const int MOD_NOREPEAT = 0x4000;
    private const int WM_HOTKEY = 0x0312;
    public const int ReadId = 1, ZoneId = 2, RefineryId = 3, ValueId = 4, ValueZoneId = 5;
    public const int SosId = 6, CibleId = 7, SoinsId = 8, TransportId = 9;   // alertes à la corpo
    public const int ReadyYesId = 10, ReadyNoId = 11;   // réponse à l'appel du chef de raid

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

    /// <summary>Touche par action : code de touche, ou position physique pour le pavé numérique.</summary>
    private readonly Dictionary<int, (uint vk, uint scan, int mods)> _bindings = new();
    private volatile (int id, uint vk, uint scan, int mods)[] _snapshot = Array.Empty<(int, uint, uint, int)>();
    private readonly HashSet<uint> _down = new();   // utilisé seulement par le fil du crochet
    private readonly HashSet<uint> _swallowed = new();   // touches gardées pour le programme (le relâchement aussi)
    private IntPtr _hook;
    private HookProc? _proc;   // gardé en vie tant que le crochet existe
    private Thread? _hookThread;
    private uint _hookThreadId;
    private IntPtr _target;    // fenêtre qui reçoit les touches (copie utilisable depuis le fil du crochet)

    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern int GetMessage(out MSG msg, IntPtr hWnd, uint min, uint max);
    [StructLayout(LayoutKind.Sequential)] private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }
    private const uint WM_QUIT = 0x12;

    public event Action<int>? Pressed;

    public HotkeyWindow() => CreateHandle(new CreateParams());

    /// <summary>
    /// Associe une touche à une action. key = 0 libère l'action.
    /// Les touches passent par un crochet clavier Windows standard (comme le « appuyer pour parler » de Discord) :
    /// il voit la touche même quand le jeu a le focus, et la laisse passer au jeu.
    /// </summary>
    public bool Register(int id, int modifiers, int key)
    {
        UnregisterHotKey(Handle, id);   // ancienne méthode (versions précédentes)
        _bindings.Remove(id);
        var ok = true;
        if (key != 0)
        {
            _bindings[id] = ((uint)key, PadScan.TryGetValue(key, out var scan) ? scan : 0u, modifiers);
            ok = EnsureHook();
        }
        _snapshot = _bindings.Select(kv => (kv.Key, kv.Value.vk, kv.Value.scan, kv.Value.mods)).ToArray();
        if (_bindings.Count == 0) RemoveHook();
        return ok;
    }

    /// <summary>
    /// Le crochet tourne sur son propre fil : il répond toujours tout de suite, même quand
    /// le programme est occupé à lire l'écran (sinon Windows finit par l'ignorer).
    /// </summary>
    private bool EnsureHook()
    {
        if (_hookThread != null) return _hook != IntPtr.Zero;
        _target = Handle;
        using var ready = new ManualResetEventSlim();
        _hookThread = new Thread(() =>
        {
            _hookThreadId = GetCurrentThreadId();
            _proc = HookCallback;
            _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
            ready.Set();
            if (_hook == IntPtr.Zero) return;
            while (GetMessage(out _, IntPtr.Zero, 0, 0) > 0) { }
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }) { IsBackground = true, Name = "Touches Parallax" };
        _hookThread.Start();
        ready.Wait(3000);
        return _hook != IntPtr.Zero;
    }

    private void RemoveHook()
    {
        if (_hookThread == null) return;
        PostThreadMessage(_hookThreadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _hookThread.Join(1000);
        _hookThread = null;
    }

    private static bool Held(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            int msg = wParam.ToInt32();
            if ((k.flags & LLKHF_INJECTED) == 0)
            {
                var extended = (k.flags & LLKHF_EXTENDED) != 0;
                // Clé unique de la touche physique (code de position + touche étendue)
                var phys = k.scanCode | (extended ? 0x10000u : 0);
                if (msg == WM_KEYUP || msg == WM_SYSKEYUP)
                {
                    _down.Remove(phys);
                    if (_swallowed.Remove(phys)) return (IntPtr)1;
                }
                else if ((msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN) && _swallowed.Contains(phys)) return (IntPtr)1;   // répétition
                else if ((msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN) && _down.Add(phys))   // pas de répétition
                {
                    int mods = (Held(0x11) ? MOD_CONTROL : 0) | (Held(0x12) ? MOD_ALT : 0) | (Held(0x10) ? MOD_SHIFT : 0);
                    foreach (var b in _snapshot)
                    {
                        if (b.mods != mods) continue;
                        // Pavé numérique : la position physique (marche avec ou sans Verr. Num)
                        var match = b.scan != 0 ? !extended && k.scanCode == b.scan : k.vkCode == b.vk;
                        if (!match) continue;
                        PostMessage(_target, WM_APP_PAD, (IntPtr)b.id, IntPtr.Zero);   // traité par la fenêtre du programme
                        // Comme avant : la touche choisie est gardée pour le programme et n'arrive pas au jeu
                        // (le pavé numérique, lui, passe : ses chiffres servent souvent ailleurs)
                        if (b.scan == 0) { _swallowed.Add(phys); return (IntPtr)1; }
                        break;
                    }
                }
            }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private const int WM_APP_PAD = 0x8000 + 41;
    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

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
