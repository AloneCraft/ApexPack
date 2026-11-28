using Xunit;

namespace ApexPack.Tests;

public class BulkStringPairTests
{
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
