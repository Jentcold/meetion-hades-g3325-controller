// Home (everything on one screen around the mouse photo), Buttons, Lighting, and the pieces they share:
// the mouse photo with clickable spots and the lighting controls (a draft until Save).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace Hades.UI;

public static class Ui
{
    public static float Header(W root, Col c, string title, string hint)
    {
        float y0 = c.Y;
        root.Add(new Label(title, Th.F(20, true)) { B = new RectangleF(c.X, c.Y, c.W, Th.D(28)) });
        c.Y += Th.D(32);
        var l = new Label(hint, Th.F(14), Th.Muted, wrap: true);
        float h = l.HeightFor(c.W);
        l.B = new RectangleF(c.X, c.Y, c.W, h);
        root.Add(l);
        c.Y += h + Th.D(16);
        return c.Y - y0;
    }

    /// <summary>Small dot hinting at an effect: your colours, a rainbow for built-in colours, dark for Off.</summary>
    public static void FxDot(Graphics g, RectangleF r, Effect e, Lighting lt)
    {
        if (e.Name.Equals("off", StringComparison.OrdinalIgnoreCase)) { Th.Dot(g, Mid(r), r.Width / 2, Th.Hex("#222222")); return; }
        Color[] cols;
        if (!e.UsesColors) cols = Enumerable.Range(0, 12).Select(i => Hue(i * 30)).ToArray();
        else if (lt.SameColor) cols = new[] { Th.Rgb(lt.Colors[0]) };
        else cols = Effects.ColorSlots.Select(i => Th.Rgb(lt.Colors[i])).ToArray();
        if (cols.Length == 1) { Th.Dot(g, Mid(r), r.Width / 2, cols[0]); return; }
        float sweep = 360f / cols.Length;
        for (int i = 0; i < cols.Length; i++) { using var b = new SolidBrush(cols[i]); g.FillPie(b, r.X, r.Y, r.Width, r.Height, -90 + i * sweep, sweep + 0.6f); }
    }
    static PointF Mid(RectangleF r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);
    public static Color Hue(double h)
    {
        double F(double n) { var k = (n + h / 60) % 6; return 255 * (1 - Math.Max(0, Math.Min(Math.Min(k, 4 - k), 1))); }
        return Color.FromArgb((int)F(5), (int)F(3), (int)F(1));
    }
}

/// <summary>The mouse photo with a spot on each button. Spot positions are percentages of the photo.</summary>
public sealed class MouseStage : W
{
    static readonly Dictionary<string, (float x, float y)> Spots = new()
    {
        ["left"] = (14.7f, 12.6f), ["wheel_click"] = (31.7f, 5.4f), ["dpi_up"] = (42.3f, 9.3f), ["dpi_down"] = (49.0f, 12.6f),
        ["right"] = (61.0f, 14.0f), ["side_forward"] = (12.0f, 27.2f), ["side_back"] = (23.3f, 34.7f), ["side_third"] = (8.4f, 38.3f),
    };
    readonly Dashboard _d;
    readonly Action<int> _pick;
    public int Selected = -1;
    Bitmap _glow; Color _glowCol; Size _glowSize;
    string _hot;

    public MouseStage(Dashboard d, Action<int> pick) { _d = d; _pick = pick; d.GlowChanged += GlowMoved; }
    public override void Detach() { _d.GlowChanged -= GlowMoved; _glow?.Dispose(); }
    void GlowMoved() => Invalidate();
    public override bool Interactive => true;

    RectangleF Stage
    {
        get
        {
            float s = Math.Min(Math.Min(B.Width * 0.58f, B.Height * 0.58f), Th.D(380));
            float h = s * 1004 / 1000f;
            return new RectangleF(B.X + (B.Width - s) / 2, B.Y + (B.Height - h) / 2, s, h);
        }
    }
    PointF SpotAt(string n) { var st = Stage; var (x, y) = Spots[n]; return new PointF(st.X + st.Width * x / 100, st.Y + st.Height * y / 100); }
    string SpotUnder(PointF p) => Spots.Keys.Where(n => Bindings.Buttons.ContainsValue(n)).FirstOrDefault(n => { var c = SpotAt(n); return Math.Abs(p.X - c.X) <= Th.D(17) && Math.Abs(p.Y - c.Y) <= Th.D(17); });
    public override bool HitSelf(PointF p) => SpotUnder(p) != null;
    int IndexOf(string n) => Bindings.Buttons.First(kv => kv.Value == n).Key;

