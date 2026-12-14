using Microsoft.UI.Xaml.Media;

namespace ApexPack.BenchmarkGui.Presentation;

public sealed class UpstreamVerdictCountItem
{
    public string Verdict { get; }
    public string Label { get; }
    public bool IsFilterable { get; }
    public SolidColorBrush ForegroundBrush { get; }

    public UpstreamVerdictCountItem(string verdict, string label, bool isFilterable, SolidColorBrush foregroundBrush)
    {
        Verdict = verdict;
        Label = label;
        IsFilterable = isFilterable;
        ForegroundBrush = foregroundBrush;
    }
}
