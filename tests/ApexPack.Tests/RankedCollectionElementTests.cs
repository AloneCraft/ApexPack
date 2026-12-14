using Xunit;

namespace ApexPack.Tests;

[ApexPackable]
public partial class RankedTextItem { public int Id; public string Text = ""; }

public class RankedCollectionElementTests
{
    [Theory]
    [InlineData(32)]
    [InlineData(1024)]
    public void IntegerLinkedListPreservesOrderAndInputBounds(int count)
    {
        int[] values = Enumerable.Range(0, count).Select(i => i % 7 - 5).ToArray();
        var list = new LinkedList<int>(values);
        byte[] bytes = ApexPackSerializer.Serialize(list);
        Assert.Equal(ApexPackSerializer.Serialize(values), bytes);

        var exactDestination = new byte[bytes.Length];
        Assert.Equal(bytes.Length, ApexPackSerializer.Serialize(exactDestination.AsSpan(), list));
        Assert.Equal(bytes, exactDestination);

        var shortDestination = new byte[bytes.Length - 1];
        Assert.Throws<InvalidOperationException>(() => ApexPackSerializer.Serialize(shortDestination.AsSpan(), list));
        Assert.Equal(bytes.AsSpan(0, bytes.Length - sizeof(int)).ToArray(),
            shortDestination.AsSpan(0, bytes.Length - sizeof(int)).ToArray());

        var restored = ApexPackSerializer.Deserialize<LinkedList<int>>([.. bytes, 42], out int consumed);
        Assert.Equal(bytes.Length, consumed);
        Assert.Equal(values, restored.ToArray());
        Assert.Throws<ApexSecurityException>(() => ApexPackSerializer.Deserialize<LinkedList<int>>(bytes[..^1]));
        var limits = new ApexSecurityOptions { MaxCollectionLength = count - 1, MaxTotalElements = count, MaxDepth = 4 };
        Assert.Throws<ApexSecurityException>(() => ApexPackSerializer.DeserializeSafe<LinkedList<int>>(bytes, in limits));
    }

    [Theory]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(33)]
    public void MultipleNodeBlocksPreserveNullsAndOrder(int count)
    {
        var data = new LinkedList<RankedTextItem>(Enumerable.Range(0, count)
            .Select(i => i % 3 == 0 ? null! : new RankedTextItem { Id = i, Text = i.ToString() }));
        var bytes = ApexPackSerializer.Serialize(data);
        var rebuilt = ApexPackSerializer.Deserialize<LinkedList<RankedTextItem>>(bytes, out int consumed);
        Assert.Equal(bytes.Length, consumed);
        Assert.Equal(data.Select(x => x?.Id), rebuilt.Select(x => x?.Id));
        Assert.ThrowsAny<Exception>(() => ApexPackSerializer.Deserialize<LinkedList<RankedTextItem>>(bytes[..^1]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SortedDictionaryRestoresThirtyTwoPairsAndRejectsDuplicateKeys(bool outOfOrder)
    {
        var pairs = Enumerable.Range(0, 32)
            .Select(i => new KeyValuePair<int, RankedTextItem>(i, i % 3 == 0 ? null! : new RankedTextItem { Id = i, Text = i.ToString() }))
            .ToArray();
        var expected = pairs.Select(pair => (pair.Key, pair.Value?.Id, pair.Value?.Text)).ToArray();
        if (outOfOrder)
            (pairs[15], pairs[16]) = (pairs[16], pairs[15]);

        byte[] bytes = ApexPackSerializer.Serialize(pairs);
        var restored = ApexPackSerializer.Deserialize<SortedDictionary<int, RankedTextItem>>([.. bytes, 42], out int consumed);
        Assert.Equal(bytes.Length, consumed);
        Assert.Equal(expected, restored.Select(pair => (pair.Key, pair.Value?.Id, pair.Value?.Text)));
        Assert.True(restored.Remove(16));
        restored.Add(32, new RankedTextItem { Id = 32 });
        Assert.Equal(32, restored.Last().Key);

        pairs[23] = new KeyValuePair<int, RankedTextItem>(pairs[22].Key, pairs[23].Value);
        byte[] duplicate = ApexPackSerializer.Serialize(pairs);
        Assert.Throws<ArgumentException>(() => ApexPackSerializer.Deserialize<SortedDictionary<int, RankedTextItem>>(duplicate));
    }

    [Fact]
    public void RootCollectionsPreserveNullsTextAndOrder()
    {
        RankedTextItem[] array = [new() { Id = 42, Text = "ab" }, null!];
        var list = new LinkedList<RankedTextItem>(array);
        byte[] expected = [3,1,42,0,0,0,5,97,98,0];
        Assert.Equal(expected, ApexPackSerializer.Serialize(array));
        Assert.Equal(expected, ApexPackSerializer.Serialize(list));
        Assert.Equal(expected, ApexPackSerializer.Serialize(ApexPackSerializer.Deserialize<RankedTextItem[]>(expected)));
        var decoded = ApexPackSerializer.Deserialize<LinkedList<RankedTextItem>>(expected);
        Assert.Equal("ab", decoded.First!.Value.Text);
        Assert.Null(decoded.Last!.Value);
        Assert.ThrowsAny<Exception>(() => ApexPackSerializer.Deserialize<LinkedList<RankedTextItem>>(expected[..^1]));
    }
}
