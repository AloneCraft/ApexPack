namespace ApexPack.BenchmarkSuite.Contracts;

/// <summary>
/// Pure domain classification of a benchmark scenario outcome without UI presentation text.
/// </summary>
public enum ScenarioOutcome : byte
{
    VerificationFailed = 0,
    Dominant = 1,
    Win = 2,
    Parity = 3,
    Weakness = 4,
}
