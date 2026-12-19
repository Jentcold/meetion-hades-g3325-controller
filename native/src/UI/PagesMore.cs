// Macros (list, recorder, editor) and Settings (profiles, linked games, DPI levels, background timing,
// tray shortcut, start with Windows, pause, hidden test-mode switch).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Hades.App;

namespace Hades.UI;

public static class Keyb
{
    [DllImport("user32.dll")] static extern short GetKeyState(int vk);
    static bool Down(int vk) => (GetKeyState(vk) & 0x8000) != 0;
    public static bool Win => Down(0x5B) || Down(0x5C);
    /// <summary>HID usage of the key in a key event (left/right modifiers told apart), or null.</summary>
    public static int? Usage(KeyEventArgs e)
    {
        bool right = e.KeyCode switch { Keys.ShiftKey => Down(0xA1), Keys.ControlKey => Down(0xA3), Keys.Menu => Down(0xA5), _ => false };
        return Words.HidUsage(e.KeyCode, right);
    }
    public static int ModBits(KeyEventArgs e) => (e.Control ? 1 : 0) | (e.Shift ? 2 : 0) | (e.Alt ? 4 : 0) | (Win ? 8 : 0);
}

public sealed class MacrosPage : Page
{
    public override string Title => "Macros";
    sealed class Edit { public int? Slot; public string Name = "New macro"; public List<(int t, int v)> Steps = new(); public int Repeat = 1; }
    Edit _cur;
    bool _recording, _timing = true;
    readonly Stopwatch _clock = Stopwatch.StartNew();
    double? _last;
    readonly HashSet<int> _held = new();
    ScrollView _stepsView;
    float _stepsScroll;
    bool _toBottom;

    public override void Leave() { _recording = false; }

    static Edit From(Macro m) => new() { Slot = m.Slot, Name = m.Name, Steps = m.Steps.Select(s => (s.type, s.value)).ToList(), Repeat = m.Repeat };

    public override float Build(Dashboard d, W root, RectangleF area)
    {
        if (d.OpenMacro is string s && s == "new") { _cur = new Edit(); _recording = false; }
        else if (d.OpenMacro is int slot) { var m = d.Macros.FirstOrDefault(x => x.Slot == slot); if (m != null) _cur = From(m); _recording = false; }
        d.OpenMacro = null;
        var c = new Col(area.X, area.Y, area.Width);
        Ui.Header(root, c, "Macros", "Macros live on the mouse, so they work in every game, even without this app running. Up to 12.");
        var all = d.Macros;

        var lc = new CardB(root, c.X, c.Y, c.W);
        lc.H2($"Your macros ({all.Count} of 12)");
        lc.C.Gap = Th.D(6);
        if (all.Count == 0) lc.Add(new Label("No macros yet.", Th.F(14), Th.Muted) { B = lc.Next(Th.D(22)) });
        foreach (var m in all)
        {
            var mm = m;
            var it = lc.Add(new Item(m.Name, $"{m.Steps.Count(x => x.type == 1 || x.type == 3)} presses", () => { _cur = From(mm); _recording = false; d.Rebuild(); }) { On = _cur?.Slot == m.Slot, B = lc.Next(Th.D(42)) });
            var trash = lc.Add(new IconBtn((g, r, col) => Glyph.Trash(g, new PointF(r.X + r.Width / 2, r.Y + r.Height / 2), Th.D(8), col), () => Delete(d, mm), "Delete")
            { Danger = true, Faint = true, B = new RectangleF(it.B.Right - Th.D(8) - Th.D(28), it.B.Y + (it.B.Height - Th.D(28)) / 2, Th.D(28), Th.D(28)) });
            it.Trail = trash;
        }
        lc.C.Skip(Th.D(6));
        var nb = new Btn("New macro", () => { _cur = new Edit(); _recording = false; d.Rebuild(); }, BtnKind.Primary) { Enabled = all.Count < 12 };
        var nr = lc.Next(nb.PrefH); nb.B = new RectangleF(nr.X, nr.Y, nb.PrefW, nb.PrefH); lc.Add(nb);
        c.Y = lc.End() + Th.D(14);

        if (_cur != null) c.Y = Editor(d, root, c) + Th.D(14);
        return c.Y - Th.D(14) - area.Y;
    }

