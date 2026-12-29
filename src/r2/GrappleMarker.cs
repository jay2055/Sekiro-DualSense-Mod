using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

// Sekiro's available marker has a pale centre, a green disc and a green rim.
// Sample the foreground game client at a fixed HUD height so radii are in pixels.
sealed class GrappleMarker : IDisposable
{
    [DllImport("user32")] static extern bool GetClientRect(IntPtr window, out Rectangle rect);
    [DllImport("user32")] static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("user32")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32")] static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32")] static extern bool StretchBlt(IntPtr dest, int x, int y, int w, int h,
        IntPtr source, int sx, int sy, int sw, int sh, uint rasterOp);
    Bitmap frame;
    byte[] pixels;
    long next;
    bool visible;

    public bool Visible(IntPtr window, long now)
    {
        if (window == IntPtr.Zero) { next = 0; return visible = false; }
        if (now < next) return visible;
        next = now + 65;
        visible = false;
        try { return visible = Capture(window); }
        catch (ExternalException) { }
        catch (ArgumentException) { }
        // A display-mode switch may invalidate a GDI surface. Keep R2 and item detection running.
        Dispose();
        next = now + 300;
        return false;
    }

    bool Capture(IntPtr window)
    {
        Rectangle rect;
        Point origin = Point.Empty;
        if (!GetClientRect(window, out rect) || rect.Height < 200 || rect.Width < 200 ||
            !ClientToScreen(window, ref origin)) return false;
        int w = (int)(540L * rect.Width / rect.Height);
        if (w < 100 || w > 3200) return false;
        if (frame == null || frame.Width != w)
        {
            Dispose();
            frame = new Bitmap(w, 540, PixelFormat.Format32bppRgb);
            pixels = new byte[w * 540 * 4];
        }
        IntPtr screen = GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero) return false;
        try
        {
            using (Graphics g = Graphics.FromImage(frame))
            {
                IntPtr dest = g.GetHdc();
                try
                {
                    SetStretchBltMode(dest, 3);
                    if (!StretchBlt(dest, 0, 0, w, 540, screen, origin.X, origin.Y,
                        rect.Width, rect.Height, 0x00CC0020)) return false;
                }
                finally { g.ReleaseHdc(dest); }
            }
        }
        finally { ReleaseDC(IntPtr.Zero, screen); }
        BitmapData data = frame.LockBits(new Rectangle(0, 0, w, 540), ImageLockMode.ReadOnly, frame.PixelFormat);
        try { Marshal.Copy(data.Scan0, pixels, 0, pixels.Length); }
        finally { frame.UnlockBits(data); }
        return Detect(pixels, w, 540);
    }

    static bool Green(byte[] p, int i)
    {
        return p[i+1] >= 98 && p[i+1] - p[i+2] >= 15 && p[i+1] - p[i] >= 12;
    }
    static readonly int[] dx = {1, 1, 0, -1, -1, -1, 0, 1};
    static readonly int[] dy = {0, 1, 1, 1, 0, -1, -1, -1};
    internal static bool Detect(byte[] p, int w, int h)
    {
        for (int y = 12; y < h - 12; ++y)
        for (int x = 12; x < w - 12; ++x)
        {
            int i = 4 * (y * w + x);
            int centre = p[i+1];
            if (centre < 155 || p[i+2] < 125 || p[i] < 122 ||
                Math.Abs(centre - p[i+2]) > 22 || Math.Abs(centre - p[i]) > 27) continue;
            if (!Green(p, i-16) || !Green(p, i+16)) continue;
            int inner = 0, rim = 0, outside = 0;
            for (int d = 0; d < 8; ++d)
            {
                int step = 4 * (dy[d] * w + dx[d]);
                bool diagonal = (d & 1) != 0;
                int disc = i + step * (diagonal ? 3 : 4);
                if (Green(p, disc) && centre - p[disc+1] >= 15) ++inner;
                int edge = i + step * (diagonal ? 6 : 8);
                if (Green(p, edge) || Green(p, edge-step)) ++rim;
                if (!Green(p, i + step * (diagonal ? 8 : 11))) ++outside;
            }
            if (inner >= 6 && rim >= 6 && outside >= 4) return true;
        }
        return false;
    }
    public void Dispose() { if (frame != null) { frame.Dispose(); frame = null; } }
}
