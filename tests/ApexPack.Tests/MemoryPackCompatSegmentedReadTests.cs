extern alias Compat;

using System.Buffers;
using Compat::MemoryPack;
using Xunit;

namespace ApexPack.Tests;

/// <summary>
/// 不変条件: 互換層で複数セグメントの入力を読んだ結果(値・読んだ長さ・例外・ref 引数の扱い)は、
/// どこで分かれていても、つながった入力から読んだときと同じ。
/// </summary>
public class MemoryPackCompatSegmentedReadTests
{
    private static readonly int[] Large = Enumerable.Range(0, 100_000).ToArray();

    // 直接読む型と、今までどおり全体を写してから読む型
    public static TheoryData<Type, object?> Values => new()
    {
        { typeof(byte[]), new byte[] { 1, 2, 3 } },
        { typeof(short[]), new short[] { 1, -2, 3 } },
        { typeof(ushort[]), new ushort[] { 1, 2, 0xFFFF } },
        { typeof(int[]), new[] { 1, -2, 3 } },
        { typeof(int[]), Array.Empty<int>() },
        { typeof(int[]), null },
        { typeof(int[]), Large },
        { typeof(uint[]), new uint[] { 1, 2, uint.MaxValue } },
        { typeof(long[]), new long[] { 1, -2, 3 } },
        { typeof(ulong[]), new ulong[] { 1, 2, ulong.MaxValue } },
        { typeof(float[]), new[] { 1.5f, -0f, float.NaN } },
        { typeof(double[]), new[] { 1.5, -0.0, double.NaN } },
        { typeof(int), 42 },
        { typeof(int?[]), new int?[] { 1, null, 3 } },
        { typeof(DayOfWeek[]), new[] { DayOfWeek.Monday, DayOfWeek.Friday } },
        { typeof(List<int>), new List<int> { 1, 2, 3 } },
        { typeof(string), "あいうabc" },
        { typeof(string[]), new[] { "a", null, "いろは" } },
    };

    [Theory]
    [MemberData(nameof(Values))]
    public void AnySplit_ReturnsValueAndConsumedLength(Type type, object? expected)
    {
        byte[] bytes = MemoryPackSerializer.Serialize(type, expected);
        byte[] padded = [.. bytes, 7, 7, 7];
        foreach (int at in Enumerable.Range(0, Math.Min(16, bytes.Length + 1)).Append(bytes.Length / 2).Append(bytes.Length))
        {
            foreach (var input in new[] { Segments.Create(bytes[..at], bytes[at..]), Segments.Create([], padded[..at], [], padded[at..], []) })
            {
                object? value = null;
                Assert.Equal(bytes.Length, MemoryPackSerializer.Deserialize(type, input, ref value));
                Assert.Equal(expected, value);
                Assert.Equal(expected, MemoryPackSerializer.Deserialize(type, input));
            }
        }
    }

    [Fact]
    public void GenericEntry_ReturnsValueAndConsumedLength()
    {
        Check<int[]>([1, 2, 3]);
        Check<int[]>(Large);
        Check<int[]>([]);
        Check<int[]>(null);
        Check<double[]>([1.5, double.NaN]);
        Check<int?[]>([1, null, 3]);
        Check<string>("あいう");
        Check(42);

        static void Check<T>(T? expected)
        {
            byte[] bytes = MemoryPackSerializer.Serialize(expected);
            byte[] padded = [.. bytes, 7, 7, 7];
            foreach (int at in Enumerable.Range(0, Math.Min(12, bytes.Length + 1)))
            {
                var input = Segments.Create([], padded[..at], [], padded[at..]);
                T? value = default;
                Assert.Equal(bytes.Length, MemoryPackSerializer.Deserialize(input, ref value));
                Assert.Equal(expected, value);
                Assert.Equal(expected, MemoryPackSerializer.Deserialize<T>(input));
            }
        }
    }

    [Fact]
    public void TruncatedOrMalformed_ThrowsSameExceptionAndKeepsRefValue()
    {
        byte[] complete = MemoryPackSerializer.Serialize(new[] { 1L, 2L, 3L });
        byte[][] inputs = [[], complete[..1], complete[..^1], [0xFD, 3], [0xFE, 255, 255, 255, 255], [0xFF, 1]];
        foreach (byte[] input in inputs)
        {
            var expected = Assert.Throws<MemoryPackSerializationException>(() => MemoryPackSerializer.Deserialize<long[]>(input));
            for (int at = 0; at <= input.Length; at++)
            {
                var split = Segments.Create(input[..at], [], input[at..]);
                long[]? typed = null;
                object? boxed = null;
                foreach (var actual in new[]
                {
                    Assert.Throws<MemoryPackSerializationException>(() => MemoryPackSerializer.Deserialize(split, ref typed)),
                    Assert.Throws<MemoryPackSerializationException>(() => MemoryPackSerializer.Deserialize(typeof(long[]), split, ref boxed)),
                    Assert.Throws<MemoryPackSerializationException>(() => MemoryPackSerializer.Deserialize(typeof(long[]), split)),
                })
                {
                    Assert.Equal(expected.Message, actual.Message);
                    Assert.IsType(expected.InnerException!.GetType(), actual.InnerException);
                }
                Assert.Null(typed);
                Assert.Null(boxed);
            }
        }
    }

