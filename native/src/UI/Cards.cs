// Cards that open over the page: confirm, the button card, the game picker, light-speed measuring,
// and the colour picker (a popover beside the swatch, with quick and recent colours).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace Hades.UI;

static class CardParts
{
    /// <summary>Title row with a close button; returns the y below it.</summary>
    public static float Title(CardW card, float x, float y, float w, string title, Action close)
    {
        card.Add(new Label(title, Th.F(20, true)) { B = new RectangleF(x, y, w - Th.D(40), Th.D(34)) });
        card.Add(new IconBtn((g, r, c) => Glyph.Cross(g, new PointF(r.X + r.Width / 2, r.Y + r.Height / 2), Th.D(5), c, 1.6f), close, "Close")
        { B = new RectangleF(x + w - Th.D(34), y, Th.D(34), Th.D(34)) });
        return y + Th.D(34);
    }
    public static float Hint(CardW card, float x, float y, float w, string text, Color? c = null)
    {
        var l = new Label(text, Th.F(14), c ?? Th.Muted, wrap: true);
        float h = l.HeightFor(w);
        l.B = new RectangleF(x, y, w, h);
        card.Add(l);
        return y + h;
    }
    public static float Tiles(CardW card, float x, float y, float w, IList<Tile> tiles)
    {
        int cols = Math.Max(1, (int)((w + Th.D(8)) / (Th.D(128) + Th.D(8))));
        float tw = (w - Th.D(8) * (cols - 1)) / cols;
        float rowY = y, rowH = 0;
        for (int i = 0; i < tiles.Count; i++)
        {
            if (i > 0 && i % cols == 0) { rowY += rowH + Th.D(8); rowH = 0; }
            var t = tiles[i];
            float h = tiles.Skip(i - i % cols).Take(cols).Max(x2 => x2.PrefH);
            t.B = new RectangleF(x + (i % cols) * (tw + Th.D(8)), rowY, tw, h);
            card.Add(t);
            rowH = Math.Max(rowH, h);
        }
        return tiles.Count == 0 ? y : rowY + rowH;
    }
    public static float Sub(CardW card, float x, float y, float w, string text)
    {
        card.Add(new Label(text, Th.F(12), Th.Muted) { B = new RectangleF(x, y, w, Th.D(18)) });
        return y + Th.D(22);
    }
}

public static class ConfirmCard
{
    public static void Show(Dashboard d, string title, string text, string yes, bool danger, Action<bool> done)
    {
        bool answered = false;
        void Finish(bool v) { if (answered) return; answered = true; d.CloseModal(); done(v); }
        d.ShowModal((card, x, y, w) =>
        {
            float pad = Th.D(22), cx = x + pad, cw = w - pad * 2, cy = y + Th.D(20);
            card.Add(new Label(title, Th.F(20, true), wrap: true) { B = new RectangleF(cx, cy, cw, Th.Measure(title, Th.F(20, true), cw, true).Height) });
            cy += Th.Measure(title, Th.F(20, true), cw, true).Height + Th.D(6);
            cy = CardParts.Hint(card, cx, cy, cw, text) + Th.D(18);
            var yesB = new Btn(yes, () => Finish(true), danger ? BtnKind.Danger : BtnKind.Primary);
            var no = new Btn("Cancel", () => Finish(false));
            var row = new Row(new RectangleF(cx, cy, cw, Th.D(34)), 12);
            yesB.B = row.Right(yesB.PrefW); no.B = row.Right(no.PrefW);
            card.Add(yesB); card.Add(no);
            d.S.SetFocus(yesB);
            return cy + Th.D(34) + Th.D(20) - y;
        }, width: 420, top: false, onClose: () => { if (!answered) { answered = true; done(false); } });
        d.ModalKey = e => { if (e.KeyCode == Keys.Enter) { Finish(true); return true; } return false; };
    }
}

public static class ButtonCard
{
    static readonly (string key, string name)[] Tabs = { ("mouse", "Mouse"), ("fire", "Fire"), ("key", "Keyboard"), ("media", "Media"), ("windows", "Windows"), ("dpi", "DPI"), ("macro", "Macro"), ("disabled", "Off") };

    static string TabOf(Binding b)
    {
        if (b.Kind is "combo" or "key") return Words.Shortcuts.Any(s => s.mods == b.Mods && s.key == b.Value) ? "windows" : "key";
        if (b.Kind == "media") return Words.WinMedia.Contains(b.Value) ? "windows" : "media";
        return Tabs.Any(t => t.key == b.Kind) ? b.Kind : "mouse";
    }

