// The window background: the pre-rendered picture, the coloured glow that follows the mouse lighting,
// and the embers rising from it. Port of ui/js/embers.js; the moving parts repaint only their own spots.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;

namespace Hades.UI;

/// <summary>Which colour the glow shows and how it steps through the lighting's colours.</summary>
public sealed class GlowState
{
    public bool Animate = true;
    public string Mode = "colors";            // colors | rainbow | off | still
    public List<double[]> List = new() { new double[] { 232, 70, 44 } };
    public double[] Cur = { 232, 70, 44 };
    public int Idx; public double Held, Hold = 4, Hue = 24, T0;
    string _sig;
    static readonly double[] Off = { 70, 70, 78 }, Theme = { 232, 70, 44 };

    /// <summary>Returns true when the new lighting restarts the sequence (the mouse starts over too).</summary>
    public bool Set(Lighting lt, IReadOnlyList<Effect> effects, LightTiming timing, double now)
    {
        var e = lt != null && lt.Effect >= 0 && lt.Effect < effects.Count ? effects[lt.Effect] : null;
        var sig = lt == null ? "" : Json.Write(ProfileData.ProfileJson(new Profile { Lighting = lt }));
        bool restart = _sig != null && _sig != sig;
        _sig = sig;
        Hold = Math.Max(0.08, e == null ? 2 : LightTiming.HoldSeconds(e, lt.Speed, timing?.For(lt.Effect)));
        Hue = 360 / (Hold * 8);
        if (!Animate) { Mode = "still"; return restart; }
        if (e == null || e.Name.Equals("off", StringComparison.OrdinalIgnoreCase)) { Mode = "off"; return restart; }
        if (e.Name.Equals("static", StringComparison.OrdinalIgnoreCase)) { Mode = "colors"; List = new() { D(lt.Colors[0]) }; Idx = 0; return restart; }
        if (!e.UsesColors) { Mode = "rainbow"; if (restart) { T0 = now; StartFade(now); } return restart; }
        var cols = lt.SameColor ? new List<double[]> { D(lt.Colors[0]) } : Effects.ColorSlots.Select(i => D(lt.Colors[i])).ToList();
        Mode = "colors"; List = cols.Count > 0 ? cols : new() { (double[])Theme.Clone() };
        if (List.All(c => c.SequenceEqual(List[0]))) List = new() { List[0] };
        Idx %= List.Count;
        if (restart) { Idx = 0; Held = 0; StartFade(now); }
        return restart;
    }
    static double[] D(int[] c) => new double[] { c[0], c[1], c[2] };

    static double[] Hsl(double h)
    {
        double F(double n) { var k = (n + h / 30) % 12; return 255 * (0.5 - 0.5 * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1))); }
        return new[] { F(0), F(8), F(4) };
    }

    public double[] Target(double t) => Mode switch
    {
        "off" => Off, "still" => Theme,
        "rainbow" => Hsl(((t - T0) * Hue) % 360),
        _ => List[Idx],
    };

    // A new profile or lighting fades over from the old colour instead of jumping (purely cosmetic, so take it slow)
    public const double FadeSeconds = 1.6;
    double[] _fadeFrom; double _fadeAt;
    public bool Fading => _fadeFrom != null;
    void StartFade(double now) { _fadeFrom = (double[])Cur.Clone(); _fadeAt = now; }

    public double[] Step(double dt, double t)
    {
        if (_fadeFrom != null)
        {
            double p = Math.Min(1, (t - _fadeAt) / FadeSeconds), e = p * p * (3 - 2 * p);   // smoothstep
            var to = Target(t);
            for (int i = 0; i < 3; i++) Cur[i] = _fadeFrom[i] + (to[i] - _fadeFrom[i]) * e;
            if (p >= 1) _fadeFrom = null;
            return Cur;
        }
        if (Mode == "colors")
        {
            Held += dt;
            if (Held > Hold && List.Count > 1) { Held = 0; Idx = (Idx + 1) % List.Count; }
        }
        var target = Target(t);
        var k = Math.Min(1, dt * 3 / Hold);
        for (int i = 0; i < 3; i++) Cur[i] += (target[i] - Cur[i]) * k;
        return Cur;
    }

    public void Snap(double t) => Cur = (double[])Target(t).Clone();
    public Color Colour => Color.FromArgb((int)Math.Round(Cur[0]), (int)Math.Round(Cur[1]), (int)Math.Round(Cur[2]));
}

