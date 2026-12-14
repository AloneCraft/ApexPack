using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ApexPack.BenchmarkSuite.Execution;
using ApexPack.BenchmarkSuite.Models;

namespace ApexPack.BenchmarkSuite.Scenarios;

internal static class TierScenarios
{
    internal static void AddTo(List<IBenchmarkScenario> scenarios)
    {
        scenarios.Add(new BenchmarkScenario<BenchmarkPrimitives, StandardOps<BenchmarkPrimitives>>(
            "T1_01_Primitives", "Tier 1", "Basic Primitives (int, long, double, guid)",
            static () => new BenchmarkPrimitives
            {
                IntVal = 42, LongVal = 999999999L, DoubleVal = 3.14159265, FloatVal = 1.414f,
                BoolVal = true, GuidVal = new Guid("6f9619ff-8b86-d011-b42d-00c04fc964ff"), DateTimeVal = new DateTime(2026, 11, 15, 12, 0, 0, DateTimeKind.Utc)
            }));

        scenarios.Add(new BenchmarkScenario<BenchmarkVector3[], Vector3ArrayOps>(
            "T1_02_Vector3Array", "Tier 1", "Unmanaged Struct Array (10,000 items)",
            static () =>
            {
                var a = new BenchmarkVector3[10_000];
                for (int i = 0; i < a.Length; i++) a[i] = new BenchmarkVector3 { X = i, Y = i * 2, Z = i * 3 };
                return a;
            }));

        scenarios.Add(new BenchmarkScenario<BenchmarkPerson, StandardOps<BenchmarkPerson>>(
            "T1_03_Person", "Tier 1", "Class with Strings & Primitives",
            static () => new BenchmarkPerson { Id = 101, Name = "Alice Johnson", Age = 30, Salary = 85000.50 }));

        scenarios.Add(new BenchmarkScenario<BenchStrings, StandardOps<BenchStrings>>(
            "T1_04_Strings", "Tier 1", "Strings (ASCII / Japanese / Mixed)",
            static () => new BenchStrings
            {
                Ascii = "The quick brown fox jumps over the lazy dog. 0123456789",
                Japanese = "吾輩は猫である。名前はまだ無い。どこで生れたかとんと見当がつかぬ。",
                Mixed = "Order #12345 — 東京都千代田区 (shipping)"
            }));

        scenarios.Add(new BenchmarkScenario<BenchPadded, StandardOps<BenchPadded>>(
            "T1_05_PaddedStruct", "Tier 1", "Unmanaged Struct with Padding",
            static () => new BenchPadded { A = 7, B = 1234567890123L, C = -12, D = 99 }));

        scenarios.Add(new BenchmarkScenario<BenchShape, StandardOps<BenchShape>>(
            "T2_01_PolymorphicShape", "Tier 2", "Abstract Class Polymorphism (Circle/Rect)",
            static () => new BenchCircle { Label = "Orb", Opacity = 0.95, Radius = 120.0 }));

        scenarios.Add(new BenchmarkScenario<BenchCombinatorialContainer, StandardOps<BenchCombinatorialContainer>>(
            "T2_02_Combinatorial", "Tier 2", "Arrays, Lists, Dictionaries & Shapes",
            static () => new BenchCombinatorialContainer
            {
                Numbers = [1, 2, 3, 4, 5],
                Tags = ["Red", "Green", "Blue", null],
                Names = ["Alpha", "Beta"],
                Scores = new Dictionary<string, int> { ["A"] = 10, ["B"] = 20 },
                Shapes = [new BenchCircle { Label = "C1", Radius = 5 }, new BenchRect { Label = "R1", Width = 10, Height = 20 }]
            }));

        scenarios.Add(new BenchmarkScenario<BenchOrder, StandardOps<BenchOrder>>(
            "T2_03_NestedObject", "Tier 2", "Nested Objects (Order > Customer > Address)",
            static () => new BenchOrder
            {
                OrderId = 900_001, Total = 1234.56m, Quantity = 3, CreatedAt = new DateTime(2026, 11, 15, 9, 30, 0, DateTimeKind.Utc),
                Customer = new BenchCustomer { Id = 77, Name = "Bob Smith", Address = new BenchAddress { Street = "1 Main St", City = "Springfield", Zip = 12345 } }
            }));

        scenarios.Add(new BenchmarkScenario<BenchPersonList, StandardOps<BenchPersonList>>(
            "T2_04_ObjectList", "Tier 2", "List of Objects (100 items)",
            static () => CreatePersonList(100)));

        scenarios.Add(new BenchmarkScenario<BenchSparseDto, StandardOps<BenchSparseDto>>(
            "T3_01_SparseDto", "Tier 3", "Sparse Nullable & Bool DTO",
            static () => new BenchSparseDto { V1 = 123, B1 = true, S1 = "Active", D1 = new DateTime(2026, 11, 15, 0, 0, 0, DateTimeKind.Utc) }));

        scenarios.Add(new BenchmarkScenario<BenchFlags, StandardOps<BenchFlags>>(
            "T3_02_ManyBools", "Tier 3", "16 Bool Flags DTO",
            static () => new BenchFlags { Id = 5, F0 = true, F3 = true, F7 = true, F8 = true, F15 = true }));

        scenarios.Add(new BenchmarkScenario<BenchNullableArray, StandardOps<BenchNullableArray>>(
            "T3_03_NullableArray", "Tier 3", "int?[] (1,000 items, 1/3 null)",
            static () =>
            {
                var v = new int?[1000];
                for (int i = 0; i < v.Length; i++) v[i] = i % 3 == 0 ? null : i * 7;
                return new BenchNullableArray { Values = v };
            }));

        scenarios.Add(new BenchmarkScenario<BenchGraphNode, GraphOps>(
            "T3_04_CircularGraph", "Tier 3", "Circular Reference Graph (100 nodes)",
            static () =>
            {
                var nodes = new BenchGraphNode[100];
                for (int i = 0; i < nodes.Length; i++) nodes[i] = new BenchGraphNode { Id = i, Name = "N" + i };
                for (int i = 0; i < nodes.Length; i++)
                {
                    nodes[i].Next = nodes[(i + 1) % nodes.Length];
                    nodes[i].Other = nodes[(i * 37) % nodes.Length];
                }
                return nodes[0];
            }, ComparisonScenarios.PreservesGraph));

        scenarios.Add(new BenchmarkScenario<BenchPersonList, StandardOps<BenchPersonList>>(
            "T3_05_LargePayload", "Tier 3", "Large Payload > 64KB (5,000 objects)",
            static () => CreatePersonList(5000)));

#if NET11_0_OR_GREATER
        scenarios.Add(new BenchmarkScenario<IEnumerable<(string? Outer, string? Inner)>, FullJoinOps>(
            "T3_06_FullJoin", "Tier 3", "FullJoin (.NET 11, 1,500 rows)",
            static () =>
            {
                var outer = Enumerable.Range(0, 1000).Select(static id => $"Item {id}").ToArray();
                var inner = Enumerable.Range(500, 1000).Select(static id => $"Item {id}").ToArray();
                return outer.FullJoin(inner, static value => value, static value => value);
            },
            static (expected, actual) => expected.SequenceEqual(actual)));

        scenarios.Add(new BenchmarkScenario<BFloat16[], NumericsArrayOps<BFloat16>>(
            "T3_07_BFloat16Array", "Tier 3", "BFloat16[] (.NET 11, 4,096 items)",
            static () => Enumerable.Range(0, 4096).Select(static i => (BFloat16)(i * 0.125f)).ToArray(),
            static (expected, actual) => expected.AsSpan().SequenceEqual(actual)));

        scenarios.Add(new BenchmarkScenario<Complex<Decimal128>[], NumericsArrayOps<Complex<Decimal128>>>(
            "T3_08_ComplexDecimal128Array", "Tier 3", "Complex<Decimal128>[] (1,024 items)",
            static () => Enumerable.Range(0, 1024)
                .Select(static i => new Complex<Decimal128>((Decimal128)(i + 1), (Decimal128)(-i)))
                .ToArray(),
            static (expected, actual) => expected.AsSpan().SequenceEqual(actual)));
#endif
    }

    private static BenchPersonList CreatePersonList(int count)
    {
        var list = new BenchPersonList();
        for (int i = 0; i < count; i++)
        {
            list.People.Add(new BenchmarkPerson { Id = i, Name = "Person_" + i, Age = 20 + i % 50, Salary = 1000.0 + i });
        }
        return list;
    }
}
