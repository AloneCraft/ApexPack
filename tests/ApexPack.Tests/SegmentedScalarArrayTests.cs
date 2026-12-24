using System.Buffers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using ApexPack.Buffers;
using Xunit;

namespace ApexPack.Tests;

/// <summary>
/// 不変条件: 複数セグメントの入力からスカラー配列を読んだ結果(値・null と空の区別・例外の型)は、
/// どこで分かれていても、つながった入力から読んだときと同じ。
/// </summary>
public class SegmentedScalarArrayTests
{
    // 件数ヘッダーが 1・3・5 バイトになる境目を含む
    private static readonly int[] Lengths = [0, 1, 3, 250, 251, 252, 1024, 65_534, 65_535, 70_000];

    public static TheoryData<Array> Samples => new()
    {
        new byte[] { 0, 1, 0x7F, 0x80, 0xFF },
        new short[] { 0, 1, -1, short.MinValue, short.MaxValue },
        new ushort[] { 0, 1, 0x1234, ushort.MaxValue },
        new int[] { 0, 1, -1, int.MinValue, int.MaxValue },
        new uint[] { 0, 1, 0x12345678, uint.MaxValue },
        new long[] { 0, 1, -1, long.MinValue, long.MaxValue },
        new ulong[] { 0, 1, 0x123456789ABCDEF0, ulong.MaxValue },
        // NaN の中身と -0 もビット単位で保つ
        new float[] { 0f, -0f, 1.5f, float.NaN, BitConverter.UInt32BitsToSingle(0x7FC1_2345), float.NegativeInfinity },
        new double[] { 0d, -0d, 1.5d, double.NaN, BitConverter.UInt64BitsToDouble(0x7FF8_1234_5678_9ABC), double.PositiveInfinity },
    };

    [Theory]
    [MemberData(nameof(Samples))]
    public void AnySplit_MatchesContiguous(Array sample) => Dispatch(nameof(CheckSplits), sample);

    [Theory]
    [MemberData(nameof(Samples))]
    public void NullTruncatedAndMalformed_MatchContiguous(Array sample) => Dispatch(nameof(CheckFailures), sample);

    /// <summary>登録したフォーマッタの形式で読み、標準の配列として直接読まない。</summary>
    [Fact]
    public void RegisteredFormatter_IsUsed() => IsolatedContext.Run(typeof(SegmentedScalarArrayTests), nameof(CheckRegisteredFormatter));

    private static void CheckSplits<T>(T[] sample) where T : unmanaged
    {
        foreach (int length in Lengths)
        {
            var value = new T[length];
            for (int i = 0; i < length; i++) value[i] = sample[i % sample.Length];
            byte[] bytes = Serializer.Serialize(value);
            byte[] padded = [.. bytes, 7, 7, 7];

            // ヘッダーの途中、要素の途中、末尾の前後で分ける
            foreach (int at in Enumerable.Range(0, 16).Concat([bytes.Length / 2, bytes.Length - 1, bytes.Length]).Where(i => i <= bytes.Length).Distinct())
            {
                AssertSame(value, Serializer.Deserialize<T[]?>(Segments.Create(bytes[..at], bytes[at..])));
                AssertSame(value, Serializer.Deserialize<T[]?>(Segments.Create([], padded[..at], [], padded[at..], [])));
            }
            if (length <= 252)
            {
                AssertSame(value, Serializer.Deserialize<T[]?>(Segments.Create(bytes.Select(b => new[] { b }).ToArray())));
            }
        }
    }

    private static void CheckFailures<T>(T[] sample) where T : unmanaged
    {
        Assert.Null(Serializer.Deserialize<T[]?>(Segments.Create([], [0])));

        byte[] complete = Serializer.Serialize(sample);
        byte[][] inputs =
        [
            [], complete[..1], complete[..2], complete[..^1],
            [0xFD], [0xFD, 3], [0xFD, 3, 0, 1], [0xFE, 3], [0xFE, 3, 0, 0, 0, 1], [0xFE, 255, 255, 255, 255], [0xFF], [0xFF, 1, 2, 3, 4, 5, 6, 7, 8],
        ];
        foreach (byte[] input in inputs)
        {
            var expected = Record.Exception(() => Serializer.Deserialize<T[]?>(input));
            Assert.NotNull(expected);
            for (int at = 0; at <= input.Length; at++)
            {
                var actual = Record.Exception(() => Serializer.Deserialize<T[]?>(Segments.Create(input[..at], [], input[at..])));
                Assert.Equal(expected.GetType(), actual?.GetType());
                Assert.Equal(expected.Message, actual?.Message);
            }
        }
    }

