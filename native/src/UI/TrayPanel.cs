// The quick panel above the tray: profiles, DPI, polling rate and a button to open the dashboard.
// Opens with a fade and a short slide up (~160 ms), closes faster (~100 ms); closes when it loses focus.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Hades.App;

namespace Hades.UI;

public sealed class TrayPanel : Form
{
    const int CssW = 320, CssH = 440;
    readonly HadesApp _app;
    readonly Surface _s;
    readonly Backdrop _back;
    readonly Timer _status = new() { Interval = 3000 }, _dpi = new() { Interval = 700 };
    readonly Stopwatch _clock = Stopwatch.StartNew();
    double _hiddenAt = -10;
    bool _shown, _closing;
    Point _home;
    DpiControl _dpiCtl;
    Canvas _dot;

    public TrayPanel(HadesApp app)
    {
        _app = app;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Th.Bg;
        KeyPreview = true;
        Text = "Hades Control";
        ClientSize = new Size((int)Th.D(CssW), (int)Th.D(CssH));
        _s = new Surface { Dock = DockStyle.Fill };
        Controls.Add(_s);
        _back = new Backdrop(_s, glow: false, embers: false);
        _s.KeyFallback = e => { if (e.KeyCode == Keys.Escape) { HideAnimated(); return true; } return false; };
        _status.Tick += (_, _) => { _dot?.Invalidate(); };
        _dpi.Tick += (_, _) => _app.FollowDpiOnce();
        _app.Changed += OnChanged;
        _app.DpiFollowed += () => { if (Visible) _dpiCtl?.Follow(); };
        Build();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x80;          // WS_EX_TOOLWINDOW: no taskbar button, no Alt+Tab entry
            cp.ClassStyle |= 0x20000;    // CS_DROPSHADOW
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => false;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Win.Round(Handle, border: Color.FromArgb(58, 56, 58));
    }

    void OnChanged() { if (Visible && !_closing) Build(); }

    void Build()
    {
        var root = _s.Root;
        root.Clear();
        var core = _app.Core;
        float pad = Th.D(14), w = ClientSize.Width - pad * 2;
        var col = new Col(pad, pad, w, 14);

        // head: logo, name, mouse status dot
        var head = col.Next(Th.D(24));
        root.Add(new Canvas((g, r) => g.DrawImage(Art.Get("logo.png"), new RectangleF(r.X, r.Y + Th.D(1), Th.D(22), Th.D(22) * 42 / 48f))) { B = head });
        root.Add(new Label("Hades Control", Th.F(14, true)) { B = new RectangleF(head.X + Th.D(32), head.Y, w - Th.D(60), head.Height) });
        _dot = root.Add(new Canvas((g, r) => Th.Dot(g, new PointF(r.X + r.Width / 2, r.Y + r.Height / 2), Th.D(4), _app.Present ? Th.Ok : Th.Warn))
        { B = new RectangleF(head.Right - Th.D(12), head.Y, Th.D(12), head.Height) });
        _dot.Tip = _app.Present ? (_app.Settings.EffectiveDryRun ? "Mouse connected (test mode)" : "Mouse connected") : "Mouse not found";

        // bottom: the button, and the first-run hint above it
        float btnH = Th.D(34);
        var openR = new RectangleF(pad, ClientSize.Height - pad - btnH, w, btnH);
        root.Add(new Btn("Open Hades Control", () => _app.OpenMain(), BtnKind.Primary) { B = openR });
        float bodyBottom = openR.Top - Th.D(14);
        if (!_app.Settings.FirstWriteOk)
        {
            var hint = new Label("Open Hades Control once to confirm before it changes your mouse.", Th.F(14), Th.Muted, wrap: true);
            float hh = hint.HeightFor(w);
            hint.B = new RectangleF(pad, bodyBottom - hh, w, hh);
            root.Add(hint);
            bodyBottom = hint.B.Top - Th.D(14);
        }

        // the middle scrolls if it ever runs out of room, so the button always stays in view
        var body = root.Add(new ScrollView { B = new RectangleF(0, col.Y, ClientSize.Width, bodyBottom - col.Y) });
        var c = new Col(pad, col.Y, w, 14);
        body.Add(new H2("Profile") { B = c.Next(Th.D(16)) });
        var chips = new System.Collections.Generic.List<(W, float, float)>();
        lock (core.Lock)
            foreach (var p in core.St.Profiles)
            {
                var pid = p.Id;
                var ch = new Chip(p.Name, p.Id == core.St.ActiveId, () => core.SelectProfile(pid));
                body.Add(ch);
                chips.Add((ch, ch.PrefW, ch.PrefH));
            }
        float chH = Flow.Place(chips, new RectangleF(c.X, c.Y, w, 0), Th.D(6));
        c.Skip(chH + c.Gap);
        body.Add(new H2("DPI") { B = c.Next(Th.D(16)) });
        _dpiCtl = new DpiControl(core);
        c.Skip(_dpiCtl.Place(body, new RectangleF(c.X, c.Y, w, 0)) + c.Gap);
        body.Add(new H2("Polling rate") { B = c.Next(Th.D(16)) });
        var poll = new PollingControl(core);
        c.Skip(poll.Place(body, new RectangleF(c.X, c.Y, w, 0)));
        body.ContentH = c.Y - body.B.Top;
        _s.Rebuilt();
    }

