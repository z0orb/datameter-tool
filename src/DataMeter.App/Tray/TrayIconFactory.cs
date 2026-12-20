using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace DataMeter.App.Tray;

public static class TrayIconFactory
{
    private const int IconSize = 32;

    private static readonly Dictionary<TrayState, Icon> Cache = [];
    private static readonly object SyncLock = new();

    public static Icon CreateIconCopy(TrayState state) => (Icon)GetIcon(state).Clone();

    public static Icon GetIcon(TrayState state)
    {
        lock (SyncLock)
        {
            if (Cache.TryGetValue(state, out var existing))
            {
                return existing;
            }

            var created = BuildIcon(state);
            Cache[state] = created;
            return created;
        }
    }

    private static Icon BuildIcon(TrayState state)
    {
        var accentHex = state switch
        {
            TrayState.Logging => "#22C55E",
            TrayState.Paused => "#F59E0B",
            TrayState.Alert => "#EF4444",
            _ => "#64748B",
        };

        var outerColor = ColorTranslator.FromHtml("#18181B");
        var accentColor = ColorTranslator.FromHtml(accentHex);
        var barColor = ColorTranslator.FromHtml("#F3F4F6");

        using var bitmap = new Bitmap(IconSize, IconSize, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.Clear(Color.Transparent);

            using var outerBrush = new SolidBrush(outerColor);
            using var borderPen = new Pen(accentColor, 3.2f);
            using var accentBrush = new SolidBrush(accentColor);
            using var barBrush = new SolidBrush(barColor);

            graphics.FillEllipse(outerBrush, 2.5f, 2.5f, 27f, 27f);
            graphics.DrawEllipse(borderPen, 2.5f, 2.5f, 27f, 27f);

            // Minimal upward/downward meter bars.
            graphics.FillRectangle(accentBrush, 8.8f, 15.2f, 4.4f, 8.8f);
            graphics.FillRectangle(barBrush, 14.4f, 9.2f, 4.4f, 14.8f);
            graphics.FillRectangle(accentBrush, 20.0f, 12.2f, 4.4f, 11.8f);
        }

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

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