    public override void OnEnter() { var p = Surface.ToLocal(this, Host.PointToClient(Control.MousePosition)); _hot = SpotUnder(p); Cursor = Cursors.Hand; Invalidate(); }
    public override void OnLeave() { _hot = null; Invalidate(); }
    public override void OnDrag(PointF p) { }
    public override void OnClick(PointF p) { var n = SpotUnder(p); if (n != null) _pick(IndexOf(n)); }

    public override void Paint(Graphics g)
    {
        var st = Stage;
        var photo = Art.Get("mouse.png");
        float k = st.Width / 600f, pad = 80 * k;
        var full = new RectangleF(st.X - pad, st.Y - pad, photo.Width * k, photo.Height * k);
        var size = Size.Round(full.Size);
        var at = new Point((int)Math.Round(full.X), (int)Math.Round(full.Y));
        var im = g.InterpolationMode;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.DrawImageUnscaled(Art.Scaled("mouse_shadow.png", size), at);
        // the glow is a blur: a quarter-size tinted copy stretched looks the same and costs almost nothing
        var small = new Size(Math.Max(8, size.Width / 4), Math.Max(8, size.Height / 4));
        if (_glow == null || _glowCol != _d.Glow || _glowSize != small)
        {
            _glow?.Dispose();
            _glow = Art.Tint(Art.Scaled("mouse_glow.png", small), _d.Glow);
            _glowCol = _d.Glow; _glowSize = small;
        }
        g.InterpolationMode = InterpolationMode.Bilinear;
        g.DrawImage(_glow, new Rectangle(at, size), 0, 0, small.Width, small.Height, GraphicsUnit.Pixel);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.DrawImageUnscaled(Art.Scaled("mouse.png", size), at);
        g.InterpolationMode = im;
        foreach (var n in Spots.Keys)
        {
            if (!Bindings.Buttons.ContainsValue(n)) continue;
            var c = SpotAt(n);
            int idx = IndexOf(n);
            bool on = idx == Selected, hot = n == _hot, fixd = idx == 0;
            Th.Dot(g, c, Th.D(on ? 14 : 13), Color.FromArgb(on ? 89 : 89, on ? 232 : 0, on ? 70 : 0, on ? 44 : 0));
            Th.Dot(g, c, Th.D(9), on || hot ? Th.Accent : fixd ? Color.FromArgb(102, 0, 0, 0) : Color.FromArgb(89, 232, 70, 44));
            using var ring = new Pen(on ? Color.White : fixd ? Color.FromArgb(115, 255, 255, 255) : Color.FromArgb(217, 255, 255, 255), Th.D(2));
            g.DrawEllipse(ring, c.X - Th.D(8), c.Y - Th.D(8), Th.D(16), Th.D(16));
        }
        foreach (var n in new[] { Selected >= 0 && Bindings.Buttons.TryGetValue(Selected, out var sn) ? sn : null, _hot }.Where(x => x != null && Spots.ContainsKey(x)).Distinct())
        {
            int idx = IndexOf(n);
            var label = Words.ButtonLabels.TryGetValue(n, out var l) ? l : n;
            var text = n == _hot ? $"{label}: {(idx == 0 ? "fixed" : Words.Describe(_d.Core.Active.Buttons.TryGetValue(idx, out var b) ? b : null, _d.Macros))}" : label;
            var c = SpotAt(n);
            var f = Th.F(12);
            float w = Th.Measure(text, f).Width + Th.D(20), h = Th.D(22);
            var r = new RectangleF(c.X - w / 2, c.Y - Th.D(9) - Th.D(8) - h, w, h);
            Th.Box(g, r, h / 2, Color.FromArgb(235, 12, 12, 14), Th.LineStrong);
            Th.Str(g, text, f, Th.Text, r, StringAlignment.Center);
        }
    }

