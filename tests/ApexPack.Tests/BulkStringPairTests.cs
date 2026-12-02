using Xunit;

namespace ApexPack.Tests;

public class BulkStringPairTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(1500)]
    public void UnknownCount_PreservesPairWireAndEnumeratesOnce(int count)
    {
        var rows = Enumerable.Range(0, count).Select(i =>
            (i % 3 == 0 ? null : "項目" + i, i % 2 == 0 ? "é" : null)).ToArray();
        int enumerations = 0;
        IEnumerable<(string?, string?)> Enumerate()
        {
            Assert.Equal(1, ++enumerations);
            foreach (var row in rows) yield return row;
        }

        byte[] expected = ApexPackSerializer.Serialize<IEnumerable<(string?, string?)>>(rows);
        Assert.Equal(expected, ApexPackSerializer.Serialize(Enumerate()));
        Assert.Equal(1, enumerations);
    }

    [Fact]
    public void PreservesShortAndLongPairsAndTheNumberOfBytesConsumed()
    {
        (string?, string?)[] source =
        [
            ("Item 500", "Item 500"),
            (null, "é"),
            ("", null),
            ("日本語", new string('x', 126)),
            ("Latin-1", "日本語"),
            ("tail", "after fallback"),
        ];
        byte[] bytes = ApexPackSerializer.Serialize<IEnumerable<(string?, string?)>>(source);
        byte[] withTrailingValue = [.. bytes, 42];

        var restored = ApexPackSerializer.Deserialize<IEnumerable<(string?, string?)>>(withTrailingValue, out int consumed);
        Assert.Equal(source, restored);
        Assert.Equal(bytes.Length, consumed);
        for (int length = 0; length < bytes.Length; length++)
        {
            byte[] truncated = bytes[..length];
            Assert.ThrowsAny<Exception>(() => ApexPackSerializer.Deserialize<IEnumerable<(string?, string?)>>(truncated));
        }
    }
}
