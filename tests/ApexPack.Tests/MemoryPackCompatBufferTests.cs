extern alias Compat;

using System.Buffers;
using System.IO.Pipelines;
using Compat::MemoryPack;
using Compat::MemoryPack.Streaming;
using Xunit;

namespace ApexPack.Tests;

/// <summary>
/// 不変条件: 互換層の Type 指定と逐次読込の入口は、入力や出力を余分な配列へ写さなくても、
/// 値・読んだ長さ・例外・取消・書き込み先の状態が変わらない。
/// </summary>
public class MemoryPackCompatBufferTests
{
    static MemoryPackCompatBufferTests() => MemoryPackFormatterProvider.Register(new FailingFormatter());

    private static readonly int[] Small = [1, 2, 3];
    private static readonly int[] Large = Enumerable.Range(0, 100_000).ToArray();

    // ---- ReadOnlySequence<byte> ----

    [Fact]
    public void Sequence_ReadsValueAndConsumedLength_WithTrailingData()
    {
        foreach (var expected in new[] { Small, Large, [] })
        {
            byte[] bytes = MemoryPackSerializer.Serialize(expected);
            byte[] padded = [0xFF, .. bytes, 7, 7, 7];
            ReadOnlySequence<byte>[] inputs =
            [
                new(bytes),
                new(padded, 1, bytes.Length),
                new(padded, 1, bytes.Length + 3),
                Split([.. bytes, 7, 7, 7]),
            ];
            foreach (var input in inputs)
            {
                object? value = null;
                Assert.Equal(bytes.Length, MemoryPackSerializer.Deserialize(typeof(int[]), input, ref value));
                Assert.Equal(expected, value);
                Assert.Equal(expected, MemoryPackSerializer.Deserialize(typeof(int[]), input));
            }
        }
    }

    [Fact]
    public void Sequence_DoesNotReadPastItsEnd()
    {
        // 有効範囲の後ろに続きのデータがあっても、範囲の終わりで切れた入力として扱う
        byte[] bytes = MemoryPackSerializer.Serialize(Small);
        foreach (int length in new[] { 0, 1, bytes.Length - 1 })
        {
            foreach (var input in new[] { new ReadOnlySequence<byte>(bytes, 0, length), Split(bytes[..length]) })
            {
                object? value = null;
                Assert.Throws<MemoryPackSerializationException>(() => MemoryPackSerializer.Deserialize(typeof(int[]), input));
                Assert.Throws<MemoryPackSerializationException>(() => MemoryPackSerializer.Deserialize(typeof(int[]), input, ref value));
                Assert.Null(value);
            }
        }
        Assert.Throws<MemoryPackSerializationException>(() => MemoryPackSerializer.Deserialize(typeof(int[]), default(ReadOnlySequence<byte>)));
    }

    [Fact]
    public void Sequence_RefusesToOverwriteReferenceTypeOnly()
    {
        var input = new ReadOnlySequence<byte>(MemoryPackSerializer.Serialize(Small));
        int[] existing = [9];
        object? value = existing;
        Assert.Throws<FeatureNotSupportedException>(() => MemoryPackSerializer.Deserialize(typeof(int[]), input, ref value));
        Assert.Same(existing, value);

        object? number = 1;
        Assert.Equal(4, MemoryPackSerializer.Deserialize(typeof(int), new ReadOnlySequence<byte>(MemoryPackSerializer.Serialize(42)), ref number));
        Assert.Equal(42, number);
    }

    // ---- Stream / PipeReader ----

    [Fact]
    public async Task Stream_ReadsOnlyValidLength()
    {
        foreach (var expected in new[] { Small, Large, [] })
        {
            byte[] bytes = MemoryPackSerializer.Serialize(expected);
            foreach (byte[] input in new[] { bytes, [.. bytes, 7, 7, 7] })
            {
                Assert.Equal(expected, await MemoryPackSerializer.DeserializeAsync(typeof(int[]), new ForwardStream(input)));
                Assert.Equal(expected, await Collect(MemoryPackStreamingSerializer.DeserializeAsync<int>(new ForwardStream(input))));
                Assert.Equal(expected, await Collect(MemoryPackStreamingSerializer.DeserializeAsync<int>(PipeReader.Create(new ForwardStream(input)))));
            }
        }
        Assert.Empty(await Collect(MemoryPackStreamingSerializer.DeserializeAsync<string>(new ForwardStream(MemoryPackSerializer.Serialize<string[]>(null)))));
    }

