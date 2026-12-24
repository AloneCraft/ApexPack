using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using ApexPack.Buffers;
using ApexPack.Tests.Comparison;
using Xunit;

namespace ApexPack.Tests;

[Packable]
public partial class SegmentedPlainNode
{
    public int Id { get; set; }
    public string? Name { get; set; }
}

[Packable]
public partial class SegmentedFixedNode
{
    public int Id { get; set; }
    public long Stamp { get; set; }
}

[Packable]
public partial class SegmentedOverriddenNode
{
    public int Id { get; set; }
}

[Packable]
public partial class SegmentedHolder
{
    public int Before { get; set; }
    public ReadOnlySequence<int?> Numbers { get; set; }
    public ReadOnlySequence<string?> Names { get; set; }
    public int After { get; set; }
}

public sealed class SegmentedCustom
{
    public int Value { get; init; }
    public Action? OnWrite { get; init; }
}

/// <summary>
/// 複数セグメントに分かれた <see cref="ReadOnlySequence{T}"/> の書き込み。
/// どこで分けても、同じ要素を 1 本の配列で書いた場合と同じバイト列になることを確かめる。
/// </summary>
public class SegmentedSequenceWriteTests
{
    // ---- バイト列と読み戻し ----

    [Fact]
    public void FixedSizeElements_MatchContiguousArray()
    {
        Check(Items(i => (byte)i));
        Check(Items(i => i % 3 == 0));
        Check(Items(i => i * 7919));
        Check(Items(i => new Guid(i, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10)));
        Check(Items(i => new DateTime(2026, 1, 1).AddMinutes(i)));
        // メモリの後ろに詰め物がある型(まとめて詰める経路)と、要素ごとに書く型
        Check(Items(i => (i, i + 1, i + 2)));
        Check(Items(i => ((byte)i, (long)i << 33)));
    }

    [Fact]
    public void FixedSizeElements_LongHeaders_MatchContiguousArray()
    {
        foreach (int count in new[] { 251, 252, 253, 65534, 65535, 65536 })
        {
            int[] items = Enumerable.Range(0, count).ToArray();
            AssertSameBytes(Serializer.Serialize(items), Split(items, 1, 0, count / 2));
            string[] names = items.Select(i => (i & 7).ToString()).ToArray();
            AssertSameBytes(Serializer.Serialize(names), Split(names, 1, 0, count / 2));
        }
    }

    [Fact]
    public void Strings_MatchContiguousArray()
    {
        Check(Items(i => "abc" + i));
        Check(Items(i => i % 3 == 0 ? null : i % 3 == 1 ? "" : "日本語" + i));
    }

    [Fact]
    public void NullableValues_MatchSingleSegment()
    {
        // T?[] は存在ビットマップを使うので、ReadOnlySequence<T?> とは元から形式が違う。1 セグメントの列と比べる
        Check(Items(i => i % 3 == 0 ? (int?)null : i), nullableValues: true);
        Check(Items(i => i % 2 == 0 ? (Guid?)null : new Guid(i, 0, 0, new byte[8])), nullableValues: true);
        Check(new int?[] { null, null, null }, nullableValues: true);

        // 手計算: 件数 + 1、要素ごとに 有無 1 バイト + 値
        Assert.Equal(new byte[] { 4, 1, 5, 0, 0, 0, 0, 1, 6, 0, 0, 0 }, Serializer.Serialize(Split(new int?[] { 5, null, 6 }, 1, 1)));
    }

    [Fact]
    public void NestedElements_MatchContiguousArray()
    {
        Check(Items(i => i % 4 == 0 ? null : new int?[] { i, null, i + 1 }));
        Check(Items(i => i % 4 == 0 ? null : new[] { "a" + i, null }));
        Check(Items(i => new KeyValuePair<int, string?>(i, i % 2 == 0 ? null : "v" + i)));
    }

