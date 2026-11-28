using Xunit;
namespace ApexPack.Tests;
public class RankedLatinTests
{
    [Fact]
    public void KeepsShortLatinAndUtf16WireBytes()
    {
        for (int length = 8; length < 16; length++)
        {
            char[] chars = Enumerable.Range(0, length).Select(i => (char)((i * 29 + 73) & 255)).ToArray();
            string value = new(chars);
            var narrow = new byte[1 + length];
            narrow[0] = (byte)(2 * length + 1);
            for (int i = 0; i < length; i++)
                narrow[i + 1] = (byte)chars[i];
            Assert.Equal(narrow, ApexPackSerializer.Serialize(value));

            for (int position = 0; position < length; position++)
            {
                char original = chars[position];
                chars[position] = '\uFF00';
                var wide = new byte[1 + length * 2];
                wide[0] = (byte)(2 * length + 2);
                for (int i = 0; i < length; i++)
                    System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(wide.AsSpan(1 + 2 * i), chars[i]);
                Assert.Equal(wide, ApexPackSerializer.Serialize(new string(chars)));
                chars[position] = original;
            }
        }
    }

    [Fact]
    public void EveryShortLengthReadsLatin1AndWideText()
    {
        var lengths = Enumerable.Range(0, 19).Concat(new[] { 124, 125, 126, 127, 255, 256, 257, 1024 });
#if NET11_0_OR_GREATER
        lengths = lengths.Concat(Enumerable.Range(128, 32));
#else
        lengths = lengths.Concat(new[] { 128, 129 });
#endif
        foreach (int count in lengths)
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
