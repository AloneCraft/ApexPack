using Xunit;

namespace ApexPack.Tests;

[ApexPackable]
public partial class RankedTextItem { public int Id; public string Text = ""; }

public class RankedCollectionElementTests
{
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