/// <summary>Paints the background of a Surface; drives the embers with a 20 fps timer while visible.</summary>
public sealed class Backdrop : IDisposable
{
    readonly Surface _s;
    readonly bool _glowOn, _embersOn;
    public readonly GlowState Glow = new();
    Bitmap _scaled; Dib _cacheDib;       // _cacheDib only without the glow (tray panel)
    Color _cacheCol = Color.Empty;
    readonly FrameClock _timer;
    readonly Stopwatch _clock = Stopwatch.StartNew();
    double _last;
    readonly Random _rnd = new();
    readonly List<Ember> _ps = new();
    static readonly float[] Shades = { 0.8f, 1f, 1.15f, 1.3f };
    double _cacheAt;
    /// <summary>Called (at most twice a second) when the glow colour has moved: the mouse photo's glow follows it.</summary>
    public Action<Color> Published;
    Color _published = Color.Empty; double _publishedAt;

    sealed class Ember { public float X, Y, R, Vy, Sway, Ph, Fr, Top; public int S; public Rectangle Last; }

    public Backdrop(Surface s, bool glow, bool embers, int count = 60)
    {
        _s = s; _glowOn = glow; _embersOn = embers;
        s.PaintBackGdi = PaintGdi;
        s.Resize += (_, _) => { _scaled?.Dispose(); _scaled = null; _cacheDib?.Dispose(); _cacheDib = null; Respawn(count); };
        s.VisibleChanged += (_, _) => Kick();
        _timer = new FrameClock(s, Tick);
        Respawn(count);
    }

    public void Dispose() { _timer.Dispose(); _scaled?.Dispose(); _scaled = null; _cacheDib?.Dispose(); _cacheDib = null; _bgPx = _alpha = _alpha0 = null; }

    public bool Moving => _embersOn && Glow.Animate && _s.Visible && _s.FindForm() is { WindowState: not FormWindowState.Minimized, Visible: true };

    /// <summary>Start or stop the timer to match; when still, show the current colour once.</summary>
    public void Kick()
    {
        if (Moving) { if (!_timer.Enabled) { _last = _clock.Elapsed.TotalSeconds; _timer.Start(); } return; }
        _timer.Stop();
        Dib.Hurry = false;
        Glow.Snap(_clock.Elapsed.TotalSeconds);
        _cacheCol = Color.Empty;
        Publish(true);
        _s.Invalidate();
    }

    public void SetLighting(Lighting lt, IReadOnlyList<Effect> effects, LightTiming timing, bool animate)
    {
        bool was = Glow.Animate;
        Glow.Animate = animate;
        var restart = Glow.Set(lt, effects, timing, _clock.Elapsed.TotalSeconds);
        if (restart || was != animate || !Moving) Kick();
    }

    /// <summary>For timing checks: make the next paint rebuild the coloured background.</summary>
    public void ForceRecolour() { _cacheCol = Color.Empty; Glow.Cur[0] = (Glow.Cur[0] + 7) % 255; }

    void Respawn(int count)
    {
        _ps.Clear();
        if (!_embersOn) return;
        for (int i = 0; i < count; i++) _ps.Add(Spawn(new Ember(), true));
    }

    double Gauss() => (_rnd.NextDouble() + _rnd.NextDouble() + _rnd.NextDouble() - 1.5) / 1.5;

    Ember Spawn(Ember p, bool anywhere)
    {
        float W = _s.ClientSize.Width, H = _s.ClientSize.Height;
        p.X = (float)(W / 2 + Gauss() * W * 0.32);
        p.Y = anywhere ? (float)(_rnd.NextDouble() * H) : H + 10;
        p.R = new[] { 1f, 1f, 1.3f, 1.7f, 2.2f }[_rnd.Next(5)] * Th.S;
        p.Vy = (float)(12 + _rnd.NextDouble() * 26 + (2.4 - p.R / Th.S) * 6) * Th.S;
        p.Sway = (float)(6 + _rnd.NextDouble() * 14) * Th.S; p.Ph = (float)(_rnd.NextDouble() * 6.28); p.Fr = (float)(0.6 + _rnd.NextDouble() * 1.4);
        p.S = _rnd.Next(Shades.Length);
        p.Top = (float)(H * (0.15 + _rnd.NextDouble() * 0.45));
        return p;
    }

