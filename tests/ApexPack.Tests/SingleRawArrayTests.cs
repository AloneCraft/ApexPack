using System.Numerics;
using Xunit;

namespace ApexPack.Tests;

public class SingleRawArrayTests
{
    [Fact]
    public void SixteenAndOneHundredTwentyEightByteArraysMatchSpanSerialization()
    {
        var pair = new ShortArrayPair { First = -7, Second = 987654321 };
        Check(pair, 16);
        Check(new ShortArrayBlock { A = pair, H = pair }, 128);
    }

    [Fact]
    public void RawScalarMatchesSpanSerialization()
    {
        var pair = new ShortArrayPair { First = -7, Second = 987654321 };
        var expected = new byte[16];
        Assert.Equal(expected.Length, ApexPackSerializer.Serialize(expected.AsSpan(), pair));
        byte[] bytes = ApexPackSerializer.SerializeByRef(in pair);
        Assert.Equal(expected, bytes);
        Assert.Equal(expected, SerializeAsGeneric(pair));
        Assert.Equal(pair, ApexPackSerializer.Deserialize<ShortArrayPair>(bytes));
    }

    [Fact]
    public void FixedCountArraysMatchSpanSerialization()
    {
        var pair = new ShortArrayPair { First = -7, Second = 987654321 };
        var block = new ShortArrayBlock { A = pair, H = pair };
        Check(pair, 16, 32);
        Check(pair, 16, 1024);
        Check(block, 128, 32);
        Check(block, 128, 251);
        Check(block, 128, 252);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(33)]
    [InlineData(251)]
    public void ShortFixedArrayPreservesDistinctElements(int count)
    {
        var values = Enumerable.Range(0, count)
            .Select(i => new ShortArrayPair { First = i, Second = ~((long)i << 32) })
            .ToArray();
        byte[] expected = new byte[1 + 16 * count];
        Assert.Equal(expected.Length, ApexPackSerializer.Serialize(expected.AsSpan(), values));
        Assert.Equal(expected, ApexPackSerializer.Serialize(values));
        Assert.Equal(values, ApexPackSerializer.Deserialize<ShortArrayPair[]>([.. expected, 42], out int consumed));
        Assert.Equal(expected.Length, consumed);
    }

    [Theory]
    [InlineData(511)]
    [InlineData(512)]
    [InlineData(513)]
    [InlineData(1024)]
    public void LargeFixedArrayPreservesReadAndAllocationLimits(int count)
    {
        var pair = new ShortArrayPair { First = -7, Second = 987654321 };
        var block = new ShortArrayBlock { A = pair, H = pair };
        Check(block, 128, count);

        var values = Enumerable.Repeat(block, count).ToArray();
        byte[] payload = ApexPackSerializer.Serialize(values);
        var limits = new ApexSecurityOptions
        {
            MaxCollectionLength = count - 1,
            MaxTotalElements = count,
            MaxDepth = 8,
        };
        Assert.Throws<ApexSecurityException>(() => ApexPackSerializer.DeserializeSafe<ShortArrayBlock[]>(payload, in limits));
    }

