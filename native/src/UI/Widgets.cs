// The building blocks, drawn like ui/css/theme.css: buttons, chips, list rows, sliders, check boxes,
// fields (real text boxes), selects, tiles, tabs, key-capture boxes, colour buttons, popups and cards.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace Hades.UI;

public static class Glyph
{
    static Pen P(Color c, float w) => new(c, w) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
    public static void Burger(Graphics g, RectangleF r, Color c) { using var p = P(c, Th.D(1.8f)); float x0 = r.X + r.Width * .2f, x1 = r.Right - r.Width * .2f; foreach (var f in new[] { .3f, .5f, .7f }) g.DrawLine(p, x0, r.Y + r.Height * f, x1, r.Y + r.Height * f); }
    public static void Chevron(Graphics g, PointF c, float s, Color col) { using var p = P(col, Th.D(1.6f)); g.DrawLines(p, new[] { new PointF(c.X - s, c.Y - s / 2), new PointF(c.X, c.Y + s / 2), new PointF(c.X + s, c.Y - s / 2) }); }
    public static void Cross(Graphics g, PointF c, float s, Color col, float w = 1.3f) { using var p = P(col, Th.D(w)); g.DrawLine(p, c.X - s, c.Y - s, c.X + s, c.Y + s); g.DrawLine(p, c.X + s, c.Y - s, c.X - s, c.Y + s); }
    public static void Minus(Graphics g, PointF c, float s, Color col) { using var p = new Pen(col, Th.D(1.3f)); g.DrawLine(p, c.X - s, c.Y + .5f, c.X + s, c.Y + .5f); }
    public static void Square(Graphics g, PointF c, float s, Color col) { using var p = new Pen(col, Th.D(1.2f)); g.DrawRectangle(p, c.X - s, c.Y - s, s * 2, s * 2); }
    public static void Tick(Graphics g, RectangleF r, Color col) { using var p = P(col, Th.D(2)); g.DrawLines(p, new[] { new PointF(r.X + r.Width * .22f, r.Y + r.Height * .52f), new PointF(r.X + r.Width * .43f, r.Y + r.Height * .72f), new PointF(r.X + r.Width * .78f, r.Y + r.Height * .3f) }); }
    public static void Trash(Graphics g, PointF c, float s, Color col)
    {
        using var p = P(col, Th.D(1.6f));
        float k = s / 12f;
        PointF Q(float x, float y) => new(c.X + (x - 12) * k, c.Y + (y - 12) * k);
        g.DrawLine(p, Q(4, 7), Q(20, 7));
        g.DrawLine(p, Q(10, 11), Q(10, 17)); g.DrawLine(p, Q(14, 11), Q(14, 17));
        g.DrawLines(p, new[] { Q(6, 7), Q(7, 19), Q(9, 21), Q(15, 21), Q(17, 19), Q(18, 7) });
        g.DrawLines(p, new[] { Q(9, 7), Q(9, 4), Q(15, 4), Q(15, 7) });
    }
}

public class Label : W
{
    public string Text; public Font Font; public Color Color; public bool Wrap; public StringAlignment Align = StringAlignment.Near;
    public StringAlignment VAlign = StringAlignment.Center;
    public Label(string t, Font f = null, Color? c = null, bool wrap = false) { Text = t; Font = f ?? Th.F(14); Color = c ?? Th.Text; Wrap = wrap; }
    public float HeightFor(float w) => Th.Measure(Text, Font, w, Wrap).Height;
    public float PrefW => Th.Measure(Text, Font).Width;
    public override void Paint(Graphics g) => Th.Str(g, Text, Font, Enabled ? Color : Th.A(Color, 110), B, Align, Wrap ? StringAlignment.Near : VAlign, Wrap);
}

/// <summary>Section heading like the CSS h2: small, uppercase, muted, spaced out.</summary>
public sealed class H2 : Label
{
    public H2(string t) : base(t.ToUpperInvariant(), Th.F(12, true), Th.Muted) { }
    public bool Interactive2; public Action DoubleClick;
    public override bool Interactive => Interactive2;
    public override void OnDoubleClick(PointF p) => DoubleClick?.Invoke();
    public override void Paint(Graphics g)
    {
        // letter-spacing .07em: draw letter by letter
        float x = B.X, sp = Th.D(12) * .07f;
        using var br = new SolidBrush(Hover && Cursor != null ? Th.Text : Color);
        foreach (var ch in Text)
        {
            var s = ch.ToString();
            g.DrawString(s, Font, br, x, B.Y + (B.Height - Th.LineH(Font)) / 2, Th.Fmt);
            x += Th.Measure(s, Font).Width + sp - (ch == ' ' ? -Th.D(3) : 0);
        }
    }
    public new float PrefW => Text.Sum(c => Th.Measure(c.ToString(), Font).Width + Th.D(12) * .07f + (c == ' ' ? Th.D(3) : 0));
}

