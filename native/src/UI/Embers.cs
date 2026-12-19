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
    Bitmap _scaled; Dib _cacheDib;
    Bitmap _cache => _cacheDib?.Bmp;
    Color _cacheCol = Color.Empty;
    Bitmap[] _dots = Array.Empty<Bitmap>();
    Color _dotCol = Color.Empty;
    readonly Timer _timer = new() { Interval = 50 };
    readonly Stopwatch _clock = Stopwatch.StartNew();
    double _last;
    readonly Random _rnd = new();
    readonly List<Ember> _ps = new();
    readonly ImageAttributes _ia = new();
    readonly ColorMatrix _cm = new();
    static readonly float[] Shades = { 0.8f, 1f, 1.15f, 1.3f };
    double _cacheAt;
    /// <summary>Called (at most twice a second) when the glow colour has moved: the mouse photo's glow follows it.</summary>
    public Action<Color> Published;
    Color _published = Color.Empty; double _publishedAt;

    sealed class Ember { public float X, Y, R, Vy, Sway, Ph, Fr, Top; public int S; public Rectangle Last; }

    public Backdrop(Surface s, bool glow, bool embers, int count = 60)
    {
        _s = s; _glowOn = glow; _embersOn = embers;
        s.PaintBack = Paint;
        s.PaintBackGdi = PaintGdi;
        s.Resize += (_, _) => { _scaled?.Dispose(); _scaled = null; _cacheDib?.Dispose(); _cacheDib = null; Respawn(count); };
        s.VisibleChanged += (_, _) => Kick();
        _timer.Tick += (_, _) => Tick();
        Respawn(count);
    }

    public void Dispose() { _timer.Dispose(); _scaled?.Dispose(); _cacheDib?.Dispose(); foreach (var d in _dots) d.Dispose(); _ia.Dispose(); }

    public bool Moving => _embersOn && Glow.Animate && _s.Visible && _s.FindForm() is { WindowState: not FormWindowState.Minimized, Visible: true };

    /// <summary>Start or stop the timer to match; when still, show the current colour once.</summary>
    public void Kick()
    {
        if (Moving) { if (!_timer.Enabled) { _last = _clock.Elapsed.TotalSeconds; _timer.Start(); } return; }
        _timer.Stop();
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
        double now = _clock.Elapsed.TotalSeconds, dt = Math.Min(0.1, now - _last);
        _last = now;
        foreach (var p in _ps) { p.Y -= p.Vy * (float)dt; if (p.Y < p.Top) Spawn(p, false); }
        Glow.Step(dt, now);
        var c = Glow.Colour;
        // a big colour move (profile switch, colour cycle) is redrawn every frame at 30 fps so the fade is smooth;
        // a slow drift (breathing) only every 0.4 s, which keeps idle use low
        bool fast = _glowOn && (Glow.Fading || Far(c, _cacheCol, 5));
        if (Glow.Fading) _fadeFrames++;
        else if (_fadeFrames > 0) { Perf.Log($"glow fade: {_fadeFrames} frames, slowest paint {_fadeWorst:0} ms"); _fadeFrames = 0; _fadeWorst = 0; }
        int want = fast ? 33 : 50;
        if (_timer.Interval != want) _timer.Interval = want;
        if (fast || _glowOn && Far(c, _cacheCol, 2) && now - _cacheAt > 0.4)
        {
            _cacheCol = Color.Empty;   // rebuild on the next paint: the whole window changes
            _s.Invalidate();
            foreach (var p in _ps) p.Last = Rectangle.Empty;
            Publish(false);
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
        }
        var col = Glow.Colour;
        if (_cache != null && _cache.Size == sz && (!_glowOn || !_cacheCol.IsEmpty)) return;
        if (_cacheDib == null || _cacheDib.Size != sz) { _cacheDib?.Dispose(); _cacheDib = new Dib(sz.Width, sz.Height); }
        if (!_glowOn) { using var g = Graphics.FromImage(_cache); g.CompositingMode = CompositingMode.SourceCopy; g.DrawImageUnscaled(_scaled, 0, 0); }
        else Recolour(sz, col);
        _cacheCol = col; _cacheAt = _clock.Elapsed.TotalSeconds;
        using var _t2 = Perf.T("ember dots");
        if (_embersOn && Far(col, _dotCol, 3))
        {
            foreach (var d in _dots) d.Dispose();
            var white = Art.Get("ember.png");
            _dots = Shades.Select(f => Art.Tint(white, Shade(col, f), 1, new Size(24, 24))).ToArray();
            _dotCol = col;
        }
    }

    // The glow is blended in by hand: the background's pixels and the glow's stretched shape are kept as
    // plain arrays, so a new colour costs one pass over the pixels instead of a stretched GDI+ draw.
    byte[] _bgPx, _alpha;
    int[] _rowL, _rowR;
    int _stride;

    void PrepareGlow(Size sz)
    {
        using var _t = Perf.T("prepare glow");
        var rect = new Rectangle(Point.Empty, sz);
        var bd = _scaled.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        _stride = bd.Stride;
        _bgPx = new byte[_stride * sz.Height];
        System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, _bgPx, 0, _bgPx.Length);
        _scaled.UnlockBits(bd);
        using var mask = new Bitmap(sz.Width, sz.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(mask))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(Art.Get("glow.png"), rect);
        }
        var md = mask.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var m = new byte[md.Stride * sz.Height];
        System.Runtime.InteropServices.Marshal.Copy(md.Scan0, m, 0, m.Length);
        mask.UnlockBits(md);
        _alpha = new byte[sz.Width * sz.Height];
        _rowL = new int[sz.Height]; _rowR = new int[sz.Height];
        for (int y = 0; y < sz.Height; y++)
        {
            int l = sz.Width, r = -1;
            for (int x = 0; x < sz.Width; x++)
            {
                byte a = m[y * md.Stride + x * 4 + 3];
                _alpha[y * sz.Width + x] = a;
                if (a != 0) { if (x < l) l = x; r = x; }
            }
            _rowL[y] = l; _rowR[y] = r;
        }
    }

    void Recolour(Size sz, Color col)
    {
        if (_bgPx == null || _alpha.Length != sz.Width * sz.Height) PrepareGlow(sz);
        using var _t = Perf.T("recolour blend");
        int cb = col.B, cg = col.G, cr = col.R, w = sz.Width;
        var rect = new Rectangle(Point.Empty, sz);
        var bd = _cache.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            if (bd.Stride != _stride) return;
            unsafe
            {
                fixed (byte* src = _bgPx, al = _alpha)
                {
                    byte* dst = (byte*)bd.Scan0;
                    Buffer.MemoryCopy(src, dst, (long)_stride * sz.Height, (long)_stride * sz.Height);
                    for (int y = 0; y < sz.Height; y++)
                    {
                        int l = _rowL[y], r = _rowR[y];
                        if (r < l) continue;
                        byte* a = al + y * w + l;
                        byte* p = dst + y * _stride + l * 4;
                        for (int x = l; x <= r; x++, a++, p += 4)
                        {
                            int k = *a;
                            if (k == 0) continue;
                            p[0] = (byte)(p[0] + ((cb - p[0]) * k >> 8));
                            p[1] = (byte)(p[1] + ((cg - p[1]) * k >> 8));
                            p[2] = (byte)(p[2] + ((cr - p[2]) * k >> 8));
                        }
                    }
                }
            }
        }
        finally { _cache.UnlockBits(bd); }
    }

    static Color Shade(Color c, float f)
    {
        int S(int v) => (int)Math.Round(Math.Min(255, v * f + (f > 1 ? 30 : 0)));
        return Color.FromArgb(S(c.R), S(c.G), S(c.B));
    }

    int _fadeFrames; double _fadeWorst;

    /// <summary>The fast path: copy the cached background with GDI, then draw the embers on top.</summary>
    bool PaintGdi(Dib frame, Rectangle clip)
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        EnsureCache();
        if (_cacheDib == null) return false;
        Dib.Flush();
        Dib.Copy(frame.Hdc, clip, _cacheDib.Hdc);
        Dib.Flush();
        if (_embersOn && Glow.Mode != "off" && _dots.Length > 0)
        {
            using var g = Graphics.FromImage(frame.Bmp);
            g.SetClip(clip);
            PaintEmbers(g, clip);
        }
        if (_fadeFrames > 0) _fadeWorst = Math.Max(_fadeWorst, (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
        return true;
    }

    void Paint(Graphics g, Rectangle clip)
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        PaintInner(g, clip);
        if (_fadeFrames > 0) _fadeWorst = Math.Max(_fadeWorst, (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
    }

    void PaintInner(Graphics g, Rectangle clip)
    {
        EnsureCache();
        if (_cache == null) { g.Clear(Th.Bg); return; }
        var cm = g.CompositingMode;
        g.CompositingMode = CompositingMode.SourceCopy;
        g.DrawImage(_cache, clip, clip, GraphicsUnit.Pixel);
        g.CompositingMode = cm;
        PaintEmbers(g, clip);
    }

    void PaintEmbers(Graphics g, Rectangle clip)
    {
        if (!_embersOn || Glow.Mode == "off" || _dots.Length == 0) return;
        float t = (float)_clock.Elapsed.TotalSeconds;
        float H = _s.ClientSize.Height;
        var im = g.InterpolationMode;
        g.InterpolationMode = InterpolationMode.Bilinear;
        foreach (var p in _ps)
        {
            float life = Math.Max(0, Math.Min(1, (p.Y - p.Top) / Math.Max(1, H - p.Top)));
            float a = 0.65f * life * (0.75f + 0.25f * (float)Math.Sin(t * p.Fr * 3 + p.Ph));
            if (a < 0.01f) continue;
            float x = p.X + (float)Math.Sin(t * p.Fr + p.Ph) * p.Sway, d = p.R * 6;
            var r = new RectangleF(x - d, p.Y - d, d * 2, d * 2);
            if (!r.IntersectsWith(clip)) continue;
            _cm.Matrix33 = a;
            _ia.SetColorMatrix(_cm);
            var dot = _dots[p.S];
            g.DrawImage(dot, Rectangle.Round(r), 0, 0, dot.Width, dot.Height, GraphicsUnit.Pixel, _ia);
        }
        g.InterpolationMode = im;
    }
}
