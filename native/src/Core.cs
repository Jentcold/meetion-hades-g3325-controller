// Core: what the UI calls to change profiles and the mouse. Port of bridge.py (the pywebview Api),
// as plain C# methods instead of JSON dicts.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Hades;

public readonly record struct Result(bool Ok, string Error = null, object Value = null)
{
    public static Result Good(object v = null) => new(true, null, v);
    public static Result Bad(string e) => new(false, e);
}

public sealed class Core
{
    /// <summary>Asking the mouse which DPI level it is on (read 8B): confirmed on the real mouse 2026-12-18.</summary>
    public const bool CurrentDpiReadVerified = true;
    /// <summary>Queue keys a full profile upload makes stale.</summary>
    public static readonly string[] PartialKeys = { "rate", "dpi", "dpi-current", "lighting", "matrix" };

    readonly Store _store;
    readonly MouseDevice _dev;
    readonly MacroStore _mstore;
    public readonly IReadOnlyList<Effect> Effects;
    public readonly LightTiming Timing;
    readonly double _debounceS;
    readonly object _lock = new();
    readonly Dictionary<string, Timer> _timers = new();
    public State St;
    public bool Paused;

    /// <summary>Raised after anything saved changes (the UI refreshes).</summary>
    public event Action Changed;
    public Action<string> OnManualSelect = _ => { };
    public Action<bool> OnPause = _ => { };

    public Core(Store store, MouseDevice dev, MacroStore mstore, LightTiming timing, IReadOnlyList<Effect> effects = null, double debounceS = 0.15)
    {
        _store = store; _dev = dev; _mstore = mstore; Timing = timing; Effects = effects ?? Hades.Effects.Default; _debounceS = debounceS;
        St = store.Load();
    }

    public Profile Active { get { lock (_lock) return St.Get(St.ActiveId) ?? St.Profiles[0]; } }
    public object Lock => _lock;

    void Save() { _store.Save(St); Changed?.Invoke(); }

    void Submit(string key, List<Packet> packets)
    {
        if (_debounceS <= 0) { _dev.Submit(key, packets); return; }
        if (_timers.TryGetValue(key, out var old)) old.Dispose();
        Timer t = null;
        t = new Timer(_ =>
        {
            lock (_lock) { if (_timers.TryGetValue(key, out var cur) && cur == t) _timers.Remove(key); }
            t.Dispose();
            try { _dev.Submit(key, packets); } catch (Exception) { }
        }, null, TimeSpan.FromSeconds(_debounceS), Timeout.InfiniteTimeSpan);
        _timers[key] = t;
    }

    /// <summary>Put the active profile on the mouse. A switch sends only the settings that differ from what the mouse
    /// already has; with everything (launch, plug-in, wake-up) all of it goes. Pending partial changes are dropped first.</summary>
    public void ApplyActive(bool everything = false)
    {
        lock (_lock)
        {
            if (everything) _dev.ForgetSent();
            foreach (var t in _timers.Values) t.Dispose();
            _timers.Clear();
            _dev.DropPending(PartialKeys);
            _dev.Submit("profile", ProfileData.ProfilePackets(Active, Effects));
        }
    }

    // -- profiles --------------------------------------------------------------------------------
    public Result SelectProfile(string pid, bool manual = true)
    {
        lock (_lock)
        {
            if (St.Get(pid) == null) return Result.Bad("unknown profile");
            St.ActiveId = pid;
            Save();
            ApplyActive();
        }
        if (manual) OnManualSelect(pid);
        return Result.Good();
    }

    public Result RenameProfile(string pid, string name)
    {
        lock (_lock)
        {
            var p = St.Get(pid);
            if (p == null) return Result.Bad("unknown profile");
            name = (name ?? "").Trim();
            if (name.Length > 40) name = name.Substring(0, 40);
            if (name != "") p.Name = name;
            Save();
            return Result.Good();
        }
    }

    public Result NewProfile(string name)
    {
        lock (_lock)
        {
            var p = Active.Clone();
            p.Id = ProfileData.NewId();
            p.Name = string.IsNullOrWhiteSpace(name) ? "New profile" : name.Trim().Substring(0, Math.Min(40, name.Trim().Length));
            p.Games = new List<string>();
            St.Profiles.Add(p);
            Save();
            return Result.Good(p.Id);
        }
    }