    // -- showing and hiding -----------------------------------------------------------------
    public void Toggle()
    {
        if (_shown) { HideAnimated(); return; }
        if (_clock.Elapsed.TotalSeconds - _hiddenAt < 0.3) return;     // this tray click already closed it
        ShowAnimated();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Win.WM_DPICHANGED) { m.Result = IntPtr.Zero; return; }   // the panel sizes itself for the screen it opens on
        base.WndProc(ref m);
    }

    void Place()
    {
        Th.SetScale(Win.Scale());
        ClientSize = new Size((int)Th.D(CssW), (int)Th.D(CssH));
        var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
        int x = wa.Right - Width - (int)Th.D(12), y = wa.Bottom - Height - (int)Th.D(12);
        _home = new Point(x, y);
    }

    public void ShowAnimated()
    {
        Place();
        _closing = false;
        _shown = true;
        Build();
        int slide = (int)Th.D(12);
        Opacity = 0;
        Location = new Point(_home.X, _home.Y + slide);
        Show();
        Activate();
        Win.SetForegroundWindow(Handle);
        _s.Focus();
        _status.Start(); _dpi.Start();
        _app.FollowDpiOnce();
        _s.Anim.Run(160, t =>
        {
            float k = Anim.EaseOut(t);
            Opacity = k;
            Location = new Point(_home.X, _home.Y + (int)Math.Round(slide * (1 - k)));
        });
    }

    /// <summary>For the off-screen checks: shown far away from every screen, no animation, no focus.</summary>
    public void ShowOffscreen()
    {
        _shown = true;
        Th.SetScale(Win.Scale());
        ClientSize = new Size((int)Th.D(CssW), (int)Th.D(CssH));
        Build();
        Opacity = 1; Location = new Point(-6000, -6000);
        Show();
    }

    public void HideAnimated()
    {
        if (!_shown) return;
        _shown = false;
        _closing = true;
        _hiddenAt = _clock.Elapsed.TotalSeconds;
        _status.Stop(); _dpi.Stop();
        int slide = (int)Th.D(8);
        var from = Location;
        _s.Anim.Run(100, t =>
        {
            Opacity = 1 - t;
            Location = new Point(from.X, from.Y + (int)Math.Round(slide * t));
        }, () => { if (!_shown) { Hide(); _closing = false; _s.DropBuffers(); _app.FreeMemorySoon(); } });
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (_app.Headless) return;
        HideAnimated();                  // clicked somewhere else
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _app.Changed -= OnChanged;
        _status.Dispose(); _dpi.Dispose(); _back.Dispose();
        base.OnFormClosing(e);
    }
}
