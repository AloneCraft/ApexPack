using Xunit;
namespace ApexPack.Tests;
public class RankedLatinTests
{
    [Fact]
    public void EveryShortLengthReadsLatin1AndWideText()
    {
        foreach (int count in Enumerable.Range(0, 19).Concat(new[] { 124, 125, 126, 127, 128, 129, 255, 256, 257, 1024 }))
        {
            var latin = new string(Enumerable.Range(0, count).Select(i => (char)((17 * i + 157) & 255)).ToArray());
            var wide = latin + "\u0100";
            foreach (var text in new[] { latin, wide })
            {
                var bytes = ApexPackSerializer.Serialize(text);
                Assert.Equal(text, ApexPackSerializer.Deserialize<string>(bytes));
                Assert.ThrowsAny<Exception>(() => ApexPackSerializer.Deserialize<string>(bytes[..^1]));
            }
        }
    }
}
