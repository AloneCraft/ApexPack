using Xunit;

namespace ApexPack.Tests;

public class FixedIntDictionaryReadTests
{
    [Fact]
    public void RejectsDuplicateKeys()
    {
        var bytes = ApexPackSerializer.Serialize(new Dictionary<int, int> { [1] = 2, [3] = 4 });
        bytes.AsSpan(1, sizeof(int)).CopyTo(bytes.AsSpan(1 + 2 * sizeof(int), sizeof(int)));
        Assert.Throws<ArgumentException>(() => ApexPackSerializer.Deserialize<Dictionary<int, int>>(bytes));
    }

    [Fact]
    public void RejectsTruncatedPairsAndCollectionLimit()
    {
        var bytes = ApexPackSerializer.Serialize(new Dictionary<int, int> { [1] = 2, [3] = 4 });
        Assert.ThrowsAny<Exception>(() => ApexPackSerializer.Deserialize<Dictionary<int, int>>(bytes.AsSpan(0, bytes.Length - 1)));
        var limits = new ApexSecurityOptions { MaxCollectionLength = 1, MaxTotalElements = 4, MaxDepth = 4 };
        Assert.Throws<ApexSecurityException>(() => ApexPackSerializer.DeserializeSafe<Dictionary<int, int>>(bytes, in limits));
    }
}