    float Editor(Dashboard d, W root, Col c)
    {
        var m = _cur;
        var ec = new CardB(root, c.X, c.Y, c.W);
        ec.H2(m.Slot != null ? "Edit macro" : "New macro");
        var row = new Row(ec.Next(Th.D(32)));
        ec.Add(new Label("Name", Th.F(14)) { B = row.Left(Th.D(70)) });
        var name = ec.Add(new TextField(m.Name, v => m.Name = v, 40) { B = row.Rest() });
        name.Input = v => m.Name = v;

        row = new Row(ec.Next(Th.D(34)));
        var rec = ec.Add(new Btn(_recording ? "Stop" : "Record", null) { B = row.Left(Th.D(_recording ? 84 : 84)) });
        if (_recording) rec.Icon = (g, r, col) => Th.Dot(g, new PointF(r.X + r.Width / 2, r.Y + r.Height / 2), Th.D(5), Th.Accent);
        var pause = new Btn("+ pause", () => { m.Steps.Add((0, 50)); _toBottom = true; d.Rebuild(); }, small: true);
        ec.Add(pause); pause.B = row.Right(pause.PrefW, pause.PrefH);
        ec.Add(new Check("Record the pauses between presses", _timing, on => _timing = on) { B = row.Rest(Th.D(24)) });

        // the pad: click it, press Record, then type or click
        ec.C.Skip(Th.D(2));
        var padR = ec.Next(Th.D(64));
        Canvas pad = null;
        pad = ec.Add(new Canvas((g, r) =>
        {
            Th.Card(g, r, 12, false, false);
            if (pad.IsFocused) Th.Stroke(g, r, Th.D(12), Th.A(Th.Accent, 160), Th.D(1.5f));
            Th.Str(g, _recording ? "Recording — press keys or click here" : "Click here, then press Record", Th.F(14), Th.Muted, r, StringAlignment.Center);
        }, hit: true) { B = padR, CanFocus = true, Cursor = Cursors.Hand });
        pad.KeyDown = e =>
        {
            if (!_recording) return false;
            var u = Keyb.Usage(e);
            if (u != null && !_held.Contains(u.Value)) { _held.Add(u.Value); Add(d, 1, u.Value); }
            return true;
        };
        pad.KeyUp = e =>
        {
            if (!_recording) return false;
            var u = Keyb.Usage(e);
            if (u != null) { _held.Remove(u.Value); Add(d, 2, u.Value); }
            return true;
        };
        int? MB(MouseButtons b) => b switch { MouseButtons.Left => 240, MouseButtons.Middle => 242, MouseButtons.Right => 241, MouseButtons.XButton1 => 244, MouseButtons.XButton2 => 243, _ => null };
        pad.DownB = (p, b) => { if (_recording && MB(b) is int v) Add(d, 3, v); };
        pad.UpB = (p, b) => { if (_recording && MB(b) is int v) Add(d, 4, v); };
        rec.Click = () =>
        {
            _recording = !_recording;
            if (_recording) { _last = null; _held.Clear(); }
            d.Rebuild();
            if (_recording) { var np = Surface.Walk(d.S.Root).OfType<Canvas>().FirstOrDefault(x => x.CanFocus); if (np != null) { d.S.Focus(); d.S.SetFocus(np); } }
        };

        // the steps
        ec.C.Skip(Th.D(4));
        float stepH = Th.D(30), sg = Th.D(4);
        float listH = m.Steps.Count == 0 ? Th.D(22) : Math.Min(Th.D(300), m.Steps.Count * (stepH + sg) - sg);
        var listR = ec.Next(listH);
        _stepsView = ec.Add(new ScrollView { B = listR, ContentH = m.Steps.Count * (stepH + sg) - sg });
        if (m.Steps.Count == 0) _stepsView.Add(new Label("No steps yet.", Th.F(14), Th.Muted) { B = listR });
        for (int i = 0; i < m.Steps.Count; i++)
        {
            int ii = i;
            var (t, v) = m.Steps[i];
            var r = new RectangleF(listR.X, listR.Y + i * (stepH + sg), listR.Width - Th.D(8), stepH);
            _stepsView.Add(new Canvas((g, rr) => Th.Fill(g, rr, Th.D(6), Th.Panel2)) { B = r });
            var sr = new Row(RectangleF.Inflate(r, -Th.D(8), 0), 8);
            var del = _stepsView.Add(new IconBtn((g, rr, col) => Glyph.Trash(g, new PointF(rr.X + rr.Width / 2, rr.Y + rr.Height / 2), Th.D(7), col), () => { m.Steps.RemoveAt(ii); d.Rebuild(); }, "Remove step")
            { Danger = true, B = sr.Right(Th.D(24), Th.D(24)) });
            if (t == 0)
            {
                var num = _stepsView.Add(new TextField(v.ToString(), x => { if (int.TryParse(x, out var n)) m.Steps[ii] = (0, Math.Max(10, (int)Math.Round(n / 10.0) * 10)); d.Rebuild(); }) { Numeric = true, B = sr.Right(Th.D(80), Th.D(26)) });
            }
            _stepsView.Add(new Label(StepLabel(t, v), Th.F(13), t == 0 ? Th.Muted : Th.Text) { B = sr.Rest() });
        }
        _stepsView.Y = _toBottom ? _stepsView.Max : Math.Min(_stepsScroll, _stepsView.Max);
        _toBottom = false;
        d.S.OnScrolled -= KeepScroll; d.S.OnScrolled += KeepScroll;

        // footer
        ec.C.Skip(Th.D(2));
        row = new Row(ec.Next(Th.D(34)));
        ec.Add(new Label("Play", Th.F(14)) { B = row.Left(Th.Measure("Play", Th.F(14)).Width + 2) });
        var rep = ec.Add(new TextField(m.Repeat.ToString(), x => { if (int.TryParse(x, out var n)) m.Repeat = Math.Max(1, Math.Min(65535, n)); }) { Numeric = true, B = row.Left(Th.D(84), Th.D(32)) });
        rep.Input = x => { if (int.TryParse(x, out var n)) m.Repeat = Math.Max(1, Math.Min(65535, n)); };
        ec.Add(new Label("time(s) per press", Th.F(14)) { B = row.Left(Th.Measure("time(s) per press", Th.F(14)).Width + 4) });
        var save = new Btn("Save to mouse", () =>
        {
            var r = d.Core.SaveMacro(m.Slot, string.IsNullOrWhiteSpace(m.Name) ? "Macro" : m.Name, m.Steps.Select(x => (x.t, x.v)).ToList(), Math.Max(1, m.Repeat));
            if (!d.Ok(r)) return;
            m.Slot = (int)r.Value;
            d.Toast("Saved to the mouse");
            d.Macros = d.Core.Macros();
            d.Rebuild();
        }, BtnKind.Primary);
        ec.Add(save); save.B = row.Right(save.PrefW);
        if (m.Slot != null)
        {
            var del = new Btn("Delete macro", () => { var mm = d.Macros.FirstOrDefault(x => x.Slot == m.Slot); if (mm != null) Delete(d, mm); }, BtnKind.DangerGhost)
            { Icon = (g, r, col) => Glyph.Trash(g, new PointF(r.X + r.Width / 2, r.Y + r.Height / 2), Th.D(8), col) };
            ec.Add(del); del.B = row.Right(del.PrefW);
        }
        return ec.End();
    }

