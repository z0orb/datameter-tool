using System.Windows;
using System.Windows.Media;

namespace DataMeter.App.Tray;

public static class TrayIconFactory
{
    private static readonly Dictionary<TrayState, ImageSource> Cache = [];
    private static readonly object SyncLock = new();

    public static ImageSource GetIcon(TrayState state)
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

    private static DrawingImage BuildIcon(TrayState state)
    {
        var accentHex = state switch
        {
            TrayState.Logging => "#22C55E",
            TrayState.Paused => "#F59E0B",
            TrayState.Alert => "#EF4444",
            _ => "#64748B",
        };

        var outerBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#18181B"));
        outerBrush.Freeze();
        var borderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(accentHex));
        borderBrush.Freeze();
        var barBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F3F4F6"));
        barBrush.Freeze();

        var group = new DrawingGroup();

        var bgPen = new Pen(borderBrush, 1.8);
        bgPen.Freeze();
        group.Children.Add(new GeometryDrawing(
            outerBrush,
            bgPen,
            new EllipseGeometry(new Point(8, 8), 6.8, 6.8)));

        // Minimal upward/downward meter bars.
        group.Children.Add(new GeometryDrawing(
            borderBrush,
            null,
            new RectangleGeometry(new Rect(4.4, 7.6, 2.2, 4.4), 0.6, 0.6)));
        group.Children.Add(new GeometryDrawing(
            barBrush,
            null,
            new RectangleGeometry(new Rect(7.2, 4.6, 2.2, 7.4), 0.6, 0.6)));
        group.Children.Add(new GeometryDrawing(
            borderBrush,
            null,
            new RectangleGeometry(new Rect(10.0, 6.1, 2.2, 5.9), 0.6, 0.6)));

        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }
}