    public override void OnDown(PointF p, MouseButtons b) { }
}

public sealed class HomePage : Page
{
    public override string Title => "";
    public override bool Scrolls => false;

    public override float Build(Dashboard d, W root, RectangleF area)
    {
        var core = d.Core;
        Profile p; lock (core.Lock) p = core.Active.Clone();
        float leftW = Th.D(290), rightW = Th.D(310), gap = Th.D(14);
        // the mouse in the middle
        root.Add(new MouseStage(d, i => PickButton(d, i)) { B = new RectangleF(area.X + Th.D(310), area.Y, area.Width - Th.D(310) - Th.D(330), area.Height) });

        // left: Buttons, Macros
        float macrosMax = area.Height * 0.38f;
        var macros = d.Macros;
        float macrosH = Th.D(16) * 2 + Th.D(26) + (macros.Count == 0 ? Th.D(20) : macros.Count * Th.D(36) - Th.D(4)) + Th.D(8) + Th.D(26);
        macrosH = Math.Min(macrosH, macrosMax);
        float buttonsH = Math.Min(area.Height - macrosH - gap, Th.D(16) * 2 + Th.D(26) + Bindings.Buttons.Count * Th.D(36) - Th.D(4));
        var bbox = Box(d, root, new RectangleF(area.X, area.Y, leftW, buttonsH), "Buttons", "buttons", out var bc);
        foreach (var kv in Bindings.Buttons)
        {
            int idx = kv.Key;
            var label = Words.ButtonLabels.TryGetValue(kv.Value, out var l) ? l : kv.Value;
            var detail = idx == 0 ? "fixed" : Words.Describe(p.Buttons.TryGetValue(idx, out var b) ? b : null, macros);
            bc.Add(new Item(label, detail, () => PickButton(d, idx), tight: true) { B = bc.Next2(Th.D(32)) });
        }
        bc.Finish();
        var mbox = Box(d, root, new RectangleF(area.X, bbox.Box.B.Bottom + gap, leftW, macrosH), "Macros", "macros", out var mc);
        if (macros.Count == 0) mc.Add(new Label("No macros yet.", Th.F(12), Th.Muted) { B = mc.Next2(Th.D(20)) });
        foreach (var m in macros)
        {
            var slot = m.Slot;
            mc.Add(new Item(m.Name, $"slot {m.Slot}", () => { d.OpenMacro = slot; d.Go("macros"); }, tight: true) { B = mc.Next2(Th.D(32)) });
        }
        var nb = new Btn("New macro", () => { d.OpenMacro = "new"; d.Go("macros"); }, small: true);
        mc.Skip(Th.D(4));
        var nr = mc.Next2(nb.PrefH); nb.B = new RectangleF(nr.X, nr.Y, nb.PrefW, nb.PrefH);
        mc.Add(nb);
        mc.Finish();

        // right: DPI & polling, Lighting (at the bottom)
        float rx = area.Right - rightW;
        var dbox = new BoxB(d, root, new RectangleF(rx, area.Y, rightW, 0), "DPI & polling", "settings#dpi-levels");
        dbox.Sub("DPI");
        var dpi = new DpiControl(core);
        d.DpiFollowed += dpi.Follow;
        dbox.Skip(dpi.Place(dbox.Box, dbox.Rect(0)) + Th.D(4));
        dbox.Sub("Polling rate");
        var poll = new PollingControl(core);
        dbox.Skip(poll.Place(dbox.Box, dbox.Rect(0)));
        dbox.Fit();

        var lc = new LightingControls(d, compact: true);
        var lbox = new BoxB(d, root, new RectangleF(rx, 0, rightW, 0), "Lighting", "lighting");
        lc.Build(lbox);
        lbox.Fit();
        lbox.MoveBottomTo(area.Bottom - Th.D(10));
        return area.Height;
    }