    public Result DeleteProfile(string pid)
    {
        lock (_lock)
        {
            if (pid == St.NormalId) return Result.Bad("The Normal use profile can't be deleted");
            var p = St.Get(pid);
            if (p == null) return Result.Bad("unknown profile");
            St.Profiles.Remove(p);
            if (St.ActiveId == pid) { St.ActiveId = St.NormalId; ApplyActive(); }
            Save();
            return Result.Good();
        }
    }

    public Result SetNormal(string pid)
    {
        lock (_lock)
        {
            if (St.Get(pid) == null) return Result.Bad("unknown profile");
            St.NormalId = pid;
            Save();
            return Result.Good();
        }
    }

    public Result SetGames(string pid, IEnumerable<string> exes)
    {
        lock (_lock)
        {
            var target = St.Get(pid);
            if (target == null) return Result.Bad("unknown profile");
            var set = exes.Select(e => e.Trim().ToLowerInvariant()).Where(e => e != "").Distinct().OrderBy(e => e, StringComparer.Ordinal).ToList();
            foreach (var p in St.Profiles) p.Games = p.Games.Where(g => !set.Contains(g)).ToList();
            target.Games = set;
            Save();
            return Result.Good();
        }
    }

    public (Dictionary<string, string> rules, string normal) GameRules()
    {
        lock (_lock)
        {
            var d = new Dictionary<string, string>();
            foreach (var p in St.Profiles) foreach (var g in p.Games) d[g] = p.Id;
            return (d, St.NormalId);
        }
    }

    // -- settings that go to the mouse -------------------------------------------------------------
    public Result SetDpi(IList<int> levels, int active)
    {
        lock (_lock)
        {
            try { Protocol.EncodeDpiTable(levels, active); } catch (ArgumentException e) { return Result.Bad(e.Message); }
            var p = Active;
            p.DpiLevels = levels.Concat(p.DpiLevels.Skip(levels.Count)).Take(8).ToList();
            p.DpiActive = active;
            p.DpiCurrent = Math.Max(1, Math.Min(p.DpiCurrent, p.DpiActive));
            Save();
            Submit("dpi", Protocol.DpiCmds(p.DpiLevels, p.DpiActive));
            return Result.Good();
        }
    }

    /// <summary>Switch the mouse to one of the profile's DPI levels (the Home slider).</summary>
    public Result SetCurrentDpi(int level)
    {
        lock (_lock)
        {
            var p = Active;
            if (level < 1 || level > p.DpiActive) return Result.Bad($"this profile has {p.DpiActive} DPI levels");
            p.DpiCurrent = level;
            Save();
            Submit("dpi-current", new List<Packet> { Protocol.CurrentDpiCmd(level) });
            return Result.Good();
        }
    }

    /// <summary>Follow the mouse's own DPI buttons: ask the mouse which level it is on (read only).
    /// Returns the level and whether it changed, or null when the mouse can't be asked.</summary>
    public (int level, bool changed)? ReadCurrentDpi()
    {
        if (!CurrentDpiReadVerified || _dev.DryRun) return null;
        try { _dev.WriteGuard(); } catch (Exception) { return null; }     // vendor app open / not confirmed yet: stay quiet
        int active;
        lock (_lock) active = Active.DpiActive;
        int? level;
        try { level = Protocol.ParseCurrentDpi(_dev.Read(0x8B), active); } catch (Exception) { return null; }
        if (level == null) return null;
        lock (_lock)
        {
            var p = Active;
            bool changed = p.DpiCurrent != level.Value;
            if (changed) { p.DpiCurrent = level.Value; Save(); }
            return (level.Value, changed);
        }
    }

    public Result SetPolling(int hz)
    {
        lock (_lock)
        {
            byte[] pkt;
            try { pkt = Protocol.ReportRateCmd(hz); } catch (ArgumentException e) { return Result.Bad(e.Message); }
            Active.PollingHz = hz;
            Save();
            Submit("rate", new List<Packet> { new(true, pkt) });
            return Result.Good();
        }
    }

    static void CheckLighting(Lighting lt, int nEffects)
    {
        if (lt.Effect < 0 || lt.Effect >= nEffects || lt.Colors.Count != 8) throw new ArgumentException("bad effect or colours");
    }

    public Result SetLighting(Lighting lt)
    {
        lock (_lock)
        {
            List<Packet> packets;
            try { CheckLighting(lt, Effects.Count); packets = ProfileData.LightingPackets(lt, Effects); }
            catch (ArgumentException e) { return Result.Bad(e.Message); }
            Active.Lighting = lt.Clone();
            Save();
            Submit("lighting", packets);
            return Result.Good();
        }
    }

