// Colours, fonts, sizes and drawing helpers: the same dark ember theme as ui/css/theme.css.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Reflection;

namespace Hades.UI;

public static class Th
{
    /// <summary>Screen scale (1.25 at 125%). Every size below is in CSS pixels times this.</summary>
    public static float S = 1;
    public static float D(float css) => css * S;

    public static readonly Color Bg = Hex("#0b0b0d");
    public static readonly Color Text = Hex("#ececec");
    public static readonly Color Muted = Hex("#9aa0a8");
    public static readonly Color Accent = Hex("#e8462c");
    public static readonly Color AccentStrong = Hex("#c63a22");
    public static readonly Color AccentSoft = Color.FromArgb(41, 232, 70, 44);
    public static readonly Color Ok = Hex("#4caf6a");
    public static readonly Color Warn = Hex("#e0a030");
    public static readonly Color Line = Color.FromArgb(23, 255, 255, 255);
    public static readonly Color LineStrong = Color.FromArgb(41, 255, 255, 255);
    public static readonly Color Panel2 = Color.FromArgb(14, 255, 255, 255);
    public static readonly Color PanelLine = Color.FromArgb(46, 232, 70, 44);
    public static readonly Color PanelSolid = Hex("#17191c");
    public static readonly Color Field = Color.FromArgb(89, 0, 0, 0);
    public static readonly Color Danger = Hex("#b3261e");
    public static readonly Color DangerText = Hex("#ff8a7a");
    public static readonly Color MenuBg = Color.FromArgb(245, 18, 19, 22);

    public static Color Hex(string h)
    {
        h = h.TrimStart('#');
        return Color.FromArgb(Convert.ToInt32(h.Substring(0, 2), 16), Convert.ToInt32(h.Substring(2, 2), 16), Convert.ToInt32(h.Substring(4, 2), 16));
    }
    public static Color Rgb(int[] c) => Color.FromArgb(c[0], c[1], c[2]);
    public static string HexOf(int[] c) => $"#{c[0]:x2}{c[1]:x2}{c[2]:x2}";
    public static Color A(Color c, int alpha) => Color.FromArgb(alpha, c);

    // -- fonts -------------------------------------------------------------------------------
    static readonly Dictionary<(float, bool), Font> _fonts = new();
    static string _family;
    static string Family
    {
        get
        {
            if (_family != null) return _family;
            using var fams = new InstalledFontCollection();
            foreach (var f in fams.Families) if (f.Name == "Segoe UI Variable Text") return _family = f.Name;
            return _family = "Segoe UI";
        }
    }

    public static Font F(float cssPx, bool bold = false)
    {
        var key = (cssPx * S, bold);
        if (!_fonts.TryGetValue(key, out var f))
            _fonts[key] = f = bold ? Semibold(cssPx * S) : new Font(Family, cssPx * S, FontStyle.Regular, GraphicsUnit.Pixel);
        return f;
    }

    static Font Semibold(float px)
    {
        var f = new Font("Segoe UI Semibold", px, FontStyle.Regular, GraphicsUnit.Pixel);
        if (f.Name == "Segoe UI Semibold") return f;
        f.Dispose();
        return new Font(Family, px, FontStyle.Bold, GraphicsUnit.Pixel);
    }

    /// <summary>Forget the fonts (the scale changed). Old ones are not disposed: widgets still drawn may hold them.</summary>
    public static void ResetFonts() => _fonts.Clear();

    /// <summary>Change the scale for every window; returns true if it changed.</summary>
    public static bool SetScale(float s)
    {
        if (s <= 0 || Math.Abs(s - S) < 0.001f) return false;
        S = s; ResetFonts();
        return true;
    }

    // -- measuring ---------------------------------------------------------------------------
    static readonly Bitmap _mbmp = new(1, 1);
    static readonly Graphics _mg = Graphics.FromImage(_mbmp);
    public static readonly StringFormat Fmt = new(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.MeasureTrailingSpaces, Trimming = StringTrimming.EllipsisCharacter };
    public static readonly StringFormat FmtWrap = new(StringFormat.GenericTypographic) { Trimming = StringTrimming.Word };
    public static readonly StringFormat FmtOne = new(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter };

    public static SizeF Measure(string s, Font f, float maxW = float.MaxValue, bool wrap = false)
    {
        if (string.IsNullOrEmpty(s)) return new SizeF(0, f.GetHeight(_mg));
        _mg.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        var sz = _mg.MeasureString(s, f, new SizeF(maxW, float.MaxValue), wrap ? FmtWrap : FmtOne);
        return new SizeF((float)Math.Ceiling(sz.Width), (float)Math.Max(Math.Ceiling(sz.Height), f.GetHeight(_mg)));
    }
    public static float LineH(Font f) => f.GetHeight(_mg);

    // -- drawing -----------------------------------------------------------------------------
    public static GraphicsPath Round(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        rad = Math.Max(0.5f, Math.Min(rad, Math.Min(r.Width, r.Height) / 2));
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void Fill(Graphics g, RectangleF r, float rad, Color c)
    {
        if (c.A == 0) return;
        using var p = Round(r, rad);
        using var b = new SolidBrush(c);
        g.FillPath(b, p);
    }

    public static void Stroke(Graphics g, RectangleF r, float rad, Color c, float w = 1, bool dashed = false)
    {
        if (c.A == 0) return;
        var rr = RectangleF.Inflate(r, -w / 2, -w / 2);
        using var p = Round(rr, rad);
        using var pen = new Pen(c, w);
        if (dashed) pen.DashPattern = new[] { 3f, 3f };
        g.DrawPath(pen, p);
    }

    public static void Box(Graphics g, RectangleF r, float rad, Color fill, Color border, float bw = 1)
    {
        Fill(g, r, rad, fill);
        Stroke(g, r, rad, border, Math.Max(1, bw * S));
    }

    public static void Str(Graphics g, string s, Font f, Color c, RectangleF r, StringAlignment h = StringAlignment.Near,
                            StringAlignment v = StringAlignment.Center, bool wrap = false)
    {
        if (string.IsNullOrEmpty(s)) return;
        using var b = new SolidBrush(c);
        var fmt = (StringFormat)(wrap ? FmtWrap : FmtOne).Clone();
        fmt.Alignment = h; fmt.LineAlignment = v;
        g.DrawString(s, f, b, r, fmt);
        fmt.Dispose();
    }

    public static void Dot(Graphics g, PointF c, float r, Color col)
    {
        using var b = new SolidBrush(col);
        g.FillEllipse(b, c.X - r, c.Y - r, r * 2, r * 2);
    }

    public static void HQ(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        g.CompositingQuality = CompositingQuality.HighSpeed;
    }

    /// <summary>The card look: warm translucent gradient, thin ember border, top highlight, soft shadow (pre-rendered).</summary>
    /// <summary>The card look: drawn once per size into a picture, then only copied (a card costs ~5 ms to draw).</summary>
    public static void Card(Graphics g, RectangleF r, float rad = 12, bool strong = false, bool shadow = true)
    {
        int pad = shadow ? (int)Math.Ceiling(Art.CardShadowPad * S) : 2;
        var key = ((int)Math.Round(r.Width), (int)Math.Round(r.Height), rad, strong, shadow, S);
        _cardsUsed.Add(key);
        if (!_cards.TryGetValue(key, out var bmp))
        {
            bmp = new Bitmap(key.Item1 + pad * 2, key.Item2 + pad * 2, PixelFormat.Format32bppPArgb);
            using (var bg = Graphics.FromImage(bmp)) { HQ(bg); CardDraw(bg, new RectangleF(pad, pad, key.Item1, key.Item2), rad, strong, shadow); }
            _cards[key] = bmp;
        }
        var cm = g.CompositingMode; var im = g.InterpolationMode;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.DrawImage(bmp, new Rectangle((int)Math.Round(r.X) - pad, (int)Math.Round(r.Y) - pad, bmp.Width, bmp.Height), 0, 0, bmp.Width, bmp.Height, GraphicsUnit.Pixel);
        g.InterpolationMode = im;
    }
    static readonly Dictionary<(int, int, float, bool, bool, float), Bitmap> _cards = new();
    static readonly HashSet<(int, int, float, bool, bool, float)> _cardsUsed = new();

    /// <summary>Called on every page rebuild: forget card pictures that were not drawn since the last one.</summary>
    public static void SweepCards()
    {
        foreach (var k in _cards.Keys.Where(k => !_cardsUsed.Contains(k)).ToList()) { _cards[k].Dispose(); _cards.Remove(k); }
        _cardsUsed.Clear();
    }

    public static void DropCards() { foreach (var b in _cards.Values) b.Dispose(); _cards.Clear(); _cardsUsed.Clear(); }

    static void CardDraw(Graphics g, RectangleF r, float rad, bool strong, bool shadow)
    {
        rad = D(rad);
        if (shadow) Art.NineSlice(g, Art.CardShadow, Art.CardShadowPad, RectangleF.Inflate(r, Art.CardShadowPad * S, Art.CardShadowPad * S), S);
        using var p = Round(r, rad);
        using var br = new LinearGradientBrush(new PointF(r.Left, r.Top), new PointF(r.Left + r.Width * 0.35f, r.Bottom),
            strong ? Color.FromArgb(240, 52, 26, 22) : Color.FromArgb(204, 40, 21, 18), strong ? Color.FromArgb(247, 18, 17, 19) : Color.FromArgb(230, 12, 12, 14));
        br.InterpolationColors = new ColorBlend
        {
            Colors = strong ? new[] { Color.FromArgb(240, 52, 26, 22), Color.FromArgb(245, 18, 17, 19), Color.FromArgb(247, 18, 17, 19) }
                            : new[] { Color.FromArgb(204, 40, 21, 18), Color.FromArgb(219, 15, 14, 16), Color.FromArgb(230, 12, 12, 14) },
            Positions = new[] { 0f, 0.55f, 1f },
        };
        g.FillPath(br, p);
        using var hl = new Pen(Color.FromArgb(26, 255, 140, 100), Math.Max(1, S));
        g.DrawLine(hl, r.Left + rad, r.Top + S, r.Right - rad, r.Top + S);
        Stroke(g, r, rad, PanelLine, Math.Max(1, S));
    }
}

/// <summary>The pre-rendered pictures (native/art/out, embedded in the exe) and tinting.</summary>
public static class Art
{
    static readonly Dictionary<string, Bitmap> _cache = new();