    static ScrollBox Box(Dashboard d, W root, RectangleF r, string title, string page, out ScrollBox sb)
    {
        sb = new ScrollBox(d, root, r, title, page);
        return sb;
    }

    public static void PickButton(Dashboard d, int idx)
    {
        if (idx == 0) { d.Toast("Left click can't be changed, so the mouse always works."); return; }
        ButtonCard.Open(d, idx);
    }
}

/// <summary>A Home box whose list scrolls when there isn't room (Buttons, Macros).</summary>
public sealed class ScrollBox
{
    public readonly CardW Box; readonly ScrollView _sv; readonly Col _c; readonly RectangleF _r;
    public ScrollBox(Dashboard d, W root, RectangleF r, string title, string page)
    {
        _r = r;
        Box = root.Add(new CardW { B = r });
        var t = Box.Add(new H2(title) { B = new RectangleF(r.X + Th.D(18), r.Y + Th.D(16), r.Width - Th.D(36), Th.D(16)), Cursor = Cursors.Hand, Tip = "Double-click to open the full page" });
        t.Interactive2 = true;
        t.DoubleClick = () => GoTo(d, page);
        _sv = Box.Add(new ScrollView { B = new RectangleF(r.X + Th.D(12), r.Y + Th.D(42), r.Width - Th.D(24), r.Height - Th.D(42) - Th.D(12)) });
        _c = new Col(r.X + Th.D(18), r.Y + Th.D(42), r.Width - Th.D(36), 4);
    }
    public static void GoTo(Dashboard d, string page) { var parts = page.Split('#'); d.Go(parts[0], parts.Length > 1 ? parts[1] : null); }
    public T Add<T>(T w) where T : W => _sv.Add(w);
    public RectangleF Next2(float h) => _c.Next(h);
    public void Skip(float h) => _c.Skip(h);
    public void Finish() { _sv.ContentH = _c.Y - _c.Gap - _sv.B.Top + Th.D(4); }
}

/// <summary>A Home box that grows to fit (DPI & polling, Lighting).</summary>
public sealed class BoxB
{
    public readonly CardW Box; readonly Col _c; float _top;
    public BoxB(Dashboard d, W root, RectangleF r, string title, string page)
    {
        Box = root.Add(new CardW { B = r });
        _top = r.Y;
        var t = Box.Add(new H2(title) { B = new RectangleF(r.X + Th.D(18), r.Y + Th.D(16), r.Width - Th.D(36), Th.D(16)), Cursor = Cursors.Hand, Tip = "Double-click to open the full page" });
        t.Interactive2 = true;
        t.DoubleClick = () => ScrollBox.GoTo(d, page);
        _c = new Col(r.X + Th.D(18), r.Y + Th.D(42), r.Width - Th.D(36), 8);
    }
    public float W => _c.W;
    public float X => _c.X;
    public float Y { get => _c.Y; set => _c.Y = value; }
    public void Sub(string t) { Box.Add(new Label(t, Th.F(12), Th.Muted) { B = new RectangleF(_c.X, _c.Y, _c.W, Th.D(18)) }); _c.Y += Th.D(20); }
    public RectangleF Rect(float h) => new(_c.X, _c.Y, _c.W, h);
    public RectangleF Next(float h) => _c.Next(h);
    public void Skip(float h) => _c.Y += h + Th.D(8);
    public T Add<T>(T w) where T : W => Box.Add(w);
    public void Fit() => Box.B.Height = _c.Y - Th.D(8) - _top + Th.D(16);
    public void MoveBottomTo(float bottom)
    {
        float dy = bottom - Box.B.Height - Box.B.Y;
        foreach (var w in Surface.Walk(Box)) w.B.Offset(0, dy);
    }
}