    void Tick()
    {
        if (!Moving) { Kick(); return; }
        double now = _clock.Elapsed.TotalSeconds, gap = now - _last, dt = Math.Min(0.1, gap);
        _last = now;
        foreach (var p in _ps) { p.Y -= p.Vy * (float)dt; if (p.Y < p.Top) Spawn(p, false); }
        Glow.Step(dt, now);
        var c = Glow.Colour;
        // the fade after a profile switch is redrawn every frame at 30 fps so the fade is smooth;
        // the light's own movement (breathing, cycling) at most 10 times a second, which keeps idle use low
        bool fast = _glowOn && Glow.Fading, drift = _glowOn && !fast && now - _cacheAt > 0.095 && Far(c, _cacheCol, 2);
        if (Glow.Fading) _fadeFrames++;
        else if (_fadeFrames > 0) { Perf.Log($"glow fade: {_fadeFrames} frames, slowest frame {_fadeWorst:0} ms, average {_fadeSum / _fadeFrames:0.0} ms, longest gap {_fadeGap:0} ms"); _fadeFrames = 0; _fadeWorst = _fadeSum = _fadeGap = 0; }
        if (_fadeFrames > 1) _fadeGap = Math.Max(_fadeGap, gap * 1000);
        int want = fast ? 33 : 50;
        if (_timer.Interval != want) _timer.Interval = want;
        Dib.Hurry = fast;
        if (fast || drift)
        {
            _cacheCol = Color.Empty;   // rebuild on the next paint: the whole window changes
            _s.Invalidate();
            foreach (var p in _ps) p.Last = Rectangle.Empty;
            Publish(false);
            _s.Update();               // paint now, so frames land on the clock's even beat
            double took = (_clock.Elapsed.TotalSeconds - now) * 1000;
            if (fast) _fadeSum += took; if (fast) _fadeWorst = Math.Max(_fadeWorst, took);
            return;
        }
        var rects = new List<Rectangle>(_ps.Count);
        float t = (float)now;
        foreach (var p in _ps)
        {
            var r = Where(p, t);
            var u = p.Last.IsEmpty ? r : Rectangle.Union(p.Last, r);
            if (!u.IsEmpty) rects.Add(u);
            p.Last = r;
        }
        _s.PaintRects(Merge(rects));
        Publish(false);
    }

    static List<Rectangle> Merge(List<Rectangle> rs)
    {
        // join overlapping spots so a busy area is painted once
        var outp = new List<Rectangle>();
        foreach (var r in rs.OrderBy(r => r.Y))
        {
            int i = outp.FindIndex(o => o.IntersectsWith(r));
            if (i >= 0) outp[i] = Rectangle.Union(outp[i], r); else outp.Add(r);
        }
        return outp;
    }

    Rectangle Where(Ember p, float t)
    {
        float H = _s.ClientSize.Height;
        float life = Math.Max(0, Math.Min(1, (p.Y - p.Top) / Math.Max(1, H - p.Top)));
        float a = 0.65f * life * (0.75f + 0.25f * (float)Math.Sin(t * p.Fr * 3 + p.Ph));
        if (a < 0.01f || Glow.Mode == "off") return Rectangle.Empty;
        float x = p.X + (float)Math.Sin(t * p.Fr + p.Ph) * p.Sway, d = p.R * 6;
        return Rectangle.FromLTRB((int)Math.Floor(x - d) - 1, (int)Math.Floor(p.Y - d) - 1, (int)Math.Ceiling(x + d) + 1, (int)Math.Ceiling(p.Y + d) + 1);
    }

    static bool Far(Color a, Color b, int d) => b.IsEmpty || Math.Abs(a.R - b.R) >= d || Math.Abs(a.G - b.G) >= d || Math.Abs(a.B - b.B) >= d;

    void Publish(bool force)
    {
        double now = _clock.Elapsed.TotalSeconds;
        var c = Glow.Colour;
        if (!force && (now - _publishedAt < 0.5 || !Far(c, _published, 6))) return;
        _published = c; _publishedAt = now;
        Published?.Invoke(c);
    }

    void EnsureCache()
    {
        var sz = _s.ClientSize;
        if (sz.Width < 1 || sz.Height < 1) return;
        if (_scaled == null || _scaled.Size != sz)
        {
            using var _t0 = Perf.T("scale background");
            _scaled?.Dispose();
            _scaled = new Bitmap(sz.Width, sz.Height, PixelFormat.Format32bppPArgb);
            using var g = Graphics.FromImage(_scaled);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var src = Art.Get("bg.png");
            float k = Math.Max(sz.Width / (float)src.Width, sz.Height / (float)src.Height);
            float w = src.Width * k, h = src.Height * k;
            g.Clear(Th.Bg);
            g.DrawImage(src, (sz.Width - w) / 2, (sz.Height - h) / 2, w, h);
            _cacheCol = Color.Empty;
            _bgPx = null;
            _stageIn = Rectangle.Empty;
        }
        var col = Glow.Colour;
        if (_glowOn ? !_cacheCol.IsEmpty : _cacheDib != null) return;
        if (_glowOn) FoldStage(sz);
        else
        {
            _cacheDib = new Dib(sz.Width, sz.Height);
            using var g = Graphics.FromImage(_cacheDib.Bmp); g.CompositingMode = CompositingMode.SourceCopy; g.DrawImageUnscaled(_scaled, 0, 0);
        }
        _cacheCol = col; _cacheAt = _clock.Elapsed.TotalSeconds;
    }