    public static Bitmap Get(string name)
    {
        if (_cache.TryGetValue(name, out var b)) return b;
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Hades.Art." + name)
                      ?? throw new FileNotFoundException("missing artwork " + name);
        using var raw = new Bitmap(s);
        b = new Bitmap(raw.Width, raw.Height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(b)) g.DrawImage(raw, 0, 0, raw.Width, raw.Height);
        _cache[name] = b;
        return b;
    }

    /// <summary>A picture's own size, without keeping the picture.</summary>
    public static Size SizeOf(string name) { if (!_sizes.TryGetValue(name, out var s)) _sizes[name] = s = Get(name).Size; return s; }
    static readonly Dictionary<string, Size> _sizes = new();

    /// <summary>Forget the big originals: only their scaled copies are drawn. They are unpacked again if the window's size changes.</summary>
    public static void DropOriginals()
    {
        foreach (var n in new[] { "bg.png", "mouse.png", "mouse_glow.png", "mouse_shadow.png" }) Drop(_cache, n);
        foreach (var n in new[] { "mouse_glow.png", "mouse_shadow.png" }) Drop(_scaled, n);      // folded into the background
    }
    public static void DropAll() { foreach (var n in _cache.Keys.ToList()) Drop(_cache, n); foreach (var n in _scaled.Keys.ToList()) Drop(_scaled, n); }
    static void Drop(Dictionary<string, Bitmap> d, string n) { if (d.TryGetValue(n, out var b)) { b.Dispose(); d.Remove(n); } }