    [Fact]
    public void Fixed16RootReadsMediumArraysAndHonorsSafeLimit()
    {
        var pair = new ShortArrayPair { First = -11, Second = 3123456789L };
        Check(pair, 16, 251);
        Check(pair, 16, 252);
        Check(pair, 16, 1024);

        byte[] payload = ApexPackSerializer.Serialize(new ShortArrayPair[1024]);
        var limits = new ApexSecurityOptions { MaxCollectionLength = 1023, MaxTotalElements = 4096, MaxDepth = 8 };
        Assert.Throws<ApexSecurityException>(() => ApexPackSerializer.DeserializeSafe<ShortArrayPair[]>(payload, in limits));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Fixed128RootDistinguishesNullAndEmpty(bool isNull)
    {
        ShortArrayBlock[]? values = isNull ? null : [];
        byte header = isNull ? (byte)0 : (byte)1;
        Assert.Equal(header, Assert.Single(ApexPackSerializer.Serialize(values)));
        var restored = ApexPackSerializer.Deserialize<ShortArrayBlock[]?>([header, 42], out int consumed);
        Assert.Equal(1, consumed);
        if (isNull)
            Assert.Null(restored);
        else
            Assert.Empty(restored!);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(251)]
    [InlineData(252)]
#if NET9_0 || NET10_0
    [InlineData(5461)]
    [InlineData(5462)]
#endif
#if NET11_0_OR_GREATER
    [InlineData(8191)]
    [InlineData(8192)]
#endif
    [InlineData(10000)]
    [InlineData(65534)]
    [InlineData(65535)]
    public void UnmanagedVectorArrayMatchesSpanSerialization(int count)
    {
        byte[] nullPayload = ApexPackSerializer.SerializeUnmanagedArray<Vector3>(null);
        Assert.Equal(new byte[] { 0 }, nullPayload);
        Assert.Null(ApexPackSerializer.DeserializeUnmanagedArray<Vector3>(nullPayload));
        Vector3[] values = Enumerable.Range(0, count).Select(static i => new Vector3(i, -i, i + 0.5f)).ToArray();
        byte[] actual = ApexPackSerializer.SerializeUnmanagedArray(values);
        byte[] expected = new byte[actual.Length];
        Assert.Equal(expected.Length, ApexPackSerializer.Serialize(expected.AsSpan(), values));
        Assert.Equal(expected, actual);
        Assert.Equal(values, ApexPackSerializer.DeserializeUnmanagedArray<Vector3>(actual));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FixedRootArrayDistinguishesNullAndEmpty(bool isNull)
    {
        ShortArrayPair[]? values = isNull ? null : [];
        byte expected = isNull ? (byte)0 : (byte)1;
        byte[] payload = ApexPackSerializer.Serialize(values);
        Assert.Equal(expected, Assert.Single(payload));

        Span<byte> destination = stackalloc byte[1];
        Assert.Equal(1, ApexPackSerializer.Serialize(destination, values));
        Assert.Equal(expected, destination[0]);

        var restored = ApexPackSerializer.Deserialize<ShortArrayPair[]?>([expected, 42], out int consumed);
        Assert.Equal(1, consumed);
        if (isNull)
            Assert.Null(restored);
        else
            Assert.Empty(restored!);
    }

    [Theory]
    [InlineData(252)]
    [InlineData(5462)]
    [InlineData(10000)]
    public void UnmanagedVectorArrayRejectsTruncatedMediumBody(int count)
    {
        byte[] payload = ApexPackSerializer.SerializeUnmanagedArray(new Vector3[count]);
        Assert.Equal(0xFD, payload[0]);
        Assert.Throws<ApexSecurityException>(() => ApexPackSerializer.DeserializeUnmanagedArray<Vector3>(payload.AsSpan(0, payload.Length - 1)));
    }

    private static byte[] SerializeAsGeneric<T>(T value) => ApexPackSerializer.Serialize(value);

    private static void Check<T>(T value, int size, int count = 1)
    {
        T[] values = Enumerable.Repeat(value, count).ToArray();
        byte[] bytes = ApexPackSerializer.Serialize(values);
        var expected = new byte[size * count + (count < 252 ? 1 : 3)];
        Assert.Equal(expected.Length, ApexPackSerializer.Serialize(expected.AsSpan(), values));
        Assert.Equal(expected, bytes);
        Assert.Equal(count < 252 ? count + 1 : 0xFD, bytes[0]);
        Assert.Equal(values, ApexPackSerializer.Deserialize<T[]>(bytes));
        Assert.Equal(values, ApexPackSerializer.Deserialize<T[]>([.. bytes, 42], out int consumed));
        Assert.Equal(bytes.Length, consumed);
        Assert.Throws<ApexSecurityException>(() => ApexPackSerializer.Deserialize<T[]>(bytes.AsSpan(0, bytes.Length - 1)));
    }
}

[ApexPackable]
public partial struct ShortArrayPair
{
    public long First;
    public long Second;
}

[ApexPackable]
public partial struct ShortArrayBlock
{
    public ShortArrayPair A, B, C, D, E, F, G, H;
}