    // The glow is blended in by hand: result = _bgPx + colour * _alpha, for every pixel. The mouse picture's shadow
    // and its own glow are folded into the same two arrays, so they follow the colour for free in the same pass.
    byte[] _bgPx, _alpha, _alpha0;            // _alpha0: the room glow alone, without the mouse
    int _stride;
    Rectangle _stage, _stageIn;               // where the mouse picture is, and where it is folded in now

    /// <summary>Where the mouse picture is on screen (empty: not on this page).</summary>
    public void SetStage(Rectangle r)
    {
        if (r == _stage) return;
        _stage = r;
        _cacheCol = Color.Empty;
        _s.Invalidate();
    }

    static byte[] Pixels(Bitmap b, out int stride)
    {
        var bd = b.LockBits(new Rectangle(Point.Empty, b.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        stride = bd.Stride;
        var px = new byte[stride * b.Height];
        System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, px, 0, px.Length);
        b.UnlockBits(bd);
        return px;
    }

    void PrepareGlow(Size sz)
    {
        using var _t = Perf.T("prepare glow");
        using (var mask = new Bitmap(sz.Width, sz.Height, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(mask))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(Art.Get("glow.png"), new Rectangle(Point.Empty, sz));
            }
            var m = Pixels(mask, out int ms);
            _alpha0 = new byte[sz.Width * sz.Height];
            for (int y = 0; y < sz.Height; y++)
                for (int x = 0; x < sz.Width; x++) _alpha0[y * sz.Width + x] = m[y * ms + x * 4 + 3];
        }
        _alpha = new byte[_alpha0.Length];
        _bgPx = new byte[sz.Width * 4 * sz.Height];
        _stride = sz.Width * 4;
        _stageIn = _stage;
        Fold(new Rectangle(Point.Empty, sz), sz);
    }