    public static void Open(Dashboard d, int index)
    {
        var nm = Bindings.Buttons[index];
        var title = Words.ButtonLabels.TryGetValue(nm, out var l) ? l : nm;
        Binding Cur() { lock (d.Core.Lock) return d.Core.Active.Buttons.TryGetValue(index, out var b) ? b : Binding.Disabled; }
        string tab = TabOf(Cur());
        Func<CardW, float, float, float, float> build = null;
        void Save(Binding nb) { if (d.Ok(d.Core.SetBinding(index, nb))) { d.Macros = d.Core.Macros(); } d.RefreshModal(build); }
        void Close() => d.CloseModal();
        foreach (var w in Surface.Walk(d.S.Root).OfType<MouseStage>()) w.Selected = index;

        build = (card, x, y, w) =>
        {
            var b = Cur();
            var macros = d.Macros;
            float pad = Th.D(22), cx = x + pad, cw = w - pad * 2, cy = y + Th.D(20);
            cy = CardParts.Title(card, cx, cy, cw, title, Close);
            card.Add(new Label("Now: " + Words.Describe(b, macros), Th.F(12), Th.Muted) { B = new RectangleF(cx, cy + Th.D(2), cw, Th.D(18)) });
            cy += Th.D(34);
            card.Add(new Seg(Tabs.Select(t => t.name).ToList(), Array.FindIndex(Tabs, t => t.key == tab), i => { tab = Tabs[i].key; d.RefreshModal(build); }) { B = new RectangleF(cx, cy, cw, Th.D(34)) });
            cy += Th.D(34) + Th.D(16);
            float bodyTop = cy;
            Tile T(string n, bool on, Action pick, string sub = null) => new(n, on, pick, sub);
            if (!Tabs.Any(t => t.key == b.Kind) && b.Kind != "combo")
                cy = CardParts.Hint(card, cx, cy, cw, "This button has a setting from the MeeTion app that this app keeps as it is. Pick anything below to replace it.") + Th.D(12);
            switch (tab)
            {
                case "mouse":
                    cy = CardParts.Tiles(card, cx, cy, cw, Words.MouseActions.Select(kv => T(kv.Value, b.Kind == "mouse" && b.Value == kv.Key, () => Save(new Binding("mouse", kv.Key)))).ToList());
                    break;
                case "media":
                    cy = CardParts.Tiles(card, cx, cy, cw, Words.MediaOrder.Select(v => T(Words.Media[v], b.Kind == "media" && b.Value == v, () => Save(new Binding("media", v)))).ToList());
                    break;
                case "windows":
                    cy = CardParts.Tiles(card, cx, cy, cw, Words.WinMedia.Select(v => T(Words.Media[v], b.Kind == "media" && b.Value == v, () => Save(new Binding("media", v))))
                        .Concat(Words.Shortcuts.Select(s => T(s.name, (b.Kind is "key" or "combo") && b.Mods == s.mods && b.Value == s.key, () => Save(new Binding("key", s.key, s.mods)),
                            string.Join(" + ", Words.Mods.Where(m => (s.mods & m.bit) != 0).Select(m => m.name).Append(Words.KeyName(s.key)))))).ToList());
                    break;
                case "dpi":
                    cy = CardParts.Tiles(card, cx, cy, cw, Words.DpiActions.Select(kv => T(kv.Value, b.Kind == "dpi" && b.Value == kv.Key, () => Save(new Binding("dpi", kv.Key)))).ToList());
                    break;
                case "disabled":
                    cy = CardParts.Tiles(card, cx, cy, cw, new List<Tile> { T("Do nothing", b.Kind == "disabled", () => Save(Binding.Disabled), "The button is switched off") });
                    break;
                case "fire":
                {
                    // the old app's Fire function: press something several times quickly (a burst) per click
                    bool isFire = b.Kind == "fire";
                    var f = isFire ? b : new Binding("fire", 240, 10, 3);
                    void Fire(long? value = null, int? mods = null, int? mode = null) => Save(new Binding("fire", value ?? f.Value, mods ?? f.Mods, mode ?? f.Mode));
                    cy = CardParts.Hint(card, cx, cy, cw, "Each press fires a quick burst — handy in shooters.") + Th.D(12);
                    cy = CardParts.Sub(card, cx, cy, cw, "What it presses");
                    var keyTile = T(isFire && !Words.MouseActions.ContainsKey(f.Value) ? Words.KeyName(f.Value) : "A key…", isFire && !Words.MouseActions.ContainsKey(f.Value), null, "Click, then press it");
                    keyTile.Click = () => d.S.SetFocus(keyTile);
                    keyTile.OnKeyCapture = e =>
                    {
                        var u = Keyb.Usage(e);
                        if (u != null && !Words.IsModifierUsage(u.Value)) Fire(value: u.Value);
                        return true;
                    };
                    cy = CardParts.Tiles(card, cx, cy, cw, new long[] { 240, 241, 242 }.Select(v => T(Words.MouseActions[v], isFire && f.Value == v, () => Fire(value: v))).Append(keyTile).ToList());
                    cy += Th.D(14);
                    cy = CardParts.Sub(card, cx, cy, cw, "Shots per press");
                    var shots = new[] { 2, 3, 4, 5, 10 };
                    var other = T("Other", isFire && f.Mode != 0 && !shots.Contains(f.Mode), null);
                    var tiles = shots.Select(n => T($"{n} shots", isFire && f.Mode == n, () => Fire(mode: n))).Append(T("Nonstop", isFire && f.Mode == 0, () => Fire(mode: 0), "While held")).Append(other).ToList();
                    cy = CardParts.Tiles(card, cx, cy, cw, tiles);
                    var num = card.Add(new TextField((f.Mode == 0 ? 3 : f.Mode).ToString(), v => { if (int.TryParse(v, out var n)) Fire(mode: Math.Max(1, Math.Min(255, n))); }) { Numeric = true });
                    num.B = new RectangleF(other.B.X + Th.D(64), other.B.Y + (other.B.Height - Th.D(28)) / 2, Math.Min(Th.D(72), other.B.Width - Th.D(72)), Th.D(28));
                    other.Click = () => num.FocusBox();
                    cy += Th.D(14);
                    cy = CardParts.Sub(card, cx, cy, cw, "Time between shots");
                    var row = new Row(new RectangleF(cx, cy, cw, Th.D(24)));
                    var val = card.Add(new Label($"{Math.Min(100, f.Mods == 0 ? 10 : f.Mods)} ms", Th.F(14)) { Align = StringAlignment.Far, B = row.Right(Th.D(84)) });
                    var rate = card.Add(new Slider(1, 100, 1, Math.Min(100, f.Mods == 0 ? 10 : f.Mods)) { B = row.Rest(Th.D(22)), Tip = "Time between shots" });
                    rate.Input = v => { val.Text = $"{v} ms"; val.Invalidate(); };
                    rate.Change = v => Fire(mods: (int)v);
                    cy += Th.D(24);
                    break;
                }
                case "key":
                {
                    bool isKey = b.Kind is "key" or "combo";
                    var cap = card.Add(new Capture(isKey && b.Value != 0 ? Words.Describe(b, macros) : "Click here, then press a key", e =>
                    {
                        var u = Keyb.Usage(e);
                        if (u == null || Words.IsModifierUsage(u.Value)) return true;      // wait for a non-modifier key
                        Save(new Binding("key", u.Value, Keyb.ModBits(e)));
                        return true;
                    }, isKey && b.Value != 0 ? null : "Press a key…") { B = new RectangleF(cx, cy, cw, Th.D(66)) });
                    cy += Th.D(66) + Th.D(10);
                    cy = CardParts.Hint(card, cx, cy, cw, "Hold Ctrl, Shift, Alt or Win together with the key to make a shortcut.");
                    break;
                }
                case "macro":
                    if (macros.Count == 0)
                    {
                        cy = CardParts.Hint(card, cx, cy, cw, "You have no macros yet.") + Th.D(12);
                        var mk = new Btn("Make a macro", () => { Close(); d.OpenMacro = "new"; d.Go("macros"); }, BtnKind.Primary);
                        mk.B = new RectangleF(cx, cy, mk.PrefW, mk.PrefH); card.Add(mk);
                        cy += mk.PrefH;
                    }
                    else
                    {
                        bool isMac = b.Kind == "macro";
                        cy = CardParts.Sub(card, cx, cy, cw, "Macro");
                        cy = CardParts.Tiles(card, cx, cy, cw, macros.Select(m => T(m.Name, isMac && b.Value == m.Slot, () => Save(new Binding("macro", m.Slot, 0, isMac ? b.Mode : 0)))).ToList());
                        cy += Th.D(14);
                        cy = CardParts.Sub(card, cx, cy, cw, "How it runs");
                        cy = CardParts.Tiles(card, cx, cy, cw, Words.MacroModes.Select(mm => T(mm.name, isMac && b.Mode == mm.mode, () => Save(new Binding("macro", isMac ? b.Value : macros[0].Slot, 0, mm.mode)))).ToList());
                    }
                    break;
            }
            cy = Math.Max(cy, bodyTop + Th.D(270)) + Th.D(18);
            var done = new Btn("Done", Close, BtnKind.Primary);
            done.B = new RectangleF(cx + cw - done.PrefW, cy, done.PrefW, done.PrefH);
            card.Add(done);
            return cy + done.PrefH + Th.D(20) - y;
        };
        d.ShowModal(build, 600, onClose: () => { foreach (var w in Surface.Walk(d.S.Root).OfType<MouseStage>()) { w.Selected = -1; w.Invalidate(); } d.Rebuild(); });
    }
}

