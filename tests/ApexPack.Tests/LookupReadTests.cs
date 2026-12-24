using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using ApexPack;
using Xunit;

namespace ApexPack.Tests;

/// <summary>
/// 読み込んだ ILookup の外から見える動作。同じキーのグループが何度現れても、
/// 要素を現れた順につないだ 1 つのグループになる。
/// </summary>
public class LookupReadTests
{
    // ---- 繰り返しの回数と順序 ----

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(18)]
    [InlineData(100)]
    public void RepeatedKey_JoinsElementsInOrder(int times)
    {
        // 値型と参照型の両方。1 回に 0～2 件ずつ足す
        var numbers = Enumerable.Range(0, times).Select(i => (Key: 7, Values: Enumerable.Range(i * 10, i % 3).ToArray())).ToArray();
        var texts = numbers.Select(g => (Key: "k", Values: g.Values.Select(v => "v" + v).ToArray())).ToArray();

        AssertGroup(Assert.Single(Read(numbers)), 7, numbers.SelectMany(g => g.Values).ToArray(), -1);
        AssertGroup(Assert.Single(Read(texts)), "k", texts.SelectMany(g => g.Values).ToArray(), "missing");
    }

    [Fact]
    public void InterleavedKeys_KeepFirstAppearanceOrder()
    {
        var lookup = Read<string?, int>(
            ("b", [1]), (null, [2, 3]), ("a", []), ("b", [4]), ("", [5]),
            (null, []), ("a", [6]), ("c", []), (null, [7]), ("b", [8, 9]), ("d", [10]));

        Assert.Equal(6, lookup.Count);
        Assert.Equal(new string?[] { "b", null, "a", "", "c", "d" }, lookup.Select(g => g.Key));
        Assert.Equal(new[] { 1, 4, 8, 9 }, lookup["b"]);
        Assert.Equal(new[] { 2, 3, 7 }, lookup[null]);
        Assert.Equal(new[] { 6 }, lookup["a"]);
        Assert.Equal(new[] { 5 }, lookup[""]);
        Assert.Empty(lookup["c"]);
        Assert.Equal(new[] { 10 }, lookup["d"]);
        Assert.Equal(lookup.Select(g => g.Key), ((IEnumerable)lookup).Cast<IGrouping<string?, int>>().Select(g => g.Key));
        foreach (var group in lookup) Assert.Same(group, lookup[group.Key]);
    }

    [Fact]
    public void ManyRepeatedKeys_MatchToLookup()
    {
        var groups = Enumerable.Range(0, 600).Select(i => (Key: (long)(i * 7 % 97), Values: new[] { i, -i })).ToArray();
        var expected = groups.SelectMany(g => g.Values.Select(v => (g.Key, Value: v))).ToLookup(x => x.Key, x => x.Value);

        var actual = Read(groups);

        Assert.Equal(expected.Select(g => g.Key), actual.Select(g => g.Key));
        foreach (var group in expected) AssertGroup(actual[group.Key], group.Key, group.ToArray(), int.MaxValue);
    }

    [Fact]
    public void NullKey_IsSeparateFromDefaultValue()
    {
        var lookup = Read<int?, string?>((0, ["zero"]), (null, [null]), (0, [null]), (null, ["none"]));

        Assert.Equal(new int?[] { 0, null }, lookup.Select(g => g.Key));
        Assert.Equal(new[] { "zero", null }, lookup[0]);
        Assert.Equal(new[] { null, "none" }, lookup[null]);
        Assert.False(Read<int?, string?>((0, ["zero"])).Contains(null));
        Assert.Empty(Read<int?, string?>((0, ["zero"]))[null]);
        Assert.False(Read<int?, string?>((null, ["none"])).Contains(0));
    }

    [Fact]
    public void EmptyGroups_AreKept()
    {
        Assert.Empty(Read<int, int>());

        var lookup = Read<int, string>((1, []), (2, []), (1, []), (2, ["x"]), (2, []));

        Assert.Equal(new[] { 1, 2 }, lookup.Select(g => g.Key));
        Assert.True(lookup.Contains(1));
        AssertGroup(lookup[1], 1, [], "x");
        AssertGroup(lookup[2], 2, ["x"], "y");
        Assert.False(lookup.Contains(3));
        Assert.Empty(lookup[3]);
    }

    // ---- キーの型 ----

    [Fact]
    public void StandardKeyTypes_FindEveryGroup()
    {
        Keys(false, true);
        Keys('a', 'あ');
        Keys<sbyte>(-1, 0, 1);
        Keys<byte>(0, 255);
        Keys<short>(-1, 0);
        Keys<ushort>(0, 65535);
        Keys(int.MinValue, 0, int.MaxValue);
        Keys(0u, uint.MaxValue);
        Keys(long.MinValue, 0, long.MaxValue);
        Keys(0ul, ulong.MaxValue);
        Keys(0f, 1.5f, float.PositiveInfinity);
        Keys(0d, 1.5, double.PositiveInfinity);
        Keys(0m, 1.5m);
        Keys(DayOfWeek.Sunday, DayOfWeek.Friday);
        Keys(Guid.Empty, new Guid(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11));
        Keys(DateTime.UnixEpoch, DateTime.MaxValue);
        Keys(DateTimeOffset.UnixEpoch, DateTimeOffset.MaxValue);
        Keys(TimeSpan.Zero, TimeSpan.MaxValue);
        Keys(DateOnly.MinValue, DateOnly.MaxValue);
        Keys(TimeOnly.MinValue, TimeOnly.MaxValue);
        Keys(Int128.MinValue, Int128.MaxValue);
        Keys(UInt128.MinValue, UInt128.MaxValue);
        Keys("", "a", "A", "あ");
        Keys((1, "a"), (1, "b"));
    }

    [Fact]
    public void EqualKeysWithDifferentBits_KeepFirstKey()
    {
        // 0.0 と -0.0、NaN 同士は等しいキーとして扱われる
        var zeros = Read<double, int>((0.0, [1]), (-0.0, [2]), (double.NaN, [3]), (-double.NaN, [4]));
        Assert.Equal(2, zeros.Count);
        Assert.False(double.IsNegative(zeros.First().Key));
        Assert.Equal(new[] { 1, 2 }, zeros[-0.0]);
        Assert.Equal(new[] { 3, 4 }, zeros[double.NaN]);

        // DateTime は Kind が違っても時刻が同じなら等しい
        var utc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var dates = Read<DateTime, int>((utc, [1]), (DateTime.SpecifyKind(utc, DateTimeKind.Unspecified), [2]));
        Assert.Equal(DateTimeKind.Utc, Assert.Single(dates).Key.Kind);
        Assert.Equal(new[] { 1, 2 }, dates[utc]);
    }

    [Fact]
    public void CustomKey_HashAndEqualsCallsAreUnchanged()
    {
        // 利用者のキー型では、呼び出し回数も外から見える。新しいキーは検索と登録で 2 回、既にあるキーは 1 回
        byte[] bytes = Write<LookupCountingKey, int>((new(1), [1]), (new(2), [2]), (new(1), [3]));
        LookupCountingKey.HashCalls = LookupCountingKey.EqualsCalls = 0;

        var lookup = Serializer.Deserialize<ILookup<LookupCountingKey, int>>(bytes);

        Assert.Equal(5, LookupCountingKey.HashCalls);
        Assert.Equal(1, LookupCountingKey.EqualsCalls);
        Assert.Equal(new[] { 1, 3 }, lookup[new(1)]);
        Assert.Equal(new[] { 2 }, lookup[new(2)]);
    }

    [Fact]
    public void CustomKey_HashExceptionIsNotWrapped()
    {
        byte[] bytes = Write<LookupCountingKey, int>((new(1), [1]), (new(1), [2]), (new(-1), [3]));

        Assert.Equal("hash", Assert.Throws<NotSupportedException>(() => Serializer.Deserialize<ILookup<LookupCountingKey, int>>(bytes)).Message);

        // 失敗した読込の控えが、次の読込に混ざらない
        Assert.Equal(new[] { 1, 2 }, Assert.Single(Read<int, int>((1, [1]), (1, [2]))));
    }

    // ---- 保存形式 ----

    [Fact]
    public void Bytes_AreUnchanged()
    {
        Assert.Equal(Convert.FromHexString(Repeated), Write<byte, byte>((1, [2]), (1, [3, 4])));
        // 読んだ結果を書き直すと、1 つにまとまったグループになる
        Assert.Equal(Write<byte, byte>((1, [2, 3, 4])), Serializer.Serialize(Serializer.Deserialize<ILookup<byte, byte>>(Convert.FromHexString(Repeated))));
    }

    [Fact]
    public void Truncated_ThrowsTheSameExceptionType()
    {
        byte[] bytes = Write<int, string>((1, ["a"]), (1, ["b"]), (2, ["c"]), (1, ["d"]));
        // I = InvalidOperationException、S = PackSecurityException。まとめ方を変える前の版で確かめた並び
        string actual = string.Concat(Enumerable.Range(0, bytes.Length).Select(length =>
        {
            byte[] part = bytes[..length];
            var exception = Record.Exception(() => Serializer.Deserialize<ILookup<int, string>>(part));
            return exception switch { InvalidOperationException => 'I', PackSecurityException => 'S', _ => '?' };
        }));

        Assert.Equal("ISSSSSSSSSSSSSSSSSSSSSIIIIISS", actual);
    }

    [Fact]
    public void RepeatedKey_CountsTowardElementLimit()
    {
        // 上限はまとめる前の件数で数える。グループ 3 件と要素 4 件で合計 7 件
        byte[] bytes = Write<int, int>((1, [1]), (1, [2]), (1, [3, 4]));

        Assert.Equal(new[] { 1, 2, 3, 4 }, Assert.Single(Limited(7)));
        Assert.Throws<PackSecurityException>(() => Limited(6));

        ILookup<int, int> Limited(int limit)
            => Serializer.DeserializeSafe<ILookup<int, int>>(bytes, new SecurityOptions { MaxDepth = 8, MaxCollectionLength = 10, MaxTotalElements = limit });
    }

    // ---- 確保バイト数 ----

    [Fact]
    public void RepeatedKey_CopiesElementsOnce()
    {
        // 1 回 100 件 × 100 回。読み取った配列と結合後の配列で要素 2 回分。以前は約 51 回分だった
        byte[] bytes = Write(Enumerable.Range(0, 100).Select(_ => (1, new long[100])).ToArray());
        long elements = 100 * 100 * sizeof(long);

        Assert.InRange(MinimumAllocation(() => Serializer.Deserialize<ILookup<int, long>>(bytes)), elements * 2, elements * 5 / 2);
    }

    // ---- 部品 ----

    private const string Repeated = "03" + "0102" + "02" + "0103" + "0304";

    private static void Keys<TKey>(params TKey[] keys)
    {
        // どのキーも 2 回ずつ
        var lookup = Read(keys.Select((key, i) => (key, new[] { i })).Concat(keys.Select((key, i) => (key, new[] { i + 100 }))).ToArray());

        Assert.Equal(keys, lookup.Select(g => g.Key));
        for (int i = 0; i < keys.Length; i++)
        {
            Assert.True(lookup.Contains(keys[i]));
            Assert.Equal(new[] { i, i + 100 }, lookup[keys[i]]);
        }
    }

    /// <summary>グループの全メンバーが <paramref name="expected"/> だけを見せること。</summary>
    private static void AssertGroup<TKey, TValue>(IEnumerable<TValue> actual, TKey key, TValue[] expected, TValue missing)
    {
        Assert.Equal(key, Assert.IsAssignableFrom<IGrouping<TKey, TValue>>(actual).Key);
        var list = Assert.IsAssignableFrom<IList<TValue>>(actual);
        var readOnly = Assert.IsAssignableFrom<IReadOnlyList<TValue>>(actual);

        Assert.Equal(expected.Length, list.Count);
        Assert.Equal(expected.Length, readOnly.Count);
        Assert.True(list.IsReadOnly);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i], list[i]);
            Assert.Equal(expected[i], readOnly[i]);
            Assert.Equal(Array.IndexOf(expected, expected[i]), list.IndexOf(expected[i]));
            Assert.True(list.Contains(expected[i]));
        }
        Assert.Throws<IndexOutOfRangeException>(() => list[-1]);
        Assert.Throws<IndexOutOfRangeException>(() => list[expected.Length]);
        Assert.Throws<IndexOutOfRangeException>(() => readOnly[expected.Length]);
        foreach (var absent in new[] { missing, default! })
        {
            Assert.Equal(Array.IndexOf(expected, absent), list.IndexOf(absent));
            Assert.Equal(expected.Contains(absent), list.Contains(absent));
        }

        var copy = Enumerable.Repeat(missing, expected.Length + 2).ToArray();
        list.CopyTo(copy, 1);
        Assert.Equal(expected.Prepend(missing).Append(missing), copy);
        Assert.Throws<ArgumentException>(() => list.CopyTo(new TValue[expected.Length], 1));

        var generic = new List<TValue>();
        using (var e = actual.GetEnumerator())
        {
            while (e.MoveNext()) generic.Add(e.Current);
        }
        var untyped = new List<object?>();
        foreach (object? item in (IEnumerable)actual) untyped.Add(item);
        Assert.Equal(expected, generic);
        Assert.Equal(expected.Cast<object?>(), untyped);

        Assert.Throws<NotSupportedException>(() => list[0] = missing);
        Assert.Throws<NotSupportedException>(() => list.Add(missing));
    }

    private static long MinimumAllocation(Action action)
    {
        long minimum = long.MaxValue;
        for (int i = 0; i < 10; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            action();
            minimum = Math.Min(minimum, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        return minimum;
    }

    private static ILookup<TKey, TValue> Read<TKey, TValue>(params (TKey Key, TValue[] Values)[] groups)
        => Serializer.Deserialize<ILookup<TKey, TValue>>(Write(groups));

    private static byte[] Write<TKey, TValue>(params (TKey Key, TValue[] Values)[] groups)
        => Serializer.Serialize<ILookup<TKey, TValue>>(new RawLookup<TKey, TValue>(groups));

    /// <summary>同じキーのグループを、まとめずにそのまま並べて書くための ILookup。</summary>
    private sealed class RawLookup<TKey, TValue>((TKey Key, TValue[] Values)[] groups) : ILookup<TKey, TValue>
    {
        public int Count => groups.Length;
        public IEnumerable<TValue> this[TKey key] => throw new NotSupportedException();
        public bool Contains(TKey key) => throw new NotSupportedException();
        public IEnumerator<IGrouping<TKey, TValue>> GetEnumerator()
            => groups.Select(g => (IGrouping<TKey, TValue>)new RawGroup<TKey, TValue>(g.Key, g.Values)).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class RawGroup<TKey, TValue>(TKey key, TValue[] values) : IGrouping<TKey, TValue>
    {
        public TKey Key => key;
        public IEnumerator<TValue> GetEnumerator() => ((IEnumerable<TValue>)values).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => values.GetEnumerator();
    }
}

/// <summary>ハッシュ計算と等値比較の回数を数えるキー。負の値ではハッシュ計算が例外を出す。</summary>
[Packable]
public readonly partial struct LookupCountingKey : IEquatable<LookupCountingKey>
{
    [ThreadStatic] public static int HashCalls;
    [ThreadStatic] public static int EqualsCalls;

    public LookupCountingKey(int id) => Id = id;

    public int Id { get; }

    public bool Equals(LookupCountingKey other)
    {
        EqualsCalls++;
        return Id == other.Id;
    }

    public override bool Equals(object? obj) => obj is LookupCountingKey other && Equals(other);

    public override int GetHashCode()
    {
        HashCalls++;
        return Id < 0 ? throw new NotSupportedException("hash") : Id;
    }
}