public enum BtnKind { Normal, Primary, Danger, DangerGhost }

public class Btn : W
{
    public string Text; public BtnKind Kind; public bool Small; public Action Click;
    public Action<Graphics, RectangleF, Color> Icon;
    public Btn(string text, Action click, BtnKind kind = BtnKind.Normal, bool small = false) { Text = text; Click = click; Kind = kind; Small = small; Cursor = Cursors.Hand; }
    public Font Font => Th.F(Small ? 12 : 14);
    public float PrefW => Th.Measure(Text, Font).Width + Th.D(Small ? 20 : 28) + (Icon != null ? Th.D(22) : 0) + Th.D(2);
    public float PrefH => Th.D(Small ? 26 : 34);
    public override bool Interactive => true;
    public override void OnClick(PointF p) { if (Enabled) Click?.Invoke(); }
    public override void Paint(Graphics g)
    {
        Color bg, border, fg = Th.Text;
        switch (Kind)
        {
            case BtnKind.Primary: bg = border = Hover && Enabled ? Th.Hex("#d4402a") : Th.AccentStrong; fg = Color.White; break;
            case BtnKind.Danger: bg = border = Hover && Enabled ? Th.Hex("#c62f26") : Th.Danger; fg = Color.White; break;
            case BtnKind.DangerGhost: bg = Hover && Enabled ? Color.FromArgb(46, 179, 38, 30) : Color.Transparent; border = Color.FromArgb(89, 255, 138, 122); fg = Th.DangerText; break;
            default: bg = Pressed ? Color.FromArgb(26, 255, 255, 255) : Th.Panel2; border = Hover && Enabled ? Color.FromArgb(71, 255, 255, 255) : Th.LineStrong; break;
        }
        if (!Enabled) { bg = Th.A(bg, bg.A * 45 / 100); border = Th.A(border, border.A * 45 / 100); fg = Th.A(fg, 115); }
        Th.Box(g, B, Th.D(8), bg, border);
        if (IsFocused) Th.Stroke(g, RectangleF.Inflate(B, Th.D(2), Th.D(2)), Th.D(10), Th.Accent, Th.D(2));
        var tr = B;
        if (Icon != null)
        {
            float tw = Th.Measure(Text, Font).Width, total = tw + Th.D(22);
            float x = B.X + (B.Width - total) / 2;
            Icon(g, new RectangleF(x, B.Y + (B.Height - Th.D(16)) / 2, Th.D(16), Th.D(16)), fg);
            tr = new RectangleF(x + Th.D(22), B.Y, tw + Th.D(2), B.Height);
            Th.Str(g, Text, Font, fg, tr, StringAlignment.Near);
            return;
        }
        Th.Str(g, Text, Font, fg, tr, StringAlignment.Center);
    }
}

/// <summary>A square icon button (menu, close, trash).</summary>
public sealed class IconBtn : W
{
    public Action<Graphics, RectangleF, Color> Draw; public Action Click; public bool Danger, Faint, Active;
    public IconBtn(Action<Graphics, RectangleF, Color> draw, Action click, string tip = null) { Draw = draw; Click = click; Tip = tip; Cursor = Cursors.Hand; }
    public override bool Interactive => true;
    public override void OnClick(PointF p) => Click?.Invoke();
    public override void Paint(Graphics g)
    {
        bool hot = Hover || Active;
        if (hot) Th.Fill(g, B, Th.D(8), Danger ? Color.FromArgb(46, 179, 38, 30) : Th.Panel2);
        var c = hot ? (Danger ? Th.DangerText : Th.Text) : Th.Muted;
        if (Faint && !hot && !(Parent?.Hover ?? false)) c = Th.A(c, 140);
        Draw(g, B, c);
    }
}