public static class GamePicker
{
    public static void Open(Dashboard d, Action<string> onPick)
    {
        List<Services.OpenProgram> progs = null;
        string query = "";
        Services.OpenProgram asking = null;
        string words = "";
        Func<CardW, float, float, float, float> build = null;
        void Close() => d.CloseModal();
        void Pick(string exe) { Close(); onPick(exe); }
        TextField search = null;

        build = (card, x, y, w) =>
        {
            float pad = Th.D(22), cx = x + pad, cw = w - pad * 2, cy = y + Th.D(20);
            cy = CardParts.Title(card, cx, cy, cw, "Add a game", Close) + Th.D(4);
            cy = CardParts.Hint(card, cx, cy, cw, "Start the game first, then pick it here. When it's in front, this profile switches on by itself.") + Th.D(14);
            float listMax = d.ClientSize.Height * 0.46f;
            if (asking != null)
            {
                var p = asking;
                cy = CardParts.Hint(card, cx, cy, cw, $"Switch to this profile only when the {Words.BrowserName(p.Exe)} window's title contains these words. Keep a word or two that's always in the site's title, like its name.", Th.Text) + Th.D(10);
                var row = new Row(new RectangleF(cx, cy, cw, Th.D(36)));
                void AddWords() { var wds = words.Trim().ToLowerInvariant(); if (wds != "") Pick($"{p.Exe}|{wds}"); }
                var add = new Btn("Add", AddWords, BtnKind.Primary);
                add.B = row.Right(add.PrefW); card.Add(add);
                var tf = card.Add(new TextField(words, v => words = v) { B = row.Rest() });
                tf.Input = v => words = v;
                tf.Enter = AddWords;
                cy += Th.D(36) + Th.D(10);
                var back = new Btn("Back", () => { asking = null; d.RefreshModal(build); });
                back.B = new RectangleF(cx, cy, back.PrefW, back.PrefH); card.Add(back);
                cy += back.PrefH;
                d.BeginInvoke(new Action(() => tf.FocusBox()));
                return cy + Th.D(20) - y;
            }
            search = card.Add(new TextField(query, null) { Placeholder = "Search, or type a file name like valorant.exe", B = new RectangleF(cx, cy, cw, Th.D(36)) });
            search.Input = v => { query = v; d.RefreshModal(build); };
            cy += Th.D(36) + Th.D(14);
            var list = card.Add(new ScrollView { B = new RectangleF(cx, cy, cw, 10) });
            float ly = cy;
            var rows = new List<W>();
            void Section(string t) { if (rows.Count > 0) ly += Th.D(12); list.Add(new Label(t, Th.F(12), Th.Muted) { B = new RectangleF(cx, ly, cw, Th.D(18)) }); ly += Th.D(22); }
            void Row(string title, string detail, Action act) { var it = list.Add(new Item(title, detail, act) { B = new RectangleF(cx, ly, cw - Th.D(8), Th.D(40)) }); rows.Add(it); ly += Th.D(44); }
            var q = query.Trim().ToLowerInvariant();
            if (progs == null) { list.Add(new Label("Looking for open programs…", Th.F(12), Th.Muted) { B = new RectangleF(cx, ly, cw, Th.D(20)) }); ly += Th.D(24); }
            else
            {
                bool Hit(Services.OpenProgram p) => q == "" || p.Title.ToLowerInvariant().Contains(q) || p.Exe.Contains(q);
                var games = progs.Where(p => p.Kind == "game" && Hit(p)).ToList();
                var tabs = progs.Where(p => p.Kind == "browser" && Hit(p)).ToList();
                var apps = progs.Where(p => p.Kind == "app" && Hit(p)).ToList();
                if (games.Count > 0) { Section("Games"); foreach (var p in games) { var pp = p; Row(p.Title, p.Exe, () => Pick(pp.Exe)); } }
                if (tabs.Count > 0) { Section("Browser games and web apps"); foreach (var p in tabs) { var pp = p; Row(p.Title, "only this site", () => { asking = pp; words = Words.CleanTitle(pp.Title); d.RefreshModal(build); }); } }
                if (apps.Count > 0) { Section("Other open apps"); foreach (var p in apps) { var pp = p; Row(p.Title, p.Exe, () => Pick(pp.Exe)); } }
                if (games.Count + tabs.Count + apps.Count == 0) { list.Add(new Label(q != "" ? "Nothing open matches." : "No open programs found. Start the game, then try again.", Th.F(12), Th.Muted) { B = new RectangleF(cx, ly, cw, Th.D(20)) }); ly += Th.D(24); }
                if (q != "" && Regex.IsMatch(q, @"^[\w .()-]+$"))
                {
                    ly += Th.D(8);
                    Row($"Add \"{(q.EndsWith(".exe") ? q : q + ".exe")}\" by name", "for a game that isn't open", () => Pick(q));
                }
            }
            float contentH = ly - cy;
            list.B.Height = Math.Min(listMax, contentH);
            list.ContentH = contentH;
            cy += list.B.Height;
            return cy + Th.D(20) - y;
        };
        d.ShowModal(build, 600);
        d.ModalKey = e =>
        {
            if (e.KeyCode != Keys.Enter || asking != null) return false;
            var first = Surface.Walk(d.Modal.Card).OfType<Item>().FirstOrDefault();
            first?.Click?.Invoke();
            return first != null;
        };
        search?.FocusBox();
        ThreadPool.QueueUserWorkItem(_ =>
        {
            List<Services.OpenProgram> r;
            try { r = Services.WindowedPrograms(); } catch (Exception) { r = new(); }
            d.App.Post(() => { if (d.IsDisposed || d.Modal == null) return; progs = r; d.RefreshModal(build); search?.FocusBox(); });
        });
    }
}

