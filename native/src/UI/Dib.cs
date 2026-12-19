// A picture that both drawing libraries can use: GDI+ draws into it through Bmp (premultiplied BGRA),
// and Windows' own GDI copies and blends it through Hdc. GDI's BitBlt/AlphaBlend are several times
// faster than GDI+ DrawImage for whole-window copies, which is what every frame of a glow fade needs.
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

    /// <summary>Lay a premultiplied picture over another, optionally faded (alpha 0..1).</summary>
    public static void Blend(IntPtr dst, Rectangle r, IntPtr src, float alpha = 1)
    {
        int a = (int)Math.Round(Math.Max(0, Math.Min(1, alpha)) * 255);
        if (a <= 0) return;
        AlphaBlend(dst, r.X, r.Y, r.Width, r.Height, src, r.X, r.Y, r.Width, r.Height, (a << 16) | (1 << 24));   // AC_SRC_OVER, AC_SRC_ALPHA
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
    [DllImport("msimg32.dll")] static extern bool AlphaBlend(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, int blend);
    [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
}
