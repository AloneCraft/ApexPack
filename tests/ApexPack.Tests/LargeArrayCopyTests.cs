using System.Buffers.Binary;
using Xunit;

namespace ApexPack.Tests;

public class LargeArrayCopyTests
{
    [Theory]
    [InlineData(251, 1)]
    [InlineData(252, 3)]
    [InlineData(1024, 3)]
    [InlineData(16383, 3)]
    [InlineData(16384, 3)]
    [InlineData(16385, 3)]
    [InlineData(32767, 3)]
    [InlineData(32768, 3)]
    [InlineData(32769, 3)]
    [InlineData(65534, 3)]
    [InlineData(65535, 5)]
    public void IntArrayPreservesWireFormatAcrossBoundaries(int count, int headerSize)
    {
        int[] source = Enumerable.Range(0, count)
            .Select(static i => unchecked(i * 16777619))
            .ToArray();
        byte[] payload = ApexPackSerializer.Serialize(source);
        var expected = new byte[headerSize + count * sizeof(int)];
        if (headerSize == 1)
        {
            expected[0] = (byte)(count + 1);
        }
        else if (headerSize == 3)
        {
            expected[0] = 0xFD;
            BinaryPrimitives.WriteUInt16LittleEndian(expected.AsSpan(1), (ushort)(count + 1));
        }
        else
        {
            expected[0] = 0xFE;
            BinaryPrimitives.WriteUInt32LittleEndian(expected.AsSpan(1), (uint)(count + 1));
        }
        for (int i = 0; i < count; i++)
            BinaryPrimitives.WriteInt32LittleEndian(expected.AsSpan(headerSize + i * sizeof(int)), source[i]);

        Assert.Equal(expected, payload);
        var spanOutput = new byte[expected.Length];
        Assert.Equal(expected.Length, ApexPackSerializer.Serialize(spanOutput.AsSpan(), source));
        Assert.Equal(expected, spanOutput);

        Assert.Equal(source, ApexPackSerializer.Deserialize<int[]>([.. expected, 42], out int consumed));
        Assert.Equal(payload.Length, consumed);

        byte[] truncated = payload[..^1];
        Assert.Throws<ApexSecurityException>(() => ApexPackSerializer.Deserialize<int[]>(truncated));
    }

    [Fact]
    public void IntArrayRootPreservesNullEmptyAndSafeLimit()
    {
        Assert.Equal(new byte[] { 0 }, ApexPackSerializer.Serialize<int[]?>(null));
        Assert.Equal(new byte[] { 1 }, ApexPackSerializer.Serialize(Array.Empty<int>()));
        Assert.Null(ApexPackSerializer.Deserialize<int[]?>(new byte[] { 0 }));
        Assert.Empty(ApexPackSerializer.Deserialize<int[]>(new byte[] { 1 }));

        byte[] payload = ApexPackSerializer.Serialize(new int[1024]);
        var limits = new ApexSecurityOptions { MaxCollectionLength = 1023, MaxTotalElements = 4096, MaxDepth = 8 };
        Assert.Throws<ApexSecurityException>(() => ApexPackSerializer.DeserializeSafe<int[]>(payload, in limits));
    }
}
