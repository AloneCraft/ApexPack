using System;

namespace ApexPack.BenchmarkSuite.Contracts;

/// <summary>
/// Immutable aggregate KPI snapshot across completed scenarios.
/// </summary>
public readonly record struct BenchmarkSummary(
    int CompletedCount,
    int VerifiedCount,
    double GeometricMeanSerializeSpeedup,
    double GeometricMeanDeserializeSpeedup,
    double TotalSizeRatioVsMp,
    bool AllVerified)
{
    public static BenchmarkSummary Empty { get; } = new(0, 0, 1.0, 1.0, 1.0, true);
}

/// <summary>
/// O(1) incremental aggregator updating running geometric means and payload totals on every completed scenario.
/// </summary>
public struct BenchmarkSummaryAccumulator
{
    private double _logSumSer;
    private double _logSumDeser;
    private long _totalApexBytes;
    private long _totalMpBytes;
    private int _completedCount;
    private int _verifiedCount;
    private bool _hasFailure;

    public readonly int CompletedCount => _completedCount;

    public void Reset()
    {
        _logSumSer = 0;
        _logSumDeser = 0;
        _totalApexBytes = 0;
        _totalMpBytes = 0;
        _completedCount = 0;
        _verifiedCount = 0;
        _hasFailure = false;
    }

    public void Add(in ScenarioResult result)
    {
        var metrics = result.Metrics;
        Add(in metrics);
    }

    public void Add(in ScenarioMetrics metrics)
    {
        _completedCount++;
        double serSpeedup = metrics.SerializeSpeedup;
        double deserSpeedup = metrics.DeserializeSpeedup;
        if (serSpeedup > 0 && double.IsFinite(serSpeedup))
        {
            _logSumSer += Math.Log(serSpeedup);
        }
        if (deserSpeedup > 0 && double.IsFinite(deserSpeedup))
        {
            _logSumDeser += Math.Log(deserSpeedup);
        }
        _totalApexBytes += metrics.ApexSizeBytes;
        _totalMpBytes += metrics.MpSizeBytes;
        if (metrics.RoundtripVerified)
        {
            _verifiedCount++;
        }
        else
        {
            _hasFailure = true;
        }
    }

    public readonly BenchmarkSummary Build()
    {
        if (_completedCount == 0)
        {
            return BenchmarkSummary.Empty;
        }

        return new BenchmarkSummary(
            CompletedCount: _completedCount,
            VerifiedCount: _verifiedCount,
            GeometricMeanSerializeSpeedup: Math.Exp(_logSumSer / _completedCount),
            GeometricMeanDeserializeSpeedup: Math.Exp(_logSumDeser / _completedCount),
            TotalSizeRatioVsMp: _totalMpBytes > 0 ? (double)_totalApexBytes / _totalMpBytes : 1.0,
            AllVerified: !_hasFailure);
    }
}
