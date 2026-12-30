using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ParallaxSignature;

/// <summary>
/// Surveille la QUANTITÉ de mémoire utilisée par Star Citizen, comme le Gestionnaire des tâches.
/// Les chiffres viennent de la liste des processus de Windows : le programme n'ouvre jamais le jeu,
/// ne lit jamais le contenu de sa mémoire et n'y touche pas.
/// </summary>
internal sealed class MemoryWatch
{
    public sealed record Sample(DateTime At, double Gb);
    public sealed record Jump(DateTime At, double Gb, string? What);

    private const double JumpGb = 1.5;            // hausse d'un coup jugée « forte » entre deux lectures
    private const int MaxSamples = 24 * 60 * 2;   // 24 h de lectures toutes les 30 s

    private readonly List<Sample> _samples = new();
    private readonly List<Jump> _jumps = new();
    private readonly Queue<(DateTime At, string What)> _recent = new();
    private int? _pid;
    private DateTime? _closedAt;

    public IReadOnlyList<Sample> Samples => _samples;
    public IReadOnlyList<Jump> Jumps => _jumps;
    public bool Running => _pid != null && _closedAt == null;
    public double? NowGb => _samples.Count > 0 ? _samples[^1].Gb : null;
    public int? Pid => _pid;
    public DateTime? ClosedAt => _closedAt;

    /// <summary>Ce qui vient de se passer en jeu (lu dans Game.log), pour expliquer une forte hausse.</summary>
    public void Note(string what)
    {
        lock (_recent)
        {
            _recent.Enqueue((DateTime.Now, what));
            while (_recent.Count > 20) _recent.Dequeue();
        }
    }

    /// <summary>Une lecture. Renvoie vrai si quelque chose a changé.</summary>
    public bool Tick()
    {
        int? id = null;
        long bytes = 0;
        try
        {
            // Même liste que le Gestionnaire des tâches (aucun accès au processus du jeu lui-même)
            var list = Process.GetProcessesByName("StarCitizen");
            foreach (var p in list)
            {
                try { if (id == null || p.PrivateMemorySize64 > bytes) { id = p.Id; bytes = p.PrivateMemorySize64; } } catch { }
                p.Dispose();
            }
        }
        catch { return false; }

        if (id == null)
        {
            if (_pid != null && _closedAt == null) { _closedAt = DateTime.Now; return true; }
            return false;
        }

        if (_pid != id)
        {
            // Nouvelle session de jeu : on repart de zéro
            _pid = id;
            _closedAt = null;
            _samples.Clear();
            _jumps.Clear();
            lock (_recent) _recent.Clear();
        }

        var now = DateTime.Now;
        var gb = bytes / 1073741824.0;
        if (_samples.Count > 0)
        {
            var prev = _samples[^1];
            if (gb - prev.Gb >= JumpGb)
            {
                string? what = null;
                lock (_recent) foreach (var r in _recent) if (r.At >= prev.At.AddSeconds(-30) && r.At <= now) what = r.What;
                _jumps.Add(new Jump(now, Math.Round(gb - prev.Gb, 1), what));
                if (_jumps.Count > 50) _jumps.RemoveAt(0);
            }
        }
        _samples.Add(new Sample(now, Math.Round(gb, 2)));
        if (_samples.Count > MaxSamples) _samples.RemoveAt(0);
        return true;
    }

    public void Reset()
    {
        _pid = null; _closedAt = null;
        _samples.Clear(); _jumps.Clear(); lock (_recent) _recent.Clear();
    }

    /* Mémoire du PC ---------------------------------------------------------------------- */

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

    /// <summary>RAM totale et RAM libre du PC, en Go.</summary>
    public static (double Total, double Free) PcMemory()
    {
        var s = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref s)) return (0, 0);
        return (Math.Round(s.TotalPhys / 1073741824.0, 1), Math.Round(s.AvailPhys / 1073741824.0, 1));
    }

    /// <summary>Seuil conseillé : la RAM du PC + 25 %, arrondi au Go.</summary>
    public static int DefaultThreshold()
    {
        var (total, _) = PcMemory();
        return total <= 0 ? 40 : (int)Math.Round(total * 1.25);
    }

    /// <summary>Ce qu'on affiche dans la page « Mémoire du jeu ».</summary>
    public object View(bool enabled, int threshold, bool overlay)
    {
        var (total, free) = PcMemory();
        var first = _samples.Count > 0 ? _samples[0] : null;
        var last = _samples.Count > 0 ? _samples[^1] : null;
        double? perHour = null;
        if (first != null && last != null && (last.At - first.At).TotalMinutes >= 10)
            perHour = Math.Round((last.Gb - first.Gb) / (last.At - first.At).TotalHours, 1);
        // Pour la courbe : au plus ~400 points
        var step = Math.Max(1, _samples.Count / 400);
        var points = new List<object>();
        for (var i = 0; i < _samples.Count; i += step) points.Add(new { t = _samples[i].At, gb = _samples[i].Gb });
        if (last != null && (_samples.Count - 1) % step != 0) points.Add(new { t = last.At, gb = last.Gb });
        return new
        {
            enabled,
            threshold,
            overlay,
            defaultThreshold = DefaultThreshold(),
            running = Running,
            closedAt = _closedAt,
            pcTotal = total,
            pcFree = free,
            startedAt = first?.At,
            startGb = first?.Gb,
            nowGb = last?.Gb,
            perHour,
            points,
            jumps = _jumps.Select(j => new { t = j.At, gb = j.Gb, what = j.What }),
        };
    }
}
