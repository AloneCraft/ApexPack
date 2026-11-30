using Xunit;

namespace ApexPack.Tests;

public class FixedIntDictionaryReadTests
{
    [Fact]
    public void SortedDictionaryPreservesOrderAndRejectsInvalidPairs()
    {
        Assert.Null(ApexPackSerializer.Deserialize<SortedDictionary<int, int>>(new byte[] { 0 }, out int emptyConsumed));
        Assert.Equal(1, emptyConsumed);
        Assert.Empty(ApexPackSerializer.Deserialize<SortedDictionary<int, int>>(new byte[] { 1, 42 }, out emptyConsumed));
        Assert.Equal(1, emptyConsumed);

        var entries = new Dictionary<int, int> { [3] = -4, [-1] = 2 };
        byte[] bytes = ApexPackSerializer.Serialize(entries);
        var restored = ApexPackSerializer.Deserialize<SortedDictionary<int, int>>([.. bytes, 42], out int consumed);
        Assert.Equal(bytes.Length, consumed);
        Assert.Equal(new[] { -1, 3 }, restored.Keys);
        Assert.Equal(new[] { 2, -4 }, restored.Values);
        Assert.Throws<ApexSecurityException>(() => ApexPackSerializer.Deserialize<SortedDictionary<int, int>>(bytes.AsSpan(0, bytes.Length - 1)));
        var limits = new ApexSecurityOptions { MaxCollectionLength = 1, MaxTotalElements = 4, MaxDepth = 4 };
        Assert.Throws<ApexSecurityException>(() => ApexPackSerializer.DeserializeSafe<SortedDictionary<int, int>>(bytes, in limits));
        bytes.AsSpan(1, sizeof(int)).CopyTo(bytes.AsSpan(1 + 2 * sizeof(int), sizeof(int)));
        Assert.Throws<ArgumentException>(() => ApexPackSerializer.Deserialize<SortedDictionary<int, int>>(bytes));
    }

    [Fact]
    public void SortedListPreservesOrderAndRejectsInvalidPairs()
    {
        var entries = new Dictionary<int, int> { [3] = -4, [1] = 2 };
        byte[] bytes = ApexPackSerializer.Serialize(entries);
        var restored = ApexPackSerializer.Deserialize<SortedList<int, int>>(bytes);
        Assert.Equal(new[] { 1, 3 }, restored.Keys);
        Assert.Equal(new[] { 2, -4 }, restored.Values);
        Assert.Throws<ApexSecurityException>(() => ApexPackSerializer.Deserialize<SortedList<int, int>>(bytes.AsSpan(0, bytes.Length - 1)));
        var limits = new ApexSecurityOptions { MaxCollectionLength = 1, MaxTotalElements = 4, MaxDepth = 4 };
        Assert.Throws<ApexSecurityException>(() => ApexPackSerializer.DeserializeSafe<SortedList<int, int>>(bytes, in limits));
        bytes.AsSpan(1, sizeof(int)).CopyTo(bytes.AsSpan(1 + 2 * sizeof(int), sizeof(int)));
        Assert.Throws<ArgumentException>(() => ApexPackSerializer.Deserialize<SortedList<int, int>>(bytes));
    }

    [Fact]
    public void SortedListReadsGeneratedReferenceValuesAndNulls()
    {
        var input = new SortedList<int, GenericArrayElement<int>?>
        {
            [-2] = new() { Value = 7 },
            [3] = null,
            [5] = new() { Value = -9 },
        };
        byte[] bytes = ApexPackSerializer.Serialize(input);
        var result = ApexPackSerializer.Deserialize<SortedList<int, GenericArrayElement<int>?>>([.. bytes, 42], out int consumed);
        Assert.Equal(bytes.Length, consumed);
        Assert.Equal(input.Keys, result.Keys);
        Assert.Equal(7, result[-2]!.Value);
        Assert.Null(result[3]);
        Assert.Equal(-9, result[5]!.Value);
    }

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
