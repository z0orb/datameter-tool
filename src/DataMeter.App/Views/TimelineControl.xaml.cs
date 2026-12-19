using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DataMeter.App.ViewModels;
using DataMeter.Core.Formatting;
using DataMeter.Core.Models;
using ScottPlot;
using ScottPlot.Plottables;
using ScottPlot.TickGenerators;
using Color = ScottPlot.Color;

namespace DataMeter.App.Views;

public partial class TimelineControl : UserControl
{
    private const int RollingWindowSeconds = 300;
    private const double MinYAxisKbps = 10.0;
    private const double DragThresholdPixels = 4.0;

    private readonly List<double> _seconds = [];
    private readonly List<double> _downKbps = [];
    private readonly List<double> _upKbps = [];
    private readonly List<HorizontalSpan> _spikeSpans = [];
    private readonly List<SpikeEvent> _spikes = [];

    private readonly Scatter _downScatter;
    private readonly Scatter _upScatter;
    private HorizontalSpan? _selectionSpan;
    private bool _fullSessionMode;

    private bool _isDragging;
    private Point _dragStartPoint;
    private int _dragStartSecond;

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
        PlotControl.PreviewMouseLeftButtonDown += OnPlotMouseDown;
        PlotControl.PreviewMouseMove += OnPlotMouseMove;
        PlotControl.PreviewMouseLeftButtonUp += OnPlotMouseUp;

        ApplyAxisLimits();
        PlotControl.Refresh();
    }

    public bool IsInteractive { get; set; }

    public event Action<int, int>? RangeSelected;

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

    public void SetSpikes(IReadOnlyList<SpikeEvent> spikes)
    {
        var plot = PlotControl.Plot;
        foreach (var span in _spikeSpans)
        {
            plot.Remove(span);
        }

        _spikeSpans.Clear();
        _spikes.Clear();

        if (spikes is null || spikes.Count == 0)
        {
            PlotControl.Refresh();
            return;
        }

        foreach (var spike in spikes)
        {
            _spikes.Add(spike);
            var span = plot.Add.HorizontalSpan(spike.StartSecond, Math.Max(spike.StartSecond + 1, spike.EndSecond));
            span.FillStyle.Color = Color.FromHex("#F59E0B").WithAlpha(0.16);
            span.LineStyle.Color = Color.FromHex("#F59E0B").WithAlpha(0.55);
            span.LineStyle.Width = 1;
            _spikeSpans.Add(span);
        }

        PlotControl.Refresh();
    }

    public void SetSelectedRange(int? startSecond, int? endSecond)
    {
        var plot = PlotControl.Plot;

        if (!startSecond.HasValue || !endSecond.HasValue)
        {
            if (_selectionSpan is not null)
            {
                plot.Remove(_selectionSpan);
                _selectionSpan = null;
            }

            PlotControl.Refresh();
            return;
        }

        var x1 = Math.Min(startSecond.Value, endSecond.Value);
        var x2 = Math.Max(x1 + 1, Math.Max(startSecond.Value, endSecond.Value));

        if (_selectionSpan is null)
        {
            _selectionSpan = plot.Add.HorizontalSpan(x1, x2);
            _selectionSpan.FillStyle.Color = Color.FromHex("#4CC2FF").WithAlpha(0.24);
            _selectionSpan.LineStyle.Color = Color.FromHex("#4CC2FF").WithAlpha(0.9);
            _selectionSpan.LineStyle.Width = 1.5f;
        }
        else
        {
            _selectionSpan.X1 = x1;
            _selectionSpan.X2 = x2;
        }

        PlotControl.Refresh();
    }

    public void Reset()
    {
        _seconds.Clear();
        _downKbps.Clear();
        _upKbps.Clear();

        SetSpikes([]);
        SetSelectedRange(null, null);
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

    private void OnPlotMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!IsInteractive || _seconds.Count == 0)
        {
            return;
        }

        _dragStartPoint = e.GetPosition(PlotControl);
        _dragStartSecond = GetSecondFromPoint(_dragStartPoint);
        _isDragging = true;
        PlotControl.CaptureMouse();
    }

    private void OnPlotMouseMove(object sender, MouseEventArgs e)
    {
        if (!IsInteractive || !_isDragging || _seconds.Count == 0)
        {
            return;
        }

        var current = e.GetPosition(PlotControl);
        if (Math.Abs(current.X - _dragStartPoint.X) < DragThresholdPixels)
        {
            return;
        }

        var currentSecond = GetSecondFromPoint(current);
        var (start, end) = NormalizeSelection(_dragStartSecond, currentSecond);
        SetSelectedRange(start, end);
    }

    private void OnPlotMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!IsInteractive || !_isDragging)
        {
            return;
        }

        _isDragging = false;
        PlotControl.ReleaseMouseCapture();

        if (_seconds.Count == 0)
        {
            return;
        }

        var releasePoint = e.GetPosition(PlotControl);
        var isClick = Math.Abs(releasePoint.X - _dragStartPoint.X) < DragThresholdPixels;
        var maxSec = Math.Max(1, (int)Math.Round(_seconds[^1]));

        int start;
        int end;

        if (isClick)
        {
            var clickedSec = GetSecondFromPoint(releasePoint);
            var matchedSpike = _spikes.FirstOrDefault(
                s => clickedSec >= s.StartSecond - 2 && clickedSec <= s.EndSecond + 2);

            if (matchedSpike is not null)
            {
                start = matchedSpike.StartSecond;
                end = matchedSpike.EndSecond;
            }
            else
            {
                start = Math.Max(1, clickedSec - 5);
                end = Math.Min(maxSec, clickedSec + 5);
            }
        }
        else
        {
            var releaseSecond = GetSecondFromPoint(releasePoint);
            (start, end) = NormalizeSelection(_dragStartSecond, releaseSecond);
        }

        SetSelectedRange(start, end);
        RangeSelected?.Invoke(start, end);
    }

    private int GetSecondFromPoint(Point point)
    {
        var dpi = VisualTreeHelper.GetDpi(PlotControl);
        var pixel = new Pixel((float)(point.X * dpi.DpiScaleX), (float)(point.Y * dpi.DpiScaleY));
        var coords = PlotControl.Plot.GetCoordinates(pixel);
        var maxSec = _seconds.Count > 0 ? Math.Max(1, (int)Math.Round(_seconds[^1])) : 1;
        return Math.Clamp((int)Math.Round(coords.X), 1, maxSec);
    }

    private (int Start, int End) NormalizeSelection(int a, int b)
    {
        var maxSec = _seconds.Count > 0 ? Math.Max(1, (int)Math.Round(_seconds[^1])) : 1;
        var start = Math.Clamp(Math.Min(a, b), 1, maxSec);
        var end = Math.Clamp(Math.Max(a, b), start, maxSec);
        return (start, end);
    }
}