    /// <summary>Work out _bgPx and _alpha for one area: room, room glow, mouse shadow, mouse glow, in that order.</summary>
    void Fold(Rectangle area, Size sz)
    {
        area.Intersect(new Rectangle(Point.Empty, sz));
        if (area.Width <= 0 || area.Height <= 0) return;
        byte[] sh = null, gl = null; int ss = 0;
        var st = _stageIn;
        if (st.Width > 0 && st.Height > 0)
        {
            sh = Pixels(Art.Scaled("mouse_shadow.png", st.Size), out ss);
            gl = Pixels(Art.Scaled("mouse_glow.png", st.Size), out _);
        }
        var bd = _scaled.LockBits(new Rectangle(Point.Empty, sz), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        var scan = bd.Scan0; int bs = bd.Stride, w = sz.Width;
        try
        {
            Dib.Rows(area, y =>
            {
                unsafe
                {
                    byte* bg = (byte*)scan + y * bs;
                    for (int x = area.Left; x < area.Right; x++)
                    {
                        int i = y * w + x, p = y * _stride + x * 4;
                        float a = _alpha0[i] / 255f, keep = 1 - a;
                        if (sh != null && st.Contains(x, y))
                        {
                            int q = (y - st.Y) * ss + (x - st.X) * 4 + 3;
                            float s = 1 - sh[q] / 255f, g = gl[q] / 255f;
                            a = a * s * (1 - g) + g;
                            keep = keep * s * (1 - g);
                        }
                        _alpha[i] = (byte)(a * 255 + 0.5f);
                        _bgPx[p] = (byte)(bg[x * 4] * keep); _bgPx[p + 1] = (byte)(bg[x * 4 + 1] * keep); _bgPx[p + 2] = (byte)(bg[x * 4 + 2] * keep);
                        _bgPx[p + 3] = 255;
                    }
                }
            });
        }
        finally { _scaled.UnlockBits(bd); }
    }

    void FoldStage(Size sz)
    {
        if (_bgPx == null || _alpha.Length != sz.Width * sz.Height) PrepareGlow(sz);
        else if (_stageIn != _stage)
        {
            var was = _stageIn; _stageIn = _stage;
            Fold(was, sz); Fold(_stage, sz);
        }
    }

    /// <summary>Paint one area of the background in the current colour straight into the frame.</summary>
    void BlendInto(Dib frame, Rectangle r)
    {
        r.Intersect(new Rectangle(Point.Empty, frame.Size));
        if (r.Width <= 0 || r.Height <= 0) return;
        var col = _cacheCol;
        Dib.Flush();
        // colour * alpha / 255 for each of the 256 alphas, as whole pixels
        var add = new uint[256];
        for (int a = 0; a < 256; a++) add[a] = (uint)(col.R * a / 255) << 16 | (uint)(col.G * a / 255) << 8 | (uint)(col.B * a / 255);
        var bits = frame.Bits; int w = frame.Width;
        Dib.Rows(r, y =>
        {
            unsafe
            {
                fixed (byte* s0 = _bgPx, a0 = _alpha)
                fixed (uint* t = add)
                {
                    uint* s = (uint*)(s0 + y * _stride) + r.X, d = (uint*)bits + (long)y * w + r.X, end = d + r.Width;
                    byte* a = a0 + y * w + r.X;
                    while (d < end) *d++ = *s++ + t[*a++];
                }
            }
        });
    }

    static Color Shade(Color c, float f)
    {
        int S(int v) => (int)Math.Round(Math.Min(255, v * f + (f > 1 ? 30 : 0)));
        return Color.FromArgb(S(c.R), S(c.G), S(c.B));
    }

    int _fadeFrames; double _fadeWorst, _fadeSum, _fadeGap;

    /// <summary>Copy the coloured background into the frame, then put the embers on top.</summary>
    bool PaintGdi(Dib frame, Rectangle clip)
    {
        EnsureCache();
        if (_glowOn) { if (_bgPx == null || _bgPx.Length != frame.Width * 4 * frame.Height) return false; BlendInto(frame, clip); }
        else { if (_cacheDib == null) return false; Dib.Copy(frame.Hdc, clip, _cacheDib.Hdc); Dib.Flush(); }
        PaintEmbers(frame, clip);
        return true;
    }

    // ember shapes, one per size, as plain alpha values
    readonly Dictionary<int, byte[]> _shape = new();
    byte[] Shape(int n)
    {
        if (_shape.TryGetValue(n, out var a)) return a;
        using var b = new Bitmap(n, n, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(b))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(Art.Get("ember.png"), new Rectangle(0, 0, n, n));
        }
        var px = Pixels(b, out int st);
        a = new byte[n * n];
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) a[y * n + x] = px[y * st + x * 4 + 3];
        return _shape[n] = a;
    }

    unsafe void PaintEmbers(Dib frame, Rectangle clip)
    {
        if (!_embersOn || Glow.Mode == "off") return;
        float t = (float)_clock.Elapsed.TotalSeconds, H = _s.ClientSize.Height;
        var col = _cacheCol.IsEmpty ? Glow.Colour : _cacheCol;
        clip.Intersect(new Rectangle(Point.Empty, frame.Size));
        foreach (var p in _ps)
        {
            float life = Math.Max(0, Math.Min(1, (p.Y - p.Top) / Math.Max(1, H - p.Top)));
            float a = 0.65f * life * (0.75f + 0.25f * (float)Math.Sin(t * p.Fr * 3 + p.Ph));
            if (a < 0.01f) continue;
            float x = p.X + (float)Math.Sin(t * p.Fr + p.Ph) * p.Sway, d = p.R * 6;
            int n = Math.Max(2, (int)Math.Round(d * 2)), x0 = (int)Math.Round(x - d), y0 = (int)Math.Round(p.Y - d);
            var r = Rectangle.Intersect(new Rectangle(x0, y0, n, n), clip);
            if (r.Width <= 0 || r.Height <= 0) continue;
            var sh = Shape(n); var c = Shade(col, Shades[p.S]);
            int k = (int)(a * 256);
            for (int yy = r.Top; yy < r.Bottom; yy++)
            {
                byte* q = (byte*)frame.Bits + ((long)yy * frame.Width + r.Left) * 4;
                int i = (yy - y0) * n + r.Left - x0;
                for (int xx = r.Left; xx < r.Right; xx++, q += 4, i++)
                {
                    int m = sh[i] * k >> 8;
                    if (m == 0) continue;
                    q[0] = (byte)(q[0] + (c.B - q[0]) * m / 255);
                    q[1] = (byte)(q[1] + (c.G - q[1]) * m / 255);
                    q[2] = (byte)(q[2] + (c.R - q[2]) * m / 255);
                }
            }
        }
    }
}
