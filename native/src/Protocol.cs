// Wire protocol of the MeeTion Hades G3325 (USB 04D9:A09F). Port of src/hades/protocol.py; the
// byte fixtures in native/fixtures/packets.json prove both produce the same bytes.
// Commands are 8 bytes [cmd, p1..p6, checksum], scrambled, sent as a feature report to MI_02.
// Bulk data follows as 32-byte output reports.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Hades;

public readonly record struct Packet(bool Feature, byte[] Data)
{
    public string Kind => Feature ? "feature" : "output";
    public string Hex => Protocol.Hex(Data);
}

public class MacroTooLong : Exception { public MacroTooLong(string m) : base(m) { } }

public static class Protocol
{
    static readonly byte[] Const = System.Text.Encoding.ASCII.GetBytes("RoNgtEng");
    static readonly byte[] Key = { 0, (byte)'2', (byte)'A', (byte)'D', (byte)'5', (byte)'B', (byte)'B', 0 };
    static readonly (int, int)[] Swaps = { (0, 5), (1, 4), (2, 7), (3, 6) };
    static readonly Dictionary<int, int> RateMs = new() { [125] = 8, [250] = 4, [500] = 2, [1000] = 1 };
    public static readonly int[] Rates = { 125, 250, 500, 1000 };

    public static string Hex(byte[] b) => string.Concat(b.Select(x => x.ToString("x2")));
    public static string SpacedHex(byte[] b) => string.Join(" ", b.Select(x => x.ToString("x2")));
    public static byte[] FromHex(string h)
    {
        var o = new byte[h.Length / 2];
        for (int i = 0; i < o.Length; i++) o[i] = Convert.ToByte(h.Substring(i * 2, 2), 16);
        return o;
    }

    static byte SwapNib(byte b) => (byte)((b << 4) | (b >> 4));

    public static byte Checksum(byte[] b) { int s = 0; for (int i = 0; i < 7; i++) s += b[i]; return (byte)~s; }

    public static byte[] Build(int cmd, params int[] ps)
    {
        if (ps.Length > 6) throw new ArgumentException("at most 6 parameters");
        var b = new byte[8];
        b[0] = (byte)cmd;
        for (int i = 0; i < ps.Length; i++) b[i + 1] = (byte)ps[i];
        b[7] = Checksum(b);
        return b;
    }

    static ulong ToU64(byte[] p) { ulong v = 0; foreach (var x in p) v = (v << 8) | x; return v; }
    static byte[] FromU64(ulong v) { var p = new byte[8]; for (int i = 7; i >= 0; i--) { p[i] = (byte)v; v >>= 8; } return p; }

    public static byte[] Scramble(byte[] b8)
    {
        var p = (byte[])b8.Clone();
        foreach (var (a, b) in Swaps) (p[a], p[b]) = (p[b], p[a]);
        for (int i = 1; i < 7; i++) p[i] ^= Key[i];
        ulong v = ToU64(p);
        v = (v << 3) | (v >> 61);
        p = FromU64(v);
        for (int i = 0; i < 8; i++) p[i] = (byte)(p[i] + SwapNib(Const[i]));
        return p;
    }

    public static byte[] Descramble(byte[] b8)
    {
        var p = (byte[])b8.Clone();
        for (int i = 0; i < 8; i++) p[i] = (byte)(p[i] - SwapNib(Const[i]));
        ulong v = ToU64(p);
        v = (v >> 3) | (v << 61);
        p = FromU64(v);
        for (int i = 1; i < 7; i++) p[i] ^= Key[i];
        foreach (var (a, b) in Swaps) (p[a], p[b]) = (p[b], p[a]);
        return p;
    }

    public static byte[] ReportRateCmd(int hz)
    {
        if (!RateMs.TryGetValue(hz, out var ms)) throw new ArgumentException("polling rate must be 125, 250, 500 or 1000");
        return Scramble(Build(0x01, ms));
    }

    // -- payload encoders --------------------------------------------------------------------
    public static Packet Feature(int cmd, params int[] ps) => new(true, Scramble(Build(cmd, ps)));

    public static List<Packet> Outputs(byte[] data)
    {
        var o = new List<Packet>();
        for (int i = 0; i < data.Length; i += 32)
        {
            var chunk = new byte[32];
            Array.Copy(data, i, chunk, 0, Math.Min(32, data.Length - i));
            o.Add(new Packet(false, chunk));
        }
        return o;
    }

    public static int DpiByte(int dpi)
    {
        if (dpi >= 200 && dpi <= 5000 && dpi % 100 == 0) return dpi / 100 - 1;
        if (dpi > 5000 && dpi <= 10000 && dpi % 200 == 0) return (dpi / 200) | 0x40;
        throw new ArgumentException($"invalid DPI {dpi}: 200-5000 in steps of 100, up to 10000 in steps of 200");
    }

