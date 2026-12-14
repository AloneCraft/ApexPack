using ApexPack.BenchmarkSuite.Contracts;

namespace ApexPack.BenchmarkSuite.Execution;

/// <summary>
/// Outer per-scenario polymorphism boundary (invoked once per scenario, never inside timed loops).
/// </summary>
internal interface IBenchmarkScenario
{
    ScenarioDescriptor Descriptor { get; }
    ScenarioMetrics Execute(in BenchmarkProfile profile);
}
