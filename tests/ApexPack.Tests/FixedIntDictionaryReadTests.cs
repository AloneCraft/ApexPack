using ApexPack.Buffers;
using Xunit;

namespace ApexPack.Tests;

public class FixedIntDictionaryReadTests
{
    [Theory]
    [InlineData(32, false)]
    [InlineData(32, true)]
    [InlineData(1024, false)]
    [InlineData(1024, true)]
    public void SortedDictionaryRoundTripsInComparerOrder(int count, bool descending)
    {
        var comparer = descending ? Comparer<int>.Create(static (a, b) => b.CompareTo(a)) : Comparer<int>.Default;
        var dictionary = new SortedDictionary<int, int>(comparer);
        for (int i = 0; i < count; i++)
            dictionary.Add(3 * i - 1500, -i);

        byte[] bytes = ApexPackSerializer.Serialize(dictionary);
        Assert.Equal(ApexPackSerializer.Serialize(dictionary.ToArray()), bytes);
        var restored = ApexPackSerializer.Deserialize<SortedDictionary<int, int>>(bytes, out int consumed);
        Assert.Equal(bytes.Length, consumed);
        Assert.Equal(dictionary.OrderBy(static pair => pair.Key).ToArray(), restored.ToArray());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(32)]
    public void SortedDictionaryPreservesOrderAndRejectsInvalidPairs(int count)
    {
        Assert.Null(ApexPackSerializer.Deserialize<SortedDictionary<int, int>>(new byte[] { 0 }, out int emptyConsumed));
        Assert.Equal(1, emptyConsumed);
        Assert.Empty(ApexPackSerializer.Deserialize<SortedDictionary<int, int>>(new byte[] { 1, 42 }, out emptyConsumed));
        Assert.Equal(1, emptyConsumed);

        var entries = new Dictionary<int, int> { [3] = -4, [-1] = 2 };
        for (int i = 2; i < count; i++)
            entries.Add(i + 4, i - 16);
        byte[] bytes = ApexPackSerializer.Serialize(entries);
        var restored = ApexPackSerializer.Deserialize<SortedDictionary<int, int>>([.. bytes, 42], out int consumed);
        Assert.Equal(bytes.Length, consumed);
        Assert.Equal(entries.OrderBy(static pair => pair.Key).ToArray(), restored.ToArray());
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
    public void RejectsDuplicatePairsAtTheSameReaderPosition()
    {
        var bytes = ApexPackSerializer.Serialize(new Dictionary<int, int> { [1] = 2, [3] = 4, [5] = 6 });
        const int headerSize = 1;
        const int pairSize = 2 * sizeof(int);
        bytes.AsSpan(headerSize, sizeof(int)).CopyTo(bytes.AsSpan(headerSize + pairSize, sizeof(int)));
        var reader = new ApexSpanReader(bytes);
        var tracker = new NullReferenceTracker();
        var guard = new TrustedSecurityGuard();

        Exception? failure = null;
        try { DictionaryFormatter<int, int, ScalarFormatter<int>, ScalarFormatter<int>>.Read(ref reader, ref tracker, ref guard); }
        catch (ArgumentException error) { failure = error; }

        Assert.IsType<ArgumentException>(failure);
        Assert.Equal(headerSize + 2 * pairSize, reader.Consumed);
        Assert.Equal(pairSize, reader.Remaining);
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
