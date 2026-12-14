namespace ApexPack.BenchmarkSuite.Contracts;

/// <summary>
/// A single completed scenario result emitted incrementally during benchmark execution.
/// </summary>
public readonly record struct ScenarioResult(
    int Index,
    int Total,
    ScenarioDescriptor Descriptor,
    ScenarioMetrics Metrics);
