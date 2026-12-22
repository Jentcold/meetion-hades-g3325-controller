// A tiny retained widget system drawn with GDI+ on one control (no child windows except text boxes).
// Three layers: background (cached picture + embers, painted by the window), the UI layer (all widgets,
// cached in a bitmap and re-rendered only where something changed), and fades on top.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;

namespace Hades.UI;

/// <summary>A widget. B is in content coordinates; ScrollView ancestors shift it on screen.</summary>
public class W
{
    public RectangleF B;
    public bool Visible = true, Enabled = true;
    public W Parent;
    public readonly List<W> Kids = new();
    public bool Hover, Pressed;
    public Cursor Cursor;
    public string Tip;
    public virtual bool Focusable => false;
    public virtual bool ClipKids => false;

    public Surface Host { get { var w = this; while (w.Parent != null) w = w.Parent; return (w as RootW)?.S; } }

    public T Add<T>(T k) where T : W { k.Parent = this; Kids.Add(k); return k; }
    public void Clear() { foreach (var k in Kids) k.Detach(); Kids.Clear(); }
    public virtual void Detach() { foreach (var k in Kids) k.Detach(); }

    /// <summary>Scroll offset applied by ScrollView ancestors (add to B to get window coordinates).</summary>
    public PointF Shift
    {
        get
        {
            float dy = 0;
            for (var p = Parent; p != null; p = p.Parent) if (p is ScrollView sv) dy -= sv.Y;
            return new PointF(0, dy);
        }
    }
    public RectangleF Screen { get { var s = Shift; var r = B; r.Offset(s); return r; } }

    /// <summary>The visible part on screen (cut by scrolling areas).</summary>
    public RectangleF VisibleScreen
    {
        get
        {
            var r = Screen;
            for (var p = Parent; p != null; p = p.Parent) if (p.ClipKids) r.Intersect(p.Screen);
            return r;
        }
    }

    public bool Shown { get { for (W w = this; w != null; w = w.Parent) if (!w.Visible) return false; return true; } }

    public virtual void Paint(Graphics g) { }
    public virtual void PaintOver(Graphics g) { }
    public virtual bool HitSelf(PointF p) => B.Contains(p);
    public virtual void OnEnter() { if (Cursor != null || Interactive) Invalidate(); }
    public virtual void OnLeave() { if (Cursor != null || Interactive) Invalidate(); }
    public virtual void OnDown(PointF p, MouseButtons b) { }
    public virtual void OnDrag(PointF p) { }
    public virtual void OnUp(PointF p, MouseButtons b) { }
    public virtual void OnClick(PointF p) { }
    public virtual void OnDoubleClick(PointF p) { }
    public virtual bool OnWheel(int delta) => false;
    public virtual bool OnKey(KeyEventArgs e) => false;
    public virtual bool OnKeyUp(KeyEventArgs e) => false;
    public virtual void OnFocus(bool on) { Invalidate(); }
    public virtual bool Interactive => false;

    public void Invalidate() => Host?.InvalidateUi(VisibleScreen);
    public void InvalidateAll() => Host?.InvalidateUi(null);
    public bool IsFocused => Host?.FocusedW == this;
    public bool Within(W anc) { for (var w = this; w != null; w = w.Parent) if (w == anc) return true; return false; }
}

public sealed class RootW : W { public Surface S; }

/// <summary>A vertically scrolling area. Children use content coordinates starting at B.Top.</summary>
public class ScrollView : W
{
    public float Y, ContentH;
    /// <summary>Drawn before the scrolling contents, without their clip (frames, shadows).</summary>
    public virtual void PaintFrame(Graphics g) { }
    public override bool ClipKids => true;
    public float Max => Math.Max(0, ContentH - B.Height);
    public void ScrollTo(float y) { var ny = Math.Max(0, Math.Min(Max, y)); if (Math.Abs(ny - Y) < 0.5f) return; Y = ny; Host?.Scrolled(this); InvalidateAll(); }
    public override bool OnWheel(int delta) { if (Max <= 0) return false; ScrollTo(Y - delta / 120f * Th.D(60)); return true; }
    public void Reveal(W w)
    {
        var r = w.B;
        if (r.Top - B.Top < Y) ScrollTo(r.Top - B.Top - Th.D(10));
        else if (r.Bottom - B.Top > Y + B.Height) ScrollTo(r.Bottom - B.Top - B.Height + Th.D(10));
    }
    public override void PaintOver(Graphics g)
    {
        if (Max <= 0) return;
        float h = Math.Max(Th.D(30), B.Height * B.Height / ContentH);
        float y = B.Top + (B.Height - h) * (Y / Max);
        Th.Fill(g, new RectangleF(B.Right - Th.D(5), y, Th.D(3), h), Th.D(1.5f), Color.FromArgb(Hover ? 90 : 50, 255, 255, 255));
    }
    public override bool Interactive => true;
}

