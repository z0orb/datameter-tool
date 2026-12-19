using System.Windows.Controls;
using DataMeter.App.ViewModels;
using DataMeter.Core.Formatting;
using ScottPlot;
using ScottPlot.Plottables;
using ScottPlot.TickGenerators;

namespace DataMeter.App.Views;

public partial class TimelineControl : UserControl
{
    private const int RollingWindowSeconds = 300;
    private const double MinYAxisKbps = 10.0;

    private readonly List<double> _seconds = [];
    private readonly List<double> _downKbps = [];
    private readonly List<double> _upKbps = [];

    private readonly Scatter _downScatter;
    private readonly Scatter _upScatter;
    private bool _fullSessionMode;

    public TimelineControl()
    {
        InitializeComponent();

        var plot = PlotControl.Plot;
        plot.FigureBackground.Color = Color.FromHex("#1F1F1F");
        plot.DataBackground.Color = Color.FromHex("#181818");
        plot.Grid.MajorLineColor = Color.FromHex("#2E2E2E");
        plot.Axes.Color(Color.FromHex("#A0A0A0"));
        plot.Axes.Right.MinimumSize = 20;

        plot.Axes.Bottom.TickGenerator = new NumericAutomatic
        {
            LabelFormatter = static value => DurationFormatter.FormatElapsed((int)Math.Max(0, Math.Round(value))),
        };
        plot.Axes.Left.TickGenerator = new NumericAutomatic
        {
            LabelFormatter = static value => value >= 1000 ? $"{value / 1000.0:0.0} MB/s" : $"{value:0} KB/s",
        };

        _downScatter = plot.Add.Scatter(_seconds, _downKbps);
        _downScatter.LegendText = "Download";
        _downScatter.Color = Color.FromHex("#4CC2FF");
        _downScatter.LineWidth = 2;
        _downScatter.MarkerSize = 0;
        _downScatter.FillY = true;
        _downScatter.FillYColor = Color.FromHex("#4CC2FF").WithAlpha(0.18);

        _upScatter = plot.Add.Scatter(_seconds, _upKbps);
        _upScatter.LegendText = "Upload";
        _upScatter.Color = Color.FromHex("#F59E0B");
        _upScatter.LineWidth = 2;
        _upScatter.MarkerSize = 0;
        _upScatter.FillY = true;
        _upScatter.FillYColor = Color.FromHex("#F59E0B").WithAlpha(0.14);

        plot.ShowLegend(Alignment.UpperLeft);
        plot.Legend.BackgroundColor = Color.FromHex("#252525").WithAlpha(0.85);
        plot.Legend.FontColor = Color.FromHex("#E5E5E5");
        plot.Legend.OutlineColor = Color.FromHex("#3A3A3A");

        PlotControl.UserInputProcessor.IsEnabled = false;
        ApplyAxisLimits();
        PlotControl.Refresh();
    }

    public void AppendPoint(TimelinePoint point)
    {
        _seconds.Add(point.SecondOffset);
        _downKbps.Add(point.DownKbps);
        _upKbps.Add(point.UpKbps);

        ApplyAxisLimits();
        PlotControl.Refresh();
    }

    public void Hydrate(IReadOnlyList<TimelinePoint> points)
    {
        ArgumentNullException.ThrowIfNull(points);

        _seconds.Clear();
        _downKbps.Clear();
        _upKbps.Clear();

        foreach (var point in points)
        {
            _seconds.Add(point.SecondOffset);
            _downKbps.Add(point.DownKbps);
            _upKbps.Add(point.UpKbps);
        }

        ApplyAxisLimits();
        PlotControl.Refresh();
    }

    public void Reset()
    {
        _seconds.Clear();
        _downKbps.Clear();
        _upKbps.Clear();

        ApplyAxisLimits();
        PlotControl.Refresh();
    }

    public void SetFullSessionMode(bool fullSession)
    {
        _fullSessionMode = fullSession;
        ApplyAxisLimits();
        PlotControl.Refresh();
    }

    private void ApplyAxisLimits()
    {
        var plot = PlotControl.Plot;

        if (_seconds.Count == 0)
        {
            plot.Axes.SetLimits(0, RollingWindowSeconds, 0, MinYAxisKbps);
            return;
        }

        var latest = _seconds[^1];
        double xMin;
        double xMax;

        if (_fullSessionMode || latest <= RollingWindowSeconds)
        {
            xMin = 0;
            xMax = Math.Max(60, latest);
        }
        else
        {
            xMax = latest;
            xMin = latest - RollingWindowSeconds;
        }

        var visiblePeak = MinYAxisKbps;
        for (var i = _seconds.Count - 1; i >= 0; i--)
        {
            if (_seconds[i] < xMin)
            {
                break;
            }

            if (_downKbps[i] > visiblePeak)
            {
                visiblePeak = _downKbps[i];
            }

            if (_upKbps[i] > visiblePeak)
            {
                visiblePeak = _upKbps[i];
            }
        }

        var yMax = Math.Max(MinYAxisKbps, visiblePeak * 1.15);
        plot.Axes.SetLimits(xMin, xMax, 0, yMax);
    }
}
