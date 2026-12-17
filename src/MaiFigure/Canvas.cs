using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace MaiFigure;

/// <summary>
/// One reusable drawing surface for a layered window: a 32-bit premultiplied DIB section that GDI+
/// draws into directly and UpdateLayeredWindow reads directly. Nothing is allocated per frame.
/// </summary>
internal sealed class Canvas : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int biSize, biWidth, biHeight;
        public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
    }

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);

    private readonly IntPtr _hbitmap, _bits, _memDc, _old;

    public int Width { get; }
    public int Height { get; }

    /// <summary>GDI+ view of the same pixels (premultiplied ARGB, top-down).</summary>
    public Bitmap Bitmap { get; }

    public Canvas(int width, int height)
    {
        Width = width;
        Height = height;
        var bmi = new BITMAPINFOHEADER
        {
            biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = width,
            biHeight = -height, // top-down
            biPlanes = 1,
            biBitCount = 32,
        };
        IntPtr screen = Native.GetDC(IntPtr.Zero);
        _hbitmap = CreateDIBSection(screen, ref bmi, 0, out _bits, IntPtr.Zero, 0);
        _memDc = Native.CreateCompatibleDC(screen);
        Native.ReleaseDC(IntPtr.Zero, screen);
        if (_hbitmap == IntPtr.Zero) throw new InvalidOperationException("Could not create the drawing surface.");
        _old = Native.SelectObject(_memDc, _hbitmap);
        Bitmap = new Bitmap(width, height, width * 4, PixelFormat.Format32bppPArgb, _bits);
    }

    /// <summary>Pushes the pixels to a layered window at screen position (x, y).</summary>
    public bool Present(IntPtr hwnd, int x, int y, byte alpha = 255)
    {
        IntPtr screen = Native.GetDC(IntPtr.Zero);
        try
        {
            var size = new Native.SIZE(Width, Height);
            var src = new Native.POINT(0, 0);
            var dst = new Native.POINT(x, y);
            var blend = new Native.BLENDFUNCTION { BlendOp = Native.AC_SRC_OVER, SourceConstantAlpha = alpha, AlphaFormat = Native.AC_SRC_ALPHA };
            return Native.UpdateLayeredWindow(hwnd, screen, ref dst, ref size, _memDc, ref src, 0, ref blend, Native.ULW_ALPHA);
        }
        finally
        {
            Native.ReleaseDC(IntPtr.Zero, screen);
        }
    }

    public void Dispose()
    {
        Bitmap.Dispose();
        Native.SelectObject(_memDc, _old);
        Native.DeleteDC(_memDc);
        Native.DeleteObject(_hbitmap);
    }
}
