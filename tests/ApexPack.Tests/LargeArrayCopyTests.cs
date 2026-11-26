using Xunit;

namespace ApexPack.Tests;

public class LargeArrayCopyTests
{
    [Theory]
    [InlineData(16383)]
    [InlineData(16384)]
    [InlineData(16385)]
    public void IntArrayRoundTripsAcrossBulkCopyThreshold(int count)
    {
        int[] source = Enumerable.Range(0, count)
            .Select(static i => unchecked(i * 16777619))
            .ToArray();
        byte[] payload = ApexPackSerializer.Serialize(source);

        Assert.Equal(source, ApexPackSerializer.Deserialize<int[]>(payload, out int consumed));
        Assert.Equal(payload.Length, consumed);

        byte[] truncated = payload[..^1];
        Assert.Throws<ApexSecurityException>(() => ApexPackSerializer.Deserialize<int[]>(truncated));
    }
}
