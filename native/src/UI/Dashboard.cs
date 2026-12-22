// The main window: frameless with Windows' own move/resize/snap, a top bar (menu, home link, profile
// pill, window buttons), banners, the five pages, cards that open over the page, and toasts.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using ThreadPool = System.Threading.ThreadPool;
using System.Windows.Forms;
using Hades.App;

namespace Hades.UI;

public abstract class Page
{
    public abstract string Title { get; }
    /// <summary>Build the page's widgets into root inside area; returns the content height used.</summary>
    public abstract float Build(Dashboard d, W root, RectangleF area);
    public virtual bool Scrolls => true;
    public virtual void Leave() { }
}

/// <summary>Builds a card: children go inside with padding; End() fixes the card's height.</summary>
public sealed class CardB
{
    public readonly CardW Card;
    public readonly Col C;
    readonly float _padY;
    public CardB(W parent, float x, float y, float w, float padX = 18, float padY = 16)
    {
        Card = parent.Add(new CardW { B = new RectangleF(x, y, w, 10) });
        _padY = Th.D(padY);
        C = new Col(x + Th.D(padX), y + _padY, w - Th.D(padX) * 2, 10);
    }
    public float W => C.W;
    public T Add<T>(T w) where T : W => Card.Add(w);
    public RectangleF Next(float h) => C.Next(h);
    public void H2(string t) { Add(new H2(t) { B = C.Next(Th.D(16)) }); }
    public float Hint(string t, float after = 16)
    {
        var l = new Label(t, Th.F(14), Th.Muted, wrap: true);
        var h = l.HeightFor(C.W);
        l.B = new RectangleF(C.X, C.Y, C.W, h);
        Add(l);
        C.Y += h + Th.D(after);
        return h;
    }
    public float End() { Card.B.Height = C.Y - C.Gap - Card.B.Y + _padY; return Card.B.Bottom; }
}

/// <summary>A dimmed backdrop with a card on it; fades and rises in (~160 ms).</summary>
public sealed class ModalW : W
{
    public float Fade = 1;
    public CardW Card;
    public Action OnClose;
    public bool DimClose = true;
    public override bool Interactive => true;
    public override bool HitSelf(PointF p) => true;
    public override void OnClick(PointF p) { if (DimClose && !Card.B.Contains(p)) OnClose?.Invoke(); }
    public override void Paint(Graphics g) { using var b = new SolidBrush(Color.FromArgb((int)(184 * Fade), 5, 5, 7)); g.FillRectangle(b, B); }
}

public sealed class Toast : W
{
    public string Text; public bool Err; public float Alpha;
    public override void Paint(Graphics g)
    {
        if (Alpha <= 0.01f || string.IsNullOrEmpty(Text)) return;
        int a = (int)(255 * Alpha);
        Th.Box(g, B, Th.D(8), Color.FromArgb(a, Th.PanelSolid), Th.A(Err ? Th.Accent : Th.LineStrong, Err ? a : (int)(41 * Alpha)));
        Th.Str(g, Text, Th.F(14), Th.A(Th.Text, a), RectangleF.Inflate(B, -Th.D(14), 0));
    }
}

public sealed class Dashboard : Form
{
    public readonly HadesApp App;
    public readonly Surface S;
    public readonly Backdrop Back;
    public readonly Core Core;
    public string PageName = "home";
    readonly Dictionary<string, Page> _pages;
    public List<Macro> Macros = new();
    public object OpenMacro;          // "new" or a slot number, for the Macros page
    public string ScrollTo;           // an anchor on the next page, like "dpi-levels"
    readonly Timer _status = new() { Interval = 3000 }, _dpi = new() { Interval = 700 }, _toastT = new() { Interval = 2600 }, _tidy = new() { Interval = 3000 };
    bool _vendor;
    ScrollView _main;
    readonly Toast _toast = new();
    IconBtn _menuBtn;
    W _pill;
    Popup _menuPop, _pillPop;
    public new ModalW Modal;
    public Func<KeyEventArgs, bool> ModalKey;
    Color _glow = Th.Accent;
    public Color Glow => _glow;
    public event Action DpiFollowed;
    bool _rebuildWanted;
    public LightDraft Draft;
    public Func<KeyEventArgs, bool> PageKey;

    static readonly Dictionary<string, string> Names = new() { ["home"] = "", ["buttons"] = "Buttons", ["macros"] = "Macros", ["lighting"] = "Lighting", ["settings"] = "Settings" };

