using System;

namespace ApexPack.BenchmarkSuite.Contracts;

/// <summary>
/// Immutable raw and derived measurement metrics for one scenario comparison (ApexPack vs MemoryPack).
/// </summary>
public readonly record struct ScenarioMetrics(
    double ApexSerializeNs,
    double ApexDeserializeNs,
    int ApexSizeBytes,
    long ApexSerializeAllocBytes,
    long ApexDeserializeAllocBytes,
    double MpSerializeNs,
    double MpDeserializeNs,
    int MpSizeBytes,
    long MpSerializeAllocBytes,
    long MpDeserializeAllocBytes,
    bool RoundtripVerified)
{
    public double SerializeSpeedup => ApexSerializeNs > 0 ? MpSerializeNs / ApexSerializeNs : 1.0;

    public double DeserializeSpeedup => ApexDeserializeNs > 0 ? MpDeserializeNs / ApexDeserializeNs : 1.0;

    public double SizeRatioVsMp => MpSizeBytes > 0 ? (double)ApexSizeBytes / MpSizeBytes : 1.0;

    /// <summary>
    /// 総合倍率 = 速度倍率 × サイズ倍率(MemoryPack のサイズ ÷ ApexPack のサイズ)。1 より大きければ ApexPack の勝ち。
    /// </summary>
    public double OverallSerialize => SerializeSpeedup / SizeRatioVsMp;

    /// <summary>逆直列化の総合倍率(速度倍率 × サイズ倍率)。</summary>
    public double OverallDeserialize => DeserializeSpeedup / SizeRatioVsMp;

    /// <summary>
    /// 速度は serialize / deserialize の遅い方で判定する。3% 未満の差は計測ノイズと区別できないため拮抗とする。
    /// </summary>
    public ScenarioOutcome Outcome
    {
        get
        {
            if (!RoundtripVerified) return ScenarioOutcome.VerificationFailed;
            double worst = Math.Min(SerializeSpeedup, DeserializeSpeedup);
            bool sizeOk = SizeRatioVsMp <= 1.0;
            if (worst >= 1.25 && sizeOk) return ScenarioOutcome.Dominant;
            if (worst >= 1.03 && sizeOk) return ScenarioOutcome.Win;
            if (worst >= 0.97 && sizeOk) return ScenarioOutcome.Parity;
            return ScenarioOutcome.Weakness;
        }
    }
}