public static class TimingCard
{
    public static void Open(Dashboard d, int effect)
    {
        var core = d.Core;
        Lighting saved; lock (core.Lock) saved = core.Active.Lighting.Clone();
        var lt = saved.Clone(); lt.Effect = effect; lt.Speed = saved.Effect == effect ? saved.Speed : 2;
        var e = core.Effects[effect];
        core.PreviewLighting(lt);
        var taps = new List<double>();
        var clock = Stopwatch.StartNew();
        Func<CardW, float, float, float, float> build = null;
        bool flash = false;
        List<double> Gaps() => taps.Skip(1).Select((t, i) => t - taps[i]).ToList();
        void Tap()
        {
            var now = clock.Elapsed.TotalSeconds;
            if (taps.Count > 0 && now - taps[taps.Count - 1] > 30) taps.Clear();     // a long pause starts over
            taps.Add(now);
            flash = true;
            d.RefreshModal(build);
            d.S.Anim.Run(180, _ => { }, () => { flash = false; d.Modal?.Card.InvalidateAll(); });
        }
        void Close() { core.EndPreview(); d.CloseModal(); }
        build = (card, x, y, w) =>
        {
            float pad = Th.D(22), cx = x + pad, cw = w - pad * 2, cy = y + Th.D(20);
            cy = CardParts.Title(card, cx, cy, cw, $"Measure {e.Name}", Close) + Th.D(4);
            cy = CardParts.Hint(card, cx, cy, cw, $"Your mouse is showing {e.Name} now{(e.UsesSpeed ? " at the middle speed" : "")}. Tap in time with it for 6 to 10 colour changes; a missed or extra tap is fine. {(e.UsesSpeed ? "One measurement covers every speed. " : "")}Closing this puts your saved lighting back.") + Th.D(14);
            var padW = card.Add(new Canvas((g, r) =>
            {
                var gl = d.Glow;
                Th.Fill(g, r, Th.D(12), Color.FromArgb(flash ? 71 : 26, gl));
                Th.Stroke(g, r, Th.D(12), Th.LineStrong, Th.D(1), dashed: true);
                Th.Str(g, "Tap here (or press Space) each time the mouse changes colour", Th.F(14), Th.Text, RectangleF.Inflate(r, -Th.D(20), 0), StringAlignment.Center);
            }, hit: true) { B = new RectangleF(cx, cy, cw, Th.D(112)), Cursor = Cursors.Hand });
            padW.Down = _ => Tap();
            cy += Th.D(112) + Th.D(10);
            var g2 = Gaps().OrderBy(v => v).ToList();
            var count = $"{taps.Count} tap{(taps.Count == 1 ? "" : "s")}" + (g2.Count > 0 ? $" · about {g2[g2.Count / 2]:0.00} s per colour" : "");
            card.Add(new Label(count, Th.F(14), Th.Muted) { Align = StringAlignment.Center, B = new RectangleF(cx, cy, cw, Th.D(22)) });
            cy += Th.D(22) + Th.D(14);
            var use = new Btn("Use this timing", () =>
            {
                var r = d.App.SaveTiming(lt.Effect, lt.Speed, Gaps());
                if (!d.Ok(r)) return;
                Close();
                d.Toast($"{e.Name}: {(double)r.Value:0.00} s per colour");
            }, BtnKind.Primary) { Enabled = g2.Count >= 4 };
            var again = new Btn("Start over", () => { taps.Clear(); d.RefreshModal(build); });
            var row = new Row(new RectangleF(cx, cy, cw, Th.D(34)), 12);
            use.B = row.Right(use.PrefW); again.B = row.Right(again.PrefW);
            card.Add(use); card.Add(again);
            return cy + Th.D(34) + Th.D(20) - y;
        };
        d.ShowModal(build, 600, onClose: () => core.EndPreview());
        d.ModalKey = k => { if (k.KeyCode == Keys.Space) { Tap(); return true; } return false; };
        d.S.Focus();
    }
}

