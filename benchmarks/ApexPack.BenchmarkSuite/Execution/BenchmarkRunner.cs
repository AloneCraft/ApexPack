using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using ApexPack.BenchmarkSuite.Contracts;
using ApexPack.BenchmarkSuite.Scenarios;

namespace ApexPack.BenchmarkSuite.Execution;

/// <summary>
/// Streaming-first benchmark execution facade supporting both zero-overhead synchronous CLI runs
/// and incremental row-by-row asynchronous streaming for Desktop and BrowserWasm UIs.
/// </summary>
public static class BenchmarkRunner
{
    static BenchmarkRunner()
    {
        MemoryPackFormatterRegistration.EnsureRegistered();
    }

    public static IReadOnlyList<ScenarioDescriptor> Scenarios => ScenarioCatalog.Descriptors;

    public static string CurrentRuntimeDescription
        => $"{RuntimeInformation.FrameworkDescription} ({RuntimeInformation.RuntimeIdentifier})";

    public static IReadOnlyList<ScenarioResult> VerifyPayloads(
        Range? range = null,
        BenchmarkCatalog catalog = BenchmarkCatalog.Standard)
    {
        var slice = SliceScenarios(range, catalog);
        var results = new ScenarioResult[slice.Length];
        var profile = BenchmarkProfile.PayloadVerification;
        for (int i = 0; i < slice.Length; i++)
        {
            var scenario = slice[i];
            var metrics = scenario.Execute(in profile);
            results[i] = new ScenarioResult(i, slice.Length, scenario.Descriptor, metrics);
        }
        return results;
    }

    public static BenchmarkReport Run(
        BenchmarkProfile profile,
        Action<ScenarioDescriptor, int, int>? onStarting = null,
        Action<ScenarioResult>? onCompleted = null,
        Range? range = null,
        CancellationToken cancellationToken = default,
        BenchmarkCatalog catalog = BenchmarkCatalog.Standard)
    {
        var slice = SliceScenarios(range, catalog);
        var results = new List<ScenarioResult>(slice.Length);
        var accumulator = new BenchmarkSummaryAccumulator();

        for (int i = 0; i < slice.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var scenario = slice[i];
            onStarting?.Invoke(scenario.Descriptor, i + 1, slice.Length);
            var metrics = scenario.Execute(in profile);
            var result = new ScenarioResult(i, slice.Length, scenario.Descriptor, metrics);
            results.Add(result);
            accumulator.Add(in result);
            onCompleted?.Invoke(result);
        }

        return new BenchmarkReport(
            TimestampUtc: DateTime.UtcNow,
            RuntimeDescription: CurrentRuntimeDescription,
            ProfileName: profile.Name,
            Summary: accumulator.Build(),
            Results: results);
    }

    public static async IAsyncEnumerable<ScenarioResult> StreamAsync(
        BenchmarkProfile profile,
        Action<ScenarioDescriptor, int, int>? onStarting = null,
        Range? range = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var slice = SliceScenarios(range);
        bool isBrowser = OperatingSystem.IsBrowser();

        for (int i = 0; i < slice.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var scenario = slice[i];
            onStarting?.Invoke(scenario.Descriptor, i + 1, slice.Length);

            ScenarioMetrics metrics;
            if (isBrowser)
            {
                // Yield to the browser event loop strictly outside measurement so status & prior row paint.
                await Task.Delay(1, cancellationToken);
                metrics = scenario.Execute(in profile);
            }
            else
            {
                // Run each scenario on a worker thread so UI stays responsive and does not disturb timing.
                metrics = await Task.Run(() => scenario.Execute(in profile), cancellationToken);
            }

            yield return new ScenarioResult(i, slice.Length, scenario.Descriptor, metrics);

            if (isBrowser)
            {
                await Task.Delay(1, cancellationToken);
            }
        }
    }

    private static IBenchmarkScenario[] SliceScenarios(Range? range, BenchmarkCatalog catalog = BenchmarkCatalog.Standard)
    {
        var all = catalog == BenchmarkCatalog.NullableArrays ? NullableArrayScenarios.Build() : ScenarioCatalog.All;
        if (range is null)
        {
            return all;
        }
        var (offset, length) = range.Value.GetOffsetAndLength(all.Length);
        return all.AsSpan(offset, length).ToArray();
    }
}
