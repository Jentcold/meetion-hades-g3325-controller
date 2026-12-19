// Macros: model, global 12-slot store (same macros.json as the Python app), recorder, upload packets.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace Hades;

public sealed class Macro
{
    public string Name = "Macro";
    public int Slot;
    public List<(int type, int value)> Steps = new();   // 0 delay ms, 1/2 key down/up, 3/4 mouse down/up
    public int Repeat = 1;

    public List<Packet> UploadPackets() => Protocol.MacroCmds(Slot, Protocol.EncodeMacro(Steps, Repeat));
}

public sealed class MacroStore
{
    readonly string _path;
    public MacroStore(string path) { _path = path; }

    public List<Macro> Load()
    {
        try
        {
            return Json.Arr(Json.Parse(File.ReadAllText(_path, Encoding.UTF8))).Select(x =>
            {
                var m = Json.Obj(x);
                return new Macro
                {
                    Name = Json.Str(m["name"]), Slot = Json.Int(m["slot"]), Repeat = Json.Int(Json.Get(m, "repeat", 1)),
                    Steps = Json.Arr(m["steps"]).Select(s => { var a = Json.Arr(s); return (Json.Int(a[0]), Json.Int(a[1])); }).ToList(),
                };
            }).ToList();
        }
        catch (Exception e) when (e is IOException or FormatException or KeyNotFoundException or InvalidCastException or ArgumentException or UnauthorizedAccessException or InvalidOperationException)
        {
            return new List<Macro>();
        }
    }

    public void Save(IEnumerable<Macro> macros) => Files.WriteAtomic(_path, Json.Write(macros.Select(m => Json.O(
        "name", m.Name, "slot", m.Slot, "steps", m.Steps.Select(s => new[] { s.type, s.value }).ToList(), "repeat", m.Repeat)).ToList()));

    public static int? FreeSlot(IEnumerable<Macro> macros)
    {
        var used = new HashSet<int>(macros.Select(m => m.Slot));
        for (int s = 1; s <= 12; s++) if (!used.Contains(s)) return s;
        return null;
    }
}

/// <summary>Records key and mouse presses with real timing (delays rounded to 10 ms).</summary>
public sealed class Recorder
{
    readonly Func<double> _clock;
    public bool RecordTiming;
    readonly List<(int, int)> _steps = new();
    double? _last;

    public Recorder(Func<double> clock = null, bool recordTiming = true)
    {
        var sw = Stopwatch.StartNew();
        _clock = clock ?? (() => sw.Elapsed.TotalSeconds);
        RecordTiming = recordTiming;
    }

    void Add(int type, int value)
    {
        double now = _clock();
        if (RecordTiming && _last.HasValue)
        {
            int ms = (int)Math.Round((now - _last.Value) * 100, MidpointRounding.ToEven) * 10;
            if (ms > 0) _steps.Add((0, ms));
        }
        _last = now;
        _steps.Add((type, value));
    }

    public void Key(bool down, int usage) => Add(down ? 1 : 2, usage);
    public void Mouse(bool down, int code) => Add(down ? 3 : 4, code);

    public List<(int type, int value)> Stop()
    {
        var s = _steps.ToList();
        _steps.Clear();
        _last = null;
        return s;
    }
}