/// <summary>The colour picker popover: colour square, hue bar, hex box, quick and recent colours.</summary>
public sealed class ColourPicker : W
{
    public static ColourPicker Current;
    static readonly string[] Quick = { "#ff0000", "#ff5a00", "#ffb000", "#ffff00", "#00ff40", "#00ffd0", "#0080ff", "#a000ff", "#ff00a0", "#ffffff" };
    readonly Dashboard _d; readonly W _anchor;
    double _h, _s, _v;
    readonly string _start;
    readonly Action<int[]> _input, _done; readonly Action _cancel;
    Bitmap _sq; double _sqHue = -1;
    RectangleF _sqR, _hueR, _prevR;
    TextField _hex;
    readonly List<(RectangleF r, string hex)> _chips = new();
    int _drag;   // 1 square, 2 hue
    float _fade;

    ColourPicker(Dashboard d, W anchor, int[] rgb, Action<int[]> input, Action<int[]> done, Action cancel)
    {
        _d = d; _anchor = anchor; _input = input; _done = done; _cancel = cancel;
        (_h, _s, _v) = ToHsv(rgb);
        _start = Hex(rgb);
    }

    public static void Open(Dashboard d, W anchor, int[] rgb, Action<int[]> input, Action<int[]> done, Action cancel)
    {
        Current?.Finish(true);
        var p = new ColourPicker(d, anchor, rgb, input, done, cancel);
        Current = p;
        p.Layout();
        d.S.Root.Add(p);
        d.S.OutsideClick += p.Outside;
        d.S.Rebuilt();
        p._hex.FocusBox();
        d.S.Anim.Run(120, t => { p._fade = Anim.EaseOut(t); p.Invalidate(); });
    }

