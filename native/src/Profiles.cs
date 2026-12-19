// Profiles: data model, JSON store (atomic, with backup; same file as the Python app), and read-only
// import of the vendor app's files. Port of profiles.py.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Hades;

public sealed class Lighting
{
    public int Effect;                 // index into the effect table
    public int Speed = 2;              // 0..4
    public int Brightness = 4;         // 1..4
    public List<int[]> Colors = Enumerable.Repeat(new[] { 232, 70, 44 }, 8).Select(c => (int[])c.Clone()).ToList();
    public bool SameColor = true;

    public Lighting Clone() => new()
    {
        Effect = Effect, Speed = Speed, Brightness = Brightness, SameColor = SameColor,
        Colors = Colors.Select(c => (int[])c.Clone()).ToList(),
    };

    public bool SameAs(Lighting o) => o != null && Effect == o.Effect && Speed == o.Speed && Brightness == o.Brightness
        && SameColor == o.SameColor && Colors.Count == o.Colors.Count && Colors.Zip(o.Colors, (a, b) => a.SequenceEqual(b)).All(x => x);
}

public sealed class Profile
{
    public string Id = "";
    public string Name = "";
    public int PollingHz = 1000;
    public List<int> DpiLevels = new() { 800, 1600, 2400, 3200, 4800, 6400, 8000, 10000 };
    public int DpiActive = 4;
    public int DpiCurrent = 1;         // level the mouse is switched to (1-based)
    public Lighting Lighting = new();
    public Dictionary<int, Binding> Buttons = new();
    public List<string> Games = new();

    public Profile Clone() => new()
    {
        Id = Id, Name = Name, PollingHz = PollingHz, DpiLevels = DpiLevels.ToList(), DpiActive = DpiActive,
        DpiCurrent = DpiCurrent, Lighting = Lighting.Clone(), Buttons = new Dictionary<int, Binding>(Buttons), Games = Games.ToList(),
    };
}

public sealed class State
{
    public List<Profile> Profiles = new();
    public string NormalId = "";
    public string ActiveId = "";
    public List<int> SnapValues = Store.DefaultSnaps.ToList();
    public int Version = 1;

    public Profile Get(string id) => Profiles.FirstOrDefault(p => p.Id == id);
}

public static class ProfileData
{
    public static string NewId() => Guid.NewGuid().ToString("N").Substring(0, 8);

    public static Dictionary<int, Binding> DefaultButtons() => new()
    {
        [0] = new Binding("mouse", 0xF0), [1] = new Binding("mouse", 0xF1), [2] = new Binding("mouse", 0xF2),
        [3] = new Binding("mouse", 0xF4), [4] = new Binding("mouse", 0xF3), [5] = new Binding("disabled"),
        [6] = new Binding("dpi", 1), [7] = new Binding("dpi", 2),
    };

    public static State DefaultState()
    {
        var p = new Profile { Id = NewId(), Name = "Normal use", Buttons = DefaultButtons() };
        return new State { Profiles = { p }, NormalId = p.Id, ActiveId = p.Id };
    }

    public static List<Packet> LightingPackets(Lighting lt, IReadOnlyList<Effect> effects)
    {
        var colors = lt.SameColor ? Enumerable.Repeat(lt.Colors[0], 8).ToList() : lt.Colors;
        var o = new List<Packet> { Effects.EffectPacket(effects, lt.Effect, lt.Speed, lt.Brightness) };
        o.AddRange(Protocol.ColorsCmds(colors));
        return o;
    }

    public static List<Packet> ProfilePackets(Profile p, IReadOnlyList<Effect> effects)
    {
        var o = new List<Packet> { new(true, Protocol.ReportRateCmd(p.PollingHz)) };
        o.AddRange(Bindings.MatrixCmds(p.Buttons));
        o.AddRange(Protocol.DpiCmds(p.DpiLevels, p.DpiActive));
        o.Add(Protocol.CurrentDpiCmd(Math.Max(1, Math.Min(p.DpiCurrent, p.DpiActive))));
        o.AddRange(LightingPackets(p.Lighting, effects));
        return o;
    }

    // -- JSON (same layout as the Python app's profiles.json) --------------------------------
    public static object BindingJson(Binding b) => Json.O("kind", b.Kind, "value", b.Value, "mods", b.Mods, "mode", b.Mode);

    public static object ProfileJson(Profile p) => Json.O(
        "id", p.Id, "name", p.Name, "polling_hz", p.PollingHz, "dpi_levels", p.DpiLevels, "dpi_active", p.DpiActive,
        "dpi_current", p.DpiCurrent,
        "lighting", Json.O("effect", p.Lighting.Effect, "speed", p.Lighting.Speed, "brightness", p.Lighting.Brightness,
                           "colors", p.Lighting.Colors, "same_color", p.Lighting.SameColor),
        "buttons", ButtonsJson(p.Buttons), "games", p.Games);

    static object ButtonsJson(Dictionary<int, Binding> b)
    {
        var d = Json.O();
        foreach (var kv in b.OrderBy(k => k.Key)) d[kv.Key.ToString()] = BindingJson(kv.Value);
        return d;
    }