/// <summary>Short animations driven by one 60 Hz timer that stops when nothing moves.</summary>
public sealed class Anim
{
    readonly Timer _t = new() { Interval = 15 };
    readonly List<(Stopwatch sw, double ms, Action<float> step, Action done)> _runs = new();
    public Anim() { _t.Tick += (_, _) => Tick(); }
    public static float EaseOut(float t) => 1 - (1 - t) * (1 - t) * (1 - t);
    public void Run(double ms, Action<float> step, Action done = null)
    {
        _runs.Add((Stopwatch.StartNew(), ms, step, done));
        step(0);
        _t.Start();
    }
    void Tick()
    {
        foreach (var r in _runs.ToList())
        {
            float t = (float)Math.Min(1, r.sw.Elapsed.TotalMilliseconds / r.ms);
            r.step(t);
            if (t >= 1) { _runs.Remove(r); r.done?.Invoke(); }
        }
        if (_runs.Count == 0) _t.Stop();
    }
    public bool Busy => _runs.Count > 0;
}

/// <summary>The drawing surface: owns the widget tree, the cached UI layer and input routing.</summary>
public class Surface : Control
{
    public readonly RootW Root;
    public W FocusedW { get; private set; }
    public W Modal;                       // when set, only it gets the mouse and keys
    public Action<Graphics, Rectangle> PaintBack = (g, r) => g.Clear(Th.Bg);
    public readonly Anim Anim = new();
    public float UiAlpha = 1;             // whole-UI fade (page change)
    // the UI layer, the page being faded out, and the frame being put together: all GDI pictures
    Dib _uiDib, _oldDib, _frame;
    Bitmap _ui => _uiDib?.Bmp;
    /// <summary>Background painted with GDI (fast); returns false to fall back to PaintBack.</summary>
    public Func<Dib, Rectangle, bool> PaintBackGdi;
    float _oldAlpha;
    Region _dirty = new();
    bool _allDirty = true;
    W _hover, _press;
    readonly ToolTip _tip = new() { InitialDelay = 500 };
    string _tipText;

