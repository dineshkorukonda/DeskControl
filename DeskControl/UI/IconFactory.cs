using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace DeskControl.UI;

internal static class IconFactory
{
    public static Icon CreateTrayIcon(bool lightTaskbar)
    {
        const int size = 32;
        using var bmp = RenderGlyphBitmap(size, lightTaskbar, roundedPlate: false);
        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(hIcon);
        }
    }

    public static BitmapSource CreateWindowIcon(bool darkSurface)
    {
        const int size = 64;
        using var bmp = RenderGlyphBitmap(size, lightForeground: false, roundedPlate: true, darkPlate: darkSurface);
        IntPtr hIcon = bmp.GetHicon();
        try
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(
                hIcon,
                Int32Rect.Empty,
                BitmapSizeOptions.FromWidthAndHeight(size, size));
            source.Freeze();
            return source;
        }
        finally
        {
            NativeMethods.DestroyIcon(hIcon);
        }
    }

    private static Bitmap RenderGlyphBitmap(int size, bool lightForeground, bool roundedPlate, bool darkPlate = true)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);

        float s = size / 32f;

        Color primary;
        Color accent;
        if (roundedPlate)
        {
            var plateColor = darkPlate ? Color.FromArgb(255, 10, 10, 10) : Color.FromArgb(255, 245, 246, 248);
            var borderColor = darkPlate ? Color.FromArgb(72, 255, 255, 255) : Color.FromArgb(44, 0, 0, 0);
            using var platePath = CreateRoundedRect(new RectangleF(1.5f * s, 1.5f * s, 29f * s, 29f * s), 7f * s);
            using var plateBrush = new SolidBrush(plateColor);
            using var platePen = new Pen(borderColor, 1.2f * s);
            g.FillPath(plateBrush, platePath);
            g.DrawPath(platePen, platePath);

            primary = darkPlate ? Color.FromArgb(255, 245, 245, 245) : Color.FromArgb(255, 17, 19, 24);
            accent = darkPlate ? Color.FromArgb(255, 91, 156, 246) : Color.FromArgb(255, 0, 103, 192);
        }
        else
        {
            primary = lightForeground ? Color.FromArgb(255, 24, 26, 32) : Color.FromArgb(255, 245, 245, 245);
            accent = lightForeground ? Color.FromArgb(255, 0, 103, 192) : Color.FromArgb(255, 91, 156, 246);
        }

        // Precision dual mixer tracks + active accent dial & camera status dot
        using var trackPen = new Pen(primary, 2.5f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var accentPen = new Pen(accent, 2.5f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var primaryBrush = new SolidBrush(primary);
        using var accentBrush = new SolidBrush(accent);

        // Top slider track
        g.DrawLine(trackPen, 5.5f * s, 10.5f * s, 26.5f * s, 10.5f * s);
        g.FillEllipse(accentBrush, 16.5f * s, 6.8f * s, 7.4f * s, 7.4f * s);

        // Bottom slider track
        g.DrawLine(trackPen, 5.5f * s, 21.5f * s, 26.5f * s, 21.5f * s);
        g.FillEllipse(primaryBrush, 8.2f * s, 17.8f * s, 7.4f * s, 7.4f * s);

        // Subtle inner cutout on knobs for crisp readability at 16px
        using var innerDot = new SolidBrush(roundedPlate ? (darkPlate ? Color.FromArgb(255, 10, 10, 10) : Color.White) : Color.FromArgb(160, 0, 0, 0));
        g.FillEllipse(innerDot, 18.8f * s, 9.1f * s, 2.8f * s, 2.8f * s);
        g.FillEllipse(innerDot, 10.5f * s, 20.1f * s, 2.8f * s, 2.8f * s);

        return bmp;
    }

    private static GraphicsPath CreateRoundedRect(RectangleF bounds, float radius)
    {
        float d = radius * 2f;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