    public static byte[] EncodeDpiTable(IList<int> levels, int active)
    {
        if (active < 1 || active > 8 || active > levels.Count || levels.Count > 8)
            throw new ArgumentException("active must be 1..8 and not exceed the number of levels");
        var o = new byte[8];
        for (int i = 0; i < 8; i++) o[i] = i < active ? (byte)DpiByte(levels[i]) : (byte)0x80;
        return o;
    }

    public static List<Packet> DpiCmds(IList<int> levels, int active)
    {
        var table = EncodeDpiTable(levels, active);
        var o = new List<Packet> { Feature(0x11, active, 8) };
        o.AddRange(Outputs(table));
        return o;
    }

    // The real mouse answers 8B with `8b LL 00 00 00 00 00 00` (no checksum); LL counts from 1.
    public const int CurrentDpiReplyBase = 1;

    public static int? ParseCurrentDpi(byte[] plain, int active)
    {
        if (plain.Length != 8 || plain[0] != 0x8B) return null;
        for (int i = 2; i < 8; i++) if (plain[i] != 0) return null;
        int level = plain[1] + 1 - CurrentDpiReplyBase;
        return level >= 1 && level <= active ? level : null;
    }

    public static Packet CurrentDpiCmd(int level)
    {
        if (level < 1 || level > 8) throw new ArgumentException("DPI level must be 1..8");
        return Feature(0x0B, level);
    }

    public static List<Packet> ColorsCmds(IList<int[]> colors)
    {
        if (colors.Count != 8 || colors.Any(c => c.Length != 3 || c.Any(x => x < 0 || x > 255)))
            throw new ArgumentException("exactly 8 RGB colours with components 0-255");
        var o = new List<Packet> { Feature(0x10, 0, 24) };
        o.AddRange(Outputs(colors.SelectMany(c => c.Select(x => (byte)x)).ToArray()));
        return o;
    }

    public static Packet EffectCmd(int effect, int opt1, int opt2)
    {
        if (effect < 0 || effect > 10 || opt1 < 0 || opt1 > 255 || opt2 < 0 || opt2 > 255)
            throw new ArgumentException("effect 0-10, options 0-255");
        return Feature(0x0D, effect, opt1, opt2);
    }

    /// <summary>Port of the vendor QML deCode(): steps are (type, value); type 0 = delay ms,
    /// 1/2 = key down/up (HID usage), 3/4 = mouse down/up (0xF0..0xF4).</summary>
    public static byte[] EncodeMacro(IList<(int type, int value)> steps, int repeat)
    {
        if (repeat < 1 || repeat > 0xFFFF) throw new ArgumentException("repeat must be 1..65535");
        var o = new Dictionary<int, long> { [0] = repeat >> 8, [1] = repeat & 0xFF };
        int i = 0, n = steps.Count, di = 2, t = 0, info = 0;
        while (i < n && t == 0) { (t, info) = steps[i]; i++; }
        if (t == 0) return new byte[128];
        o[di + 1] = info;
        int prev = t;
        double tc = 0;
        while (i < n)
        {
            (t, info) = steps[i];
            if (t == 0) tc += info / 10.0;
            else
            {
                int rel = prev == 2 || prev == 4 ? 0x80 : 0;
                if (tc < 127)
                {
                    int whole = (int)tc;
                    o[di] = (whole == 0 ? 1 : whole) | rel;
                    di += 2;
                }
                else
                {
                    o[di] = rel; di += 2;
                    int unit;
                    if (tc < 100000) { unit = 1; tc = Math.Floor(tc / 2); }
                    else if (tc < 300000) { unit = 2; tc = Math.Floor(tc / 5); }
                    else { unit = 3; tc = Math.Floor(tc / 10); }
                    o[di] = 0; o[di + 1] = unit; di += 2;
                    long whole = (long)tc;
                    o[di] = whole >> 8; o[di + 1] = whole & 0xFF; di += 2;
                }
                tc = 0; prev = t;
                o[di + 1] = info;
            }
            i++;
        }
        o[di] = 1 | (prev == 2 || prev == 4 ? 0x80 : 0);
        di += 2;
        o[di] = 0; o[di + 1] = 0;
        if (di + 2 > 126) throw new MacroTooLong($"macro needs {di + 2} bytes; the mouse holds 126");
        var buf = new byte[128];
        foreach (var kv in o) buf[kv.Key] = (byte)(kv.Value & 0xFF);
        return buf;
    }

    public static List<Packet> MacroCmds(int slot, byte[] payload)
    {
        if (slot < 1 || slot > 12 || payload.Length != 128) throw new ArgumentException("slot 1-12 and a 128-byte payload");
        var o = new List<Packet> { Feature(0x13, slot, 0x80) };
        o.AddRange(Outputs(payload));
        return o;
    }
}