    public Dashboard(HadesApp app)
    {
        App = app; Core = app.Core;
        Text = "Hades Control";
        Icon = Art.AppIcon();
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Th.Bg;
        KeyPreview = true;
        Th.SetScale(Win.Scale());                       // the screen under the mouse, where the window opens
        var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
        ClientSize = new Size(Math.Min((int)Th.D(1280), (int)(wa.Width * 0.88)), Math.Min((int)Th.D(800), (int)(wa.Height * 0.92)));
        MinimumSize = new Size(Math.Min((int)Th.D(1000), wa.Width), Math.Min((int)Th.D(620), wa.Height));
        S = new Surface { Dock = DockStyle.Fill };
        Controls.Add(S);
        Back = new Backdrop(S, glow: true, embers: true);
        Back.Published = c => _glow = c;
        S.OnScrolled += _ => SyncStage();
        _pages = new()
        {
            ["home"] = new HomePage(), ["buttons"] = new ButtonsPage(), ["macros"] = new MacrosPage(),
            ["lighting"] = new LightingPage(), ["settings"] = new SettingsPage(),
        };
        S.KeyFallback = Key;
        S.OnHitCaption = p => HitFrame(p) != HTCLIENT;
        _status.Tick += (_, _) => Poll();
        _dpi.Tick += (_, _) => { if (WindowState != FormWindowState.Minimized) App.FollowDpiOnce(); };
        _toastT.Tick += (_, _) => { _toastT.Stop(); S.Anim.Run(200, t => { _toast.Alpha = 1 - t; _toast.Invalidate(); }); };
        _tidy.Tick += (_, _) => { _tidy.Stop(); Art.DropOriginals(); if (GC.GetTotalMemory(false) > 14 << 20) GC.Collect(); };
        App.Changed += OnChanged;
        App.DpiFollowed += OnDpi;
        Resize += (_, _) => { if (WindowState != FormWindowState.Minimized) Rebuild(); Back.Kick(); };
        Macros = Core.Macros();
        SyncGlow();
        Rebuild();
        Poll();
        _status.Start(); _dpi.Start();
    }

    void OnDpi() => DpiFollowed?.Invoke();

    void OnChanged()
    {
        if (IsDisposed) return;
        using var _t = Perf.T("app changed (macros + glow + rebuild)");
        Macros = Core.Macros();
        SyncGlow();
        Rebuild();
    }

    void SyncGlow()
    {
        Lighting lt;
        lock (Core.Lock) lt = Core.Active.Lighting.Clone();
        Back.SetLighting(lt, Core.Effects, App.Timing, App.Settings.AnimateBg);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        App.Changed -= OnChanged;
        App.DpiFollowed -= OnDpi;
        _status.Dispose(); _dpi.Dispose(); _toastT.Dispose(); _tidy.Dispose();
        Back.Dispose();
        foreach (var p in _pages.Values) p.Leave();
        base.OnFormClosed(e);
    }