    [Fact]
    public void ReferenceElementsWithNull_MatchContiguousArray()
    {
        Check(Items(i => i % 3 == 1 ? null : new SegmentedPlainNode { Id = i, Name = i % 2 == 0 ? null : "n" + i }), same: (a, b) => a?.Id == b?.Id && a?.Name == b?.Name);
        Check(Items(i => i % 3 == 1 ? null : new SegmentedFixedNode { Id = i, Stamp = -i }), same: (a, b) => a?.Id == b?.Id && a?.Stamp == b?.Stamp);
    }

    [Fact]
    public void MemberOfPackableType_RoundTrips()
    {
        int?[] numbers = { 1, null, 3, null };
        string?[] names = { "a", null, "", "d" };
        var single = new SegmentedHolder { Before = 7, Numbers = new(numbers), Names = new(names), After = 9 };
        var split = new SegmentedHolder { Before = 7, Numbers = Split(numbers, 1, 0, 2), Names = Split(names, 0, 3), After = 9 };

        byte[] bytes = Serializer.Serialize(split);
        Assert.Equal(Serializer.Serialize(single), bytes);
        var restored = Serializer.Deserialize<SegmentedHolder>(bytes)!;
        Assert.Equal(numbers, restored.Numbers.ToArray());
        Assert.Equal(names, restored.Names.ToArray());
        Assert.Equal(9, restored.After);
    }

    [Fact]
    public void ReversedByteOrderWriter_MatchesContiguousArray()
    {
        Compare(Enumerable.Range(1, 9).ToArray());
        Compare(Enumerable.Range(1, 9).Select(i => (i, i + 1, i + 2)).ToArray());
        Compare(Enumerable.Range(1, 9).Select(i => (string?)("s" + i)).ToArray());

        static void Compare<T>(T[] items)
        {
            byte[] expected = Write(items);
            foreach (var split in Layouts(items)) Assert.Equal(expected, Write(split));
        }

        static byte[] Write<T>(T value)
        {
            var writer = new BigEndianSimWriter(new byte[1024]);
            var tracker = new NullReferenceTracker();
            FormatterCache<T>.Instance.Write(ref writer, in value, ref tracker);
            return writer.WrittenSpan.ToArray();
        }
    }

    // ---- 参照追跡 ----

    [Fact]
    public void TrackedReferences_KeepIdentityAcrossSegments()
    {
        var root = new RegSharedNode { Id = 1 };
        var child = new RegSharedNode { Id = 2, Parent = root };
        RegSharedNode?[] items = { child, root, null, child, new RegSharedNode { Id = 3, Parent = child }, root };
        byte[] expected = Serializer.Serialize(items);

        foreach (var split in Layouts(items))
        {
            byte[] bytes = AssertSameBytes(expected, split);
            var restored = Serializer.Deserialize<ReadOnlySequence<RegSharedNode?>>(bytes).ToArray();
            Assert.Equal(items.Select(n => n?.Id), restored.Select(n => n?.Id));
            Assert.Same(restored[0], restored[3]);
            Assert.Same(restored[1], restored[5]);
            Assert.Same(restored[0]!.Parent, restored[1]);
            Assert.Same(restored[4]!.Parent, restored[0]);
        }
    }

    // ---- 独自フォーマッタ ----

    private sealed class CustomFormatter : Formatter<SegmentedCustom>
    {
        [ThreadStatic] public static List<int>? Visits;

        public override void Write<TWriter, TTracker>(ref TWriter writer, scoped in SegmentedCustom value, ref TTracker tracker)
        {
            Visits?.Add(value?.Value ?? -1);
            value?.OnWrite?.Invoke();
            writer.WriteString(value is null ? null : "custom" + value.Value);
        }

        public override SegmentedCustom Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
            => reader.ReadString() is { } text ? new SegmentedCustom { Value = int.Parse(text.AsSpan(6)) } : null!;
    }

    /// <summary>まとめ書きの入口まで差し替えたフォーマッタ。1 要素ずつに分けても配列と同じ入口が選ばれることを見る。</summary>
    private sealed class OverriddenFormatter : Formatter<SegmentedOverriddenNode>
    {
        public override void Write<TWriter, TTracker>(ref TWriter writer, scoped in SegmentedOverriddenNode value, ref TTracker tracker)
            => writer.WriteByte((byte)(100 + value.Id));