    public static object StateJson(State st) => Json.O(
        "profiles", st.Profiles.Select(ProfileJson).ToList(), "normal_id", st.NormalId, "active_id", st.ActiveId,
        "snap_values", st.SnapValues, "version", st.Version);

    public static Binding BindingFrom(Dictionary<string, object> v) => new(
        Json.Str(v["kind"]), Json.Long(Json.Get(v, "value", 0)), Json.Int(Json.Get(v, "mods", 0)), Json.Int(Json.Get(v, "mode", 0)));

    public static Profile ProfileFrom(Dictionary<string, object> p)
    {
        var lt = Json.Obj(Json.Get(p, "lighting", new Dictionary<string, object>()));
        var light = new Lighting();
        if (lt.ContainsKey("effect")) light.Effect = Json.Int(lt["effect"]);
        if (lt.ContainsKey("speed")) light.Speed = Json.Int(lt["speed"]);
        if (lt.ContainsKey("brightness")) light.Brightness = Json.Int(lt["brightness"]);
        if (lt.ContainsKey("same_color")) light.SameColor = Json.Bool(lt["same_color"]);
        var cols = lt.ContainsKey("colors") ? Json.Arr(lt["colors"]).Select(c => Json.Arr(c).Select(Json.Int).ToArray()).ToList() : new List<int[]>();
        if (cols.Count > 0) light.Colors = cols;
        var prof = new Profile
        {
            Id = Json.Str(p["id"]), Name = Json.Str(p["name"]), PollingHz = Json.Int(Json.Get(p, "polling_hz", 1000)),
            DpiLevels = Json.Arr(p["dpi_levels"]).Select(Json.Int).ToList(), DpiActive = Json.Int(p["dpi_active"]),
            DpiCurrent = Json.Int(Json.Get(p, "dpi_current", 1)), Lighting = light,
            Games = Json.Arr(Json.Get(p, "games", Array.Empty<object>())).Select(Json.Str).ToList(),
        };
        foreach (var kv in Json.Obj(Json.Get(p, "buttons", new Dictionary<string, object>())))
            prof.Buttons[int.Parse(kv.Key)] = BindingFrom(Json.Obj(kv.Value));
        return prof;
    }

    public static State StateFrom(Dictionary<string, object> d)
    {
        var profiles = Json.Arr(d["profiles"]).Select(x => ProfileFrom(Json.Obj(x))).ToList();
        if (profiles.Count == 0) throw new FormatException("no profiles");
        var normal = Json.Str(d["normal_id"]);
        return new State
        {
            Profiles = profiles, NormalId = normal, ActiveId = Json.Str(Json.Get(d, "active_id", normal)),
            SnapValues = d.ContainsKey("snap_values") ? Json.Arr(d["snap_values"]).Select(Json.Int).ToList() : Store.DefaultSnaps.ToList(),
            Version = Json.Int(Json.Get(d, "version", 1)),
        };
    }

