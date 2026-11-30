using Xunit;

namespace ApexPack.Tests;

public class LargeArrayCopyTests
{
    [Theory]
    [InlineData(16383)]
    [InlineData(16384)]
    [InlineData(16385)]
    [InlineData(32767)]
    [InlineData(32768)]
    [InlineData(32769)]
#if NET10_0_OR_GREATER
    [InlineData(251)]
    [InlineData(252)]
    [InlineData(65534)]
    [InlineData(65535)]
#endif
    public void IntArrayPreservesWireFormatAcrossBoundaries(int count)
    {
        int[] source = Enumerable.Range(0, count)
            .Select(static i => unchecked(i * 16777619))
            .ToArray();
        byte[] payload = ApexPackSerializer.Serialize(source);
        var expected = new byte[payload.Length];
        Assert.Equal(payload.Length, ApexPackSerializer.Serialize(expected.AsSpan(), source));
        Assert.Equal(expected, payload);

        Assert.Equal(source, ApexPackSerializer.Deserialize<int[]>(payload, out int consumed));
        Assert.Equal(payload.Length, consumed);

        byte[] truncated = payload[..^1];
        Assert.Throws<ApexSecurityException>(() => ApexPackSerializer.Deserialize<int[]>(truncated));
    }
}