        public override SegmentedOverriddenNode Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
            => new() { Id = reader.ReadByte() - 100 };

        public override bool TryWriteElements(ref BufferWriter writer, scoped ReadOnlySpan<SegmentedOverriddenNode> source)
        {
            foreach (var item in source) writer.WriteByte((byte)(100 + item.Id));
            return true;
        }

        public override bool TryWriteElements(ref SpanWriter writer, scoped ReadOnlySpan<SegmentedOverriddenNode> source)
        {
            foreach (var item in source) writer.WriteByte((byte)(100 + item.Id));
            return true;
        }

        public override bool TryReadElements(ref SpanReader reader, scoped Span<SegmentedOverriddenNode> destination)
        {
            foreach (ref var item in destination) item = new() { Id = reader.ReadByte() - 100 };
            return true;
        }
    }

    static SegmentedSequenceWriteTests()
    {
        FormatterCache<SegmentedCustom>.Register(new CustomFormatter());
        FormatterCache<SegmentedOverriddenNode>.Register(new OverriddenFormatter());
    }

    [Fact]
    public void CustomFormatter_VisitsEachElementOnceInOrder()
    {
        SegmentedCustom?[] items = { new() { Value = 4 }, null, new() { Value = 2 }, new() { Value = 9 }, null };
        Check(items, same: (a, b) => a?.Value == b?.Value);

        foreach (var split in Layouts(items))
        {
            var visits = CustomFormatter.Visits = new List<int>();
            Serializer.Serialize(split);
            FormatterCache<ReadOnlySequence<SegmentedCustom?>>.Instance.SerializeWithReferences(in split);
            CustomFormatter.Visits = null;
            Assert.Equal(new[] { 4, -1, 2, 9, -1, 4, -1, 2, 9, -1 }, visits);
        }
    }

    [Fact]
    public void CustomBulkFormatter_MatchesContiguousArray()
    {
        var items = Enumerable.Range(1, 5).Select(i => new SegmentedOverriddenNode { Id = i }).ToArray();
        byte[] expected = Serializer.Serialize(items);
        Assert.Equal(new byte[] { 6, 101, 102, 103, 104, 105 }, expected);
        foreach (var split in Layouts(items))
        {
            byte[] bytes = Serializer.Serialize(split);
            Assert.Equal(expected, bytes);
            Assert.Equal(items.Select(n => n.Id), Serializer.Deserialize<ReadOnlySequence<SegmentedOverriddenNode>>(bytes).ToArray().Select(n => n.Id));
        }
    }

    // ---- 壊れた列・書き込み先の不足 ----

    [Theory]
    [InlineData(1L)] // 件数が実際より少ない
    [InlineData(9L)] // 件数が実際より多い(ToArray は残りを既定値で埋める)
    [InlineData(int.MaxValue)] // 配列にできない件数
    [InlineData(int.MaxValue * 4L)]
    public void WrongRunningIndex_BehavesLikeToArray(long runningIndex)
    {
        Compare(new byte[] { 1, 2, 3 }, new byte[] { 4, 5 });
        Compare(new string?[] { "a", "b", "c" }, new string?[] { "d", null });

        void Compare<T>(T[] head, T[] tail)
        {
            var first = new Segment<T>(head, 0);
            var last = first.Append(tail, runningIndex);
            var value = new ReadOnlySequence<T>(first, 0, last, tail.Length);

            byte[]? expected = null, actual = null;
            var expectedError = Record.Exception(() => expected = Serializer.Serialize(value.ToArray()));
            var actualError = Record.Exception(() => actual = Serializer.Serialize(value));
            Assert.Equal(expectedError?.GetType(), actualError?.GetType());
            Assert.Equal(expected, actual);
        }
    }