    // -- frame: no title bar, but Windows still moves, resizes, snaps and shadows the window ---
    const int WM_NCCALCSIZE = 0x83, WM_NCHITTEST = 0x84, HTCLIENT = 1, HTCAPTION = 2;
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct MARGINS { public int l, r, t, b; }
    [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref MARGINS m);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        var m = new MARGINS { l = 0, r = 0, t = 1, b = 0 };
        DwmExtendFrameIntoClientArea(Handle, ref m);
        Win.Round(Handle);
        SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x27);   // SWP_FRAMECHANGED | NOMOVE | NOSIZE | NOZORDER
    }
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Win.WM_DPICHANGED)
        {
            var (sc, rect) = Win.DpiChanged(m);
            Th.SetScale(sc);
            var wa = Screen.FromRectangle(rect).WorkingArea;
            MinimumSize = new Size(Math.Min((int)Th.D(1000), wa.Width), Math.Min((int)Th.D(620), wa.Height));
            Bounds = rect;
            Rebuild();
            m.Result = IntPtr.Zero;
            return;
        }
        if (m.Msg == WM_NCCALCSIZE && m.WParam != IntPtr.Zero)
        {
            if (WindowState == FormWindowState.Maximized)
            {
                // a maximized window hangs over the screen edge by the frame width: keep the content on screen
                var r = (RECT)Marshal.PtrToStructure(m.LParam, typeof(RECT));
                int f = SystemInformation.FrameBorderSize.Width + 4;
                r.L += f; r.T += f; r.R -= f; r.B -= f;
                Marshal.StructureToPtr(r, m.LParam, false);
            }
            m.Result = IntPtr.Zero;
            return;
        }
        if (m.Msg == WM_NCHITTEST)
        {
            var p = PointToClient(new Point(unchecked((short)(long)m.LParam), unchecked((short)((long)m.LParam >> 16))));
            m.Result = (IntPtr)HitFrame(p);
            return;
        }
        base.WndProc(ref m);
    }

    int HitFrame(Point p)
    {
        int b = (int)Th.D(6);
        if (WindowState != FormWindowState.Maximized)
        {
            bool l = p.X < b, r = p.X >= ClientSize.Width - b, t = p.Y < b, bt = p.Y >= ClientSize.Height - b;
            if (t && l) return 13; if (t && r) return 14; if (bt && l) return 16; if (bt && r) return 17;
            if (l) return 10; if (r) return 11; if (t) return 12; if (bt) return 15;
        }
        return Caption(p) ? HTCAPTION : HTCLIENT;
    }

    /// <summary>The empty parts of the top bar move the window.</summary>
    bool Caption(Point p)
    {
        if (p.Y >= Th.D(46)) return false;
        if (Modal != null) return false;
        var w = S.At(p);
        return w == null;
    }

    // -- building -----------------------------------------------------------------------------
    public void Rebuild()
    {
        if (ClientSize.Width < 50) return;
        if (ActiveControl is TextBox tb && tb.Focused) { _rebuildWanted = true; tb.LostFocus -= LateRebuild; tb.LostFocus += LateRebuild; return; }
        _rebuildWanted = false;
        using var _t = Perf.T("rebuild " + PageName);
        Th.SweepCards();
        var keepY = _main?.Y ?? 0;
        DpiFollowed = null;                       // the old page's sliders are gone
        PageKey = null;
        var modal = Modal;
        var root = S.Root;
        root.Clear();
        _menuPop = _pillPop = null;
        BuildTopBar(root);
        BuildPage(root, keepY);
        if (modal != null) { root.Add(modal); }
        _toast.B = ToastRect();
        root.Add(_toast);
        S.Modal = modal;
        S.Rebuilt();
        SyncStage();
        _tidy.Stop(); _tidy.Start();
    }

    /// <summary>Tell the background where the mouse picture is, so its shadow and glow go there.</summary>
    void SyncStage()
    {
        var m = Surface.Walk(S.Root).OfType<MouseStage>().FirstOrDefault();
        var r = m?.Picture ?? Rectangle.Empty;
        if (m != null) r.Offset(0, -(int)Math.Round(_main.Y));
        Back.SetStage(r);
    }

    void LateRebuild(object s, EventArgs e) { ((Control)s).LostFocus -= LateRebuild; if (_rebuildWanted) BeginInvoke(new Action(Rebuild)); }

    RectangleF ToastRect()
    {
        var sz = Th.Measure(_toast.Text ?? "", Th.F(14));
        float w = sz.Width + Th.D(30), h = Th.D(40);
        return new RectangleF(ClientSize.Width - Th.D(18) - w, ClientSize.Height - Th.D(18) - h, w, h);
    }

    public void Toast(string msg, bool err = false)
    {
        _toast.Text = msg; _toast.Err = err; _toast.Alpha = 1;
        var old = _toast.B;
        _toast.B = ToastRect();
        S.InvalidateUi(RectangleF.Union(old, _toast.B));
        _toastT.Stop(); _toastT.Start();
    }

    /// <summary>Show an error from a Core call; true if it went through.</summary>
    public bool Ok(Result r) { if (!r.Ok) Toast(r.Error ?? "Something went wrong", true); return r.Ok; }

    void BuildTopBar(W root)
    {
        float h = Th.D(46);
        root.Add(new Canvas((g, r) =>
        {
            using var br = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2), Color.FromArgb(217, 8, 8, 10), Color.FromArgb(89, 8, 8, 10), 90f);
            g.FillRectangle(br, r);
            using var line = new Pen(Color.FromArgb(13, 255, 255, 255));
            g.DrawLine(line, r.X, r.Bottom - 1, r.Right, r.Bottom - 1);
        }) { B = new RectangleF(0, 0, ClientSize.Width, h) });
        _menuBtn = root.Add(new IconBtn((g, r, c) => Glyph.Burger(g, RectangleF.Inflate(r, -Th.D(8), -Th.D(8)), c), ToggleMenu, "Menu")
        { B = new RectangleF(Th.D(8), (h - Th.D(34)) / 2, Th.D(34), Th.D(34)) });
        var title = "Hades Control";
        float tw = Th.Measure(title, Th.F(14, true)).Width;
        var home = root.Add(new HomeLink(title) { B = new RectangleF(Th.D(50), (h - Th.D(30)) / 2, tw + Th.D(48), Th.D(30)) });
        home.Click = () => Go("home");
        var pn = Names[PageName];
        if (pn != "") root.Add(new Label("/ " + pn, Th.F(14), Th.Muted) { B = new RectangleF(home.B.Right + Th.D(2), 0, Th.D(120), h) });

        // profile pill in the middle
        string name; lock (Core.Lock) name = Core.Active.Name;
        float pw = Math.Min(Th.D(320), Th.Measure(name, Th.F(14, true)).Width + Th.D(62));
        _pill = root.Add(new Pill(this, name) { B = new RectangleF((ClientSize.Width - pw) / 2, (h - Th.D(30)) / 2, pw, Th.D(30)) });

        // window buttons
        float bw = Th.D(46);
        float x = ClientSize.Width - bw * 3;
        root.Add(new WinBtn(0, () => WindowState = FormWindowState.Minimized) { B = new RectangleF(x, 0, bw, h), Tip = "Minimize" });
        root.Add(new WinBtn(1, () => WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized) { B = new RectangleF(x + bw, 0, bw, h), Tip = "Maximize" });
        root.Add(new WinBtn(2, Close) { B = new RectangleF(x + bw * 2, 0, bw, h), Tip = "Close to tray" });
    }

    void BuildPage(W root, float keepY)
    {
        var page = _pages[PageName];
        float top = Th.D(46);
        var area = new RectangleF(0, top, ClientSize.Width, ClientSize.Height - top);
        float padX = Th.D(22), padT = Th.D(18), padB = Th.D(28);
        float maxW = Th.D(1000);
        float w = page.Scrolls ? Math.Min(maxW, area.Width - padX * 2) : area.Width - padX * 2;
        float x = (area.Width - w) / 2;
        _main = root.Add(new ScrollView { B = area });
        float y = top + padT;
        // banners
        float bw = Math.Min(maxW, area.Width - padX * 2), bx = (area.Width - bw) / 2;
        if (_vendor) y = Banner(_main, bx, y, bw, "The MeeTion app is open. Changes won't reach the mouse until it's closed.", "Close MeeTion app", false, () =>
        {
            Services.CloseVendor(); Poll();
        });
        if (!App.Settings.FirstWriteOk) y = Banner(_main, bx, y, bw, "Hades Control hasn't changed your mouse yet. When you're ready, it will send your current profile.", "Start using Hades Control", true, () =>
        {
            Ok(App.SetSetting("first_write_ok", true));
        });
        var rect = page.Scrolls ? new RectangleF(x, y, w, 0) : new RectangleF(x, y, w, area.Bottom - padB - y + Th.D(10));
        float used = page.Build(this, _main, rect);
        _main.ContentH = page.Scrolls ? (y + used + padB - top) : area.Height;
        _main.Y = Math.Min(keepY, _main.Max);
        if (ScrollTo != null)
        {
            var anchor = Surface.Walk(_main).FirstOrDefault(k => (k as CardW)?.Tip == ScrollTo);
            ScrollTo = null;
            if (anchor != null) _main.Y = Math.Min(_main.Max, anchor.B.Top - top - Th.D(10));
        }
    }

    float Banner(W parent, float x, float y, float w, string text, string btn, bool primary, Action act)
    {
        var b = new Btn(btn, act, primary ? BtnKind.Primary : BtnKind.Normal, small: true);
        float bwid = b.PrefW;
        var l = new Label(text, Th.F(14), Th.Hex("#f2d29b"), wrap: true);
        float lh = l.HeightFor(w - bwid - Th.D(40));
        float h = Math.Max(Th.D(40), lh + Th.D(18));
        parent.Add(new Canvas((g, r) => Th.Box(g, r, Th.D(12), Color.FromArgb(235, 58, 42, 18), Th.Hex("#6b4a17"))) { B = new RectangleF(x, y, w, h) });
        l.B = new RectangleF(x + Th.D(14), y + (h - lh) / 2, w - bwid - Th.D(40), lh);
        parent.Add(l);
        b.B = new RectangleF(x + w - Th.D(14) - bwid, y + (h - b.PrefH) / 2, bwid, b.PrefH);
        parent.Add(b);
        return y + h + Th.D(12);
    }

    public void Go(string page, string anchor = null)
    {
        if (!_pages.ContainsKey(page)) return;
        CloseMenus();
        if (page == PageName && anchor == null) return;
        _pages[PageName].Leave();
        PageName = page; ScrollTo = anchor;
        if (_main != null) _main.Y = 0;
        S.CrossFade(() => { Rebuild(); _main.Y = Math.Min(_main.Y, _main.Max); SyncStage(); });
    }

    // -- menus ---------------------------------------------------------------------------------
    void CloseMenus() { _menuPop?.Close(); _pillPop?.Close(); _menuPop = _pillPop = null; }

    void ToggleMenu()
    {
        if (_menuPop?.Parent != null) { _menuPop.Close(); _menuPop = null; return; }
        _pillPop?.Close();
        var items = new[] { ("home", "Home"), ("buttons", "Buttons"), ("macros", "Macros"), ("lighting", "Lighting"), ("settings", "Settings") }
            .Select(x => new MenuItemW(x.Item2, x.Item1 == PageName, () => Go(x.Item1))).ToList();
        _menuPop = Popup.Show(_menuBtn, items, Th.D(220), rowH: 38);
        _menuBtn.Active = true;
        _menuPop.Closed = () => { _menuBtn.Active = false; _menuBtn.Invalidate(); };
    }

    public void TogglePill()
    {
        if (_pillPop?.Parent != null) { _pillPop.Close(); _pillPop = null; return; }
        _menuPop?.Close();
        List<MenuItemW> items;
        lock (Core.Lock)
            items = Core.St.Profiles.Select(p =>
            {
                var pid = p.Id;
                return new MenuItemW(p.Name, p.Id == Core.St.ActiveId, () => Ok(Core.SelectProfile(pid)), p.Id == Core.St.NormalId ? "Default" : null);
            }).ToList();
        _pillPop = Popup.Show(_pill, items, Th.D(260), alignCenter: true, maxRows: 5, yOff: 8);
    }

    bool Key(KeyEventArgs e)
    {
        if (ColourPicker.Current != null)
        {
            if (e.KeyCode == Keys.Escape) { ColourPicker.Current.Finish(false); return true; }
            if (e.KeyCode == Keys.Enter) { ColourPicker.Current.Finish(true); return true; }
        }
        if (Modal == null && PageKey != null && PageKey(e)) return true;
        if (Modal != null && ModalKey != null && ModalKey(e)) return true;
        if (e.KeyCode != Keys.Escape) return false;
        if (Modal != null) { Modal.OnClose?.Invoke(); return true; }
        CloseMenus();
        return true;
    }

    // -- cards over the page -------------------------------------------------------------------
    /// <summary>Open a card over the page. build fills the card (x, y, width) and returns its height.</summary>
    public ModalW ShowModal(Func<CardW, float, float, float, float> build, float width = 600, bool top = true, Action onClose = null)
    {
        CloseModal(instant: true);
        var m = new ModalW { B = new RectangleF(0, 0, ClientSize.Width, ClientSize.Height) };
        float w = Math.Min(Th.D(width), ClientSize.Width - Th.D(48));
        float x = (ClientSize.Width - w) / 2;
        float y = top ? Math.Max(Th.D(40), ClientSize.Height * 0.09f) : ClientSize.Height * 0.12f + Th.D(12);
        var card = m.Add(new CardW { Strong = true, B = new RectangleF(x, y, w, 10) });
        card.FadeBy = () => m.Fade;
        m.Card = card;
        float h = build(card, x, y, w);
        card.B.Height = h;
        m.OnClose = () => { onClose?.Invoke(); CloseModal(); };
        Modal = m;
        S.Root.Kids.Remove(_toast);
        S.Root.Add(m);
        S.Root.Add(_toast);
        S.Modal = m;
        CloseMenus();
        S.Rebuilt();
        m.Fade = 0;
        S.Anim.Run(160, t => { m.Fade = Anim.EaseOut(t); S.InvalidateUi(null); });
        return m;
    }

    /// <summary>Rebuild the open card's contents (after a choice inside it changed).</summary>
    public void RefreshModal(Func<CardW, float, float, float, float> build)
    {
        if (Modal == null) return;
        var card = Modal.Card;
        card.Clear();
        float h = build(card, card.B.X, card.B.Y, card.B.Width);
        card.B.Height = h;
        S.Rebuilt();
    }

    public void CloseModal(bool instant = false)
    {
        var m = Modal;
        if (m == null) return;
        Modal = null;
        ModalKey = null;
        S.Modal = null;
        if (instant) { S.Root.Kids.Remove(m); m.Detach(); S.Rebuilt(); return; }
        foreach (var tf in Surface.Walk(m).OfType<TextField>()) tf.Box.Visible = false;
        S.Anim.Run(100, t => { m.Fade = 1 - t; S.InvalidateUi(null); }, () => { S.Root.Kids.Remove(m); m.Detach(); S.Rebuilt(); });
        S.Rebuilt();
    }

    // -- status --------------------------------------------------------------------------------
    void Poll()
    {
        // looking for the MeeTion app scans every process: do it off the window thread
        ThreadPool.QueueUserWorkItem(_ =>
        {
            bool v = Services.VendorRunning();
            App.Post(() =>
            {
                if (IsDisposed) return;
                if (v != _vendor) { _vendor = v; Rebuild(); }
                else _pill?.Invalidate();
            });
        });
    }

    // -- small top-bar widgets -----------------------------------------------------------------
    sealed class HomeLink : W
    {
        readonly string _t; public Action Click;
        public HomeLink(string t) { _t = t; Cursor = Cursors.Hand; Tip = "Home"; }
        public override bool Interactive => true;
        public override void OnClick(PointF p) => Click?.Invoke();
        public override void Paint(Graphics g)
        {
            if (Hover) Th.Fill(g, B, Th.D(8), Th.Panel2);
            g.DrawImage(Art.Get("logo.png"), new RectangleF(B.X + Th.D(8), B.Y + (B.Height - Th.D(19)) / 2, Th.D(22), Th.D(19)));
            Th.Str(g, _t, Th.F(14, true), Th.Text, new RectangleF(B.X + Th.D(40), B.Y, B.Width - Th.D(40), B.Height));
        }
    }

    sealed class Pill : W
    {
        readonly Dashboard _d; readonly string _name;
        public Pill(Dashboard d, string name) { _d = d; _name = name; Cursor = Cursors.Hand; }
        public override bool Interactive => true;
        public override void OnClick(PointF p) => _d.TogglePill();
        public override void Paint(Graphics g)
        {
            bool open = _d._pillPop?.Parent != null;
            Th.Box(g, B, B.Height / 2, Color.FromArgb(15, 255, 255, 255), Hover || open ? Th.Accent : Th.LineStrong);
            var present = _d.App.Present;
            Tip = present ? (_d.App.Settings.EffectiveDryRun ? "Mouse connected (test mode)" : "Mouse connected") : "Mouse not found";
            Th.Dot(g, new PointF(B.X + Th.D(17.5f), B.Y + B.Height / 2), Th.D(3.5f), present ? Th.Ok : Th.Warn);
            Th.Str(g, _name, Th.F(14, true), Th.Text, new RectangleF(B.X + Th.D(30), B.Y, B.Width - Th.D(56), B.Height));
            Glyph.Chevron(g, new PointF(B.Right - Th.D(19), B.Y + B.Height / 2), Th.D(3.5f), Th.Text);
        }
    }

    sealed class WinBtn : W
    {
        readonly int _kind; readonly Action _click;
        public WinBtn(int kind, Action click) { _kind = kind; _click = click; }
        public override bool Interactive => true;
        public override void OnClick(PointF p) => _click();
        public override void Paint(Graphics g)
        {
            if (Hover) { using var b = new SolidBrush(_kind == 2 ? Th.Hex("#c42b1c") : Color.FromArgb(20, 255, 255, 255)); g.FillRectangle(b, B); }
            var c = Hover ? (_kind == 2 ? Color.White : Th.Text) : Th.Muted;
            var m = new PointF(B.X + B.Width / 2, B.Y + B.Height / 2);
            var sm = g.SmoothingMode;
            g.SmoothingMode = _kind == 2 ? SmoothingMode.AntiAlias : SmoothingMode.None;
            if (_kind == 0) Glyph.Minus(g, m, Th.D(5), c);
            else if (_kind == 1) Glyph.Square(g, m, Th.D(4.5f), c);
            else Glyph.Cross(g, m, Th.D(4.5f), c);
            g.SmoothingMode = sm;
        }
    }
}