public sealed class ButtonsPage : Page
{
    public override string Title => "Buttons";
    public override float Build(Dashboard d, W root, RectangleF area)
    {
        var c = new Col(area.X, area.Y, area.Width);
        Ui.Header(root, c, "Buttons", "Click a button on the mouse, or in the list, to change what it does. Left click and scrolling stay fixed so the mouse always works.");
        float listW = Th.D(300), gap = Th.D(16);
        root.Add(new MouseStage(d, i => HomePage.PickButton(d, i)) { B = new RectangleF(area.X, c.Y, area.Width - listW - gap, Th.D(500)) });
        var card = new CardB(root, area.Right - listW, c.Y, listW);
        Profile p; lock (d.Core.Lock) p = d.Core.Active.Clone();
        card.C.Gap = Th.D(6);
        foreach (var kv in Bindings.Buttons)
        {
            int idx = kv.Key;
            var label = Words.ButtonLabels.TryGetValue(kv.Value, out var l) ? l : kv.Value;
            card.Add(new Item(label, idx == 0 ? "fixed" : Words.Describe(p.Buttons.TryGetValue(idx, out var b) ? b : null, d.Macros), () => HomePage.PickButton(d, idx)) { B = card.Next(Th.D(40)) });
        }
        float bottom = Math.Max(card.End(), c.Y + Th.D(500));
        return bottom - area.Y;
    }
}

/// <summary>The lighting being edited; survives page rebuilds until saved or undone.</summary>
public sealed class LightDraft
{
    public Lighting Lt; public bool Dirty; public string ProfileId; public string Note = "";
    public static LightDraft For(Dashboard d)
    {
        var dr = d.Draft ??= new LightDraft();
        Profile p; lock (d.Core.Lock) p = d.Core.Active;
        if (dr.Lt == null || !dr.Dirty || dr.ProfileId != p.Id) { lock (d.Core.Lock) dr.Lt = p.Lighting.Clone(); dr.ProfileId = p.Id; dr.Dirty = false; }
        return dr;
    }
}

public sealed class LightingControls
{
    readonly Dashboard _d; readonly bool _compact; readonly LightDraft _dr;
    Lighting Lt => _dr.Lt;
    public LightingControls(Dashboard d, bool compact) { _d = d; _compact = compact; _dr = LightDraft.For(d); }
    Effect E => _d.Core.Effects[Math.Max(0, Math.Min(Lt.Effect, _d.Core.Effects.Count - 1))];

    void Touch() { _dr.Dirty = true; _dr.Note = "Not saved yet"; _d.Rebuild(); }

    void Save()
    {
        if (!_d.Ok(_d.Core.SetLighting(Lt.Clone()))) return;
        _dr.Dirty = false; _dr.Note = "Saved";
        _d.Rebuild();
    }

    void Undo() { _dr.Dirty = false; _dr.Note = ""; _d.Rebuild(); }

    // -- Home box (compact) -------------------------------------------------------------------
    public void Build(BoxB b)
    {
        var effects = _d.Core.Effects;
        float lw = Th.D(74);
        var row = new Row(b.Next(Th.D(32)));
        b.Add(new Label("Effect", Th.F(14)) { B = row.Left(lw) });
        b.Add(new Select(effects.Select(e => e.Name).ToList(), Lt.Effect, i => { Lt.Effect = i; Touch(); }) { B = row.Rest() });
        if (E.UsesSpeed) SliderRow(b.Next(Th.D(24)), lw, "Speed", 0, 4, Lt.Speed, v => Lt.Speed = (int)v, b.Box);
        if (E.UsesBrightness) SliderRow(b.Next(Th.D(24)), lw, "Brightness", 1, 4, Lt.Brightness, v => Lt.Brightness = (int)v, b.Box);
        if (E.UsesColors)
        {
            var r = b.Next(Th.D(26));
            Swatches(b.Box, r, Th.D(6), false);
            b.Add(new Check("Use one colour", Lt.SameColor, on => SameColour(on)) { B = b.Next(Th.D(24)) });
        }
        else b.Add(new Label("This effect uses the mouse's built-in colours.", Th.F(12), Th.Muted) { B = b.Next(Th.D(20)) });
        b.Skip(Th.D(4));
        Actions(b.Box, b.Next(Th.D(30)), small: true);
    }