    void Layout()
    {
        float w = Th.D(236), pad = Th.D(12);
        var recent = Recent();
        float h = pad + Th.D(140) + Th.D(8) + Th.D(28) + Th.D(8) + Th.D(32) + Th.D(8) + Th.D(16) + Th.D(22) + (recent.Count > 0 ? Th.D(8) + Th.D(16) + Th.D(22) : 0) + Th.D(8) + Th.D(30) + pad;
        var a = _anchor.Screen;
        float x = a.X, y = a.Bottom + Th.D(6), m = Th.D(8);
        var sz = _d.S.ClientSize;
        if (y + h > sz.Height - m) y = a.Top - h - Th.D(6);
        x = Math.Max(m, Math.Min(x, sz.Width - w - m)); y = Math.Max(m, Math.Min(y, sz.Height - h - m));
        B = new RectangleF(x, y, w, h);
        float cx = x + pad, cw = w - pad * 2, cy = y + pad;
        _sqR = new RectangleF(cx, cy, cw, Th.D(140)); cy += Th.D(148);
        _prevR = new RectangleF(cx, cy, Th.D(28), Th.D(28));
        _hueR = new RectangleF(cx + Th.D(38), cy + Th.D(8), cw - Th.D(38), Th.D(12)); cy += Th.D(36);
        _hex = Add(new TextField(Hex(Rgb()).ToUpperInvariant(), null, 7) { B = new RectangleF(cx, cy, cw, Th.D(32)) });
        _hex.Input = v => { var t = v.Trim().TrimStart('#'); if (Regex.IsMatch(t, "^[0-9a-fA-F]{6}$")) { (_h, _s, _v) = ToHsv(FromHex("#" + t)); Changed(false); } };
        _hex.Enter = () => Finish(true);
        cy += Th.D(40);
        _chips.Clear();
        void ChipRow(string title, IList<string> list)
        {
            Add(new Label(title, Th.F(11), Th.Muted) { B = new RectangleF(cx, cy, cw, Th.D(16)) }); cy += Th.D(16);
            float cs = (cw - Th.D(5) * 9) / 10;
            for (int i = 0; i < list.Count; i++) _chips.Add((new RectangleF(cx + i * (cs + Th.D(5)), cy, cs, cs), list[i]));
            cy += Th.D(22) + Th.D(8);
        }
        ChipRow("Quick colours", Quick);
        if (recent.Count > 0) ChipRow("Recently used", recent);
        var done = Add(new Btn("Done", () => Finish(true), BtnKind.Primary, small: false));
        done.B = new RectangleF(x + w - pad - Th.D(70), cy, Th.D(70), Th.D(30));
    }