    public static Bitmap CardShadow => Get("card_shadow.png");

    /// <summary>A picture scaled once to an exact size (kept until a different size is asked for).</summary>
    public static Bitmap Scaled(string name, Size size)
    {
        if (_scaled.TryGetValue(name, out var b) && b.Size == size) return b;
        b?.Dispose();
        var src = Get(name);
        b = new Bitmap(Math.Max(1, size.Width), Math.Max(1, size.Height), PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(b))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(src, new Rectangle(Point.Empty, b.Size));
        }
        _scaled[name] = b;
        return b;
    }
    static readonly Dictionary<string, Bitmap> _scaled = new();
    public static int CardShadowPad = 40;

    public static Icon AppIcon()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Hades.Art.app.ico");
        return s == null ? SystemIcons.Application : new Icon(s);
    }

    /// <summary>A copy of a white picture in a colour (alpha kept), at its own size.</summary>
    public static Bitmap Tint(Bitmap white, Color c, float alpha = 1, Size? size = null)
    {
        var sz = size ?? white.Size;
        var o = new Bitmap(Math.Max(1, sz.Width), Math.Max(1, sz.Height), PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(o);
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using var ia = new ImageAttributes();
        ia.SetColorMatrix(new ColorMatrix(new[]
        {
            new[] { 0f, 0, 0, 0, 0 }, new[] { 0f, 0, 0, 0, 0 }, new[] { 0f, 0, 0, 0, 0 },
            new[] { 0f, 0, 0, alpha, 0 }, new[] { c.R / 255f, c.G / 255f, c.B / 255f, 0, 1 },
        }));
        g.DrawImage(white, new Rectangle(0, 0, sz.Width, sz.Height), 0, 0, white.Width, white.Height, GraphicsUnit.Pixel, ia);
        return o;
    }

    /// <summary>Draw a 9-slice picture: the corners keep their size (scaled by s), edges and middle stretch.</summary>
    public static void NineSlice(Graphics g, Bitmap img, int pad, RectangleF dest, float s)
    {
        int w = img.Width, h = img.Height;
        int cx = pad + 12, cy = pad + 12;      // corner size in the source
        float dx = cx * s, dy = cy * s;
        if (dest.Width < dx * 2 || dest.Height < dy * 2) { g.DrawImage(img, dest); return; }
        var src = new[] { 0, cx, w - cx, w };
        var srcY = new[] { 0, cy, h - cy, h };
        var dst = new[] { dest.Left, dest.Left + dx, dest.Right - dx, dest.Right };
        var dstY = new[] { dest.Top, dest.Top + dy, dest.Bottom - dy, dest.Bottom };
        var old = g.InterpolationMode;
        g.InterpolationMode = InterpolationMode.Bilinear;
        for (int y = 0; y < 3; y++)
            for (int x = 0; x < 3; x++)
            {
                if (x == 1 && y == 1) continue;   // the middle is under the card
                g.DrawImage(img, RectangleF.FromLTRB(dst[x], dstY[y], dst[x + 1], dstY[y + 1]),
                    RectangleF.FromLTRB(src[x], srcY[y], src[x + 1], srcY[y + 1]), GraphicsUnit.Pixel);
            }
        g.InterpolationMode = old;
    }
}

/// <summary>Logs anything on the window thread that takes longer than 40 ms (it would feel like a freeze).</summary>
public static class Perf
{
    public static Action<string> Log = _ => { };
    public static double LimitMs = 20;
    public readonly struct Timer : IDisposable
    {
        readonly string _name; readonly long _t0;
        public Timer(string name) { _name = name; _t0 = System.Diagnostics.Stopwatch.GetTimestamp(); }
        public void Dispose()
        {
            var ms = (System.Diagnostics.Stopwatch.GetTimestamp() - _t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            if (ms >= LimitMs) Log($"slow: {_name} {ms:0} ms");
        }
    }
    public static Timer T(string name) => new(name);
}