    /// <summary>Show a lighting on the mouse without saving it (used while measuring an effect's speed).</summary>
    public Result PreviewLighting(Lighting lt)
    {
        lock (_lock)
        {
            try { CheckLighting(lt, Effects.Count); Submit("lighting", ProfileData.LightingPackets(lt, Effects)); }
            catch (ArgumentException e) { return Result.Bad(e.Message); }
            return Result.Good();
        }
    }

    /// <summary>Put the saved lighting back on the mouse.</summary>
    public void EndPreview() { lock (_lock) Submit("lighting", ProfileData.LightingPackets(Active.Lighting, Effects)); }

    public Result SetBinding(int index, Binding b)
    {
        lock (_lock)
        {
            if (!Bindings.Editable(index)) return Result.Bad("This button can't be changed");
            var p = Active;
            var buttons = new Dictionary<int, Binding>(p.Buttons) { [index] = b };
            List<Packet> packets;
            try { packets = Bindings.MatrixCmds(buttons); }
            catch (Exception e) when (e is ArgumentException or OverflowException) { return Result.Bad(e.Message); }
            p.Buttons = buttons;
            Save();
            Submit("matrix", packets);
            return Result.Good();
        }
    }

    public Result SetSnapValues(IEnumerable<int> values)
    {
        lock (_lock)
        {
            var vals = values.Distinct().OrderBy(v => v).ToList();
            try { foreach (var v in vals) Protocol.DpiByte(v); } catch (ArgumentException e) { return Result.Bad(e.Message); }
            St.SnapValues = vals;
            Save();
            return Result.Good();
        }
    }

    // -- macros ----------------------------------------------------------------------------------
    public List<Macro> Macros() => _mstore.Load();

    public Result SaveMacro(int? slot, string name, List<(int, int)> steps, int repeat)
    {
        lock (_lock)
        {
            var ms = _mstore.Load();
            var existing = slot.HasValue ? ms.FirstOrDefault(m => m.Slot == slot.Value) : null;
            if (existing == null)
            {
                slot = MacroStore.FreeSlot(ms);
                if (slot == null) return Result.Bad("All 12 macro slots are in use");
            }
            var mac = new Macro { Name = (name ?? "Macro").Substring(0, Math.Min(40, (name ?? "Macro").Length)), Slot = slot.Value, Steps = steps, Repeat = repeat };
            List<Packet> packets;
            try { packets = mac.UploadPackets(); }
            catch (MacroTooLong) { return Result.Bad("This macro is too long for the mouse (about 60 key presses max)"); }
            catch (ArgumentException e) { return Result.Bad(e.Message); }
            ms = ms.Where(x => x.Slot != mac.Slot).Append(mac).OrderBy(x => x.Slot).ToList();
            _mstore.Save(ms);
            _dev.Submit($"macro-{mac.Slot}", packets);
            return Result.Good(mac.Slot);
        }
    }

    /// <summary>Send every saved macro again (after the mouse comes back or the MeeTion app closes).</summary>
    public void UploadAllMacros()
    {
        lock (_lock)
            foreach (var m in _mstore.Load())
                try { _dev.Submit($"macro-{m.Slot}", m.UploadPackets()); } catch (Exception) { }
    }

    /// <summary>Delete a macro; any button (in any profile) that played it is switched off.</summary>
    public Result DeleteMacro(int slot)
    {
        lock (_lock)
        {
            _mstore.Save(_mstore.Load().Where(m => m.Slot != slot));
            int cleared = 0; bool activeChanged = false;
            var active = Active;
            foreach (var p in St.Profiles)
                foreach (var kv in p.Buttons.ToList())
                    if (kv.Value.Kind == "macro" && kv.Value.Value == slot)
                    {
                        p.Buttons = new Dictionary<int, Binding>(p.Buttons) { [kv.Key] = Binding.Disabled };
                        cleared++;
                        activeChanged |= p == active;
                    }
            if (cleared > 0) Save(); else Changed?.Invoke();
            if (activeChanged) Submit("matrix", Bindings.MatrixCmds(Active.Buttons));
            return Result.Good(cleared);
        }
    }

    public void SetPaused(bool paused) { Paused = paused; OnPause(paused); Changed?.Invoke(); }
}