public class Chip : W
{
    public string Text; public bool On; public Action Click; public Action Remove; public Color? Dot; public Brush DotBrush;
    public Action<Graphics, RectangleF> DotPaint;
    public bool Center;
    public Chip(string text, bool on, Action click) { Text = text; On = on; Click = click; Cursor = Cursors.Hand; }
    Font Font => Th.F(12);
    public float PrefW => Th.Measure(Text, Font).Width + Th.D(22) + (Remove != null ? Th.D(16) : 0) + (Dot != null || DotBrush != null ? Th.D(17) : 0);
    public float PrefH => Th.D(26);
    public override bool Interactive => true;
    RectangleF XRect => new(B.Right - Th.D(22), B.Y, Th.D(18), B.Height);
    public override void OnClick(PointF p) { if (Remove != null && XRect.Contains(p)) Remove(); else Click?.Invoke(); }
    public override void Paint(Graphics g)
    {
        var bg = On ? Th.AccentStrong : Th.Panel2;
        var border = On ? Th.AccentStrong : (Hover ? Color.FromArgb(71, 255, 255, 255) : Th.LineStrong);
        Th.Box(g, B, B.Height / 2, bg, border);
        var fg = On ? Color.White : Th.Text;
        float tw = Th.Measure(Text, Font).Width;
        float dotW = Dot != null || DotBrush != null || DotPaint != null ? Th.D(17) : 0;
        float x = Center ? B.X + (B.Width - tw - dotW) / 2 : B.X + Th.D(11);
        if (dotW > 0)
        {
            var dr = new RectangleF(x, B.Y + (B.Height - Th.D(10)) / 2, Th.D(10), Th.D(10));
            if (DotPaint != null) DotPaint(g, dr);
            else if (DotBrush != null) g.FillEllipse(DotBrush, dr); else Th.Dot(g, new PointF(dr.X + dr.Width / 2, dr.Y + dr.Height / 2), dr.Width / 2, Dot.Value);
            using var ring = new Pen(Color.FromArgb(51, 255, 255, 255), 1);
            g.DrawEllipse(ring, dr);
            x += dotW;
        }
        Th.Str(g, Text, Font, fg, new RectangleF(x, B.Y, tw + Th.D(2), B.Height));
        if (Remove != null)
        {
            var xr = XRect;
            Glyph.Cross(g, new PointF(xr.X + xr.Width / 2 - Th.D(2), xr.Y + xr.Height / 2), Th.D(3.2f), Th.A(fg, XRect.Contains(Host?.PointToClient(Control.MousePosition) ?? Point.Empty) && Hover ? 255 : 150), 1.4f);
        }
    }
    public override void OnEnter() => Invalidate();
}

/// <summary>A list row: label on the left, muted detail on the right, optional badge and trailing button.</summary>
public class Item : W
{
    public string Text, Detail, Badge; public bool On, Tight, Plain; public Action Click; public IconBtn Trail;
    public Item(string text, string detail, Action click, bool tight = false) { Text = text; Detail = detail; Click = click; Tight = tight; Cursor = click == null ? null : Cursors.Hand; }
    public float PrefH => Th.D(Tight ? 32 : 40);
    public override bool Interactive => Click != null;
    public override void OnClick(PointF p) => Click?.Invoke();
    public override void Paint(Graphics g)
    {
        var border = On ? Th.Accent : (Hover && Click != null ? Th.LineStrong : Color.Transparent);
        Th.Box(g, B, Th.D(8), Th.Panel2, border);
        float pad = Th.D(Tight ? 10 : 12);
        var f = Th.F(Tight ? 13 : 14);
        float right = B.Right - pad;
        if (Trail != null) right = Trail.B.Left - Th.D(8);
        if (!string.IsNullOrEmpty(Detail))
        {
            var df = Th.F(12);
            float dw = Math.Min(Th.Measure(Detail, df).Width + Th.D(2), (right - B.X) * .6f);
            Th.Str(g, Detail, df, Th.Muted, new RectangleF(right - dw, B.Y, dw, B.Height), StringAlignment.Far);
            right -= dw + Th.D(10);
        }
        if (!string.IsNullOrEmpty(Badge))
        {
            var bf = Th.F(11);
            float bw = Th.Measure(Badge, bf).Width + Th.D(16);
            var br = new RectangleF(right - bw, B.Y + (B.Height - Th.D(20)) / 2, bw, Th.D(20));
            Th.Fill(g, br, br.Height / 2, Th.AccentSoft);
            Th.Str(g, Badge, bf, Th.Hex("#ffb3a5"), br, StringAlignment.Center);
            right -= bw + Th.D(10);
        }
        Th.Str(g, Text, f, Th.Text, new RectangleF(B.X + pad, B.Y, right - B.X - pad, B.Height));
    }
    public override void OnEnter() { Invalidate(); Trail?.Invalidate(); }
    public override void OnLeave() { Invalidate(); Trail?.Invalidate(); }
}

