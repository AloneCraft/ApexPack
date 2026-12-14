using System.Collections.Generic;
using ApexPack.BenchmarkSuite.Contracts;
using ApexPack.BenchmarkSuite.Execution;

namespace ApexPack.BenchmarkSuite.Scenarios;

internal static class ScenarioCatalog
{
    private static readonly IBenchmarkScenario[] s_all = BuildAll();
    private static readonly ScenarioDescriptor[] s_descriptors = BuildDescriptors(s_all);

    internal static IBenchmarkScenario[] All => s_all;

    internal static IReadOnlyList<ScenarioDescriptor> Descriptors => s_descriptors;

    private static IBenchmarkScenario[] BuildAll()
    {
        var scenarios = new List<IBenchmarkScenario>(96);
        TierScenarios.AddTo(scenarios);
        ComparisonScenarios.AddTo(scenarios);
        return scenarios.ToArray();
    }

    private static ScenarioDescriptor[] BuildDescriptors(IBenchmarkScenario[] scenarios)
    {
        var descriptors = new ScenarioDescriptor[scenarios.Length];
        for (int i = 0; i < scenarios.Length; i++)
        {
            descriptors[i] = scenarios[i].Descriptor;
        }
        return descriptors;
    }
}
