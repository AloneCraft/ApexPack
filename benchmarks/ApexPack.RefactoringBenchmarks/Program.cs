using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using ApexPack;
using ApexPack.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ApexPack.RefactoringBenchmarks;

internal static class Program
{
    public static void Main()
    {
        Console.Error.WriteLine($"Runtime {Environment.Version}, Roslyn {typeof(Compilation).Assembly.GetName().Version}");
        Console.WriteLine("case,batch,operations,us_per_op,bytes_per_op,gen0,gen1,gen2");
        var root = CSharpSyntaxTree.ParseText("[ApexPack.ApexPackable] public partial class Person { public int Age {get;set;} }");
        var other = CSharpSyntaxTree.ParseText("class Other {}");
        string[] paths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var references = paths.Where(p => Path.GetFileName(p) is "System.Private.CoreLib.dll" or "System.Runtime.dll")
            .Append(typeof(ApexPackSerializer).Assembly.Location).Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("Probe", [root, other], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var edit = compilation.ReplaceSyntaxTree(other, CSharpSyntaxTree.ParseText("class Other { int x; }"));
        static GeneratorDriver Fresh() => CSharpGeneratorDriver.Create(new ApexPackGenerator().AsSourceGenerator());
        var original = Fresh().RunGenerators(compilation);
        if (original.GetRunResult().GeneratedTrees.Length != 2)
            throw new InvalidOperationException("Expected one model and one module initializer.");
        Measure("generator-initial", 8, () => Fresh().RunGenerators(compilation));
        Measure("generator-edit", 8, () => original.RunGenerators(edit));
        foreach (int count in new[] { 3, 1024, 65536 })
        {
            MeasureArray(Enumerable.Range(0, count).Select(i => (byte)i).ToArray(), "byte");
            MeasureArray(Enumerable.Range(0, count).ToArray(), "int");
        }
    }

    private sealed class Segment : ReadOnlySequenceSegment<byte>
    {
        public Segment(ReadOnlyMemory<byte> data) => Memory = data;
        public Segment Append(ReadOnlyMemory<byte> data)
        {
            var tail = new Segment(data) { RunningIndex = RunningIndex + Memory.Length };
            Next = tail;
            return tail;
        }
    }

    private static void MeasureArray<T>(T[] input, string type) where T : unmanaged
    {
        byte[] wire = ApexPackSerializer.Serialize(input);
        int split = wire.Length / 2;
        var first = new Segment(wire.AsMemory(0, split));
        var last = first.Append(wire.AsMemory(split));
        var sequence = new ReadOnlySequence<byte>(first, 0, last, last.Memory.Length);
        if (!input.AsSpan().SequenceEqual(ApexPackSerializer.Deserialize<T[]>(sequence)))
            throw new InvalidOperationException("Array round trip failed.");
        int iterations = Math.Clamp(1024 * 1024 / wire.Length, 16, 2048);
        Measure($"{type}-{input.Length}-span", iterations, () => GC.KeepAlive(ApexPackSerializer.Deserialize<T[]>(wire)));
        Measure($"{type}-{input.Length}-split", iterations, () => GC.KeepAlive(ApexPackSerializer.Deserialize<T[]>(sequence)));
    }

    private static void Measure(string name, int iterations, Action run)
    {
        for (int i = 0; i < iterations; i++) run();
        for (int batch = 0; batch < 7; batch++)
        {
            int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
            long allocated = GC.GetTotalAllocatedBytes(true);
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < iterations; i++) run();
            double us = Stopwatch.GetElapsedTime(start).TotalMicroseconds / iterations;
            double bytes = (double)(GC.GetTotalAllocatedBytes(true) - allocated) / iterations;
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{name},{batch},{iterations},{us:F3},{bytes:F1},{GC.CollectionCount(0)-gen0},{GC.CollectionCount(1)-gen1},{GC.CollectionCount(2)-gen2}"));
        }
    }
}