public sealed class Slider : W
{
    public double Min, Max, Step, Value; public Action<double> Input, Change; public string Label;
    bool _drag;
    public Slider(double min, double max, double step, double value) { Min = min; Max = max; Step = step; Value = value; Cursor = Cursors.Hand; }
    public override bool Interactive => true;
    public override bool Focusable => true;
    float Pad => Th.D(8);
    float X(double v) => B.X + Pad + (float)((v - Min) / (Max - Min)) * (B.Width - Pad * 2);
    double V(float x) { var t = Math.Max(0, Math.Min(1, (x - B.X - Pad) / (B.Width - Pad * 2))); var v = Min + t * (Max - Min); return Math.Round(v / Step) * Step; }
    void Set(double v, bool commit) { v = Math.Max(Min, Math.Min(Max, v)); if (v != Value) { Value = v; Input?.Invoke(v); Invalidate(); } if (commit) Change?.Invoke(Value); }
    public override void OnDown(PointF p, MouseButtons b) { if (!Enabled) return; _drag = true; Set(V(p.X), false); }
    public override void OnDrag(PointF p) { if (_drag) Set(V(p.X), false); }
    public override void OnUp(PointF p, MouseButtons b) { if (_drag) { _drag = false; Set(V(p.X), true); } }
    public bool Dragging => _drag;
    public override bool OnKey(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Left or Keys.Down) { Set(Value - Step, true); return true; }
        if (e.KeyCode is Keys.Right or Keys.Up) { Set(Value + Step, true); return true; }
        return false;
    }
    public override void Paint(Graphics g)
    {
        float cy = B.Y + B.Height / 2, x = X(Value);
        var a = Enabled ? 255 : 100;
        Th.Fill(g, new RectangleF(B.X + Pad, cy - Th.D(2), B.Width - Pad * 2, Th.D(4)), Th.D(2), Color.FromArgb(a * 36 / 255, 255, 255, 255));
        Th.Fill(g, new RectangleF(B.X + Pad, cy - Th.D(2), x - B.X - Pad, Th.D(4)), Th.D(2), Th.A(Th.Accent, a));
        if (IsFocused && !_drag) Th.Dot(g, new PointF(x, cy), Th.D(12), Color.FromArgb(89, 232, 70, 44));
        Th.Dot(g, new PointF(x, cy), Th.D(8), Th.A(Th.Accent, a));
        Th.Dot(g, new PointF(x, cy), Th.D(5), Color.FromArgb(a, 255, 255, 255));
    }
}

public sealed class Check : W
{
    public string Text; public bool On; public Action<bool> Change;
    public Check(string text, bool on, Action<bool> change) { Text = text; On = on; Change = change; Cursor = Cursors.Hand; }
    public override bool Interactive => true;
    public float PrefH => Th.D(24);
    public override void OnClick(PointF p) { On = !On; Invalidate(); Change?.Invoke(On); }
    public override void Paint(Graphics g)
    {
        var box = new RectangleF(B.X, B.Y + (B.Height - Th.D(16)) / 2, Th.D(16), Th.D(16));
        if (On) { Th.Fill(g, box, Th.D(3), Th.Accent); Glyph.Tick(g, box, Color.White); }
        else Th.Box(g, box, Th.D(3), Color.FromArgb(Hover ? 30 : 15, 255, 255, 255), Hover ? Color.FromArgb(120, 255, 255, 255) : Color.FromArgb(90, 255, 255, 255));
        Th.Str(g, Text, Th.F(14), Th.Text, new RectangleF(box.Right + Th.D(8), B.Y, B.Width - Th.D(24), B.Height));
    }
}