    [Fact]
    public async Task Stream_TruncatedDataFails()
    {
        // 作業用バッファの空き(0 で埋まっている)を続きのデータとして読まない
        foreach (int[] source in new[] { Small, Large })
        {
            byte[] bytes = MemoryPackSerializer.Serialize(source);
            foreach (int length in new[] { 0, 1, bytes.Length - 1 })
            {
                byte[] input = bytes[..length];
                await Assert.ThrowsAsync<MemoryPackSerializationException>(async () => await MemoryPackSerializer.DeserializeAsync(typeof(int[]), new ForwardStream(input)));
                await Assert.ThrowsAsync<MemoryPackSerializationException>(() => Collect(MemoryPackStreamingSerializer.DeserializeAsync<int>(new ForwardStream(input))));
                await Assert.ThrowsAsync<MemoryPackSerializationException>(() => Collect(MemoryPackStreamingSerializer.DeserializeAsync<int>(PipeReader.Create(new ForwardStream(input)))));
            }
        }
    }

    [Fact]
    public async Task Stream_CancellationIsNotWrapped()
    {
        byte[] bytes = MemoryPackSerializer.Serialize(Small);
        var canceled = new CancellationToken(canceled: true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await MemoryPackSerializer.DeserializeAsync(typeof(int[]), new ForwardStream(bytes), cancellationToken: canceled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Collect(MemoryPackStreamingSerializer.DeserializeAsync<int>(new ForwardStream(bytes), cancellationToken: canceled)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Collect(MemoryPackStreamingSerializer.DeserializeAsync<int>(PipeReader.Create(new ForwardStream(bytes)), cancellationToken: canceled)));
    }

    [Fact]
    public async Task Streaming_ReadsWhenEnumerationStarts()
    {
        byte[] bytes = MemoryPackSerializer.Serialize(Small);
        var stream = new ForwardStream(bytes);
        var piped = new ForwardStream(bytes);
        var fromStream = MemoryPackStreamingSerializer.DeserializeAsync<int>(stream);
        var fromPipe = MemoryPackStreamingSerializer.DeserializeAsync<int>(PipeReader.Create(piped));
        Assert.Equal(0, stream.Reads);
        Assert.Equal(0, piped.Reads);

        await using var first = fromStream.GetAsyncEnumerator();
        await using var second = fromPipe.GetAsyncEnumerator();
        Assert.True(await first.MoveNextAsync());
        Assert.True(await second.MoveNextAsync());
        Assert.Equal(1, first.Current);
        Assert.Equal(1, second.Current);
        // 最初の要素を返す前に、入力を最後まで読む
        Assert.Equal(bytes.Length, stream.Consumed);
        Assert.Equal(bytes.Length, piped.Consumed);
    }

    // ---- IBufferWriter<byte> ----

    public static TheoryData<Type, object?> Values => new()
    {
        { typeof(int), 5 },
        { typeof(int), null },
        { typeof(string), "あいう" },
        { typeof(string), null },
        { typeof(int[]), Array.Empty<int>() },
        { typeof(int[]), Large },
        { typeof(List<int>), Large.ToList() },
        { typeof(string[]), Large.Select(i => "name" + i).ToArray() },
        { typeof(Dictionary<int, string>), Large.Take(5000).ToDictionary(i => i, i => "v" + i) },
    };

    [Theory]
    [MemberData(nameof(Values))]
    public void Writer_ReceivesSameBytesAfterExistingData(Type type, object? value)
    {
        byte[] expected = MemoryPackSerializer.Serialize(type, value);
        var destination = new ArrayBufferWriter<byte>();
        destination.Write<byte>([1, 2, 3]);
        MemoryPackSerializer.Serialize(type, destination, value);
        Assert.Equal([1, 2, 3, .. expected], destination.WrittenSpan.ToArray());

        // 構造体の書き込み先でも、共有している中身へ順番どおりに届く
        var inner = new ArrayBufferWriter<byte>();
        var wrapper = new StructWriter(inner);
        MemoryPackSerializer.Serialize(type, wrapper, value);
        Assert.Equal(expected, inner.WrittenSpan.ToArray());

        // 自分のフィールドで状態を持つ構造体は、続けて書いても前の内容の後ろへ足す
        var stateful = new StatefulWriter();
        MemoryPackSerializer.Serialize(type, stateful, value);
        MemoryPackSerializer.Serialize(type, stateful, value);
        Assert.Equal([.. expected, .. expected], stateful.Written.ToArray());
    }

    [Fact]
    public void Writer_StructStateMatchesGenericEntry()
    {
        var generic = new StatefulWriter();
        var byType = new StatefulWriter();
        MemoryPackSerializer.Serialize(generic, Large);
        MemoryPackSerializer.Serialize(typeof(int[]), byType, Large);
        Assert.Equal(generic.Written.ToArray(), byType.Written.ToArray());

        // 失敗したときは構造体の状態も変えない
        Assert.Throws<InvalidCastException>(() => MemoryPackSerializer.Serialize(typeof(int), byType, "text"));
        FailingValue[] failing = [new(1), new(FailingFormatter.InvalidOperation)];
        Assert.Throws<MemoryPackSerializationException>(() => MemoryPackSerializer.Serialize(typeof(FailingValue[]), byType, failing));
        Assert.Equal(generic.Written.Length, byType.Written.Length);

        // 1 バイトも渡さない書き込み先では、繰り返し続けずに失敗する
        Assert.Throws<ArgumentOutOfRangeException>(() => MemoryPackSerializer.Serialize(typeof(int), new EmptyWriter(), 1));
    }

    [Fact]
    public void Writer_StaysUntouchedWhenSerializationFails()
    {
        // 失敗する要素の前に、最初の作業バッファに収まらない量を書かせる
        var values = Enumerable.Range(1, 50_000).Select(i => new FailingValue(i)).ToArray();
        var destination = new CountingWriter();

        values[^1] = new FailingValue(FailingFormatter.InvalidOperation);
        var wrapped = Assert.Throws<MemoryPackSerializationException>(() => MemoryPackSerializer.Serialize(typeof(FailingValue[]), destination, values));
        Assert.IsType<InvalidOperationException>(wrapped.InnerException);
        values[^1] = new FailingValue(FailingFormatter.UserError);
        Assert.Throws<IOException>(() => MemoryPackSerializer.Serialize(typeof(FailingValue[]), destination, values));
        Assert.Throws<InvalidCastException>(() => MemoryPackSerializer.Serialize(typeof(int), destination, "text"));
        Assert.Throws<ArgumentNullException>(() => MemoryPackSerializer.Serialize(null!, destination, 1));
        Assert.Throws<FeatureNotSupportedException>(() => MemoryPackSerializer.Serialize(typeof(int), destination, 1, MemoryPackSerializerOptions.Utf16));
        Assert.Equal(0, destination.Calls);

        // 失敗の後も同じ書き込み先に続けて書ける
        values[^1] = new FailingValue(1);
        MemoryPackSerializer.Serialize(typeof(FailingValue[]), destination, values);
        Assert.Equal(MemoryPackSerializer.Serialize(values), destination.Inner.WrittenSpan.ToArray());
    }

    [Fact]
    public void Writer_OwnExceptionIsNotWrapped()
        => Assert.Equal("full", Assert.Throws<InvalidOperationException>(() => MemoryPackSerializer.Serialize(typeof(int[]), new FullWriter(), Small)).Message);

    // ---- 確保バイト数 ----

    [Fact]
    public void LargePayload_IsNotCopiedToExtraArray()
    {
        byte[] bytes = MemoryPackSerializer.Serialize(Large);
        var sequence = new ReadOnlySequence<byte>(bytes);
        var destination = new ArrayBufferWriter<byte>(bytes.Length + 4096);

        // 読込で必要なのは結果の配列だけ。書込は借りたバッファから渡す
        Assert.InRange(MinimumAllocation(() => MemoryPackSerializer.Deserialize(typeof(int[]), sequence)), bytes.Length - 5, bytes.Length * 3L / 2);
        Assert.InRange(MinimumAllocation(() =>
        {
            destination.ResetWrittenCount();
            MemoryPackSerializer.Serialize(typeof(int[]), destination, Large);
        }), 0, bytes.Length / 2);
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

    // ---- 部品 ----

    private static async Task<List<T?>> Collect<T>(IAsyncEnumerable<T?> source)
    {
        var items = new List<T?>();
        await foreach (var item in source) items.Add(item);
        return items;
    }

    /// <summary>先頭・途中・末尾に空のセグメントをはさんだ入力。</summary>
    private static ReadOnlySequence<byte> Split(byte[] bytes)
    {
        int middle = bytes.Length / 2;
        var first = new Segment(default, 0);
        var last = first.Append(bytes.AsMemory(0, middle)).Append(default).Append(bytes.AsMemory(middle)).Append(default);
        return new(first, 0, last, 0);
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

    /// <summary>MemoryStream ではない、前へ読むだけの入力。</summary>
    private sealed class ForwardStream(byte[] bytes) : Stream
    {
        public int Reads { get; private set; }

        public int Consumed { get; private set; }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Reads++;
            int read = Math.Min(Math.Min(count, 1000), bytes.Length - Consumed);
            bytes.AsSpan(Consumed, read).CopyTo(buffer.AsSpan(offset));
            Consumed += read;
            return read;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private readonly struct StructWriter(ArrayBufferWriter<byte> inner) : IBufferWriter<byte>
    {
        public void Advance(int count) => inner.Advance(count);
        public Memory<byte> GetMemory(int sizeHint = 0) => inner.GetMemory(sizeHint);
        public Span<byte> GetSpan(int sizeHint = 0) => inner.GetSpan(sizeHint);
    }

    /// <summary>位置と配列を自分のフィールドに持ち、求められた大きさちょうどの領域を渡す構造体。</summary>
    private struct StatefulWriter : IBufferWriter<byte>
    {
        private byte[]? _buffer;
        private int _written;

        public readonly ReadOnlySpan<byte> Written => _buffer.AsSpan(0, _written);

        public void Advance(int count) => _written += count;

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            Array.Resize(ref _buffer, _written + sizeHint);
            return _buffer.AsMemory(_written, sizeHint);
        }

        public Span<byte> GetSpan(int sizeHint = 0) => GetMemory(sizeHint).Span;
    }

    private struct EmptyWriter : IBufferWriter<byte>
    {
        public readonly void Advance(int count) { }
        public readonly Memory<byte> GetMemory(int sizeHint = 0) => default;
        public readonly Span<byte> GetSpan(int sizeHint = 0) => default;
    }

    private sealed class CountingWriter : IBufferWriter<byte>
    {
        public ArrayBufferWriter<byte> Inner { get; } = new();

        public int Calls { get; private set; }

        public void Advance(int count)
        {
            Calls++;
            Inner.Advance(count);
        }

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            Calls++;
            return Inner.GetMemory(sizeHint);
        }

        public Span<byte> GetSpan(int sizeHint = 0)
        {
            Calls++;
            return Inner.GetSpan(sizeHint);
        }
    }

    private sealed class FullWriter : IBufferWriter<byte>
    {
        public void Advance(int count) => throw new InvalidOperationException("full");
        public Memory<byte> GetMemory(int sizeHint = 0) => throw new InvalidOperationException("full");
        public Span<byte> GetSpan(int sizeHint = 0) => throw new InvalidOperationException("full");
    }

    private sealed record FailingValue(int Number);

    private sealed class FailingFormatter : MemoryPackFormatter<FailingValue>
    {
        public const int InvalidOperation = -1;
        public const int UserError = -2;

        public override void Serialize<TBufferWriter>(ref MemoryPackWriter<TBufferWriter> writer, scoped ref FailingValue? value)
        {
            if (value!.Number == InvalidOperation) throw new InvalidOperationException("invalid");
            if (value.Number == UserError) throw new IOException("user");
            writer.WriteUnmanaged(value.Number);
        }

        public override void Deserialize(ref MemoryPackReader reader, scoped ref FailingValue? value)
        {
            reader.ReadUnmanaged(out int number);
            value = new FailingValue(number);
        }
    }
}