    void KeepScroll(ScrollView sv) { if (sv == _stepsView) _stepsScroll = sv.Y; }

    void Add(Dashboard d, int t, int v)
    {
        var now = _clock.Elapsed.TotalMilliseconds;
        if (_timing && _last != null) { int ms = (int)Math.Round((now - _last.Value) / 10) * 10; if (ms > 0) _cur.Steps.Add((0, ms)); }
        _last = now;
        _cur.Steps.Add((t, v));
        _toBottom = true;
        var focus = d.S.FocusedW;
        d.Rebuild();
        var np = Surface.Walk(d.S.Root).OfType<Canvas>().FirstOrDefault(x => x.CanFocus);
        if (np != null) d.S.SetFocus(np);
    }

    static string StepLabel(int t, int v)
    {
        if (t == 0) return $"wait {v} ms";
        var what = t <= 2 ? Words.KeyName(v) : Words.MouseActions.TryGetValue(v, out var n) ? n : $"mouse {v}";
        return $"{what} {(t % 2 == 1 ? "down" : "up")}";
    }

    void Delete(Dashboard d, Macro m)
    {
        int users;
        lock (d.Core.Lock) users = d.Core.St.Profiles.Sum(p => p.Buttons.Values.Count(b => b.Kind == "macro" && b.Value == m.Slot));
        var text = users > 0 ? $"{(users == 1 ? "One button plays" : users + " buttons play")} this macro. {(users == 1 ? "It" : "They")} will be switched off." : "No button uses it. This can't be undone.";
        ConfirmCard.Show(d, $"Delete \"{m.Name}\"?", text, "Delete", true, ok =>
        {
            if (!ok) return;
            var r = d.Core.DeleteMacro(m.Slot);
            if (!d.Ok(r)) return;
            int cleared = (int)r.Value;
            d.Toast(cleared > 0 ? $"Macro deleted; {cleared} button{(cleared > 1 ? "s" : "")} switched off" : "Macro deleted");
            if (_cur?.Slot == m.Slot) _cur = null;
            d.Macros = d.Core.Macros();
            d.Rebuild();
        });
    }
}