/// <summary>A text or number field: a real (borderless) Windows text box over a drawn frame.</summary>
public sealed class TextField : W
{
    public readonly TextBox Box;
    public Action<string> Commit, Input; public Action Enter;
    public bool Numeric; public string Placeholder;
    string _committed;
    static readonly Color FieldBg = Color.FromArgb(17, 14, 15);
    public TextField(string value, Action<string> commit, int max = 0)
    {
        Commit = commit; _committed = value ?? "";
        Box = new TextBox { BorderStyle = BorderStyle.None, BackColor = FieldBg, ForeColor = Th.Text, Text = _committed, Font = Th.F(14), Visible = false };
        if (max > 0) Box.MaxLength = max;
        Box.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; DoCommit(); Enter?.Invoke(); }
            else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; Box.Text = _committed; Host?.Focus(); Host?.KeyFallbackEsc(); }
            else if ((e.KeyCode is Keys.Up or Keys.Down) && Numeric && int.TryParse(Box.Text, out int _)) { e.SuppressKeyPress = true; StepBy?.Invoke(e.KeyCode == Keys.Up ? 1 : -1); }
        };
        Box.KeyPress += (_, e) => { if (Numeric && !char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar)) e.Handled = true; };
        Box.TextChanged += (_, _) => { Input?.Invoke(Box.Text); Invalidate(); };
        Box.GotFocus += (_, _) => Invalidate();
        Box.LostFocus += (_, _) => { DoCommit(); Invalidate(); };
    }
    public Action<int> StepBy;
    public string Text { get => Box.Text; set { _committed = value; Box.Text = value; } }
    void DoCommit() { if (Box.Text != _committed) { _committed = Box.Text; Commit?.Invoke(Box.Text); } }
    public float PrefH => Th.D(32);
    public override void Detach() { Box.Parent?.Controls.Remove(Box); Box.Dispose(); }
    public void SyncBox()
    {
        var host = Host;
        if (host == null) return;
        if (Box.Parent != host) { host.Controls.Add(Box); }
        var r = Screen;
        var vis = VisibleScreen;
        bool show = Shown && Enabled && vis.Height >= r.Height - 1 && (host.Modal == null || Within(host.Modal)) && !HiddenByPopup;
        if (show)
        {
            int h = Box.PreferredHeight;
            Box.Font = Th.F(14);
            Box.SetBounds((int)(r.X + Th.D(9)), (int)(r.Y + (r.Height - h) / 2), Math.Max(10, (int)(r.Width - Th.D(18))), h);
        }
        if (Box.Visible != show) Box.Visible = show;
        Box.Enabled = Enabled;
    }
    public bool HiddenByPopup;
    public override void Paint(Graphics g)
    {
        Th.Box(g, B, Th.D(7), FieldBg, Th.LineStrong);
        if (Box.Focused) Th.Stroke(g, RectangleF.Inflate(B, Th.D(1.5f), Th.D(1.5f)), Th.D(8.5f), Th.Accent, Th.D(2));
        if (!Box.Visible)   // while the box is hidden (fading, under a popup) draw its text
            Th.Str(g, Box.Text, Th.F(14), Enabled ? Th.Text : Th.A(Th.Text, 100), RectangleF.Inflate(B, -Th.D(9), 0));
        if (Box.Text.Length == 0 && !string.IsNullOrEmpty(Placeholder) && !Box.Focused)
            Th.Str(g, Placeholder, Th.F(14), Th.A(Th.Muted, 170), RectangleF.Inflate(B, -Th.D(10), 0));
    }
    public void FocusBox() { SyncBox(); if (Box.Visible) { Box.Focus(); Box.SelectAll(); } }
}

/// <summary>A drop-down list that opens a popup below it.</summary>
public sealed class Select : W
{
    public List<string> Options; public int Index; public Action<int> Change;
    Popup _open;
    public Select(List<string> options, int index, Action<int> change) { Options = options; Index = index; Change = change; Cursor = Cursors.Hand; }
    public override bool Interactive => true;
    public float PrefH => Th.D(32);
    public float PrefW => Options.Max(o => Th.Measure(o, Th.F(14)).Width) + Th.D(44);
    public override void OnClick(PointF p)
    {
        if (_open != null && _open.Parent != null) { _open.Close(); _open = null; return; }
        var items = Options.Select((o, i) => new MenuItemW(o, i == Index, () => { Index = i; Invalidate(); Change?.Invoke(i); })).ToList();
        _open = Popup.Show(this, items, Math.Max(B.Width, Th.D(140)));
    }
    public override void Paint(Graphics g)
    {
        Th.Box(g, B, Th.D(7), Color.FromArgb(89, 0, 0, 0), Hover ? Color.FromArgb(71, 255, 255, 255) : Th.LineStrong);
        Th.Str(g, Index >= 0 && Index < Options.Count ? Options[Index] : "", Th.F(14), Enabled ? Th.Text : Th.A(Th.Text, 100), new RectangleF(B.X + Th.D(10), B.Y, B.Width - Th.D(34), B.Height));
        Glyph.Chevron(g, new PointF(B.Right - Th.D(16), B.Y + B.Height / 2), Th.D(3.5f), Th.Muted);
    }
}

