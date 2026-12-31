using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using SigxorCapture.Core;
using Forms = System.Windows.Forms;

namespace SigxorCapture.Toolkit.Capture;

/// <summary>屏幕捕获与裁剪（GDI / System.Drawing.Bitmap，不依赖 WPF）。</summary>
public static class ScreenCaptureService
{
    private const uint SrcCopy = 0x00CC0020;

    public static Bitmap? CaptureVirtualDesktop()
    {
        Rectangle virtualScreen = Forms.SystemInformation.VirtualScreen;
        return CaptureRegion(virtualScreen.Left, virtualScreen.Top, virtualScreen.Width, virtualScreen.Height);
    }

    /// <summary>截取虚拟桌面坐标系中的指定矩形区域（滚动长截图逐帧取图用）。</summary>
    public static Bitmap? CaptureScreenRect(PixelRect rect)
    {
        if (rect.IsEmpty)
            return null;
        return CaptureRegion(rect.X, rect.Y, rect.Width, rect.Height);
    }

    private static Bitmap? CaptureRegion(int x, int y, int width, int height)
    {
        if (width <= 0 || height <= 0)
            return null;

        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        try
        {
            using Graphics graphics = Graphics.FromImage(bitmap);
            IntPtr destDc = graphics.GetHdc();
            IntPtr screenDc = GetDC(IntPtr.Zero);
            try
            {
                if (screenDc == IntPtr.Zero
                    || !BitBlt(destDc, 0, 0, width, height, screenDc, x, y, SrcCopy))
                {
                    bitmap.Dispose();
                    return null;
                }
            }
            finally
            {
                if (screenDc != IntPtr.Zero)
                    ReleaseDC(IntPtr.Zero, screenDc);
                graphics.ReleaseHdc(destDc);
            }

            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            return null;
        }
    }

    public static Bitmap? Crop(Bitmap source, PixelRect rect)
    {
        var bounds = new PixelRect(0, 0, source.Width, source.Height);
        PixelRect clipped = rect.Intersect(bounds);
        if (clipped.IsEmpty)
            return null;

        return source.Clone(
            new Rectangle(clipped.X, clipped.Y, clipped.Width, clipped.Height),
            PixelFormat.Format32bppRgb);
    }

    public static bool CopyToClipboard(Bitmap source)
    {
        try
        {
            Forms.Clipboard.SetImage(source);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void SavePng(Bitmap source, string path)
    {
        using FileStream stream = File.Create(path);
        source.Save(stream, ImageFormat.Png);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDc);

    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(
        IntPtr hdcDest, int xDest, int yDest, int width, int height,
        IntPtr hdcSrc, int xSrc, int ySrc, uint rop);
}
