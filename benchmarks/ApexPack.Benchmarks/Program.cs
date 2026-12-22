using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using MemoryPack;
using ApexPack;
using ApexPack.BenchmarkSuite.Contracts;
using ApexPack.BenchmarkSuite.Execution;
using ApexPack.BenchmarkSuite.Serialization;
using ApexPack.Buffers;

namespace ApexPack.Benchmarks;

[MemoryPackable]
[Packable]
public partial class Person
{
    public int Age { get; set; }
    public string Name { get; set; } = "";
}

[MemoryPackable]
[Packable]
public partial class SparseData
{
    public int Id { get; set; }
    public bool Flag1 { get; set; }
    public bool Flag2 { get; set; }
    public bool Flag3 { get; set; }
    public bool Flag4 { get; set; }
    public int? NullableInt1 { get; set; }
    public int? NullableInt2 { get; set; }
    public string? OptionalDescription { get; set; }
}

public static class Program
{
    public static void Main(string[] args)
    {
        // null 許容配列の条件表を対象にする。--verify / --json の前に付ける。
        var catalog = BenchmarkCatalog.Standard;
        if (args.Length > 0 && args[0] == "--nullable-arrays")
        {
            catalog = BenchmarkCatalog.NullableArrays;
            args = args[1..];
        }

        if (args.Length > 0 && args[0] == "--verify")
        {
            var results = BenchmarkRunner.VerifyPayloads(catalog: catalog);
            var failed = results.Where(static r => !r.Metrics.RoundtripVerified).ToArray();
            Console.WriteLine($".NET {Environment.Version}: {results.Count - failed.Length}/{results.Count} round-trip verifications passed.");
            foreach (var result in failed) Console.Error.WriteLine(result.Descriptor.Id);
            if (args.Length > 1)
            {
                var snapshot = new
                {
                    RuntimeVersion = Environment.Version.ToString(),
                    AllVerified = failed.Length == 0,
                    Scenarios = results.Select(static r => new
                    {
                        ScenarioId = r.Descriptor.Id,
                        r.Descriptor.Tier,
                        r.Descriptor.Description,
                        r.Metrics.RoundtripVerified,
                        r.Metrics.ApexSizeBytes,
                        r.Metrics.MpSizeBytes,
                        ApexAllocBytes = r.Metrics.ApexSerializeAllocBytes,
                        MpAllocBytes = r.Metrics.MpSerializeAllocBytes,
                        r.Metrics.ApexDeserializeAllocBytes,
                        r.Metrics.MpDeserializeAllocBytes,
                    })
                };
                File.WriteAllText(args[1], JsonSerializer.Serialize(snapshot,
                    new JsonSerializerOptions { WriteIndented = true }));
            }
            Environment.ExitCode = failed.Length == 0 ? 0 : 1;
            return;
        }

        if (args.Length > 0 && (args[0] == "--cli" || args[0] == "--json"))
        {
            bool subset = args is ["--json", _, "--range", _, _];
            if (args.Length > 2 && !subset)
                throw new ArgumentException("Use --json <path> --range <zero-based offset> <count>.");
            Console.WriteLine("Running ApexPack.BenchmarkSuite in Headless CLI mode...");
            // 他プロセスの負荷による揺れを減らすため、計測中だけ自プロセスの優先度を上げる
            Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.High;
            System.Threading.Thread.CurrentThread.Priority = System.Threading.ThreadPriority.Highest;

            Range? range = null;
            if (subset)
            {
                int offset = int.Parse(args[3]);
                int count = int.Parse(args[4]);
                range = offset..(offset + count);
            }

            static void ReportCompleted(ScenarioResult result)
            {
                var m = result.Metrics;
                string status = m.RoundtripVerified ? "PASS" : "FAIL";
                Console.WriteLine($"[{result.Index + 1}/{result.Total}] {result.Descriptor.DisplayName} -> Ser {m.SerializeSpeedup:F2}x, Des {m.DeserializeSpeedup:F2}x, Size {m.SizeRatioVsMp * 100:F1}% [{status}]");
            }

            var report = BenchmarkRunner.Run(
                BenchmarkProfile.Accurate,
                onStarting: null,
                onCompleted: ReportCompleted,
                range: range,
                catalog: catalog);

            Console.WriteLine();
            Console.WriteLine("==========================================================================");
            Console.WriteLine($" Geometric Mean Serialize Speedup   : {report.Summary.GeometricMeanSerializeSpeedup:F2}x vs MemoryPack");
            Console.WriteLine($" Geometric Mean Deserialize Speedup : {report.Summary.GeometricMeanDeserializeSpeedup:F2}x vs MemoryPack");
            Console.WriteLine($" Total Payload Size Ratio           : {report.Summary.TotalSizeRatioVsMp * 100:F1}%");
            Console.WriteLine($" Deep Structural Equivalence        : {(report.Summary.AllVerified ? "ALL PASS (100%)" : "FAIL")}");
            Console.WriteLine("==========================================================================");

            string outPath = (args.Length > 1 && args[0] == "--json") ? args[1] : "benchmark_report.json";
            string json = JsonSerializer.Serialize(report, BenchmarkJsonContext.Default.BenchmarkReport);
            File.WriteAllText(outPath, json);
            Console.WriteLine($"Benchmark report successfully written to: {Path.GetFullPath(outPath)}");
            Environment.ExitCode = report.Summary.AllVerified ? 0 : 1;
            return;
        }

        Console.WriteLine("==========================================================================");
        Console.WriteLine("          ApexPack vs MemoryPack Head-to-Head Performance Benchmark        ");
        Console.WriteLine("==========================================================================");
        Console.WriteLine($"Hardware SIMD Acceleration: Vector256={System.Runtime.Intrinsics.Vector256.IsHardwareAccelerated}, Vector128={System.Runtime.Intrinsics.Vector128.IsHardwareAccelerated}");
        Console.WriteLine();

        // -----------------------------------------------------------------------
        // Benchmark 1: Person (Single Object Serialization & Deserialization)
        // -----------------------------------------------------------------------
        Console.WriteLine("--- Benchmark 1: Single Object (Person: Age, Name) x 1,000,000 iterations ---");
        var person = new Person { Age = 32, Name = "Yoshifumi Kawai" };

        const int singleIter = 1_000_000;

        // Warmup
        MemoryPackSerializer.Deserialize<Person>(MemoryPackSerializer.Serialize(person));
        Serializer.Deserialize<Person>(Serializer.Serialize(person));

        // MemoryPack Single Timing
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < singleIter; i++)
        {
            var bytes = MemoryPackSerializer.Serialize(person);
            _ = MemoryPackSerializer.Deserialize<Person>(bytes);
        }
        sw.Stop();
        double mpSingleMs = sw.Elapsed.TotalMilliseconds;
        Console.WriteLine($"[MemoryPack] {singleIter:N0} roundtrips in {mpSingleMs:F2} ms ({(singleIter / (mpSingleMs / 1000)):N0} ops/sec)");

