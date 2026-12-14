namespace ApexPack.BenchmarkSuite.Contracts;

/// <summary>
/// Immutable metadata identifying a single benchmark scenario.
/// </summary>
public readonly record struct ScenarioDescriptor(string Id, string Tier, string Description)
{
    public string DisplayName => $"{Tier}: {Description}";
}
