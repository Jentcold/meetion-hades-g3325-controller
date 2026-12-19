// Button bindings <-> the 4-byte key-matrix entries the mouse uses (wire order). Port of bindings.py.
using System;
using System.Collections.Generic;

namespace Hades;

/// <summary>kind: mouse|key|combo|media|dpi|macro|disabled|scroll|fire|raw.
/// fire: Value = key, Mods = rate (ms), Mode = times (0 = nonstop).
/// raw: Value = the 4 wire bytes as a big-endian number (unknown types round-trip unchanged).</summary>
public sealed record Binding(string Kind, long Value = 0, int Mods = 0, int Mode = 0)
{
    public static readonly Binding Disabled = new("disabled");
}

public static class Bindings
{
    public static readonly Dictionary<string, int> Mouse = new()
        { ["left"] = 0xF0, ["right"] = 0xF1, ["middle"] = 0xF2, ["back"] = 0xF4, ["forward"] = 0xF3 };
    public static readonly Dictionary<string, int> Dpi = new() { ["up"] = 1, ["down"] = 2, ["cycle"] = 3 };

    /// <summary>Wire-order matrix indices (confirmed by the press test).</summary>
    public static readonly Dictionary<int, string> Buttons = new()
    {
        [0] = "left", [1] = "right", [2] = "wheel_click", [3] = "side_back", [4] = "side_forward",
        [5] = "side_third", [6] = "dpi_up", [7] = "dpi_down",
    };

    /// <summary>Encodings not yet confirmed on this mouse (a plain key was confirmed on 2026-12-18).</summary>
    public static readonly HashSet<string> Provisional = new() { "combo", "media" };

    static readonly Dictionary<int, byte[]> Fixed = new()
    {
        [0] = new byte[] { 0x01, 0, 0xF0, 0 }, [14] = new byte[] { 0x04, 0, 1, 0 }, [15] = new byte[] { 0x04, 0, 2, 0 },
    };

    public static byte[] ToWire(Binding b)
    {
        switch (b.Kind)
        {
            case "mouse": return new byte[] { 0x01, 0, (byte)b.Value, 0 };
            case "disabled": return new byte[] { 0x01, 0, 0, 0 };
            case "key":
            case "combo": return new byte[] { 0x00, (byte)b.Mods, (byte)b.Value, 0 };
            case "media": return new byte[] { 0x03, 0, (byte)(b.Value & 0xFF), (byte)((b.Value >> 8) & 0xFF) };
            case "dpi": return new byte[] { 0x07, 0, (byte)b.Value, 0 };
            case "macro":
                if (b.Value < 1 || b.Value > 12 || b.Mode < 0 || b.Mode > 2) throw new ArgumentException("macro slot 1-12, mode 0-2");
                return new byte[] { 0x09, (byte)b.Mode, (byte)b.Value, 0 };
            case "scroll": return new byte[] { 0x04, 0, (byte)b.Value, 0 };
            case "fire": return new byte[] { 0x0A, (byte)b.Value, (byte)b.Mods, (byte)b.Mode };
            case "raw":
                if (b.Value < 0 || b.Value > 0xFFFFFFFFL) throw new OverflowException("raw binding must fit in 4 bytes");
                return new[] { (byte)(b.Value >> 24), (byte)(b.Value >> 16), (byte)(b.Value >> 8), (byte)b.Value };
            default: throw new ArgumentException($"unknown binding kind '{b.Kind}'");
        }
    }

    static long Raw(byte[] w) => ((long)w[0] << 24) | ((long)w[1] << 16) | ((long)w[2] << 8) | w[3];

    public static Binding FromWire(byte[] w)
    {
        byte t = w[0], a = w[1], c = w[2], d = w[3];
        if (t == 0x01)
            return c == 0 && a == 0 && d == 0 ? new Binding("disabled")
                 : a == 0 && d == 0 ? new Binding("mouse", c) : new Binding("raw", Raw(w));
        if (t == 0x07 && a == 0 && d == 0) return new Binding("dpi", c);
        if (t == 0x09 && d == 0) return new Binding("macro", c, 0, a);
        if (t == 0x04 && a == 0 && d == 0) return new Binding("scroll", c);
        if (t == 0x0A) return new Binding("fire", a, c, d);
        return new Binding("raw", Raw(w));
    }

    public static bool Editable(int index) => index >= 0 && index < 16 && !Fixed.ContainsKey(index);

    public static byte[] EncodeMatrix(IReadOnlyDictionary<int, Binding> bindings)
    {
        var o = new List<byte>(64);
        for (int i = 0; i < 16; i++)
            o.AddRange(Fixed.TryGetValue(i, out var f) ? f : ToWire(bindings.TryGetValue(i, out var b) ? b : Binding.Disabled));
        return o.ToArray();
    }

    public static List<Packet> MatrixCmds(IReadOnlyDictionary<int, Binding> bindings)
    {
        var data = EncodeMatrix(bindings);
        var o = new List<Packet> { Protocol.Feature(0x12, 1, 0x40, 8) };
        o.AddRange(Protocol.Outputs(data));
        return o;
    }
}
