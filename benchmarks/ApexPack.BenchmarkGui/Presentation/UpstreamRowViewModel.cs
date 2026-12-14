using System.Globalization;
using Microsoft.UI.Xaml.Media;
using Upstream.Runner;

namespace ApexPack.BenchmarkGui.Presentation;

/// <summary>
/// Immutable, pre-formatted row view model for UpstreamComparison rows (x:Bind Mode=OneTime).
/// </summary>
public sealed class UpstreamRowViewModel
{
    public ComparisonRow Source { get; }
    public string ClassName { get; }
    public string TestName { get; }
    public string Verdict { get; }
    public SolidColorBrush VerdictBrush { get; }
    public string MemoryPackStatusText { get; }
    public string ApexPackStatusText { get; }
    public string CallsText { get; }
    public string MeasurementNote { get; }
    public string MpSerializeText { get; }
    public string ApexSerializeText { get; }
    public string SerializeSpeedupText { get; }
    public SolidColorBrush SerializeSpeedupBrush { get; }
    public string MpDeserializeText { get; }
    public string ApexDeserializeText { get; }
    public string DeserializeSpeedupText { get; }
    public SolidColorBrush DeserializeSpeedupBrush { get; }
    public string MpBytesText { get; }
    public string ApexBytesText { get; }
    public string SizeRatioText { get; }
    public SolidColorBrush SizeRatioBrush { get; }
    public SolidColorBrush RowBackgroundBrush { get; }

    public UpstreamRowViewModel(ComparisonRow row, bool isAlternate)
    {
        var inv = CultureInfo.InvariantCulture;
        Source = row;
        ClassName = row.Class;
        TestName = row.TestName;
        Verdict = row.Verdict;
        VerdictBrush = ToneBrushMap.Get(VerdictTone(row.Verdict));
        MemoryPackStatusText = FormatStatus(row.MemoryPackStatus);
        ApexPackStatusText = FormatStatus(row.ApexPackStatus);
        CallsText = row.Calls.ToString(inv);
        MeasurementNote = row.MeasurementNote;
        MpSerializeText = FormatNs(row.MemoryPackSerializeNs);
        ApexSerializeText = FormatNs(row.ApexPackSerializeNs);
        SerializeSpeedupText = FormatRatio(row.SerializeSpeedup);
        SerializeSpeedupBrush = ToneBrushMap.Get(RatioTone(row.SerializeSpeedup));
        MpDeserializeText = FormatNs(row.MemoryPackDeserializeNs);
        ApexDeserializeText = FormatNs(row.ApexPackDeserializeNs);
        DeserializeSpeedupText = FormatRatio(row.DeserializeSpeedup);
        DeserializeSpeedupBrush = ToneBrushMap.Get(RatioTone(row.DeserializeSpeedup));
        MpBytesText = row.MemoryPackBytes.HasValue ? row.MemoryPackBytes.Value.ToString("N0", inv) : "";
        ApexBytesText = row.ApexPackBytes.HasValue ? row.ApexPackBytes.Value.ToString("N0", inv) : "";
        SizeRatioText = FormatRatio(row.SizeRatio);
        SizeRatioBrush = ToneBrushMap.Get(RatioTone(row.SizeRatio));
        RowBackgroundBrush = ToneBrushMap.RowBackground(isAlternate);
    }

    public static SemanticTone VerdictTone(string? verdict) => verdict switch
    {
        Verdicts.Match => SemanticTone.Positive,
        Verdicts.Replaced => SemanticTone.Teal,
        Verdicts.OutOfScope => SemanticTone.Muted,
        Verdicts.DesignDifference => SemanticTone.Warning,
        Verdicts.Skipped => SemanticTone.Muted,
        Verdicts.BothFailed => SemanticTone.Peach,
        _ => SemanticTone.Negative,
    };

    public static string FormatStatus(string? status) => status switch
    {
        "pass" => "合格",
        "fail" => "失敗",
        "skip" => "スキップ",
        _ => status ?? "",
    };

    private static SemanticTone RatioTone(double? ratio) => ratio switch
    {
        >= 1.05 => SemanticTone.Positive,
        <= 0.95 => SemanticTone.Negative,
        _ => SemanticTone.Neutral,
    };

    private static string FormatNs(double? ns)
        => ns.HasValue ? $"{ns.Value.ToString("N1", CultureInfo.InvariantCulture)} ns" : "";

    private static string FormatRatio(double? ratio)
        => ratio.HasValue ? $"{ratio.Value.ToString("F2", CultureInfo.InvariantCulture)}x" : "";
}
