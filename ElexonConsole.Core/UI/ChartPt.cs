namespace ElexonConsole.UI;

/// <summary>A point of a chart series: X (minutes, period number...) and value.</summary>
public readonly record struct ChartPt(double X, double V);