    public override bool Interactive => true;
    public override bool HitSelf(PointF p) => B.Contains(p);
    void Outside(Point p) { if (!B.Contains(p) && !_anchor.VisibleScreen.Contains(p)) Finish(true); }

    public void Finish(bool keep)
    {
        if (Current != this) return;
        Current = null;
        _d.S.OutsideClick -= Outside;
        _d.S.Root.Kids.Remove(this);
        Detach();
        _d.S.Rebuilt();
        var cur = Rgb();
        if (!keep) { _input(FromHex(_start)); _cancel?.Invoke(); return; }
        if (Hex(cur) != _start) { Remember(Hex(cur)); _done(cur); }
        else _cancel?.Invoke();
    }

    int[] Rgb() => FromHsv(_h, _s, _v);
    void Changed(bool updateHex = true)
    {
        var c = Rgb();
        if (updateHex) _hex.Text = Hex(c).ToUpperInvariant();
        _input(c);
        Invalidate();
    }

    public override void OnDown(PointF p, MouseButtons b)
    {
        foreach (var (r, hex) in _chips) if (r.Contains(p)) { var c = FromHex(hex); var (h, s, v) = ToHsv(c); if (s == 0) h = _h; (_h, _s, _v) = (h, s, v); Changed(); return; }
        if (_sqR.Contains(p)) { _drag = 1; DragTo(p); }
        else if (RectangleF.Inflate(_hueR, 0, Th.D(6)).Contains(p)) { _drag = 2; DragTo(p); }
    }
    public override void OnDrag(PointF p) { if (_drag != 0) DragTo(p); }
    public override void OnUp(PointF p, MouseButtons b) => _drag = 0;
    void DragTo(PointF p)
    {
        if (_drag == 1) { _s = Clamp((p.X - _sqR.X) / _sqR.Width); _v = 1 - Clamp((p.Y - _sqR.Y) / _sqR.Height); }
        else _h = Clamp((p.X - _hueR.X) / _hueR.Width) * 359;
        Changed();
    }
    static double Clamp(double v) => Math.Max(0, Math.Min(1, v));

