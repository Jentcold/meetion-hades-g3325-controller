// Lighting effects: app-level mode -> wire command 0x0D (effect, opt1 = brightness, opt2 = speed).
// Port of effects.py; which controls each effect offers is copied from the vendor screen (r013.qml).
using System;
using System.Collections.Generic;

namespace Hades;

public sealed record Effect(string Name, int Wire, bool UsesSpeed, bool UsesBrightness,
                            int[] SpeedValues, int[] BrightnessValues, bool UsesColors = false)
{
    public bool Animated => !(Name == "Static" || Name == "Off");
}

public static class Effects
{
    public static readonly int[] Bright = { 0x40, 0x80, 0xC0, 0xFF };
    static readonly int[] S = { 0x0A, 0x07, 0x05, 0x03, 0x01 };
    static readonly int[] None = Array.Empty<int>();

    /// <summary>All 8 colour slots: the real mouse cycles through every one of them.</summary>
    public static readonly int[] ColorSlots = { 0, 1, 2, 3, 4, 5, 6, 7 };

    public static readonly IReadOnlyList<Effect> Default = new[]
    {
        new Effect("Static", 1, false, true, None, Bright, true),
        new Effect("Breath", 3, true, false, S, None, true),
        new Effect("Neon", 4, true, false, S, None),
        new Effect("Off", 0, false, false, None, None),
        new Effect("Twinkling", 2, false, true, None, Bright, true),
        new Effect("Wave", 5, true, true, new[] { 10, 7, 5, 3, 1 }, Bright),
        new Effect("Gliding", 6, false, false, None, None),
        new Effect("Finger moving", 7, false, true, None, Bright),
        new Effect("Vertical flipping", 8, true, true, new[] { 0x14, 0x11, 0x0F, 0x0D, 0x0B }, Bright),
        new Effect("Yo-yo", 9, true, true, new[] { 0x0F, 0x0D, 0x0A, 0x07, 0x05 }, Bright, true),
        new Effect("Spotlight", 10, true, true, new[] { 0x1E, 0x1B, 0x18, 0x16, 0x14 }, Bright, true),
    };

    static int Clamp(int v, int lo, int hi) => Math.Max(lo, Math.Min(v, hi));

    /// <summary>mode = index into table; speed 0..4; brightness 1..4 (out-of-range values are clamped).</summary>
    public static Packet EffectPacket(IReadOnlyList<Effect> table, int mode, int speed, int brightness)
    {
        var e = table[Clamp(mode, 0, table.Count - 1)];
        int o1 = e.UsesBrightness ? e.BrightnessValues[Clamp(brightness - 1, 0, e.BrightnessValues.Length - 1)] : 0;
        int o2 = e.UsesSpeed ? e.SpeedValues[Clamp(speed, 0, e.SpeedValues.Length - 1)] : 0;
        return Protocol.EffectCmd(e.Wire, o1, o2);
    }
}