    public Surface()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                 ControlStyles.Selectable | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
        Root = new RootW { S = this };
        _dirty.MakeEmpty();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _uiDib?.Dispose(); _oldDib?.Dispose(); _frame?.Dispose(); _dirty.Dispose(); _tip.Dispose(); Root.Clear(); }
        base.Dispose(disposing);
    }

    public void InvalidateUi(RectangleF? r)
    {
        if (r == null) { _allDirty = true; Invalidate(); return; }
        var rr = Rectangle.Inflate(Rectangle.Round(r.Value), 2, 2);
        rr.Intersect(ClientRectangle);
        if (rr.IsEmpty) return;
        _dirty.Union(rr);
        Invalidate(rr);
    }

    public event Action<ScrollView> OnScrolled;
    public void Scrolled(ScrollView sv) { OnScrolled?.Invoke(sv); SyncBoxes(); }

    /// <summary>Show/hide/move the real text boxes to match their widgets.</summary>
    public void SyncBoxes()
    {
        foreach (var tf in Walk(Root).OfType<TextField>()) tf.SyncBox();
    }

    public static IEnumerable<W> Walk(W w)
    {
        yield return w;
        foreach (var k in w.Kids.ToList()) foreach (var d in Walk(k)) yield return d;
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); DropBuffers(); }

    /// <summary>Free the window-sized pictures; the next paint makes them again.</summary>
    public void DropBuffers() { _uiDib?.Dispose(); _uiDib = null; _frame?.Dispose(); _frame = null; _allDirty = true; }

    void EnsureUi()
    {
        var sz = ClientSize;
        if (sz.Width < 1 || sz.Height < 1) return;
        if (_uiDib == null || _uiDib.Size != sz) { _uiDib?.Dispose(); _uiDib = new Dib(sz.Width, sz.Height); _allDirty = true; }
        if (!_allDirty && _dirty.IsEmpty(GraphicsCache)) return;
        using var g = Graphics.FromImage(_ui);
        Th.HQ(g);
        if (_allDirty) { g.SetClip(new Rectangle(Point.Empty, sz)); }
        else g.SetClip(_dirty, CombineMode.Replace);
        g.CompositingMode = CompositingMode.SourceCopy;
        g.FillRectangle(Brushes.Transparent, new Rectangle(Point.Empty, sz));
        g.CompositingMode = CompositingMode.SourceOver;
        PaintTree(g, Root, g.ClipBounds);
        _allDirty = false;
        _dirty.MakeEmpty();
    }

    static readonly Graphics GraphicsCache = Graphics.FromHwnd(IntPtr.Zero);

    static bool _inFade;
    static void PaintTree(Graphics g, W w, RectangleF clip)
    {
        if (!w.Visible) return;
        if (!_inFade && w is CardW cw && cw.FadeBy != null)
        {
            float f = cw.FadeBy();
            if (f < 0.999f) { PaintFaded(g, w, clip, f, Th.D(6) * (1 - f)); return; }
        }
        var st = g.Save();
        if (w is ScrollView sv)
        {
            sv.PaintFrame(g);
            g.IntersectClip(sv.B);
            var c = g.ClipBounds;
            g.TranslateTransform(0, -sv.Y);
            c.Offset(0, sv.Y);
            w.Paint(g);
            foreach (var k in w.Kids) if (k.Visible && k.B.IntersectsWith(c)) PaintTree(g, k, c);
            g.Restore(st);
            w.PaintOver(g);
            return;
        }
        if (w.B.Width > 0 && !w.B.IntersectsWith(RectangleF.Inflate(clip, 40, 40)) && !(w is RootW) && w.Kids.Count == 0) { g.Restore(st); return; }
        w.Paint(g);
        foreach (var k in w.Kids) PaintTree(g, k, clip);
        w.PaintOver(g);
        g.Restore(st);
    }

    /// <summary>Draw a subtree into a picture and put it down see-through and a little lower (cards opening).</summary>
    static void PaintFaded(Graphics g, W w, RectangleF clip, float alpha, float dy)
    {
        var pad = Art.CardShadowPad * Th.S;
        var r = Rectangle.Round(RectangleF.Inflate(w.B, pad, pad));
        if (r.Width < 1 || r.Height < 1 || alpha <= 0.01f) return;
        using var bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppPArgb);
        using (var bg = Graphics.FromImage(bmp))
        {
            Th.HQ(bg);
            bg.TranslateTransform(-r.X, -r.Y);
            _inFade = true;
            try { PaintTree(bg, w, w.B); } finally { _inFade = false; }
        }
        using var ia = new ImageAttributes();
        ia.SetColorMatrix(new ColorMatrix { Matrix33 = alpha });
        g.DrawImage(bmp, new Rectangle(r.X, (int)(r.Y + dy), r.Width, r.Height), 0, 0, r.Width, r.Height, GraphicsUnit.Pixel, ia);
    }

    /// <summary>Off-screen checks: paint exactly as WM_PAINT does, through Windows' double buffer.</summary>
    public double TestScreenPaint()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        using (var wg = CreateGraphics())
        using (var buf = BufferedGraphicsManager.Current.Allocate(wg, ClientRectangle))
        {
            OnPaint(new PaintEventArgs(buf.Graphics, ClientRectangle));
            buf.Render(wg);
        }
        return sw.Elapsed.TotalMilliseconds;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        using var _t = Perf.T($"paint {e.ClipRectangle.Width}x{e.ClipRectangle.Height}");
        var clip = Rectangle.Intersect(e.ClipRectangle, ClientRectangle);
        EnsureUi();
        if (clip.IsEmpty || !Compose(clip)) return;
        var hdc = e.Graphics.GetHdc();
        try { Dib.Copy(hdc, clip, _frame.Hdc); }
        finally { e.Graphics.ReleaseHdc(hdc); }
    }

    /// <summary>Put one area of the window together in _frame: background, embers, UI layer, fading page.</summary>
    bool Compose(Rectangle clip)
    {
        var sz = ClientSize;
        if (sz.Width < 1 || sz.Height < 1) return false;
        if (_frame == null || _frame.Size != sz) { _frame?.Dispose(); _frame = new Dib(sz.Width, sz.Height); }
        if (PaintBackGdi == null || !PaintBackGdi(_frame, clip))
        {
            using var g = Graphics.FromImage(_frame.Bmp);
            g.SetClip(clip);
            g.CompositingMode = CompositingMode.SourceCopy;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            PaintBack(g, clip);
        }
        if (_uiDib != null) _frame.Over(_uiDib, clip, UiAlpha);
        if (_oldDib != null && _oldAlpha > 0.001f) _frame.Over(_oldDib, clip, _oldAlpha);
        return true;
    }

    /// <summary>Cross-fade from what is on screen now to whatever rebuild() draws (~120 ms).</summary>
    public void CrossFade(Action rebuild, double ms = 120)
    {
        EnsureUi();
        _oldDib?.Dispose();
        _oldDib = _uiDib?.Clone();
        rebuild();
        InvalidateUi(null);
        if (_oldDib == null) return;
        Anim.Run(ms, t => { var k = Anim.EaseOut(t); _oldAlpha = 1 - k; UiAlpha = k; Invalidate(); },
            () => { _oldDib?.Dispose(); _oldDib = null; _oldAlpha = 0; UiAlpha = 1; Invalidate(); });
    }

    // -- input ------------------------------------------------------------------------------
    W HitTest(W w, PointF p)
    {
        if (!w.Visible) return null;
        if (w.ClipKids && !w.B.Contains(p)) return null;
        var inner = p;
        if (w is ScrollView sv) inner = new PointF(p.X, p.Y + sv.Y);
        for (int i = w.Kids.Count - 1; i >= 0; i--)
        {
            var h = HitTest(w.Kids[i], inner);
            if (h != null) return h;
        }
        return (w.Interactive || w.Cursor != null) && w.Enabled && w.HitSelf(p) ? w : null;
    }

    public W At(Point p) => HitTest(Modal ?? (W)Root, Local(Modal, p));
    PointF Local(W top, Point p)
    {
        // modal widgets are never inside a ScrollView, so window and content coordinates agree
        return p;
    }

    /// <summary>Point in the coordinates of w (undo ScrollView shifts).</summary>
    public static PointF ToLocal(W w, Point p) { var s = w.Shift; return new PointF(p.X - s.X, p.Y - s.Y); }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_press != null) { _press.OnDrag(ToLocal(_press, e.Location)); return; }
        var h = At(e.Location);
        SetHover(h);
        Cursor = h?.Cursor ?? (h != null && h.Interactive ? Cursors.Default : Cursors.Default);
        var tip = h?.Tip;
        if (tip != _tipText) { _tipText = tip; _tip.SetToolTip(this, tip ?? ""); }
    }

    void SetHover(W h)
    {
        if (h == _hover) return;
        var old = _hover; _hover = h;
        if (old != null) { old.Hover = false; old.OnLeave(); }
        // a scroll area shows its bar while the mouse is over anything inside it
        foreach (var sv in Walk(Root).OfType<ScrollView>())
        {
            bool over = h != null && h.Within(sv);
            if (sv.Hover != over) { sv.Hover = over; sv.Invalidate(); }
        }
        if (h != null) { h.Hover = true; h.OnEnter(); }
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (_press == null) SetHover(null); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var h = At(e.Location);
        if (h == null && Modal != null) { ModalOutside?.Invoke(); return; }
        if (h == null) { SetFocus(null); OutsideClick?.Invoke(e.Location); return; }
        if (!(h is TextField)) Focus();
        SetFocus(h.Focusable ? h : null);
        OutsideClick?.Invoke(e.Location);
        _press = h; h.Pressed = true; h.Invalidate();
        Capture = true;
        h.OnDown(ToLocal(h, e.Location), e.Button);
    }

    /// <summary>Called for every press, so open menus can close when the press is outside them.</summary>
    public event Action<Point> OutsideClick;
    public Action ModalOutside;

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        var p = _press; _press = null; Capture = false;
        if (p == null) return;
        p.Pressed = false; p.Invalidate();
        var lp = ToLocal(p, e.Location);
        p.OnUp(lp, e.Button);
        if (p.Enabled && p.HitSelf(lp) && p.Host == this && e.Button == MouseButtons.Left) p.OnClick(lp);
        var h = At(e.Location);
        SetHover(h);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        var h = At(e.Location);
        h?.OnDoubleClick(ToLocal(h, e.Location));
        DoubleClicked?.Invoke(e.Location, h);
    }
    public event Action<Point, W> DoubleClicked;

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        for (var w = At(e.Location); w != null; w = w.Parent)
            if (w.OnWheel(e.Delta)) { var h = At(e.Location); SetHover(h); return; }
    }

    public void SetFocus(W w)
    {
        if (FocusedW == w) return;
        var old = FocusedW; FocusedW = w;
        old?.OnFocus(false);
        w?.OnFocus(true);
    }

    protected override bool IsInputKey(Keys k) => true;

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (FocusedW != null && FocusedW.Shown && FocusedW.OnKeyUp(e)) { e.Handled = true; e.SuppressKeyPress = true; }
    }

    /// <summary>Parts of the window that Windows should treat as its frame (title-bar drag, resize edges).</summary>
    public Func<Point, bool> OnHitCaption;
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x84 && OnHitCaption != null)
        {
            var p = PointToClient(new Point(unchecked((short)(long)m.LParam), unchecked((short)((long)m.LParam >> 16))));
            if (OnHitCaption(p)) { m.Result = (IntPtr)(-1); return; }   // HTTRANSPARENT: the window decides
        }
        base.WndProc(ref m);
    }
    public void KeyFallbackEsc() => KeyFallback(new KeyEventArgs(Keys.Escape));

    /// <summary>Repaint just these small areas straight to the screen (embers), without a full paint.</summary>
    public void PaintRects(List<Rectangle> rects)
    {
        if (rects.Count == 0 || !IsHandleCreated || !Visible) return;
        // (never Invalidate() these: Windows merges scattered spots into one near-full-window paint)
        EnsureUi();
        if (_uiDib == null) return;
        var hdc = Dib.GetDC(Handle);
        try
        {
            foreach (var r0 in rects)
            {
                var r = Rectangle.Intersect(r0, ClientRectangle);
                if (r.Width <= 0 || r.Height <= 0 || !Compose(r)) continue;
                Dib.Copy(hdc, r, _frame.Hdc);
            }
        }
        finally { Dib.ReleaseDC(Handle, hdc); }
    }

    public Func<KeyEventArgs, bool> KeyFallback = _ => false;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (FocusedW != null && FocusedW.Shown && FocusedW.OnKey(e)) { e.Handled = true; e.SuppressKeyPress = true; return; }
        if (KeyFallback(e)) { e.Handled = true; e.SuppressKeyPress = true; }
    }

    /// <summary>Draw the whole surface into g, as on screen (used by the off-screen checks).</summary>
    public void RenderTo(Graphics g)
    {
        EnsureUi();
        var r = ClientRectangle;
        if (!Compose(r)) return;
        g.DrawImage(_frame.Bmp, r, r, GraphicsUnit.Pixel);
        foreach (Control c in Controls)
            if (c.Visible)
            {
                using var b = new Bitmap(c.Width, c.Height);
                c.DrawToBitmap(b, new Rectangle(Point.Empty, c.Size));
                g.DrawImage(b, c.Location);
            }
    }

    // -- used by the off-screen checks (--shot) to press things without a real mouse ----------
    public void TestMove(Point p) => OnMouseMove(new MouseEventArgs(MouseButtons.None, 0, p.X, p.Y, 0));
    public void TestClick(Point p) { TestMove(p); OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0)); OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0)); }
    public void TestDoubleClick(Point p) { TestClick(p); OnMouseDoubleClick(new MouseEventArgs(MouseButtons.Left, 2, p.X, p.Y, 0)); }
    public void TestDrag(Point a, Point b) { TestMove(a); OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, a.X, a.Y, 0)); OnMouseMove(new MouseEventArgs(MouseButtons.Left, 0, b.X, b.Y, 0)); OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, b.X, b.Y, 0)); }
    public void TestWheel(Point p, int delta) => OnMouseWheel(new MouseEventArgs(MouseButtons.None, 0, p.X, p.Y, delta));
    public void TestKey(Keys k) => OnKeyDown(new KeyEventArgs(k));

    /// <summary>Forget the widgets under the mouse (after the tree was rebuilt).</summary>
    public void Rebuilt()
    {
        if (_hover != null && !_hover.Within(Root)) _hover = null;
        if (_press != null && !_press.Within(Root)) { _press = null; Capture = false; }
        if (FocusedW != null && !FocusedW.Within(Root)) FocusedW = null;
        var p = PointToClient(MousePosition);
        if (ClientRectangle.Contains(p)) SetHover(At(p));
        SyncBoxes();
        InvalidateUi(null);
    }
}
