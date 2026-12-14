using System.Globalization;
using ApexPack.BenchmarkSuite.Contracts;
using Microsoft.UI.Xaml.Media;

namespace ApexPack.BenchmarkGui.Presentation;

/// <summary>
/// Immutable, pre-formatted row model for zero-overhead x:Bind Mode=OneTime rendering.
/// </summary>
public sealed class BenchmarkRowViewModel
{
    public string Tier { get; }
    public string Description { get; }
    public string ApexSerText { get; }
    public string MpSerText { get; }
    public string SerSpeedupText { get; }
    public SolidColorBrush SerSpeedupBrush { get; }
    public string ApexDesText { get; }
    public string MpDesText { get; }
    public string DesSpeedupText { get; }
    public SolidColorBrush DesSpeedupBrush { get; }
    public string ApexBytesText { get; }
    public string MpBytesText { get; }
    public string ApexSerAllocText { get; }
    public string MpSerAllocText { get; }
    public string ApexDesAllocText { get; }
    public string MpDesAllocText { get; }
    public string StatusBadgeText { get; }
    public SolidColorBrush StatusBadgeBrush { get; }
    public SolidColorBrush RowBackgroundBrush { get; }

    private BenchmarkRowViewModel(in ScenarioResult result, bool isAlternate)
    {
        var d = result.Descriptor;
        var m = result.Metrics;
        var inv = CultureInfo.InvariantCulture;

        Tier = d.Tier;
        Description = d.Description;
        ApexSerText = $"{m.ApexSerializeNs.ToString("F1", inv)} ns";
        MpSerText = $"{m.MpSerializeNs.ToString("F1", inv)} ns";
        SerSpeedupText = $"{m.SerializeSpeedup.ToString("F2", inv)}x";
        SerSpeedupBrush = ToneBrushMap.Get(RatioTone(m.SerializeSpeedup));
        ApexDesText = $"{m.ApexDeserializeNs.ToString("F1", inv)} ns";
        MpDesText = $"{m.MpDeserializeNs.ToString("F1", inv)} ns";
        DesSpeedupText = $"{m.DeserializeSpeedup.ToString("F2", inv)}x";
        DesSpeedupBrush = ToneBrushMap.Get(RatioTone(m.DeserializeSpeedup));
        ApexBytesText = m.ApexSizeBytes.ToString(inv);
        MpBytesText = m.MpSizeBytes.ToString(inv);
        ApexSerAllocText = m.ApexSerializeAllocBytes.ToString(inv);
        MpSerAllocText = m.MpSerializeAllocBytes.ToString(inv);
        ApexDesAllocText = m.ApexDeserializeAllocBytes.ToString(inv);
        MpDesAllocText = m.MpDeserializeAllocBytes.ToString(inv);

        (StatusBadgeText, var badgeTone) = FormatOutcome(m.Outcome);
        StatusBadgeBrush = ToneBrushMap.Get(badgeTone);
        RowBackgroundBrush = ToneBrushMap.RowBackground(isAlternate);
    }

    public static BenchmarkRowViewModel From(in ScenarioResult result, bool isAlternate)
        => new(in result, isAlternate);

    private static SemanticTone RatioTone(double speedup) => speedup switch
    {
        >= 1.03 => SemanticTone.Positive,
        < 0.97 => SemanticTone.Negative,
        _ => SemanticTone.Neutral,
    };

    private static (string Label, SemanticTone Tone) FormatOutcome(ScenarioOutcome outcome) => outcome switch
    {
        ScenarioOutcome.VerificationFailed => ("× 検証失敗 (Mismatch)", SemanticTone.Negative),
        ScenarioOutcome.Dominant => ("★ 圧勝 (Dominant)", SemanticTone.Positive),
        ScenarioOutcome.Win => ("✓ 優勢 (Win)", SemanticTone.Positive),
        ScenarioOutcome.Parity => ("= 拮抗 (Parity)", SemanticTone.Info),
        _ => ("△ 弱点 (Weakness)", SemanticTone.Warning),
    };
}
