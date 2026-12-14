using System.Buffers.Binary;
using ApexPack.Buffers;
using Xunit;

namespace ApexPack.Tests;

public class SortedListAscendingIntTests
{
    private const int Count = 1024;
    private const int HeaderBytes = 3;
    private const int PairBytes = 2 * sizeof(int);

    [Theory]
    [InlineData(1023)]
    [InlineData(1024)]
    [InlineData(1025)]
    public void SignedPairsRoundTripAndKeepTrailingBytes(int count)
    {
        var input = new SortedList<int, int>(count);
        for (int i = 0; i < count; i++)
            input.Add(i switch
            {
                0 => int.MinValue,
                _ when i == count - 1 => int.MaxValue,
                _ => i - 512,
            }, int.MinValue + i);
        byte[] bytes = ApexPackSerializer.Serialize(input);
        Assert.Equal(ApexPackSerializer.Serialize(new Dictionary<int, int>(input)), bytes);
        Assert.Equal(HeaderBytes + count * PairBytes, bytes.Length);
        Assert.Equal(int.MinValue, BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(HeaderBytes)));
        Assert.Equal(int.MinValue, BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(HeaderBytes + sizeof(int))));

        var result = ApexPackSerializer.Deserialize<SortedList<int, int>>([.. bytes, 42], out int consumed);
        Assert.Equal(bytes.Length, consumed);
        Assert.Equal(input.ToArray(), result.ToArray());
        Assert.Same(Comparer<int>.Default, result.Comparer);
        Assert.True(result.Remove(0));
        result.Add(0, input[0]);
        Assert.Equal(bytes, ApexPackSerializer.Serialize(result));
    }

    [Fact]
    public void NullAndEmptyConsumeOneByte()
    {
        Assert.Null(ApexPackSerializer.Deserialize<SortedList<int, int>>([0, 42], out int consumed));
        Assert.Equal(1, consumed);
        Assert.Empty(ApexPackSerializer.Deserialize<SortedList<int, int>>([1, 42], out consumed));
        Assert.Equal(1, consumed);
    }

    [Fact]
    public void DescendingPairsUseDefaultOrder()
    {
        var source = new Dictionary<int, int>(Count);
        for (int i = Count - 1; i >= 0; i--)
            source.Add(i, -i);
        byte[] bytes = ApexPackSerializer.Serialize(source);
        var result = ApexPackSerializer.Deserialize<SortedList<int, int>>(bytes, out int consumed);
        Assert.Equal(bytes.Length, consumed);
        Assert.Equal(source.OrderBy(pair => pair.Key).ToArray(), result.ToArray());
    }

    [Fact]
    public void WriteKeepsComparerOrderWithSpareCapacity()
    {
        var input = new SortedList<int, int>(Count * 2, Comparer<int>.Create((left, right) => right.CompareTo(left)));
        for (int i = 0; i < Count; i++)
            input.Add(i, int.MinValue + i);

        byte[] expected = ApexPackSerializer.Serialize(new Dictionary<int, int>(input));
        Assert.Equal(HeaderBytes + Count * PairBytes, expected.Length);
        Assert.Equal(Count - 1, BinaryPrimitives.ReadInt32LittleEndian(expected.AsSpan(HeaderBytes)));
        Assert.Equal(expected, ApexPackSerializer.Serialize(input));

        var destination = new byte[expected.Length];
        Assert.Equal(expected.Length, ApexPackSerializer.Serialize(destination.AsSpan(), input));
        Assert.Equal(expected, destination);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(17)]
    [InlineData(1023)]
    public void DuplicateConsumesThroughTheRejectedPair(int index)
    {
        byte[] bytes = CreateAscendingWire();
        bytes.AsSpan(HeaderBytes, sizeof(int)).CopyTo(bytes.AsSpan(HeaderBytes + index * PairBytes, sizeof(int)));
        var reader = new ApexSpanReader(bytes);
        Assert.IsType<ArgumentException>(ReadFailure(ref reader));
        Assert.Equal(HeaderBytes + (index + 1) * PairBytes, reader.Consumed);

        int publicConsumed = -42;
        Assert.Throws<ArgumentException>(() => ApexPackSerializer.Deserialize<SortedList<int, int>>(bytes, out publicConsumed));
        Assert.Equal(-42, publicConsumed);
    }

    [Fact]
    public void TruncationAndSafeLimitsRejectTheBody()
    {
        byte[] bytes = CreateAscendingWire();
        var reader = new ApexSpanReader(bytes.AsSpan(0, bytes.Length - 1));
        Assert.IsType<ApexSecurityException>(ReadFailure(ref reader));
        Assert.Equal(HeaderBytes, reader.Consumed);

        var collectionLimit = new ApexSecurityOptions { MaxCollectionLength = Count - 1 };
        var totalLimit = new ApexSecurityOptions { MaxCollectionLength = Count, MaxTotalElements = Count - 1 };
        Assert.Throws<ApexSecurityException>(() => ApexPackSerializer.DeserializeSafe<SortedList<int, int>>(bytes, in collectionLimit));
        Assert.Throws<ApexSecurityException>(() => ApexPackSerializer.DeserializeSafe<SortedList<int, int>>(bytes, in totalLimit));
        Assert.Equal(Count, ApexPackSerializer.DeserializeSafe<SortedList<int, int>>(bytes, ApexSecurityOptions.Default).Count);
    }

    private static byte[] CreateAscendingWire()
    {
        var input = new SortedList<int, int>(Count);
        for (int i = 0; i < Count; i++)
            input.Add(i, -i);
        return ApexPackSerializer.Serialize(input);
    }

    private static Exception? ReadFailure(ref ApexSpanReader reader)
    {
        var tracker = new NullReferenceTracker();
        var guard = new TrustedSecurityGuard();
        try
        {
            SortedListFormatter<int, int, ScalarFormatter<int>, ScalarFormatter<int>>.Read(ref reader, ref tracker, ref guard);
        }
        catch (Exception error)
        {
            return error;
        }
        return null;
    }
}