public sealed class MenuItemW : W
{
    public string Text, Badge; public bool On; public Action Click; public Popup Owner;
    public MenuItemW(string text, bool on, Action click, string badge = null) { Text = text; On = on; Click = click; Badge = badge; Cursor = Cursors.Hand; }
    public override bool Interactive => true;
    public override void OnClick(PointF p) { Owner?.Close(); Click?.Invoke(); }
    public override void Paint(Graphics g)
    {
        if (On) Th.Fill(g, B, Th.D(8), Th.AccentSoft);
        else if (Hover) Th.Fill(g, B, Th.D(8), Th.Panel2);
        float right = B.Right - Th.D(12);
        if (Badge != null)
        {
            var bf = Th.F(11); float bw = Th.Measure(Badge, bf).Width + Th.D(16);
            var br = new RectangleF(right - bw, B.Y + (B.Height - Th.D(20)) / 2, bw, Th.D(20));
            Th.Fill(g, br, br.Height / 2, Th.AccentSoft);
            Th.Str(g, Badge, bf, Th.Hex("#ffb3a5"), br, StringAlignment.Center);
            right -= bw + Th.D(8);
        }
        Th.Str(g, Text, Th.F(14), On || Hover ? Th.Text : Th.Text, new RectangleF(B.X + Th.D(12), B.Y, right - B.X - Th.D(12), B.Height));
    }
}

/// <summary>A floating list (top-bar menu, profile list, select options). Closes on any press outside it.</summary>
public sealed class Popup : ScrollView
{
    W _anchor; Surface _host;
    public Action Closed;
    public static Popup Show(W anchor, List<MenuItemW> items, float width, bool alignCenter = false, float maxRows = 7, float rowH = 38, float yOff = 6)
    {
        using var _t = Perf.T("popup open");
        var host = anchor.Host;
        var a = anchor.Screen;
        float pad = Th.D(6), rh = Th.D(rowH), gap = Th.D(2);
        float contentH = items.Count * (rh + gap) - gap + pad * 2;
        float h = Math.Min(contentH, maxRows * (rh + gap) + pad * 2 - gap);
        float x = alignCenter ? a.X + (a.Width - width) / 2 : a.X;
        x = Math.Max(Th.D(6), Math.Min(host.ClientSize.Width - width - Th.D(6), x));
        float y = a.Bottom + Th.D(yOff);
        if (y + h > host.ClientSize.Height - Th.D(6)) y = Math.Max(Th.D(6), a.Top - Th.D(yOff) - h);
        var p = new Popup { B = new RectangleF(x, y, width, h), ContentH = contentH, _anchor = anchor, _host = host };
        float yy = y + pad;
        foreach (var it in items) { it.Owner = p; it.B = new RectangleF(x + pad, yy, width - pad * 2, rh); p.Add(it); yy += rh + gap; }
        host.Root.Add(p);
        host.OutsideClick += p.Outside;
        foreach (var tf in Surface.Walk(host.Root).OfType<TextField>()) if (tf.Screen.IntersectsWith(p.B)) { tf.HiddenByPopup = true; }
        host.SyncBoxes();
        p.Fade = 0;
        var area = RectangleF.Inflate(p.B, Art.CardShadowPad * Th.S, Art.CardShadowPad * Th.S);
        host.Anim.Run(110, t => { p.Fade = Anim.EaseOut(t); host.InvalidateUi(area); });
        host.InvalidateUi(null);
        return p;
    }
    public float Fade = 1;
    void Outside(Point pt)
    {
        if (B.Contains(pt) || _anchor.VisibleScreen.Contains(pt)) return;
        Close();
    }
    public void Close()
    {
        if (_host == null) return;
        _host.OutsideClick -= Outside;
        foreach (var tf in Surface.Walk(_host.Root).OfType<TextField>()) tf.HiddenByPopup = false;
        _host.Root.Kids.Remove(this);
        _host.Rebuilt();
        _host = null;
        Closed?.Invoke();
    }
    public override void PaintFrame(Graphics g)
    {
        var r = B; r.Offset(0, -Th.D(4) * (1 - Fade));
        Art.NineSlice(g, Art.CardShadow, Art.CardShadowPad, RectangleF.Inflate(r, Art.CardShadowPad * Th.S, Art.CardShadowPad * Th.S), Th.S);
        Th.Box(g, r, Th.D(12), Color.FromArgb((int)(247 * Fade), 18, 19, 22), Th.A(Th.LineStrong, (int)(41 * Fade)));
    }
}