    internal static void CheckRegisteredFormatter()
    {
        Assert.True(FormatterCache<long[]?>.Register(new FirstOnlyFormatter()));
        Assert.True(FormatterCache<double[]?>.Register(new FormatterAdapter<double[]?, ArrayFormatter<double, ScalarFormatter<double>>>(preserveReferences: true)));

        byte[] first = Serializer.Serialize<long[]?>([5, 6, 7]);
        Assert.Equal(8, first.Length);
        Assert.Equal([5], Serializer.Deserialize<long[]?>(Segments.Create(first[..3], first[3..]))!);

        byte[] tracked = Serializer.Serialize<double[]?>([1.5, 2.5]);
        Assert.Equal([1.5, 2.5], Serializer.Deserialize<double[]?>(Segments.Create(tracked[..3], tracked[3..]))!);
    }

    private static void AssertSame<T>(T[] expected, T[]? actual) where T : unmanaged
    {
        Assert.NotNull(actual);
        Assert.Equal(expected.Length, actual.Length);
        Assert.True(MemoryMarshal.AsBytes<T>(expected).SequenceEqual(MemoryMarshal.AsBytes<T>(actual)));
    }

    private static void Dispatch(string method, Array sample)
        => typeof(SegmentedScalarArrayTests).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(sample.GetType().GetElementType()!)
            .Invoke(null, BindingFlags.DoNotWrapExceptions, null, [sample], null);

    /// <summary>先頭の要素だけを、件数なしで書く独自の形式。</summary>
    private sealed class FirstOnlyFormatter : Formatter<long[]?>
    {
        public override void Write<TWriter, TTracker>(ref TWriter writer, scoped in long[]? value, ref TTracker tracker)
            => MemoryMarshal.Write(MemoryMarshal.CreateSpan(ref writer.GetSpanRef(8), 8), in value![0]);

        public override long[]? Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
            => [MemoryMarshal.Read<long>(MemoryMarshal.CreateReadOnlySpan(in reader.GetSpanRef(8), 8))];
    }
}

/// <summary>渡した配列を、空のものも含めてそのままの区切りでつないだ入力。</summary>
internal static class Segments
{
    public static ReadOnlySequence<byte> Create(params byte[][] parts) => Create(parts.Select(p => (ReadOnlyMemory<byte>)p).ToArray());

    public static ReadOnlySequence<byte> Create(ReadOnlyMemory<byte>[] parts)
    {
        var first = new Segment(parts[0], 0);
        var last = parts.Skip(1).Aggregate(first, static (segment, part) => segment.Append(part));
        return new(first, 0, last, last.Memory.Length);
    }

    private sealed class Segment : ReadOnlySequenceSegment<byte>
    {
        public Segment(ReadOnlyMemory<byte> memory, long index) => (Memory, RunningIndex) = (memory, index);

        public Segment Append(ReadOnlyMemory<byte> memory)
        {
            var next = new Segment(memory, RunningIndex + Memory.Length);
            Next = next;
            return next;
        }
    }
}

/// <summary>
/// 標準の型へのフォーマッタ登録はプロセス全体に効くので、ApexPack とこのテストを別に読み込んだ環境で実行する。
/// </summary>
internal sealed class IsolatedContext() : AssemblyLoadContext(nameof(IsolatedContext), isCollectible: true)
{
    private static readonly string[] s_isolated = ["ApexPack.Tests", "ApexPack.Core", "ApexPack.MemoryPackCompat"];

    public static object? Run(Type type, string method)
    {
        var context = new IsolatedContext();
        try
        {
            var isolated = context.LoadFromAssemblyName(type.Assembly.GetName()).GetType(type.FullName!, throwOnError: true)!;
            Assert.NotSame(type, isolated);
            return isolated.GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, BindingFlags.DoNotWrapExceptions, null, null, null);
        }
        finally
        {
            context.Unload();
        }
    }

    protected override Assembly? Load(AssemblyName name)
        => s_isolated.Contains(name.Name) ? LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, name.Name + ".dll")) : null;
}
