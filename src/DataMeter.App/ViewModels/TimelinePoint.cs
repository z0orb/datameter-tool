namespace DataMeter.App.ViewModels;

public readonly record struct TimelinePoint(int SecondOffset, double DownKbps, double UpKbps);