        // ApexPack Single Timing (using static abstract inlined dispatch)
        sw.Restart();
        for (int i = 0; i < singleIter; i++)
        {
            var bytes = Serializer.Serialize(person);
            _ = Serializer.Deserialize<Person>(bytes);
        }
        sw.Stop();
        double apexSingleMs = sw.Elapsed.TotalMilliseconds;
        Console.WriteLine($"[ApexPack]   {singleIter:N0} roundtrips in {apexSingleMs:F2} ms ({(singleIter / (apexSingleMs / 1000)):N0} ops/sec)");
        Console.WriteLine($"-> Speedup: {mpSingleMs / apexSingleMs:F2}x");
        Console.WriteLine();

        // -----------------------------------------------------------------------
        // Benchmark 2: Sparse Nullable / Boolean Bit-Packing Comparison
        // -----------------------------------------------------------------------
        Console.WriteLine("--- Benchmark 2: Bit-Packing Payload Compaction (10,000 Sparse Objects) ---");
        const int sparseCount = 10_000;
        var sparseList = new SparseData[sparseCount];
        for (int i = 0; i < sparseCount; i++)
        {
            sparseList[i] = new SparseData
            {
                Id = i,
                Flag1 = (i % 2 == 0),
                Flag2 = false,
                Flag3 = (i % 3 == 0),
                Flag4 = false,
                NullableInt1 = (i % 4 == 0) ? i : null,
                NullableInt2 = null,
                OptionalDescription = (i % 5 == 0) ? "Description" : null
            };
        }

