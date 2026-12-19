// App settings (same settings.json as the Python app) and light timing (light_timing.json).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Hades;

public sealed class Settings
{
    public const string DefaultHotkey = "ctrl+alt+h";
    readonly string _path;
    readonly object _lock = new();
    public bool Autostart, DryRun, FirstWriteOk, AnimateBg = true;
    public string TrayHotkey = DefaultHotkey;
    /// <summary>Test mode for this run only (--dry-run); never written to the file.</summary>
    public bool DryRunThisRun;

    public Settings(string path)
    {
        _path = path;
        try
        {
            var d = Json.Obj(Json.Parse(File.ReadAllText(path, Encoding.UTF8)));
            if (d.TryGetValue("autostart", out var a)) Autostart = Json.Bool(a);
            if (d.TryGetValue("dry_run", out var r)) DryRun = Json.Bool(r);
            if (d.TryGetValue("first_write_ok", out var f)) FirstWriteOk = Json.Bool(f);
            if (d.TryGetValue("animate_bg", out var g)) AnimateBg = Json.Bool(g);
            if (d.TryGetValue("tray_hotkey", out var h) && h is string hs) TrayHotkey = hs;
        }
        catch (Exception e) when (e is IOException or FormatException or ArgumentException or InvalidCastException or UnauthorizedAccessException) { }
    }

    public bool EffectiveDryRun => DryRun || DryRunThisRun;

    public void Save()
    {
        lock (_lock)
        {
            // keep keys the native app doesn't know about (written by the Python app)
            var d = Json.O();
            try
            {
                foreach (var kv in Json.Obj(Json.Parse(File.ReadAllText(_path, Encoding.UTF8)))) d[kv.Key] = kv.Value;
            }
            catch (Exception e) when (e is IOException or FormatException or ArgumentException or InvalidCastException or UnauthorizedAccessException) { }
            d["autostart"] = Autostart; d["dry_run"] = DryRun; d["first_write_ok"] = FirstWriteOk;
            d["tray_hotkey"] = TrayHotkey; d["animate_bg"] = AnimateBg;
            Files.WriteAtomic(_path, Json.Write(d));
        }
    }
}

/// <summary>How long the real mouse shows each colour, per effect: one measured speed + seconds.</summary>
public sealed class LightTiming
{
    /// <summary>Built-in measurements (filled from the owner's measurements later); the file wins over these.</summary>
    public static readonly Dictionary<int, (int speed, double seconds)> BuiltIn = new();

    readonly string _path;
    public readonly Dictionary<int, (int speed, double seconds)> Measured = new();

    public LightTiming(string path)
    {
        _path = path;
        try
        {
            foreach (var kv in Json.Obj(Json.Parse(File.ReadAllText(path, Encoding.UTF8))))
            {
                var v = Json.Obj(kv.Value);
                Measured[int.Parse(kv.Key)] = (Json.Int(v["speed"]), Json.Num(v["seconds"]));
            }
        }
        catch (Exception e) when (e is IOException or FormatException or KeyNotFoundException or ArgumentException or InvalidCastException or UnauthorizedAccessException) { }
    }

    public (int speed, double seconds, bool measured)? For(int effect) =>
        Measured.TryGetValue(effect, out var m) ? (m.speed, m.seconds, true)
        : BuiltIn.TryGetValue(effect, out var b) ? (b.speed, b.seconds, false) : null;

    /// <summary>Median of the tapped gaps (seconds between colour changes); needs 4 taps.</summary>
    public (bool ok, string error, double seconds) Save(int effect, int speed, IEnumerable<double> gaps)
    {
        var g = gaps.Where(x => x >= 0.05 && x <= 30).OrderBy(x => x).ToList();
        if (g.Count < 3) return (false, "Tap at least 4 colour changes", 0);
        double seconds = Math.Round(g[g.Count / 2], 3);
        Measured[effect] = (speed, seconds);
        try
        {
            var d = Json.O();
            foreach (var kv in Measured.OrderBy(k => k.Key)) d[kv.Key.ToString()] = Json.O("speed", kv.Value.speed, "seconds", kv.Value.seconds);
            Files.WriteAtomic(_path, Json.Write(d));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (false, "Couldn't save the timing: " + e.Message, seconds); }
        return (true, null, seconds);
    }

    /// <summary>Seconds per colour at a given speed: the measured value scaled by the effect's speed bytes;
    /// a rough guess of 0.12 s per speed unit when nothing was measured.</summary>
    public static double HoldSeconds(Effect e, int speed, (int speed, double seconds, bool measured)? m)
    {
        var v = e?.SpeedValues ?? Array.Empty<int>();
        double At(int s) { int x = v.Length == 0 ? 1 : v[Math.Max(0, Math.Min(s, v.Length - 1))]; return x == 0 ? 1 : x; }
        if (m.HasValue && v.Length == 0) return m.Value.seconds;
        if (m.HasValue) return m.Value.seconds * At(speed) / At(m.Value.speed);
        return v.Length > 0 ? At(speed) * 0.12 : 2;
    }
}