    [Fact]
    public void ArgumentChecks_AreUnchanged()
    {
        byte[] bytes = MemoryPackSerializer.Serialize(new[] { 1, 2, 3 });
        var input = Segments.Create(bytes[..2], bytes[2..]);

        // 長さの違う配列は作り直し、元の配列は変えない
        int[] existing = [9];
        int[]? typed = existing;
        object? boxed = existing;
        Assert.Equal(bytes.Length, MemoryPackSerializer.Deserialize(input, ref typed));
        Assert.Equal(bytes.Length, MemoryPackSerializer.Deserialize(typeof(int[]), input, ref boxed));
        Assert.Equal([1, 2, 3], typed!);
        Assert.Equal([1, 2, 3], (int[])boxed!);
        Assert.Equal([9], existing);
        Assert.Throws<ArgumentNullException>(() => MemoryPackSerializer.Deserialize(null!, input));

        // 値型は、値が入っていても新しく読んだ値に置き換える
        byte[] number = MemoryPackSerializer.Serialize(42);
        object? old = 1;
        Assert.Equal(4, MemoryPackSerializer.Deserialize(typeof(int), Segments.Create(number[..1], number[1..]), ref old));
        Assert.Equal(42, old);
    }

    [Fact]
    public void UnreadableInput_IsNotWrapped()
    {
        byte[] bytes = MemoryPackSerializer.Serialize(new[] { 1, 2, 3 });
        var input = Segments.Create([bytes.AsMemory(0, 5), new DisposedMemory(bytes.Length - 5).Memory]);
        Assert.Throws<ObjectDisposedException>(() => MemoryPackSerializer.Deserialize<int[]>(input));
        Assert.Throws<ObjectDisposedException>(() => MemoryPackSerializer.Deserialize(typeof(int[]), input));
    }

    [Fact]
    public void RegisteredFormatter_IsUsed() => IsolatedContext.Run(typeof(MemoryPackCompatSegmentedReadTests), nameof(CheckRegisteredFormatter));

    internal static void CheckRegisteredFormatter()
    {
        MemoryPackFormatterProvider.Register(new FirstOnlyFormatter());
        byte[] bytes = MemoryPackSerializer.Serialize<int[]>([5, 6, 7]);
        Assert.Equal(4, bytes.Length);
        var input = Segments.Create(bytes[..1], [.. bytes[1..], 7, 7]);
        int[]? typed = null;
        object? boxed = null;
        Assert.Equal(4, MemoryPackSerializer.Deserialize(input, ref typed));
        Assert.Equal(4, MemoryPackSerializer.Deserialize(typeof(int[]), input, ref boxed));
        Assert.Equal([5], typed!);
        Assert.Equal(new[] { 5 }, boxed);
    }

    /// <summary>Type 指定でも、入力の長さの配列を新しく作らない。</summary>
    [Fact]
    public void LargePayload_AllocatesOnlyResult()
    {
        byte[] bytes = MemoryPackSerializer.Serialize(Large);
        var input = Segments.Create(bytes[..1001], bytes[1001..]);
        long minimum = long.MaxValue;
        for (int i = 0; i < 10; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            MemoryPackSerializer.Deserialize(typeof(int[]), input);
            minimum = Math.Min(minimum, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.InRange(minimum, bytes.Length - 5, bytes.Length * 3L / 2);
    }

    /// <summary>先頭の要素だけを、件数なしで書く独自の形式。</summary>
    private sealed class FirstOnlyFormatter : MemoryPackFormatter<int[]>
    {
        public override void Serialize<TBufferWriter>(ref MemoryPackWriter<TBufferWriter> writer, scoped ref int[]? value)
            => writer.WriteUnmanaged(value![0]);

        public override void Deserialize(ref MemoryPackReader reader, scoped ref int[]? value)
        {
            reader.ReadUnmanaged(out int number);
            value = [number];
        }
    }

    /// <summary>解放済みで、中身を読もうとすると失敗するメモリ。</summary>
    private sealed class DisposedMemory(int length) : MemoryManager<byte>
    {
        public override Memory<byte> Memory => CreateMemory(length);

        public override Span<byte> GetSpan() => throw new ObjectDisposedException(nameof(DisposedMemory));

        public override MemoryHandle Pin(int elementIndex = 0) => throw new ObjectDisposedException(nameof(DisposedMemory));

        public override void Unpin() { }

        protected override void Dispose(bool disposing) { }
    }
}
