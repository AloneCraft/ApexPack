using System.Buffers;
using System.Numerics;
using System.Runtime.InteropServices;
using ApexPack.Buffers;
using Xunit;

namespace ApexPack.Tests;

public class RawScalarArrayRootTests
{
    public static TheoryData<int> Counts => [0, 1, 2, 31, 32, 33, 250, 251, 252, 253, 1023, 1024, 1025, 65_534, 65_535];

    [Theory]
    [MemberData(nameof(Counts))]
    public void ScalarArrays_KeepTheWireFormatAndRoundTrip(int count)
    {
        Check(count, i => (byte)(i * 7));
        Check(count, i => (short)(i * 31));
        Check(count, i => i * 123_457);
        Check(count, i => ~((long)i << 29));
        Check(count, i => i * 0.5f);
        Check(count, i => i * -0.25);
        Check(count, i => (Half)(i % 1000));
        Check(count, i => new Guid(i, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10));
        Check(count, i => (Int128)i << 77);
        Check(count, i => new Vector3(i, -i, i + 0.5f));
        Check(count, i => new Complex(i, -i));
    }

    [Fact]
    public void DecimalAndBooleanArrays_RoundTrip()
    {
        foreach (int count in new[] { 0, 1, 32, 252, 1024 })
        {
            decimal[] decimals = [.. Enumerable.Range(0, count).Select(i => i * 1.01m)];
            Assert.Equal(decimals, Serializer.Deserialize<decimal[]>(Serializer.Serialize(decimals)));
            bool[] flags = [.. Enumerable.Range(0, count).Select(i => i % 3 == 0)];
            Assert.Equal(flags, Serializer.Deserialize<bool[]>(Serializer.Serialize(flags)));
        }
    }

    [Fact]
    public void NullArray_RoundTrips()
    {
        byte[] bytes = Serializer.Serialize<int[]?>(null);
        Assert.Equal(new byte[] { 0 }, bytes);
        Assert.Null(Serializer.Deserialize<int[]?>(new byte[] { 0, 99 }, out int consumed));
        Assert.Equal(1, consumed);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(32)]
    [InlineData(251)]
    [InlineData(252)]
    [InlineData(300)]
    public void EveryTruncationIsRejected(int count)
    {
        byte[] bytes = Serializer.Serialize(Enumerable.Range(0, count).ToArray());
        for (int length = 0; length < bytes.Length; length++)
        {
            byte[] shortened = bytes[..length];
            Assert.ThrowsAny<Exception>(() => Serializer.Deserialize<int[]>(shortened));
        }
    }

    [Theory]
    [InlineData(new byte[] { 0xFD, 3, 0, 1, 0, 0, 0, 2, 0, 0, 0 })]
    [InlineData(new byte[] { 0xFE, 3, 0, 0, 0, 1, 0, 0, 0, 2, 0, 0, 0 })]
    public void LongerHeadersForShortArraysAreStillAccepted(byte[] bytes)
    {
        Assert.Equal([1, 2], Serializer.Deserialize<int[]>(bytes, out int consumed));
        Assert.Equal(bytes.Length, consumed);
    }

    [Fact]
    public void HugeDeclaredCountsAreRejectedBeforeAllocation()
    {
        Assert.ThrowsAny<Exception>(() => Serializer.Deserialize<long[]>([0xFD, 0xFF, 0xFF, 0]));
        Assert.ThrowsAny<Exception>(() => Serializer.Deserialize<long[]>([0xFE, 0xFF, 0xFF, 0xFF, 0x7F, 0]));
        Assert.ThrowsAny<Exception>(() => Serializer.Deserialize<long[]>([0xFE, 0xFF, 0xFF, 0xFF, 0xFF, 0]));
    }

    [Fact]
    public void ExplicitlyRegisteredArrayFormatterWins()
    {
        Assert.True(FormatterCache<Matrix3x2[]>.Register(new CountOnlyFormatter()));
        byte[] bytes = Serializer.Serialize(new Matrix3x2[7]);
        Assert.Equal(new byte[] { 7, 0, 0, 0, 0, 0, 0, 0 }, bytes);
        Assert.Equal(7, Serializer.Deserialize<Matrix3x2[]>(bytes).Length);
    }

    private static void Check<T>(int count, Func<int, T> create) where T : unmanaged
    {
        T[] values = [.. Enumerable.Range(0, count).Select(create)];
        byte[] body = MemoryMarshal.AsBytes(values.AsSpan()).ToArray();
        uint header = (uint)count + 1;
        byte[] prefix = header < 253 ? [(byte)header]
            : header <= ushort.MaxValue ? [0xFD, (byte)header, (byte)(header >> 8)]
            : [0xFE, (byte)header, (byte)(header >> 8), (byte)(header >> 16), (byte)(header >> 24)];
        byte[] expected = [.. prefix, .. body];

        byte[] bytes = Serializer.Serialize(values);
        Assert.Equal(expected, bytes);
        Assert.Equal(values, Serializer.Deserialize<T[]>([.. bytes, 0xAB], out int consumed));
        Assert.Equal(bytes.Length, consumed);
        Assert.Equal(values, Serializer.Deserialize<T[]>(Split(bytes)));

        var writer = new ArrayBufferWriter<byte>();
        Serializer.Serialize(writer, values);
        Assert.Equal(expected, writer.WrittenSpan.ToArray());
    }

    private static ReadOnlySequence<byte> Split(byte[] bytes)
    {
        int middle = bytes.Length / 2;
        var first = new Segment(bytes.AsMemory(0, middle), null);
        var last = new Segment(bytes.AsMemory(middle), first);
        return new ReadOnlySequence<byte>(first, 0, last, last.Memory.Length);
    }

    private sealed class Segment : ReadOnlySequenceSegment<byte>
    {
        public Segment(ReadOnlyMemory<byte> memory, Segment? previous)
        {
            Memory = memory;
            if (previous is null) return;
            RunningIndex = previous.RunningIndex + previous.Memory.Length;
            previous.Next = this;
        }
    }

    private sealed class CountOnlyFormatter : Formatter<Matrix3x2[]>
    {
        public override void Write<TWriter, TTracker>(ref TWriter writer, scoped in Matrix3x2[] value, ref TTracker tracker)
            => writer.WriteInt64(value.Length);

        public override Matrix3x2[] Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
            => new Matrix3x2[reader.ReadInt64()];
    }
}
