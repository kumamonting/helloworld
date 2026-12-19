using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace HelloWorld;

internal static class IconRenderer
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public static Icon CreateBadgeIcon(string label, Color backgroundColor, Color textColor)
    {
        const int size = 32;
        using var bitmap = new Bitmap(size, size);
        using var g = Graphics.FromImage(bitmap);

        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);

        using var path = CreateRoundedRect(new Rectangle(1, 1, size - 2, size - 2), 8);
        using var bgBrush = new SolidBrush(backgroundColor);
        g.FillPath(bgBrush, path);

        var fontSize = label.Length switch
        {
            <= 2 => 14.5f,
            3 => 11.5f,
            _ => 9.5f
        };

        using var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel);
        using var textBrush = new SolidBrush(textColor);
        using var format = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap
        };

        g.DrawString(label, font, textBrush, new RectangleF(0, 1, size, size), format);

        var hIcon = bitmap.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    public static Color GetWeatherAccentColor(int weatherCode) => weatherCode switch
    {
        0 => Color.FromArgb(245, 158, 11),           // Sunny - amber
        1 or 2 => Color.FromArgb(59, 130, 246),      // Partly cloudy - blue
        3 => Color.FromArgb(100, 116, 139),          // Overcast - slate
        45 or 48 => Color.FromArgb(107, 114, 128),   // Fog - gray
        51 or 53 or 55 or 56 or 57 => Color.FromArgb(14, 165, 233), // Drizzle - sky
        61 or 63 or 65 or 66 or 67 or 80 or 81 or 82 => Color.FromArgb(37, 99, 235), // Rain
        71 or 73 or 75 or 77 or 85 or 86 => Color.FromArgb(99, 102, 241), // Snow - indigo
        95 or 96 or 99 => Color.FromArgb(124, 58, 237), // Thunderstorm - violet
        _ => Color.FromArgb(56, 189, 248)
    };

    private static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
    {
        int diameter = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}
