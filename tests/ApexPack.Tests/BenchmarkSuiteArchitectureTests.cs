using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ApexPack.BenchmarkSuite.Contracts;
using ApexPack.BenchmarkSuite.Execution;
using ApexPack.BenchmarkSuite.Models;
using ApexPack.BenchmarkSuite.Security;
using ApexPack.BenchmarkSuite.Serialization;
using ApexPack.BenchmarkSuite.Verification;
using Xunit;

namespace ApexPack.Tests;

public sealed class BenchmarkSuiteArchitectureTests
{
    [Fact]
    public void SummaryAccumulator_MatchesBatchCalculationAndHandlesBoundaries()
    {
        var acc = new BenchmarkSummaryAccumulator();
        Assert.Equal(BenchmarkSummary.Empty, acc.Build());

        var m1 = new ScenarioMetrics(
            ApexSerializeNs: 100, ApexDeserializeNs: 50,
            ApexSizeBytes: 40, ApexSerializeAllocBytes: 48, ApexDeserializeAllocBytes: 64,
            MpSerializeNs: 200, MpDeserializeNs: 200,
            MpSizeBytes: 80, MpSerializeAllocBytes: 96, MpDeserializeAllocBytes: 128,
            RoundtripVerified: true);

        var m2 = new ScenarioMetrics(
            ApexSerializeNs: 200, ApexDeserializeNs: 100,
            ApexSizeBytes: 60, ApexSerializeAllocBytes: 72, ApexDeserializeAllocBytes: 80,
            MpSerializeNs: 100, MpDeserializeNs: 50,
            MpSizeBytes: 120, MpSerializeAllocBytes: 120, MpDeserializeAllocBytes: 140,
            RoundtripVerified: false);

        acc.Add(in m1);
        var afterFirst = acc.Build();
        Assert.Equal(1, afterFirst.CompletedCount);
        Assert.Equal(1, afterFirst.VerifiedCount);
        Assert.True(afterFirst.AllVerified);
        Assert.Equal(2.0, afterFirst.GeometricMeanSerializeSpeedup, precision: 6);
        Assert.Equal(4.0, afterFirst.GeometricMeanDeserializeSpeedup, precision: 6);
        Assert.Equal(0.5, afterFirst.TotalSizeRatioVsMp, precision: 6);

        acc.Add(in m2);
        var afterSecond = acc.Build();
        Assert.Equal(2, afterSecond.CompletedCount);
        Assert.Equal(1, afterSecond.VerifiedCount);
        Assert.False(afterSecond.AllVerified);
        // geom_mean(2.0, 0.5) = 1.0, geom_mean(4.0, 0.5) = sqrt(2)
        Assert.Equal(1.0, afterSecond.GeometricMeanSerializeSpeedup, precision: 6);
        Assert.Equal(Math.Sqrt(2.0), afterSecond.GeometricMeanDeserializeSpeedup, precision: 6);
        Assert.Equal(100.0 / 200.0, afterSecond.TotalSizeRatioVsMp, precision: 6);
    }

    [Fact]
    public void ScenarioMetrics_OutcomeClassifiesDominantWinParityWeaknessAndFailure()
    {
        static ScenarioMetrics Make(double apexSer, double mpSer, double apexDes, double mpDes, int apexSize, int mpSize, bool verified)
            => new(apexSer, apexDes, apexSize, 0, 0, mpSer, mpDes, mpSize, 0, 0, verified);

        Assert.Equal(ScenarioOutcome.VerificationFailed, Make(10, 100, 10, 100, 10, 100, false).Outcome);
        Assert.Equal(ScenarioOutcome.Dominant, Make(10, 15, 10, 13, 10, 10, true).Outcome);
        Assert.Equal(ScenarioOutcome.Win, Make(10, 11, 10, 10.5, 10, 10, true).Outcome);
        Assert.Equal(ScenarioOutcome.Parity, Make(10, 10, 10, 9.8, 10, 10, true).Outcome);
        Assert.Equal(ScenarioOutcome.Weakness, Make(10, 9, 10, 10, 10, 10, true).Outcome);
        Assert.Equal(ScenarioOutcome.Weakness, Make(10, 20, 10, 20, 11, 10, true).Outcome);
    }

    [Fact]
    public async Task BenchmarkRunner_StreamAsync_EmitsRowByRowAndHonorsCancellation()
    {
        var starting = new List<string>();
        var received = new List<ScenarioResult>();
        using var cts = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var result in BenchmarkRunner.StreamAsync(
                BenchmarkProfile.PayloadVerification,
                onStarting: (desc, current, total) => starting.Add($"{current}/{total}:{desc.Id}"),
                range: 0..4,
                cancellationToken: cts.Token))
            {
                received.Add(result);
                if (received.Count == 2)
                {
                    cts.Cancel();
                }
            }
        });

        Assert.Equal(2, received.Count);
        Assert.Equal(2, starting.Count);
        Assert.Equal(0, received[0].Index);
        Assert.Equal(1, received[1].Index);
        Assert.All(received, static r => Assert.True(r.Metrics.RoundtripVerified));
    }

    [Fact]
    public void BenchmarkRunner_VerifyPayloads_AllScenariosPass()
    {
        var results = BenchmarkRunner.VerifyPayloads();
        Assert.NotEmpty(results);
        Assert.Equal(BenchmarkRunner.Scenarios.Count, results.Count);
        Assert.All(results, static r => Assert.True(r.Metrics.RoundtripVerified, r.Descriptor.Id));
    }

    [Fact]
    public void SecurityProbeRunner_BlocksAllAttackVectors()
    {
        var report = SecurityProbeRunner.Run();
        Assert.Equal(3, report.TotalCount);
        Assert.Equal(3, report.BlockedCount);
        Assert.True(report.AllBlocked);
        Assert.All(report.Vectors, static v => Assert.True(v.Blocked, v.Name));
    }

    [Fact]
    public void FieldAccessorCache_ReflectionFallbackMatchesDynamicIlGetter()
    {
        var sample = new BenchmarkPerson { Id = 42, Name = "Alice", Age = 29, Salary = 12345.5 };
        foreach (var field in typeof(BenchmarkPerson).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            var ilGetter = FieldAccessorCache.CreateGetter(field, allowDynamicCode: true);
            var reflectionGetter = FieldAccessorCache.CreateGetter(field, allowDynamicCode: false);
            Assert.Equal(ilGetter(sample), reflectionGetter(sample));
        }
    }

    [Fact]
    public void BenchmarkJsonContext_RoundTripsBenchmarkReport()
    {
        var report = BenchmarkRunner.Run(BenchmarkProfile.PayloadVerification, range: 0..2);
        string json = JsonSerializer.Serialize(report, BenchmarkJsonContext.Default.BenchmarkReport);
        var restored = JsonSerializer.Deserialize(json, BenchmarkJsonContext.Default.BenchmarkReport);

        Assert.NotNull(restored);
        Assert.Equal(report.ProfileName, restored!.ProfileName);
        Assert.Equal(2, restored.Results.Count);
        Assert.Equal(report.Summary, restored.Summary);
    }
}
