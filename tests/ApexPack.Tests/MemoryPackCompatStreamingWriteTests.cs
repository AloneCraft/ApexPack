extern alias Compat;

using System.IO.Pipelines;
using Compat::MemoryPack;
using Compat::MemoryPack.Streaming;
using Xunit;

namespace ApexPack.Tests;

/// <summary>
/// 不変条件: 互換層の逐次書込は、T[] を直列化したバイト列を宛先へ 1 回で渡す。
/// 件数の不一致や直列化の失敗では宛先に触れず、宛先の失敗と取消はそのまま伝える。
/// </summary>
public class MemoryPackCompatStreamingWriteTests
{
    static MemoryPackCompatStreamingWriteTests() => MemoryPackFormatterProvider.Register(new FailingFormatter());

    [Fact]
    public async Task Output_MatchesSerializedArray()
    {
        await Check(i => i);
        await Check(i => (byte)i);
        await Check(i => i * 0.5);
        await Check(i => i % 3 == 0 ? (int?)null : i);
        await Check(i => i % 3 == 0 ? (DateTime?)null : DateTime.UnixEpoch.AddDays(i));
        await Check(i => new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.FromMinutes(i % 60)));
        await Check(i => (i, (byte)i, (short)i));
        await Check(i => (i, "項目" + i));
        await Check(i => i % 5 == 0 ? null : "name" + i);
        await Check(i => Enumerable.Range(0, i % 4).ToArray());
        await Check(i => i % 7 == 0 ? null : new StreamedFixed { Id = i, Score = i * 0.25 });
        await Check(i => new StreamedText { Id = i, Name = "名前" + i });
        await Check(i => new FailingValue(i + 1));

        var shared = new StreamedNode { Name = "shared" };
        shared.Next = shared;
        await Check(i => i % 2 == 0 ? shared : new StreamedNode { Name = "n" + i, Next = shared });