    [Fact]
    public void SegmentGrowingWhileWriting_DoesNotWritePastReservedArea()
    {
        // 件数を数えた後、先頭のセグメントの中身を取り出した時点で、途中のセグメントが長くなる
        Segment<byte> middle = null!;
        var first = new Segment<byte>(new CallbackMemory(new byte[4], () => middle.Replace(new byte[64])).Memory, 0);
        middle = first.Append(new byte[4], 4);
        var end = middle.Append(new byte[1], 8);
        var value = new ReadOnlySequence<byte>(first, 0, end, 1);

        byte[] destination = new byte[128];
        Array.Fill(destination, (byte)0xCC);
        Assert.Throws<InvalidOperationException>(() => Serializer.Serialize(destination.AsSpan(), value));
        Assert.True(destination.AsSpan(1 + 9).IndexOfAnyExcept((byte)0xCC) < 0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public void SegmentChangingWhileWritingVariableElements_Throws(int newLength)
    {
        // 件数ヘッダーと中身が食い違うバイト列を、正常な結果として返さない
        Segment<SegmentedCustom> middle = null!;
        var replacement = Enumerable.Range(0, newLength).Select(i => new SegmentedCustom { Value = i }).ToArray();
        var first = new Segment<SegmentedCustom>(new[] { new SegmentedCustom { OnWrite = () => middle.Replace(replacement) } }, 0);
        middle = first.Append(new SegmentedCustom[] { new() { Value = 1 } }, 1);
        var end = middle.Append(new SegmentedCustom[] { new() { Value = 2 } }, 2);
        var value = new ReadOnlySequence<SegmentedCustom>(first, 0, end, 1);
        Assert.Throws<InvalidOperationException>(() => Serializer.Serialize(value));
    }

    [Fact]
    public void ShortDestination_ThrowsLikeContiguousArray()
    {
        Compare(Enumerable.Range(0, 20).ToArray());
        Compare(Enumerable.Range(0, 20).Select(i => "s" + i).ToArray());

        static void Compare<T>(T[] items)
        {
            int length = Serializer.Serialize(items).Length;
            var split = Split(items, 7, 7);
            foreach (int size in new[] { 0, 1, length / 2, length - 1 })
            {
                var expected = Record.Exception(() => Serializer.Serialize(new byte[size].AsSpan(), items));
                var actual = Record.Exception(() => Serializer.Serialize(new byte[size].AsSpan(), split));
                Assert.NotNull(expected);
                Assert.Equal(expected.GetType(), actual?.GetType());
            }
        }
    }

    // ---- 確保量 ----

    [Fact]
    public void MultipleSegments_DoNotCopyTheWholeSequence()
    {
        AssertNoCopy(Enumerable.Range(0, 100_000).ToArray());
        AssertNoCopy(Enumerable.Repeat("x", 100_000).ToArray());
        AssertNoCopy(Enumerable.Repeat((int?)5, 100_000).ToArray());

        static void AssertNoCopy<T>(T[] items)
        {
            var split = Split(items, 30_000, 0, 30_000);
            var destination = new ArrayBufferWriter<byte>(4 * 1024 * 1024);
            long minimum = long.MaxValue;
            for (int i = 0; i < 10; i++)
            {
                destination.ResetWrittenCount();
                long before = GC.GetAllocatedBytesForCurrentThread();
                Serializer.Serialize(destination, split);
                minimum = Math.Min(minimum, GC.GetAllocatedBytesForCurrentThread() - before);
            }
            // 配列へ写すと 40 万バイト以上になる
            Assert.InRange(minimum, 0, 4096);
        }
    }

    // ---- 部品 ----

    private static T[] Items<T>(Func<int, T> create) => Enumerable.Range(1, 23).Select(create).ToArray();

    private static void Check<T>(T[] items, bool nullableValues = false, Func<T, T, bool>? same = null)
    {
        foreach (int count in new[] { 0, 1, 2, items.Length })
        {
            T[] part = items.Take(count).ToArray();
            byte[] expected = Serializer.Serialize(new ReadOnlySequence<T>(part));
            if (!nullableValues) Assert.Equal(Serializer.Serialize(part), expected);
            foreach (var split in Layouts(part))
            {
                Assert.False(split.IsSingleSegment);
                byte[] bytes = AssertSameBytes(expected, split);
                T[] restored = Serializer.Deserialize<ReadOnlySequence<T>>(bytes).ToArray();
                if (same is null) Assert.Equal(part, restored);
                else
                {
                    Assert.Equal(part.Length, restored.Length);
                    for (int i = 0; i < part.Length; i++) Assert.True(same(part[i], restored[i]));
                }
            }
        }
    }

    /// <summary>配列・Span・IBufferWriter の 3 つの書き込み先で照合する。</summary>
    private static byte[] AssertSameBytes<T>(byte[] expected, ReadOnlySequence<T> value)
    {
        byte[] bytes = Serializer.Serialize(value);
        Assert.Equal(expected, bytes);

        // 可変幅の要素は、書く前に余裕を見て場所を確保するので、大きめの領域を渡す
        byte[] destination = new byte[expected.Length + 1024];
        int written = Serializer.Serialize(destination.AsSpan(), value);
        Assert.Equal(expected, destination.AsSpan(0, written).ToArray());

        var writer = new ArrayBufferWriter<byte>();
        Serializer.Serialize(writer, value);
        Assert.Equal(expected, writer.WrittenSpan.ToArray());
        return bytes;
    }

    /// <summary>空だけ、先頭・途中・末尾に空をはさむ、1 要素ずつ、偏った 2 分割。</summary>
    private static IEnumerable<ReadOnlySequence<T>> Layouts<T>(T[] items)
    {
        int middle = items.Length / 2;
        yield return Split(items, 0);
        yield return Split(items, items.Length);
        yield return Split(items, middle);
        yield return Split(items, 0, middle, 0, items.Length - middle, 0);
        if (items.Length > 0)
        {
            yield return Split(items, 1);
            yield return Split(items, items.Length - 1);
        }
        if (items.Length > 1) yield return Split(items, Enumerable.Repeat(1, items.Length - 1).ToArray());

        // 先頭と末尾のセグメントの途中から始まり途中で終わる列
        T[] padded = [default!, .. items, default!];
        var first = new Segment<T>(padded.AsMemory(0, 1 + middle), 0);
        var last = first.Append(padded.AsMemory(1 + middle), 1 + middle);
        yield return new ReadOnlySequence<T>(first, 1, last, items.Length - middle);
    }

    /// <summary>指定した長さで順に区切り、残りを最後のセグメントにする。</summary>
    private static ReadOnlySequence<T> Split<T>(T[] items, params int[] lengths)
    {
        var first = new Segment<T>(items.AsMemory(0, lengths[0]), 0);
        var last = first;
        int offset = lengths[0];
        foreach (int length in lengths.Skip(1))
        {
            last = last.Append(items.AsMemory(offset, length), offset);
            offset += length;
        }
        last = last.Append(items.AsMemory(offset), offset);
        return new ReadOnlySequence<T>(first, 0, last, last.Memory.Length);
    }

    private sealed class Segment<T> : ReadOnlySequenceSegment<T>
    {
        public Segment(ReadOnlyMemory<T> memory, long runningIndex)
        {
            Memory = memory;
            RunningIndex = runningIndex;
        }

        public void Replace(ReadOnlyMemory<T> memory) => Memory = memory;

        public Segment<T> Append(ReadOnlyMemory<T> memory, long runningIndex)
        {
            var next = new Segment<T>(memory, runningIndex);
            Next = next;
            return next;
        }
    }

    /// <summary>中身を取り出すときに処理をはさむメモリ。</summary>
    private sealed class CallbackMemory(byte[] array, Action callback) : MemoryManager<byte>
    {
        // Memory の既定の実装は長さを調べるために GetSpan を呼ぶので、使わない
        public override Memory<byte> Memory => CreateMemory(array.Length);

        public override Span<byte> GetSpan()
        {
            callback();
            return array;
        }

        public override MemoryHandle Pin(int elementIndex = 0) => throw new NotSupportedException();

        public override void Unpin()
        {
        }

        protected override void Dispose(bool disposing)
        {
        }
    }
}
