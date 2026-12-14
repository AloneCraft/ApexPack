namespace ApexPack.BenchmarkSuite.Contracts;

/// <summary>
/// Immutable execution profile separating timing accuracy parameters from scenario logic.
/// </summary>
public readonly record struct BenchmarkProfile(
    string Name,
    int WarmupMs,
    int TieredJitSettleMs,
    double BatchTargetMs,
    int Rounds,
    bool MeasureAllocations,
    bool PayloadOnly = false)
{
    /// <summary>
    /// High-precision desktop/CLI profile allowing tiered JIT promotion and multi-round median filtering.
    /// </summary>
    public static BenchmarkProfile Accurate { get; } = new(
        Name: "Accurate",
        WarmupMs: 500,
        TieredJitSettleMs: 300,
        BatchTargetMs: 15.0,
        Rounds: 11,
        MeasureAllocations: true);

    /// <summary>
    /// Fast, responsive profile tailored for Browser WebAssembly functional verification.
    /// Avoids blocking sleeps and keeps each scenario short enough for smooth row-by-row UI updates.
    /// </summary>
    public static BenchmarkProfile Browser { get; } = new(
        Name: "Browser",
        WarmupMs: 20,
        TieredJitSettleMs: 0,
        BatchTargetMs: 5.0,
        Rounds: 3,
        MeasureAllocations: true);

    /// <summary>
    /// Roundtrip verification and payload/allocation measurement without timing rounds.
    /// </summary>
    public static BenchmarkProfile PayloadVerification { get; } = new(
        Name: "PayloadVerification",
        WarmupMs: 0,
        TieredJitSettleMs: 0,
        BatchTargetMs: 0.0,
        Rounds: 0,
        MeasureAllocations: true,
        PayloadOnly: true);
}