        static async Task Check<T>(Func<int, T> create)
        {
            // 0 件、1 件、件数ヘッダーが 3 バイトになる件数、作業バッファ(256 KiB)に収まらない件数
            foreach (int count in new[] { 0, 1, 300, 70_000 })
            {
                var items = Enumerable.Range(0, count).Select(create).ToArray();
                byte[] expected = MemoryPackSerializer.Serialize(items);
                foreach (var source in new IEnumerable<T>[] { items, items.ToList(), Once(items) })
                {
                    var stream = new RecordingStream();
                    await MemoryPackStreamingSerializer.SerializeAsync(stream, count, source);
                    Assert.Equal(1, stream.Writes);
                    Assert.True(expected.AsSpan().SequenceEqual(stream.Written.ToArray()));
                }

                var pipe = new Pipe(new PipeOptions(pauseWriterThreshold: 0));
                await MemoryPackStreamingSerializer.SerializeAsync(pipe.Writer, count, Once(items));
                await pipe.Writer.CompleteAsync();
                var piped = new MemoryStream();
                await pipe.Reader.CopyToAsync(piped);
                Assert.True(expected.AsSpan().SequenceEqual(piped.ToArray()));
            }
        }
    }

    [Fact]
    public async Task Failure_LeavesDestinationUntouched()
    {
        // 失敗する要素の前に、最初の作業バッファに収まらない量を書かせる
        var values = Enumerable.Range(1, 100_000).Select(i => new FailingValue(i)).ToArray();
        var stream = new RecordingStream();
        var pipe = new Pipe(new PipeOptions(pauseWriterThreshold: 0));

        await Both<ArgumentException>(new[] { 1, 2, 3 }, 2);
        await Both<ArgumentException>(new List<int> { 1, 2, 3 }, 4);
        await Both<IOException>(FailingSource(), 3);
        await Both<FeatureNotSupportedException>(new[] { 1 }, 1, MemoryPackSerializerOptions.Utf16);
        values[^1] = new FailingValue(FailingFormatter.InvalidOperation);
        var wrapped = await Both<MemoryPackSerializationException>(values, values.Length);
        Assert.IsType<InvalidOperationException>(wrapped.InnerException);
        values[^1] = new FailingValue(FailingFormatter.UserError);
        await Both<IOException>(values, values.Length);

        Assert.Equal(0, stream.Writes);
        // 同じ宛先に続けて書ける。前の失敗の書きかけは混ざらない
        await MemoryPackStreamingSerializer.SerializeAsync(pipe.Writer, 1, [7]);
        await pipe.Writer.CompleteAsync();
        var piped = new MemoryStream();
        await pipe.Reader.CopyToAsync(piped);
        Assert.Equal(MemoryPackSerializer.Serialize(new[] { 7 }), piped.ToArray());

        async Task<TException> Both<TException>(object source, int count, MemoryPackSerializerOptions? options = null)
            where TException : Exception
        {
            return source is IEnumerable<int> ints ? await Run(ints) : await Run((IEnumerable<FailingValue>)source);

            async Task<TException> Run<T>(IEnumerable<T> items)
            {
                await Assert.ThrowsAsync<TException>(async () => await MemoryPackStreamingSerializer.SerializeAsync(pipe.Writer, count, items, options: options));
                return await Assert.ThrowsAsync<TException>(async () => await MemoryPackStreamingSerializer.SerializeAsync(stream, count, items, options: options));
            }
        }

        static IEnumerable<int> FailingSource()
        {
            yield return 1;
            throw new IOException("source");
        }
    }

    [Fact]
    public async Task DestinationFailureAndCancellation_AreNotWrapped()
    {
        int[] items = Enumerable.Range(0, 1000).ToArray();
        var full = new RecordingStream { Error = new InvalidOperationException("full") };
        Assert.Same(full.Error, await Assert.ThrowsAsync<InvalidOperationException>(async () => await MemoryPackStreamingSerializer.SerializeAsync(full, items.Length, items)));

        // 開始前に取り消されていれば、Pipe には何も入らない
        var canceled = new CancellationToken(canceled: true);
        var pipe = new Pipe();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await MemoryPackStreamingSerializer.SerializeAsync(pipe.Writer, items.Length, items, cancellationToken: canceled));
        await pipe.Writer.CompleteAsync();
        Assert.Equal(0, (await pipe.Reader.ReadAsync()).Buffer.Length);

        // 取消の判断は、今までどおり宛先に任せる
        var stream = new RecordingStream();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await MemoryPackStreamingSerializer.SerializeAsync(stream, items.Length, items, cancellationToken: canceled));
        Assert.Equal(canceled, stream.LastToken);

        // 読み手を待っている間に取り消しても、それまでに渡した内容は 1 件分がそろっている
        var slow = new Pipe(new PipeOptions(pauseWriterThreshold: 16, resumeWriterThreshold: 8));
        using var source = new CancellationTokenSource();
        var pending = MemoryPackStreamingSerializer.SerializeAsync(slow.Writer, items.Length, items, cancellationToken: source.Token).AsTask();
        Assert.False(pending.IsCompleted);
        source.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.True(slow.Reader.TryRead(out var result));
        Assert.Equal(items, MemoryPackSerializer.Deserialize<int[]>(result.Buffer));
    }

    /// <summary>宛先が読み終えるまで、渡した内容は変わらない(借りた配列を早く返さない)。</summary>
    [Fact]
    public async Task ConcurrentSlowWrites_KeepTheirContent()
    {
        await Task.WhenAll(Enumerable.Range(0, 64).Select(async seed =>
        {
            for (int round = 0; round < 5; round++)
            {
                int[] numbers = Enumerable.Repeat(seed, 2000).ToArray();
                string[] texts = Enumerable.Repeat("t" + seed, 2000).ToArray();
                var stream = new RecordingStream { Slow = true };
                await MemoryPackStreamingSerializer.SerializeAsync(stream, numbers.Length, numbers);
                await MemoryPackStreamingSerializer.SerializeAsync(stream, texts.Length, texts);
                Assert.Equal([.. MemoryPackSerializer.Serialize(numbers), .. MemoryPackSerializer.Serialize(texts)], stream.Written.ToArray());
            }
        }));
    }

    [Fact]
    public void RegisteredArrayFormatter_IsUsed() => IsolatedContext.Run(typeof(MemoryPackCompatStreamingWriteTests), nameof(CheckRegisteredFormatter));

    internal static void CheckRegisteredFormatter()
    {
        MemoryPackFormatterProvider.Register(new FirstOnlyFormatter());
        var stream = new RecordingStream();
        MemoryPackStreamingSerializer.SerializeAsync(stream, 3, [5, 6, 7]).AsTask().GetAwaiter().GetResult();
        Assert.Equal([5, 0, 0, 0], stream.Written.ToArray());
    }

    [Fact]
    public void LargePayload_AllocatesNoOutputArray()
    {
        int[] numbers = Enumerable.Range(0, 100_000).ToArray();
        string[] texts = numbers.Select(i => "name" + i).ToArray();
        Check(numbers);
        Check(texts);

        static void Check<T>(T[] items)
        {
            long length = MemoryPackSerializer.Serialize(items).Length;
            long minimum = long.MaxValue;
            for (int i = 0; i < 10; i++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                Assert.True(MemoryPackStreamingSerializer.SerializeAsync(Stream.Null, items.Length, items).IsCompletedSuccessfully);
                minimum = Math.Min(minimum, GC.GetAllocatedBytesForCurrentThread() - before);
            }
            Assert.InRange(minimum, 0, length / 10);
        }
    }

    // ---- 部品 ----

    /// <summary>1 回しか列挙できない入力。</summary>
    private static IEnumerable<T> Once<T>(T[] items)
    {
        bool used = false;
        return Enumerate();

        IEnumerable<T> Enumerate()
        {
            Assert.False(used);
            used = true;
            foreach (var item in items) yield return item;
        }
    }

    /// <summary>書かれた内容と回数を記録する宛先。</summary>
    private sealed class RecordingStream : Stream
    {
        public MemoryStream Written { get; } = new();

        public int Writes { get; private set; }

        public CancellationToken LastToken { get; private set; }

        public Exception? Error { get; init; }

        public bool Slow { get; init; }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            LastToken = cancellationToken;
            cancellationToken.ThrowIfCancellationRequested();
            if (Error is not null) throw Error;
            Writes++;
            for (int offset = 0; Slow && offset < buffer.Length; offset += 1024)
            {
                await Task.Yield();
                Written.Write(buffer.Span.Slice(offset, Math.Min(1024, buffer.Length - offset)));
            }
            if (!Slow) Written.Write(buffer.Span);
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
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

    /// <summary>先頭の要素だけを、件数なしで書く独自の形式。</summary>
    private sealed class FirstOnlyFormatter : MemoryPackFormatter<int[]>
    {
        public override void Serialize<TBufferWriter>(ref MemoryPackWriter<TBufferWriter> writer, scoped ref int[]? value)
            => writer.WriteUnmanaged(value![0]);

        public override void Deserialize(ref MemoryPackReader reader, scoped ref int[]? value)
            => throw new NotSupportedException();
    }
}

[Packable]
public partial class StreamedFixed
{
    public int Id { get; set; }
    public double Score { get; set; }
}

[Packable]
public partial class StreamedText
{
    public int Id { get; set; }
    public string? Name { get; set; }
}

[Packable(PreserveReferences = true)]
public partial class StreamedNode
{
    public string? Name { get; set; }
    public StreamedNode? Next { get; set; }
}