public sealed class Tile : W
{
    public string Text, Sub; public bool On; public Action Click;
    public Tile(string text, bool on, Action click, string sub = null) { Text = text; On = on; Click = click; Sub = sub; Cursor = Cursors.Hand; }
    public override bool Interactive => true;
    public override bool Focusable => OnKeyCapture != null;
    public Func<KeyEventArgs, bool> OnKeyCapture;
    public override bool OnKey(KeyEventArgs e) => OnKeyCapture?.Invoke(e) ?? false;
    public override void OnClick(PointF p) => Click?.Invoke();
    public float PrefH => Th.D(Sub != null ? 54 : 40);
    public override void Paint(Graphics g)
    {
        var bg = On ? Th.AccentSoft : Th.Panel2;
        var border = On ? Th.Accent : Hover ? Th.LineStrong : Th.Line;
        Th.Box(g, B, Th.D(9), bg, border);
        if (IsFocused) Th.Stroke(g, RectangleF.Inflate(B, Th.D(1), Th.D(1)), Th.D(10), Th.Accent, Th.D(2));
        float x = B.X + Th.D(12);
        if (Sub == null) { Th.Str(g, Text, Th.F(13), Th.Text, new RectangleF(x, B.Y, B.Width - Th.D(24), B.Height)); return; }
        Th.Str(g, Text, Th.F(13), Th.Text, new RectangleF(x, B.Y + Th.D(9), B.Width - Th.D(24), Th.D(18)));
        Th.Str(g, Sub, Th.F(11), Th.Muted, new RectangleF(x, B.Y + Th.D(28), B.Width - Th.D(24), Th.D(16)));
    }
}

/// <summary>Segmented tabs (the button card's kinds of function).</summary>
public sealed class Seg : W
{
    public List<string> Names; public int Index; public Action<int> Change;
    public Seg(List<string> names, int index, Action<int> change) { Names = names; Index = index; Change = change; Cursor = Cursors.Hand; }
    public override bool Interactive => true;
    RectangleF Cell(int i) { float pad = Th.D(3), w = (B.Width - pad * 2) / Names.Count; return new RectangleF(B.X + pad + i * w, B.Y + pad, w - Th.D(1), B.Height - pad * 2); }
    public override void OnDrag(PointF p) { }
    public override void OnClick(PointF p) { for (int i = 0; i < Names.Count; i++) if (Cell(i).Contains(p)) { Index = i; Invalidate(); Change?.Invoke(i); } }
    public override void Paint(Graphics g)
    {
        Th.Box(g, B, Th.D(10), Color.FromArgb(89, 0, 0, 0), Th.Line);
        var m = Host?.PointToClient(Control.MousePosition) ?? Point.Empty;
        for (int i = 0; i < Names.Count; i++)
        {
            var c = Cell(i);
            bool hot = Hover && c.Contains(m);
            if (i == Index) Th.Fill(g, c, Th.D(7), Th.AccentStrong);
            Th.Str(g, Names[i], Th.F(13), i == Index ? Color.White : hot ? Th.Text : Th.Muted, c, StringAlignment.Center);
        }
    }
    public override void OnEnter() => Invalidate();
    public override void OnLeave() => Invalidate();
}

/// <summary>A dashed box that takes key presses when clicked (key bindings, the tray shortcut).</summary>
public sealed class Capture : W
{
    public string Text, FocusText; public Func<KeyEventArgs, bool> Key; public float FontPx = 16;
    public Capture(string text, Func<KeyEventArgs, bool> key, string focusText = null) { Text = text; Key = key; FocusText = focusText; Cursor = Cursors.Hand; }
    public override bool Interactive => true;
    public override bool Focusable => true;
    public override bool OnKey(KeyEventArgs e) => Key(e);
    public override void Paint(Graphics g)
    {
        Th.Fill(g, B, Th.D(10), Color.FromArgb(64, 0, 0, 0));
        if (IsFocused) Th.Stroke(g, B, Th.D(10), Th.Accent, Th.D(1.2f));
        else Th.Stroke(g, B, Th.D(10), Hover ? Color.FromArgb(80, 255, 255, 255) : Th.LineStrong, Th.D(1), dashed: true);
        Th.Str(g, IsFocused && FocusText != null ? FocusText : Text, Th.F(FontPx), Th.Text, B, StringAlignment.Center);
    }
}

