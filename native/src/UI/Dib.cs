// A picture that both drawing libraries can use: GDI+ draws into it through Bmp (premultiplied BGRA),
// Windows' own GDI copies it through Hdc, and Over() blends one onto another. Both are several times
// faster than GDI+ DrawImage for whole windows, which is what every frame of a glow fade needs.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Hades.UI;

public sealed class Dib : IDisposable
{
    public readonly int Width, Height;
    public readonly IntPtr Hdc, Bits;
    public readonly Bitmap Bmp;
    readonly IntPtr _hbmp, _old;

    public Size Size => new(Width, Height);

    public Dib(int w, int h)
    {
        Width = Math.Max(1, w); Height = Math.Max(1, h);
        var bi = new BITMAPINFOHEADER { biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER)), biWidth = Width, biHeight = -Height, biPlanes = 1, biBitCount = 32 };
        Hdc = CreateCompatibleDC(IntPtr.Zero);
        _hbmp = CreateDIBSection(Hdc, ref bi, 0, out var bits, IntPtr.Zero, 0);
        if (_hbmp == IntPtr.Zero) { DeleteDC(Hdc); throw new OutOfMemoryException("CreateDIBSection failed"); }
        Bits = bits;
        _old = SelectObject(Hdc, _hbmp);
        Bmp = new Bitmap(Width, Height, Width * 4, PixelFormat.Format32bppPArgb, Bits);
    }

    /// <summary>Copy this picture's pixels into another of the same size.</summary>
    public Dib Clone()
    {
        var d = new Dib(Width, Height);
        Flush();
        unsafe { Buffer.MemoryCopy((void*)Bits, (void*)d.Bits, (long)Width * 4 * Height, (long)Width * 4 * Height); }
        return d;
    }

    public void Dispose()
    {
        Bmp.Dispose();
        SelectObject(Hdc, _old);
        DeleteObject(_hbmp);
        DeleteDC(Hdc);
    }

    // -- the calls ------------------------------------------------------------------------------
    public static void Copy(IntPtr dst, Rectangle r, IntPtr src) => BitBlt(dst, r.X, r.Y, r.Width, r.Height, src, r.X, r.Y, 0x00CC0020);
    public static void CopyTo(IntPtr dst, Rectangle to, IntPtr src, Point from) => BitBlt(dst, to.X, to.Y, to.Width, to.Height, src, from.X, from.Y, 0x00CC0020);

    /// <summary>Lay a premultiplied picture of the same size over this one, optionally faded. Most of the UI layer is
    /// empty, so skipping those pixels and splitting big areas over the processor's cores beats AlphaBlend.</summary>
    public unsafe void Over(Dib src, Rectangle r, float alpha = 1)
    {
        r.Intersect(new Rectangle(Point.Empty, Size)); r.Intersect(new Rectangle(Point.Empty, src.Size));
        int m = (int)Math.Round(Math.Max(0, Math.Min(1, alpha)) * 256);
        if (r.Width <= 0 || r.Height <= 0 || m == 0) return;
        Flush();
        uint* d0 = (uint*)Bits, s0 = (uint*)src.Bits;
        int dw = Width, sw = src.Width;
        Rows(r, y =>
        {
            uint* d = d0 + (long)y * dw + r.X, s = s0 + (long)y * sw + r.X, end = d + r.Width;
            for (; d < end; d++, s++)
            {
                uint p = *s;
                if (p == 0) continue;
                if (m != 256) p = (((p & 0xFF00FF) * (uint)m >> 8) & 0xFF00FF) | (((p >> 8 & 0xFF00FF) * (uint)m) & 0xFF00FF00);
                uint a = p >> 24;
                if (a == 255) { *d = p; continue; }
                uint inv = 256 - (a + (a >> 7)), q = *d;
                *d = p + ((((q & 0xFF00FF) * inv >> 8) & 0xFF00FF) | (((q >> 8 & 0xFF00FF) * inv) & 0xFF00FF00));
            }
        });
    }

    /// <summary>Split big areas over several cores: quicker, but costs more processor time in all, so only during a fade.</summary>
    public static bool Hurry;

    /// <summary>Run a job for every row.</summary>
    public static void Rows(Rectangle r, Action<int> row)
    {
        int parts = !Hurry || (long)r.Width * r.Height < 80000 ? 1 : Math.Min(Environment.ProcessorCount, 6);
        if (parts <= 1) { for (int y = r.Top; y < r.Bottom; y++) row(y); return; }
        System.Threading.Tasks.Parallel.For(0, parts, i =>
        {
            int y1 = r.Top + (int)((long)r.Height * (i + 1) / parts);
            for (int y = r.Top + (int)((long)r.Height * i / parts); y < y1; y++) row(y);
        });
    }

    /// <summary>GDI batches its work: call before GDI+ touches pixels GDI just wrote.</summary>
    public static void Flush() => GdiFlush();

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER
    {
        public int biSize, biWidth, biHeight; public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
    }
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER bi, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();
    [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
}
