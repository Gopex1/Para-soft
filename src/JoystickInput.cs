using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace ParallaxSignature;

/// <summary>
/// Boutons de joystick, HOTAS, manette (périphériques HID « jeu »), lus avec l'entrée brute de Windows
/// (Raw Input). Fonctionne même quand le jeu a le focus ; rien n'est envoyé au jeu ni retiré au jeu.
/// Un bouton est identifié par le modèle du périphérique (VID/PID) et son numéro : « VID_231D&PID_0200:12 ».
/// </summary>
public sealed class JoystickInput : NativeWindow, IDisposable
{
    private const int WM_INPUT = 0x00FF, WM_INPUT_DEVICE_CHANGE = 0x00FE;
    private const uint RIDEV_INPUTSINK = 0x100, RIDEV_DEVNOTIFY = 0x2000, RIDEV_REMOVE = 0x1;
    private const uint RID_INPUT = 0x10000003, RIM_TYPEHID = 2;
    private const uint RIDI_PREPARSEDDATA = 0x20000005, RIDI_DEVICENAME = 0x20000007;
    private const int HIDP_STATUS_SUCCESS = 0x00110000;
    private const ushort ButtonPage = 0x09;

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);
    [DllImport("user32.dll")] private static extern uint GetRawInputData(IntPtr raw, uint command, IntPtr data, ref uint size, uint headerSize);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, IntPtr data, ref uint size);
    [DllImport("hid.dll")] private static extern int HidP_GetUsages(int reportType, ushort usagePage, ushort link, [Out] ushort[] usages, ref uint length, IntPtr preparsed, IntPtr report, uint reportLength);
    [DllImport("hid.dll")] private static extern uint HidP_MaxUsageListLength(int reportType, ushort usagePage, IntPtr preparsed);
    [DllImport("hid.dll")] private static extern int HidP_GetCaps(IntPtr preparsed, byte[] caps);
    [DllImport("hid.dll")] private static extern int HidP_GetButtonCaps(int reportType, byte[] caps, ref ushort length, IntPtr preparsed);
    [DllImport("hid.dll")] private static extern int HidP_GetValueCaps(int reportType, byte[] caps, ref ushort length, IntPtr preparsed);
    [DllImport("hid.dll")] private static extern int HidP_GetUsageValue(int reportType, ushort usagePage, ushort link, ushort usage, out uint value, IntPtr preparsed, IntPtr report, uint reportLength);
    [DllImport("hid.dll", CharSet = CharSet.Unicode)] private static extern bool HidD_GetProductString(SafeFileHandle device, byte[] buffer, uint length);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    private sealed class Device
    {
        public IntPtr Preparsed;          // mémoire non gérée (libérée au Dispose)
        public uint MaxUsages;
        public bool ReportIds;
        public string Id = "";            // VID_xxxx&PID_yyyy
        public string Name = "Manette";
        public readonly Dictionary<byte, HashSet<ushort>> Pressed = new();
        // Chapeaux (« hat switch » : flèches à 4 ou 8 directions) : collection, valeurs min et max, direction actuelle
        public readonly List<(ushort link, int min, int max)> Hats = new();
        public int[] HatDir = Array.Empty<int>();
    }

    private static readonly string[] HatNames = { "up", "right", "down", "left" };
    private static readonly string[] HatFr = { "↑", "→", "↓", "←" };

    private readonly Dictionary<IntPtr, Device?> _devices = new();
    private static readonly int HeaderSize = Marshal.SizeOf<IntPtr>() * 2 + 8;   // RAWINPUTHEADER

    /// <summary>Bouton appuyé : identifiant (« VID_…&PID_…:12 ») et libellé lisible.</summary>
    public event Action<string, string>? ButtonDown;

    public JoystickInput()
    {
        CreateHandle(new CreateParams());
        var flags = RIDEV_INPUTSINK | RIDEV_DEVNOTIFY;   // même quand le programme n'a pas le focus
        var devices = new[]
        {
            new RAWINPUTDEVICE { UsagePage = 0x01, Usage = 0x04, Flags = flags, Target = Handle },   // joystick
            new RAWINPUTDEVICE { UsagePage = 0x01, Usage = 0x05, Flags = flags, Target = Handle },   // manette
            new RAWINPUTDEVICE { UsagePage = 0x01, Usage = 0x08, Flags = flags, Target = Handle }    // contrôleur multi-axes
        };
        Available = RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
    }

    public bool Available { get; }

    /// <summary>Compteurs pour le diagnostic : messages reçus de Windows, rapports de manette, appuis détectés.</summary>
    public int Messages, Reports, Presses;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_INPUT) { Messages++; try { OnInput(m.LParam); } catch { /* un périphérique exotique ne doit rien casser */ } }
        else if (m.Msg == WM_INPUT_DEVICE_CHANGE) Forget(m.LParam);
        base.WndProc(ref m);
    }

    private void OnInput(IntPtr handle)
    {
        uint size = 0;
        GetRawInputData(handle, RID_INPUT, IntPtr.Zero, ref size, (uint)HeaderSize);
        if (size == 0) return;
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (GetRawInputData(handle, RID_INPUT, buffer, ref size, (uint)HeaderSize) != size) return;
            if ((uint)Marshal.ReadInt32(buffer, 0) != RIM_TYPEHID) return;
            Reports++;
            var hDevice = Marshal.ReadIntPtr(buffer, 8);
            var dev = DeviceFor(hDevice);
            if (dev == null) return;
            var sizeHid = (uint)Marshal.ReadInt32(buffer, HeaderSize);
            var count = (uint)Marshal.ReadInt32(buffer, HeaderSize + 4);
            var reports = buffer + HeaderSize + 8;
            var usages = new ushort[Math.Max(1, dev.MaxUsages)];
            for (var i = 0; i < count; i++)
            {
                var report = reports + (int)(i * sizeHid);
                ReadHats(dev, report, sizeHid);
                uint len = (uint)usages.Length;
                if (HidP_GetUsages(0, ButtonPage, 0, usages, ref len, dev.Preparsed, report, sizeHid) != HIDP_STATUS_SUCCESS) continue;
                var key = dev.ReportIds ? Marshal.ReadByte(report) : (byte)0;
                var now = new HashSet<ushort>(usages.Take((int)len));
                var before = dev.Pressed.TryGetValue(key, out var b) ? b : new HashSet<ushort>();
                dev.Pressed[key] = now;
                foreach (var button in now.Where(u => !before.Contains(u)).OrderBy(u => u))
                {
                    Presses++;
                    ButtonDown?.Invoke($"{dev.Id}:{button}", $"{dev.Name} · bouton {button}");
                }
            }
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    /// <summary>Chapeaux : une direction franche (haut, droite, bas, gauche) qui vient d'apparaître compte comme un appui.
    /// Identifiant « VID_…&PID_…:hat1_up », comme les noms de Star Citizen.</summary>
    private void ReadHats(Device dev, IntPtr report, uint length)
    {
        for (var h = 0; h < dev.Hats.Count; h++)
        {
            var (link, min, max) = dev.Hats[h];
            if (HidP_GetUsageValue(0, 0x01, link, 0x39, out var raw, dev.Preparsed, report, length) != HIDP_STATUS_SUCCESS) continue;
            var v = (int)raw - min;
            var positions = max - min + 1;               // 4 (sans diagonales) ou 8
            var dir = -1;                                // -1 : centré ou diagonale
            if (v >= 0 && v < positions)
            {
                if (positions >= 8) { if (v % 2 == 0) dir = v / 2; }
                else if (positions == 4) dir = v;
            }
            if (dir == dev.HatDir[h]) continue;
            dev.HatDir[h] = dir;
            if (dir < 0) continue;
            Presses++;
            ButtonDown?.Invoke($"{dev.Id}:hat{h + 1}_{HatNames[dir]}", $"{dev.Name} · chapeau {h + 1} {HatFr[dir]}");
        }
    }

    private static void FindHats(Device dev)
    {
        var caps = new byte[64];
        if (HidP_GetCaps(dev.Preparsed, caps) != HIDP_STATUS_SUCCESS) return;
        var n = BitConverter.ToUInt16(caps, 48);   // NumberInputValueCaps
        if (n == 0) return;
        var buf = new byte[n * 72];                // sizeof(HIDP_VALUE_CAPS)
        if (HidP_GetValueCaps(0, buf, ref n, dev.Preparsed) != HIDP_STATUS_SUCCESS) return;
        for (var i = 0; i < n; i++)
        {
            var o = i * 72;
            var page = BitConverter.ToUInt16(buf, o);
            var isRange = buf[o + 12] != 0;
            var usage = BitConverter.ToUInt16(buf, o + 56);    // NotRange.Usage ou Range.UsageMin
            var usageMax = BitConverter.ToUInt16(buf, o + 58);
            if (page != 0x01 || !(usage == 0x39 || (isRange && usage <= 0x39 && usageMax >= 0x39))) continue;
            var link = BitConverter.ToUInt16(buf, o + 6);
            int min = BitConverter.ToInt32(buf, o + 40), max = BitConverter.ToInt32(buf, o + 44);
            if (max <= min || max - min > 15) continue;
            dev.Hats.Add((link, min, max));
        }
        dev.HatDir = Enumerable.Repeat(-1, dev.Hats.Count).ToArray();
    }

    private Device? DeviceFor(IntPtr hDevice)
    {
        if (_devices.TryGetValue(hDevice, out var known)) return known;
        Device? dev = null;
        try
        {
            uint size = 0;
            GetRawInputDeviceInfo(hDevice, RIDI_PREPARSEDDATA, IntPtr.Zero, ref size);
            if (size > 0)
            {
                var pre = Marshal.AllocHGlobal((int)size);
                if (GetRawInputDeviceInfo(hDevice, RIDI_PREPARSEDDATA, pre, ref size) > 0)
                {
                    dev = new Device { Preparsed = pre, MaxUsages = HidP_MaxUsageListLength(0, ButtonPage, pre) };
                    if (dev.MaxUsages == 0) { Marshal.FreeHGlobal(pre); dev = null; }   // pas de boutons
                }
                else Marshal.FreeHGlobal(pre);
            }
            if (dev != null)
            {
                dev.ReportIds = UsesReportIds(dev.Preparsed);
                try { FindHats(dev); } catch { /* pas de chapeau lisible */ }
                var path = DeviceName(hDevice);
                var vid = System.Text.RegularExpressions.Regex.Match(path, @"VID_([0-9A-F]{4}).*?PID_([0-9A-F]{4})", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                dev.Id = vid.Success ? $"VID_{vid.Groups[1].Value.ToUpperInvariant()}&PID_{vid.Groups[2].Value.ToUpperInvariant()}" : path;
                dev.Name = ProductName(path) ?? "Manette";
            }
        }
        catch (Exception ex) { Diagnostic.Log("Manette : lecture impossible · " + ex.Message); dev = null; }
        // Une ligne par périphérique, à sa première action : on voit dans le journal ce que Windows transmet
        Diagnostic.Log(dev == null ? "Manette : périphérique sans boutons lisibles (ignoré)"
            : $"Manette vue : {dev.Name} ({dev.Id}) · {dev.MaxUsages} boutons · {dev.Hats.Count} chapeau(x) · {(dev.ReportIds ? "avec" : "sans")} numéros de rapport");
        _devices[hDevice] = dev;
        return dev;
    }

    private static bool UsesReportIds(IntPtr preparsed)
    {
        var caps = new byte[64];
        if (HidP_GetCaps(preparsed, caps) != HIDP_STATUS_SUCCESS) return false;
        var n = BitConverter.ToUInt16(caps, 46);   // NumberInputButtonCaps
        if (n == 0) return false;
        var buf = new byte[n * 72];                // sizeof(HIDP_BUTTON_CAPS)
        if (HidP_GetButtonCaps(0, buf, ref n, preparsed) != HIDP_STATUS_SUCCESS) return false;
        return buf[2] != 0;                        // ReportID du premier groupe de boutons
    }

    private static string DeviceName(IntPtr hDevice)
    {
        uint chars = 0;
        GetRawInputDeviceInfo(hDevice, RIDI_DEVICENAME, IntPtr.Zero, ref chars);
        if (chars == 0) return "";
        var mem = Marshal.AllocHGlobal((int)chars * 2 + 2);
        try
        {
            GetRawInputDeviceInfo(hDevice, RIDI_DEVICENAME, mem, ref chars);
            return Marshal.PtrToStringUni(mem) ?? "";
        }
        finally { Marshal.FreeHGlobal(mem); }
    }

    private static string? ProductName(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        using var h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);   // sans accès : juste le nom
        if (h.IsInvalid) return null;
        var buf = new byte[254];
        if (!HidD_GetProductString(h, buf, (uint)buf.Length)) return null;
        var name = Encoding.Unicode.GetString(buf).TrimEnd('\0').Trim();
        return name.Length > 0 ? name : null;
    }

    private void Forget(IntPtr hDevice)
    {
        if (_devices.TryGetValue(hDevice, out var dev) && dev != null) Marshal.FreeHGlobal(dev.Preparsed);
        _devices.Remove(hDevice);
    }

    public void Dispose()
    {
        foreach (var d in _devices.Values) if (d != null) Marshal.FreeHGlobal(d.Preparsed);
        _devices.Clear();
        var off = new[]
        {
            new RAWINPUTDEVICE { UsagePage = 0x01, Usage = 0x04, Flags = RIDEV_REMOVE },
            new RAWINPUTDEVICE { UsagePage = 0x01, Usage = 0x05, Flags = RIDEV_REMOVE },
            new RAWINPUTDEVICE { UsagePage = 0x01, Usage = 0x08, Flags = RIDEV_REMOVE }
        };
        try { RegisterRawInputDevices(off, (uint)off.Length, (uint)Marshal.SizeOf<RAWINPUTDEVICE>()); } catch { }
        DestroyHandle();
    }
}