    // -- vendor import (read-only) -----------------------------------------------------------
    static Dictionary<string, List<(string k, string v)>> Ini(string text)
    {
        var o = new Dictionary<string, List<(string, string)>>();
        string cur = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().TrimStart('\uFEFF');
            var m = Regex.Match(line, @"^\[(\w+)\]$");
            if (m.Success) { cur = m.Groups[1].Value; if (!o.ContainsKey(cur)) o[cur] = new(); }
            else if (cur != null && line.Contains("="))
            {
                int i = line.IndexOf('=');
                o[cur].Add((line.Substring(0, i).Trim(), line.Substring(i + 1).Trim()));
            }
        }
        return o;
    }

    static List<int> Nums(string v) => v.Replace(" ", "").Split(',').Where(x => x != "").Select(int.Parse).ToList();

    static Dictionary<string, string> Section(Dictionary<string, List<(string k, string v)>> ini, string name)
    {
        var d = new Dictionary<string, string>();
        if (ini.TryGetValue(name, out var l)) foreach (var (k, v) in l) d[k] = v;   // later keys win, like dict()
        return d;
    }

    /// <summary>Vendor INI key index -> wire matrix index (wire 5 = INI 7, wire 6 = INI 5, wire 7 = INI 6).</summary>
    static int IniToWire(int i) => i switch { 7 => 5, 5 => 6, 6 => 7, _ => i };

    /// <summary>Vendor INI key-matrix entry -> wire entry (translation of FUN_00410180).</summary>
    public static byte[] IniEntryToWire(IList<int> e)
    {
        var x = e.Concat(new[] { 0, 0, 0, 0 }).Take(4).ToArray();
        int t = x[0], a = x[1], b = x[2], c = x[3];
        if (t == 0) t = b == 0x1E && c == 3 ? 0x0A : 0x01;
        else if (t == 1) t = 0x0A;
        else if (t is 2 or 6 or 7) t = 0x00;
        else if (t == 3) t = 0x03;
        else if (t == 4) { t = 0x09; b += 1; }
        else if (t == 5) { t = 0x07; if (b == 4) { a = 0; b = 4; c = 1; } }
        else if (t == 8) t = 0x08;
        else if (t == 255) t = 0x04;
        if (((b & 0xFD) == 0x21 && c == 2) || (b == 0x94 && c == 1)) t = 0x03;
        return new[] { (byte)t, (byte)a, (byte)b, (byte)c };
    }

    static readonly Dictionary<int, int> RateIdx = new() { [0] = 125, [1] = 250, [2] = 500, [3] = 1000 };
    static readonly Encoding Latin1 = Encoding.GetEncoding("iso-8859-1");

    public static List<Profile> ImportVendor(string settingDir)
    {
        var names = Ini(File.ReadAllText(Path.Combine(settingDir, "name.bin"), Latin1));
        var raw = Section(names, "profile").TryGetValue("profileName", out var r) ? r : "";
        var profiles = new List<Profile>();
        foreach (var entry in raw.Split(',').Select(s => s.Trim()).Where(s => s != ""))
        {
            var name = entry.Substring(0, entry.Length - 1).Trim();
            int slot = int.Parse(entry.Substring(entry.Length - 1));
            var f = Path.Combine(settingDir, $"p{slot + 1}.bin");
            if (!File.Exists(f)) continue;
            var ini = Ini(File.ReadAllText(f, Latin1));
            var m = Section(ini, "mouse");
            var km = ini.TryGetValue("mouseKeyMatrix", out var kml) ? kml : new List<(string, string)>();
            var lv = Nums(m.TryGetValue("lightValue", out var lvs) ? lvs : "0,2,4").Concat(new[] { 0, 0, 0 }).ToList();
            var cv = Nums(m.TryGetValue("colorValue", out var cvs) ? cvs : "");
            var colors = cv.Count >= 24
                ? Enumerable.Range(0, 8).Select(i => new[] { cv[i * 3], cv[i * 3 + 1], cv[i * 3 + 2] }).ToList()
                : new Lighting().Colors;
            var buttons = new Dictionary<int, Binding>();
            var kmd = new Dictionary<string, string>();
            var order = new List<string>();
            foreach (var (k, v) in km) { if (!kmd.ContainsKey(k)) order.Add(k); kmd[k] = v; }
            foreach (var k in order)
            {
                int wi = IniToWire(int.Parse(k));
                if (wi >= 0 && wi < 16 && !buttons.ContainsKey(wi)) buttons[wi] = Bindings.FromWire(IniEntryToWire(Nums(kmd[k])));
            }
            var dpis = Nums(m.TryGetValue("dpiValueArray", out var dv) ? dv : "");
            if (dpis.Count == 0) dpis = new Profile().DpiLevels;
            int rate = RateIdx.TryGetValue(int.Parse(m.TryGetValue("reportRate", out var rr) ? rr : "3"), out var hz) ? hz : 1000;
            string countS = m.TryGetValue("currentDpiCount", out var cc) ? cc : m.TryGetValue("dpiCount", out var dc) ? dc : dpis.Count.ToString();
            profiles.Add(new Profile
            {
                Id = $"vendor-{slot}", Name = name, PollingHz = rate, DpiLevels = dpis.Take(8).ToList(), DpiActive = int.Parse(countS),
                Lighting = new Lighting
                {
                    Effect = lv[0], Speed = lv[1], Brightness = Math.Max(1, lv[2]), Colors = colors,
                    SameColor = colors.Select(c => string.Join(",", c)).Distinct().Count() == 1,
                },
                Buttons = buttons,
            });
        }
        return profiles;
    }
}

public sealed class Store
{
    public static readonly int[] DefaultSnaps = { 200, 400, 800, 1000, 1200, 1600, 2000, 2400, 3200, 3600, 4000, 5000, 6400, 8000, 10000 };
    public readonly string Path;
    readonly Func<State> _fallback;

    public Store(string path, Func<State> fallback = null) { Path = path; _fallback = fallback ?? ProfileData.DefaultState; }

    public State Load()
    {
        if (!File.Exists(Path)) return _fallback();
        try { return ProfileData.StateFrom(Json.Obj(Json.Parse(File.ReadAllText(Path, Encoding.UTF8)))); }
        catch (Exception e) when (e is FormatException or KeyNotFoundException or InvalidCastException or ArgumentException or OverflowException or InvalidOperationException)
        {
            File.Copy(Path, Path + ".corrupt", true);
            File.Delete(Path);
            var st = _fallback();
            st.Version = 1;
            return st;
        }
    }

    public void Save(State st)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path));
        var tmp = Path + ".tmp";
        File.WriteAllText(tmp, Json.Write(ProfileData.StateJson(st)), new UTF8Encoding(false));
        if (File.Exists(Path)) File.Copy(Path, Path + ".bak", true);
        Files.Replace(tmp, Path);
    }
}

public static class Files
{
    /// <summary>Atomically put src in place of dest.</summary>
    public static void Replace(string src, string dest)
    {
        if (File.Exists(dest)) File.Replace(src, dest, null);
        else File.Move(src, dest);
    }

    public static void WriteAtomic(string path, string text)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text, new UTF8Encoding(false));
        Replace(tmp, path);
    }
}