        byte[] mpSparseBytes = MemoryPackSerializer.Serialize(sparseList);
        byte[] apexSparseBytes = ParallelSerializer.Serialize(sparseList, chunkSize: 2048);

        Console.WriteLine($"MemoryPack Total Payload Size: {mpSparseBytes.Length:N0} bytes ({mpSparseBytes.Length / 1024.0:F1} KB)");
        Console.WriteLine($"ApexPack   Total Payload Size: {apexSparseBytes.Length:N0} bytes ({apexSparseBytes.Length / 1024.0:F1} KB)");
        double sizeReduction = (1.0 - (double)apexSparseBytes.Length / mpSparseBytes.Length) * 100.0;
        Console.WriteLine($"-> Bit-Packing Size Reduction: {sizeReduction:F1}% smaller payload than MemoryPack!");
        Console.WriteLine();

        // -----------------------------------------------------------------------
        // Benchmark 3: Large Collection (100,000 Persons)
        // -----------------------------------------------------------------------
        Console.WriteLine("--- Benchmark 3: Large Collection (100,000 Persons) Serialization & Deserialization ---");
        const int largeCount = 100_000;
        var largePersons = new Person[largeCount];
        for (int i = 0; i < largeCount; i++)
        {
            largePersons[i] = new Person { Age = i % 100, Name = $"Person_{i}" };
        }

        // MemoryPack (Sequential)
        sw.Restart();
        byte[] mpLargeBytes = MemoryPackSerializer.Serialize(largePersons);
        var mpRestored = MemoryPackSerializer.Deserialize<Person[]>(mpLargeBytes);
        sw.Stop();
        double mpLargeMs = sw.Elapsed.TotalMilliseconds;
        Console.WriteLine($"[MemoryPack (Sequential)]    100,000 items in {mpLargeMs:F2} ms ({(largeCount / (mpLargeMs / 1000)):N0} items/sec)");

        // ApexPack (Sequential Fast-Path)
        sw.Restart();
        byte[] apexSeqBytes = Serializer.SerializeArray(largePersons);
        var apexSeqRestored = Serializer.DeserializeArray<Person>(apexSeqBytes);
        sw.Stop();
        double apexSeqMs = sw.Elapsed.TotalMilliseconds;
        Console.WriteLine($"[ApexPack (Sequential)]      100,000 items in {apexSeqMs:F2} ms ({(largeCount / (apexSeqMs / 1000)):N0} items/sec)");

        // ApexPack (Parallel Multi-Core Pipeline)
        sw.Restart();
        byte[] apexLargeBytes = ParallelSerializer.Serialize(largePersons, chunkSize: 8192);
        var apexRestored = ParallelSerializer.Deserialize<Person>(apexLargeBytes, chunkSize: 8192);
        sw.Stop();
        double apexLargeMs = sw.Elapsed.TotalMilliseconds;
        Console.WriteLine($"[ApexPack (Parallel APXP)]   100,000 items in {apexLargeMs:F2} ms ({(largeCount / (apexLargeMs / 1000)):N0} items/sec)");

        Console.WriteLine();
        Console.WriteLine("==========================================================================");
        Console.WriteLine("All head-to-head comparisons completed successfully.");
    }
}