    public override void Paint(Graphics g)
    {
        var r = B; r.Offset(0, -Th.D(4) * (1 - _fade));
        Art.NineSlice(g, Art.CardShadow, Art.CardShadowPad, RectangleF.Inflate(B, Art.CardShadowPad * Th.S, Art.CardShadowPad * Th.S), Th.S);
        using (var br = new LinearGradientBrush(B, Color.FromArgb(247, 52, 26, 22), Color.FromArgb(250, 18, 17, 19), 70f))
        using (var path = Th.Round(B, Th.D(12))) g.FillPath(br, path);
        Th.Stroke(g, B, Th.D(12), Th.PanelLine);
        // colour square: white -> hue across, transparent -> black down
        if (_sq == null || _sqHue != _h)
        {
            _sq?.Dispose();
            _sq = new Bitmap(48, 32, PixelFormat.Format32bppArgb);
            for (int y = 0; y < 32; y++) for (int x = 0; x < 48; x++) { var c = FromHsv(_h, x / 47.0, 1 - y / 31.0); _sq.SetPixel(x, y, Color.FromArgb(c[0], c[1], c[2])); }
            _sqHue = _h;
        }
        using (var path = Th.Round(_sqR, Th.D(8)))
        {
            var st = g.Save();
            g.SetClip(path, CombineMode.Intersect);
            var im = g.InterpolationMode; g.InterpolationMode = InterpolationMode.Bilinear;
            g.DrawImage(_sq, new RectangleF(_sqR.X - 1, _sqR.Y - 1, _sqR.Width + 2, _sqR.Height + 2), new RectangleF(0.5f, 0.5f, 47, 31), GraphicsUnit.Pixel);
            g.InterpolationMode = im;
            g.Restore(st);
        }
        var cur = Rgb();
        var dot = new PointF(_sqR.X + (float)_s * _sqR.Width, _sqR.Y + (float)(1 - _v) * _sqR.Height);
        Th.Dot(g, dot, Th.D(8), Color.FromArgb(128, 0, 0, 0));
        Th.Dot(g, dot, Th.D(7), Color.White);
        Th.Dot(g, dot, Th.D(5), Color.FromArgb(cur[0], cur[1], cur[2]));
        // preview and hue bar
        Th.Dot(g, new PointF(_prevR.X + _prevR.Width / 2, _prevR.Y + _prevR.Height / 2), _prevR.Width / 2, Color.FromArgb(cur[0], cur[1], cur[2]));
        using (var path = Th.Round(_hueR, _hueR.Height / 2))
        using (var hb = new LinearGradientBrush(_hueR, Color.Red, Color.Red, 0f))
        {
            hb.InterpolationColors = new ColorBlend { Colors = new[] { Color.Red, Color.Yellow, Color.Lime, Color.Cyan, Color.Blue, Color.Magenta, Color.Red }, Positions = new[] { 0f, 1 / 6f, 2 / 6f, 3 / 6f, 4 / 6f, 5 / 6f, 1f } };
            g.FillPath(hb, path);
        }
        var hx = _hueR.X + (float)(_h / 359) * _hueR.Width;
        Th.Dot(g, new PointF(hx, _hueR.Y + _hueR.Height / 2), Th.D(8), Color.FromArgb(102, 0, 0, 0));
        Th.Dot(g, new PointF(hx, _hueR.Y + _hueR.Height / 2), Th.D(7), Color.White);
        foreach (var (cr, hex) in _chips)
        {
            var c = FromHex(hex);
            Th.Fill(g, cr, Th.D(5), Color.FromArgb(c[0], c[1], c[2]));
            Th.Stroke(g, cr, Th.D(5), Color.FromArgb(46, 255, 255, 255));
        }
    }

    // -- colour maths (same as ui/js/colorpick.js) ----------------------------------------------
    public static string Hex(int[] c) => $"#{c[0]:x2}{c[1]:x2}{c[2]:x2}";
    public static int[] FromHex(string s) => new[] { Convert.ToInt32(s.Substring(1, 2), 16), Convert.ToInt32(s.Substring(3, 2), 16), Convert.ToInt32(s.Substring(5, 2), 16) };
    public static int[] FromHsv(double h, double s, double v)
    {
        double F(double n) { var k = (n + h / 60) % 6; return v * 255 * (1 - s * Math.Max(0, Math.Min(Math.Min(k, 4 - k), 1))); }
        return new[] { (int)Math.Round(F(5)), (int)Math.Round(F(3)), (int)Math.Round(F(1)) };
    }
    public static (double h, double s, double v) ToHsv(int[] c)
    {
        double r = c[0] / 255.0, g = c[1] / 255.0, b = c[2] / 255.0;
        double mx = Math.Max(r, Math.Max(g, b)), d = mx - Math.Min(r, Math.Min(g, b)), h = 0;
        if (d > 0) h = mx == r ? ((g - b) / d) % 6 : mx == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return ((h * 60 + 360) % 360, mx > 0 ? d / mx : 0, mx);
    }

    // recent colours live next to the settings (the web version kept them inside its browser profile)
    static string RecentPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HadesControl", "recent_colours.json");
    public static string RecentFile;
    static List<string> Recent()
    {
        try { return Json.Arr(Json.Parse(File.ReadAllText(RecentFile ?? RecentPath))).OfType<string>().Where(x => Regex.IsMatch(x, "^#[0-9a-f]{6}$")).Take(10).ToList(); }
        catch (Exception) { return new(); }
    }
    static void Remember(string hex)
    {
        var list = new[] { hex }.Concat(Recent().Where(x => x != hex)).Take(10).ToList();
        try { Files.WriteAtomic(RecentFile ?? RecentPath, Json.Write(list)); } catch (Exception) { }
    }
}
