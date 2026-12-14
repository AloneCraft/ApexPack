using System;
using System.Collections.Generic;

namespace ApexPack.BenchmarkSuite.Contracts;

/// <summary>
/// Immutable, JSON-serializable snapshot of a benchmark run (complete or cancelled partial run).
/// </summary>
public sealed record BenchmarkReport(
    DateTime TimestampUtc,
    string RuntimeDescription,
    string ProfileName,
    BenchmarkSummary Summary,
    IReadOnlyList<ScenarioResult> Results);