public sealed class SettingsPage : Page
{
    public override string Title => "Settings";
    bool _dev;

    static bool ValidDpi(int v) => (v >= 200 && v <= 5000 && v % 100 == 0) || (v > 5000 && v <= 10000 && v % 200 == 0);
    static int RoundDpi(int v) { v = Math.Min(10000, Math.Max(200, v)); return v <= 5000 ? (int)Math.Round(v / 100.0) * 100 : Math.Min(10000, (int)Math.Round(v / 200.0) * 200); }

    public override float Build(Dashboard d, W root, RectangleF area)
    {
        var core = d.Core;
        var app = d.App;
        State st; Profile p;
        lock (core.Lock) { st = new State { Profiles = core.St.Profiles.Select(x => x.Clone()).ToList(), NormalId = core.St.NormalId, ActiveId = core.St.ActiveId }; p = core.Active.Clone(); }
        var c = new Col(area.X, area.Y, area.Width);
        Ui.Header(root, c, "Settings", "Profiles, linked games, DPI levels and app options.");

        // profiles
        var pc = new CardB(root, c.X, c.Y, c.W);
        pc.H2("Profiles");
        pc.Hint("The default profile is used whenever no linked game is open.", 12);
        pc.C.Gap = Th.D(6);
        foreach (var q in st.Profiles)
        {
            var pid = q.Id;
            pc.Add(new Item(q.Name, q.Games.Count > 0 ? $"{q.Games.Count} game{(q.Games.Count > 1 ? "s" : "")}" : null, () => d.Ok(core.SelectProfile(pid)))
            { On = q.Id == st.ActiveId, Badge = q.Id == st.NormalId ? "Default" : null, B = pc.Next(Th.D(42)) });
        }
        pc.C.Skip(Th.D(6));
        var np = new Btn("New profile (copy of this one)", () =>
        {
            var r = core.NewProfile("New profile");
            if (d.Ok(r)) d.Ok(core.SelectProfile((string)r.Value));
        });
        var npr = pc.Next(np.PrefH); np.B = new RectangleF(npr.X, npr.Y, np.PrefW, np.PrefH); pc.Add(np);
        c.Y = pc.End() + Th.D(14);

        // this profile
        var ac = new CardB(root, c.X, c.Y, c.W);
        ac.H2($"Profile: {p.Name}");
        ac.Hint("When a linked game is in front, this profile switches on by itself.", 12);
        var row = new Row(ac.Next(Th.D(32)));
        ac.Add(new Label("Name", Th.F(14)) { B = row.Left(Th.D(90)) });
        ac.Add(new TextField(p.Name, v => d.Ok(core.RenameProfile(p.Id, v)), 40) { B = row.Rest() });
        // linked games
        float gy = ac.C.Y;
        ac.Add(new Label("Linked games", Th.F(14)) { B = new RectangleF(ac.C.X, gy, Th.D(90), Th.D(26)) });
        var gx = ac.C.X + Th.D(102);
        float gh;
        if (p.Games.Count == 0) { ac.Add(new Label("No games yet.", Th.F(14), Th.Muted) { B = new RectangleF(gx, gy, ac.W - Th.D(102), Th.D(26)) }); gh = Th.D(26); }
        else
        {
            var chips = new List<(W, float, float)>();
            foreach (var g in p.Games)
            {
                var gg = g;
                var ch = ac.Add(new Chip(Words.GameLabel(g), false, null) { Remove = () => d.Ok(core.SetGames(p.Id, p.Games.Where(x => x != gg).ToList())), Cursor = Cursors.Default });
                chips.Add((ch, ch.PrefW, ch.PrefH));
            }
            gh = Flow.Place(chips, new RectangleF(gx, gy, ac.W - Th.D(102), 0), Th.D(6));
        }
        ac.C.Y = gy + gh + ac.C.Gap;
        var add = new Btn("+ Add a game", () => GamePicker.Open(d, exe =>
        {
            exe = exe.Trim().ToLowerInvariant();
            if (exe == "") return;
            if (!exe.Contains("|") && !exe.EndsWith(".exe")) exe += ".exe";
            Profile cur; lock (core.Lock) cur = core.St.Get(p.Id)?.Clone();
            if (cur != null && !cur.Games.Contains(exe)) d.Ok(core.SetGames(p.Id, cur.Games.Append(exe).ToList()));
        }));
        var ar = ac.Next(add.PrefH); add.B = new RectangleF(gx, ar.Y, add.PrefW, add.PrefH); ac.Add(add);
        if (p.Id != st.NormalId)
        {
            ac.C.Skip(Th.D(6));
            row = new Row(ac.Next(Th.D(34)));
            var mk = new Btn("Make default", () => d.Ok(core.SetNormal(p.Id)));
            mk.B = row.Left(mk.PrefW); ac.Add(mk);
            var del = new Btn("Delete", () => ConfirmCard.Show(d, $"Delete \"{p.Name}\"?", "Its buttons, DPI and lighting settings are removed. This can't be undone.", "Delete", true, ok => { if (ok) d.Ok(core.DeleteProfile(p.Id)); }));
            del.B = row.Right(del.PrefW); ac.Add(del);
        }
        c.Y = ac.End() + Th.D(14);

        // DPI levels
        var dc = new CardB(root, c.X, c.Y, c.W);
        dc.Card.Tip = "dpi-levels";
        var levels = p.DpiLevels.ToList();
        int active = p.DpiActive;
        row = new Row(dc.Next(Th.D(32)));
        var count = new Select(Enumerable.Range(1, 8).Select(n => $"{n} level{(n > 1 ? "s" : "")}").ToList(), active - 1, i => d.Ok(core.SetDpi(levels, i + 1)));
        count.B = row.Right(count.PrefW); dc.Add(count);
        dc.Add(new H2("DPI levels") { B = row.Rest(Th.D(16)) });
        dc.C.Skip(Th.D(2));
        dc.Hint("The DPI slider on Home and the DPI buttons on the mouse step through these.", 12);
        float lw = (dc.W - Th.D(10) * 3) / 4;
        float ly = dc.C.Y;
        for (int i = 0; i < 8; i++)
        {
            int ii = i;
            float x = dc.C.X + (i % 4) * (lw + Th.D(10)), y = ly + (i / 4) * Th.D(62);
            bool off = i >= active;
            dc.Add(new Label($"Level {i + 1}", Th.F(12), Th.Muted) { B = new RectangleF(x, y, lw, Th.D(18)), Enabled = !off });
            var tf = dc.Add(new TextField(levels[i].ToString(), v =>
            {
                if (!int.TryParse(v, out var n)) n = levels[ii];
                if (!ValidDpi(n)) { d.Toast("Use steps of 100 up to 5000, and 200 above that", true); n = RoundDpi(n); }
                levels[ii] = n;
                d.Ok(core.SetDpi(levels, active));
            }) { Numeric = true, Enabled = !off, B = new RectangleF(x, y + Th.D(22), lw, Th.D(32)) });
            tf.StepBy = k => { int.TryParse(tf.Text, out var n); n = RoundDpi(n + k * (n < 5000 || (n == 5000 && k < 0) ? 100 : 200)); tf.Text = n.ToString(); tf.Box.SelectionStart = tf.Box.Text.Length; levels[ii] = n; d.Ok(core.SetDpi(levels, active)); };
        }
        dc.C.Y = ly + Th.D(62) * 2 - Th.D(8) + dc.C.Gap;
        c.Y = dc.End() + Th.D(14);

        // background
        var bc = new CardB(root, c.X, c.Y, c.W);
        bc.Card.Tip = "background";
        bc.H2("Background");
        bc.Add(new Check("Animate the background with the mouse lighting", app.Settings.AnimateBg, on => d.Ok(app.SetSetting("animate_bg", on))) { B = bc.Next(Th.D(24)) });
        bc.C.Skip(Th.D(2));
        bc.Hint("The app can't see your mouse's lights, so it uses these timings to keep the background in step. Measure an effect if it drifts.", 8);
        bc.C.Gap = Th.D(4);
        for (int i = 0; i < core.Effects.Count; i++)
        {
            var e = core.Effects[i];
            if (e.Name.Equals("static", StringComparison.OrdinalIgnoreCase) || e.Name.Equals("off", StringComparison.OrdinalIgnoreCase)) continue;
            int ii = i;
            var t = app.Timing.For(i);
            var it = bc.Add(new Item(e.Name, t == null ? "estimated" : $"{t.Value.seconds:0.00} s per colour{(t.Value.measured ? "" : " (built in)")}", null, tight: true) { B = bc.Next(Th.D(36)) });
            var mb = new Btn(t?.measured == true ? "Measure again" : "Measure", () => TimingCard.Open(d, ii), small: true);
            mb.B = new RectangleF(it.B.Right - Th.D(8) - mb.PrefW, it.B.Y + (it.B.Height - mb.PrefH) / 2, mb.PrefW, mb.PrefH);
            it.Trail = new IconBtn((g, r, col) => { }, null) { B = mb.B };
            bc.Add(mb);
        }
        c.Y = bc.End() + Th.D(14);

        // tray shortcut
        var hc = new CardB(root, c.X, c.Y, c.W);
        hc.H2("Tray panel shortcut");
        hc.Hint("Opens or closes the quick panel from anywhere. Click the box and press a new shortcut to change it.", 10);
        string Pretty(string combo) => string.Join(" + ", combo.Split('+').Select(x => x.Length > 1 ? char.ToUpperInvariant(x[0]) + x.Substring(1) : x.ToUpperInvariant()));
        Capture cap = null;
        cap = hc.Add(new Capture(Pretty(app.Settings.TrayHotkey), e =>
        {
            if (e.KeyCode == Keys.Escape) { d.S.SetFocus(null); return true; }
            if (e.KeyCode is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin) return true;   // wait for the main key
            string key = e.KeyCode >= Keys.A && e.KeyCode <= Keys.Z ? e.KeyCode.ToString() :
                         e.KeyCode >= Keys.D0 && e.KeyCode <= Keys.D9 ? ((int)(e.KeyCode - Keys.D0)).ToString() :
                         e.KeyCode >= Keys.F1 && e.KeyCode <= Keys.F12 ? e.KeyCode.ToString() : null;
            var mods = new[] { e.Control ? "ctrl" : null, e.Alt ? "alt" : null, e.Shift ? "shift" : null, Keyb.Win ? "win" : null }.Where(x => x != null).ToList();
            if (key == null) { d.Toast("Use a letter, number or F1–F12 with Ctrl, Alt, Shift or Win", true); return true; }
            if (mods.Count == 0) { d.Toast("Hold Ctrl, Alt, Shift or Win with the key", true); return true; }
            var r = app.SetHotkey(string.Join("+", mods.Append(key.ToLowerInvariant())));
            if (d.Ok(r)) { d.Toast("Shortcut changed to " + Pretty((string)r.Value)); d.S.SetFocus(null); }
            return true;
        }, "Press the new shortcut…") { FontPx = 15 });
        float cw = Math.Max(Th.D(240), Th.Measure("Press the new shortcut…", Th.F(15)).Width + Th.D(36));
        var crr = hc.Next(Th.D(46)); cap.B = new RectangleF(crr.X, crr.Y, cw, crr.Height);
        c.Y = hc.End() + Th.D(14);

        // start with Windows, pause
        var oc = new CardB(root, c.X, c.Y, c.W);
        bool mine = Autostart.PointsAt(app.ExePath);
        oc.Add(new Check("Start with Windows (in the tray, no window)", mine, on => d.Ok(app.SetSetting("autostart", on))) { B = oc.Next(Th.D(24)) });
        if (!mine && Autostart.Current() != null)
            oc.Hint("Windows starts the other Hades Control (the Python version) now. Ticking this switches it to this one.", 6);
        oc.Add(new Check("Pause automatic game profiles", core.Paused, on => core.SetPaused(on)) { B = oc.Next(Th.D(24)) });
        c.Y = oc.End() + Th.D(14);

        // hidden developer switch: Ctrl+Shift+D on this page shows it
        if (_dev || app.Settings.DryRun || app.Settings.DryRunThisRun)
        {
            var tc = new CardB(root, c.X, c.Y, c.W);
            tc.Add(new Check("Test mode: log commands instead of sending them to the mouse", app.Settings.EffectiveDryRun, on => d.Ok(app.SetSetting("dry_run", on))) { B = tc.Next(Th.D(24)), Enabled = !app.Settings.DryRunThisRun });
            c.Y = tc.End() + Th.D(14);
        }
        d.PageKey = e => { if (e.Control && e.Shift && e.KeyCode == Keys.D) { _dev = true; d.Rebuild(); return true; } return false; };
        return c.Y - Th.D(14) - area.Y;
    }

    public override void Leave() { }
}
