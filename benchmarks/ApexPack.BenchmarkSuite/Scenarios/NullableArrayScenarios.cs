using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ApexPack.BenchmarkSuite.Execution;
using ApexPack.BenchmarkSuite.Models;

namespace ApexPack.BenchmarkSuite.Scenarios;

/// <summary>
/// 固定長 <c>T?[]</c> の、要素の大きさと null の割合を変えた条件表。ID は <c>NullableArray_要素バイト数_null件数</c>。
/// </summary>
internal static class NullableArrayScenarios
{
    internal const int Count = 1000;

    private static readonly int[] s_nullCounts = [0, 100, 333, 666, 900];

    internal static IBenchmarkScenario[] Build()
    {
        var scenarios = new List<IBenchmarkScenario>(40);
        Add(scenarios, static i => (byte)i);
        Add(scenarios, static i => (short)i);
        Add(scenarios, static i => i);
        Add(scenarios, static i => (long)i);
        Add(scenarios, static i => Value16(i));
        Add(scenarios, static i => Value32(i));
        Add(scenarios, static i => new BenchFixedValue64 { A = Value32(i), B = Value32(i + 8) });
        Add(scenarios, static i => new BenchFixedValue128
        {
            A = Value16(i), B = Value16(i + 4), C = Value16(i + 8), D = Value16(i + 12),
            E = Value16(i + 16), F = Value16(i + 20), G = Value16(i + 24), H = Value16(i + 28)
        });
        return scenarios.ToArray();
    }

    private static BenchFixedValue16 Value16(int i) => new() { A = i, B = i + 1, C = i + 2, D = i + 3 };
    private static BenchFixedValue32 Value32(int i) => new() { A = Value16(i), B = Value16(i + 4) };

    private static void Add<T>(List<IBenchmarkScenario> scenarios, Func<int, T> factory) where T : struct
    {
        foreach (int nullCount in s_nullCounts)
        {
            scenarios.Add(new BenchmarkScenario<T?[], PublicOps<T?[]>>(
                $"NullableArray_{Unsafe.SizeOf<T>()}_{nullCount}",
                "NullableArray",
                $"{Unsafe.SizeOf<T>()} B × {Count:N0} (null {nullCount})",
                () => Create(nullCount, factory)));
        }
    }

    // null の位置は規則的に並べない。規則的だと、分岐予測が当たり続けて実際より速く見える。
    private static T?[] Create<T>(int nullCount, Func<int, T> factory) where T : struct
    {
        var order = new int[Count];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        new Random(20261222).Shuffle(order);
        var values = new T?[Count];
        for (int i = 0; i < values.Length; i++) values[i] = factory(i);
        for (int i = 0; i < nullCount; i++) values[order[i]] = null;
        return values;
    }
}