    void SliderRow(RectangleF r, float lw, string label, int min, int max, int value, Action<double> set, W parent)
    {
        var row = new Row(r);
        parent.Add(new Label(label, Th.F(14)) { B = row.Left(lw) });
        var s = parent.Add(new Slider(min, max, 1, value) { B = row.Rest(Th.D(22)), Tip = label });
        s.Input = v => set(v);
        s.Change = _ => { _dr.Dirty = true; _dr.Note = "Not saved yet"; _d.Rebuild(); };
    }

    void SameColour(bool on)
    {
        Lt.SameColor = on;
        if (on) { var c0 = Lt.Colors[Effects.ColorSlots[0]]; Lt.Colors = Lt.Colors.Select(_ => (int[])c0.Clone()).ToList(); }
        Touch();
    }

    void Swatches(W parent, RectangleF r, float gap, bool captions)
    {
        var slots = Effects.ColorSlots;
        float w = (r.Width - gap * (slots.Length - 1)) / slots.Length;
        for (int n = 0; n < slots.Length; n++)
        {
            int slot = slots[n], nn = n;
            var col = Th.Rgb(Lt.Colors[slot]);
            var btn = parent.Add(new ColourBtn(col, null) { B = new RectangleF(r.X + n * (w + gap), r.Y, w, r.Height), Tip = Th.HexOf(Lt.Colors[slot]) });
            btn.Enabled = !(Lt.SameColor && n > 0);
            if (captions) btn.Caption = Lt.SameColor && n == 0 ? "All" : $"{n + 1}";
            btn.Click = () =>
            {
                // every pick goes into the draft at once, so Save works straight away (also while the picker is open)
                var before = Lt.Colors.Select(c => (int[])c.Clone()).ToList();
                bool wasDirty = _dr.Dirty; string wasNote = _dr.Note;
                ColourPicker.Open(_d, btn, Lt.Colors[slot],
                    input: c =>
                    {
                        if (Lt.SameColor) Lt.Colors = Lt.Colors.Select(_ => (int[])c.Clone()).ToList();
                        else Lt.Colors[slot] = (int[])c.Clone();
                        var colour = Color.FromArgb(c[0], c[1], c[2]);
                        foreach (var o in Lt.SameColor ? Surface.Walk(parent).OfType<ColourBtn>() : new[] { btn }) { o.Colour = colour; o.Tip = Th.HexOf(c); o.Invalidate(); }
                        DirtyInPlace();
                    },
                    done: _ => { },
                    cancel: () =>
                    {
                        Lt.Colors = before; _dr.Dirty = wasDirty; _dr.Note = wasNote;
                        _d.BeginInvoke(new Action(_d.Rebuild));
                    });
            };
        }
    }

    Btn _save, _undo; Label _note;

    /// <summary>Show "not saved yet" without rebuilding the page (a rebuild mid-pick would swallow the next click).</summary>
    void DirtyInPlace()
    {
        _dr.Dirty = true; _dr.Note = "Not saved yet";
        if (_save != null) { _save.Enabled = true; _save.Invalidate(); }
        if (_undo != null) { _undo.Enabled = true; _undo.Invalidate(); }
        if (_note != null) { _note.Text = "Not saved yet"; _note.Invalidate(); }
    }

    void Actions(W parent, RectangleF r, bool small)
    {
        var save = _save = new Btn("Save", Save, BtnKind.Primary, small) { Enabled = _dr.Dirty };
        var undo = _undo = new Btn("Undo changes", Undo, BtnKind.Normal, small) { Enabled = _dr.Dirty };
        if (small) { save.Small = false; undo.Small = false; }
        float h = Th.D(small ? 30 : 34);
        var row = new Row(r, 8);
        float sw = Th.Measure("Save", Th.F(small ? 13 : 14)).Width + Th.D(small ? 26 : 30), uw = Th.Measure("Undo changes", Th.F(small ? 13 : 14)).Width + Th.D(small ? 26 : 30);
        save.B = row.Right(sw, h); undo.B = row.Right(uw, h);
        parent.Add(save); parent.Add(undo);
        var note = _dr.Dirty ? "Not saved yet" : (_compact ? (_dr.Note == "Saved" ? "Saved" : "") : (_dr.Note == "Saved" ? "Saved" : "All changes saved"));
        _note = parent.Add(new Label(note, Th.F(12), Th.Muted) { B = row.Rest() });
    }