public sealed class ColourBtn : W
{
    public Color Colour; public Action Click; public string Caption;
    public ColourBtn(Color c, Action click) { Colour = c; Click = click; Cursor = Cursors.Hand; }
    public override bool Interactive => true;
    public override void OnClick(PointF p) { if (Enabled) Click?.Invoke(); }
    public override void Paint(Graphics g)
    {
        var a = Enabled ? 255 : 90;
        var r = B;
        if (Caption != null) r.Height -= Th.D(18);
        Th.Fill(g, r, Th.D(8), Th.A(Colour, a));
        Th.Stroke(g, RectangleF.Inflate(r, -Th.D(1), -Th.D(1)), Th.D(7), Color.FromArgb(a * 89 / 255, 0, 0, 0), Th.D(2));
        Th.Stroke(g, r, Th.D(8), Hover && Enabled ? Color.FromArgb(128, 255, 255, 255) : Th.LineStrong);
        if (Caption != null) Th.Str(g, Caption, Th.F(11), Th.Muted, new RectangleF(B.X, r.Bottom + Th.D(2), B.Width, Th.D(16)), StringAlignment.Center);
    }
}

/// <summary>A card: warm translucent panel with the pre-rendered shadow. Children are placed inside.</summary>
public class CardW : W
{
    public bool Strong, Shadow = true; public float Radius = 12;
    public Func<float> FadeBy;
    public Color? Border;
    public Color? Plain;          // a flat panel instead of the card look (the Save bar)
    public override void Paint(Graphics g)
    {
        if (Plain != null) { Th.Box(g, B, Th.D(Radius), Plain.Value, Border ?? Th.PanelLine); return; }
        Th.Card(g, B, Radius, Strong, Shadow);
        if (Border != null) Th.Stroke(g, B, Th.D(Radius), Border.Value, Th.D(1));
    }
}

/// <summary>Draws whatever the delegate draws (mouse photo, colour square, glow).</summary>
public sealed class Canvas : W
{
    public Action<Graphics, RectangleF> Draw;
    public bool Hit;
    public Canvas(Action<Graphics, RectangleF> draw, bool hit = false) { Draw = draw; Hit = hit; }
    public override bool Interactive => Hit;
    public Action<PointF> Down, DragTo, Up, Click;
    public Action<PointF, MouseButtons> DownB, UpB;
    public Func<KeyEventArgs, bool> KeyDown, KeyUp;
    public bool CanFocus;
    public override bool Focusable => CanFocus;
    public override void OnDown(PointF p, MouseButtons b) { Down?.Invoke(p); DownB?.Invoke(p, b); }
    public override void OnDrag(PointF p) => DragTo?.Invoke(p);
    public override void OnUp(PointF p, MouseButtons b) { Up?.Invoke(p); UpB?.Invoke(p, b); }
    public override void OnClick(PointF p) => Click?.Invoke(p);
    public override bool OnKey(KeyEventArgs e) => KeyDown?.Invoke(e) ?? false;
    public override bool OnKeyUp(KeyEventArgs e) => KeyUp?.Invoke(e) ?? false;
    public override void Paint(Graphics g) => Draw(g, B);
}

/// <summary>Simple layout: a column of rows from top to bottom, and a row cut from left and right.</summary>
public sealed class Col
{
    public float X, Y, W, Gap;
    public Col(float x, float y, float w, float gap = 10) { X = x; Y = y; W = w; Gap = Th.D(gap); }
    public RectangleF Next(float h) { var r = new RectangleF(X, Y, W, h); Y += h + Gap; return r; }
    public void Skip(float px) => Y += px;
}

public sealed class Row
{
    public float L, R, Y, H, Gap;
    public Row(RectangleF r, float gap = 12) { L = r.Left; R = r.Right; Y = r.Y; H = r.Height; Gap = Th.D(gap); }
    public RectangleF Left(float w, float h = -1) { var hh = h < 0 ? H : h; var r = new RectangleF(L, Y + (H - hh) / 2, w, hh); L += w + Gap; return r; }
    public RectangleF Right(float w, float h = -1) { var hh = h < 0 ? H : h; var r = new RectangleF(R - w, Y + (H - hh) / 2, w, hh); R -= w + Gap; return r; }
    public RectangleF Rest(float h = -1) { var hh = h < 0 ? H : h; return new RectangleF(L, Y + (H - hh) / 2, Math.Max(0, R - L), hh); }
}

/// <summary>Wrap chips (or anything with a width) left to right; returns the height used.</summary>
public static class Flow
{
    public static float Place(IEnumerable<(W w, float width, float height)> items, RectangleF area, float gap)
    {
        float x = area.X, y = area.Y, lineH = 0;
        foreach (var (w, width, height) in items)
        {
            if (x > area.X && x + width > area.Right) { x = area.X; y += lineH + gap; lineH = 0; }
            w.B = new RectangleF(x, y, Math.Min(width, area.Width), height);
            x += width + gap; lineH = Math.Max(lineH, height);
        }
        return y + lineH - area.Y;
    }
}