    // -- Lighting page (full) -----------------------------------------------------------------
    public float BuildFull(W root, Col c)
    {
        float y0 = c.Y;
        var effects = _d.Core.Effects;
        var ec = new CardB(root, c.X, c.Y, c.W);
        ec.H2("Effect");
        // chips: auto-fill columns of at least 120 px
        int cols = Math.Max(1, (int)((ec.W + Th.D(8)) / (Th.D(120) + Th.D(8))));
        float cw = (ec.W - Th.D(8) * (cols - 1)) / cols, ch = Th.D(28);
        int rows = (effects.Count + cols - 1) / cols;
        float gy = ec.C.Y;
        for (int i = 0; i < effects.Count; i++)
        {
            int ii = i;
            var e = effects[i];
            var chip = ec.Add(new Chip(e.Name, i == Lt.Effect, () => { Lt.Effect = ii; Touch(); }) { Center = true, B = new RectangleF(ec.C.X + (i % cols) * (cw + Th.D(8)), gy + (i / cols) * (ch + Th.D(8)), cw, ch) });
            chip.DotPaint = (g, r) => Ui.FxDot(g, r, e, Lt);
        }
        ec.C.Y = gy + rows * (ch + Th.D(8)) - Th.D(8) + ec.C.Gap;
        if (E.UsesSpeed) { ec.C.Skip(Th.D(6)); SliderRow(ec.Next(Th.D(24)), Th.D(90), "Speed", 0, 4, Lt.Speed, v => Lt.Speed = (int)v, ec.Card); }
        if (E.UsesBrightness) { ec.C.Skip(Th.D(6)); SliderRow(ec.Next(Th.D(24)), Th.D(90), "Brightness", 1, 4, Lt.Brightness, v => Lt.Brightness = (int)v, ec.Card); }
        c.Y = ec.End() + Th.D(14);

        var cc = new CardB(root, c.X, c.Y, c.W);
        cc.H2("Effect colours");
        if (E.UsesColors)
        {
            Swatches(cc.Card, cc.Next(Th.D(38 + 18)), Th.D(10), true);
            cc.C.Skip(Th.D(2));
            cc.Add(new Check("Use one colour", Lt.SameColor, on => SameColour(on)) { B = cc.Next(Th.D(24)) });
        }
        else cc.Add(new Label("This effect uses the mouse's built-in colours.", Th.F(12), Th.Muted) { B = cc.Next(Th.D(20)) });
        c.Y = cc.End() + Th.D(14);

        // the Save bar
        var bar = root.Add(new CardW { Shadow = false, Radius = 10, B = new RectangleF(c.X - Th.D(4), c.Y, c.W + Th.D(8), Th.D(52)) });
        bar.Plain = Color.FromArgb(245, 14, 13, 15);
        bar.Border = _dr.Dirty ? Th.Accent : (Color?)null;
        Actions(bar, RectangleF.Inflate(bar.B, -Th.D(14), -Th.D(9)), small: false);
        c.Y = bar.B.Bottom;
        return c.Y - y0;
    }
}

public sealed class LightingPage : Page
{
    public override string Title => "Lighting";
    public override float Build(Dashboard d, W root, RectangleF area)
    {
        var c = new Col(area.X, area.Y, area.Width);
        Ui.Header(root, c, "Lighting", "Pick an effect and the colours it uses.");
        new LightingControls(d, compact: false).BuildFull(root, c);
        return c.Y - area.Y;
    }
}
