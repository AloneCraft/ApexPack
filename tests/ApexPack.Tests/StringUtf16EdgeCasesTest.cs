using System;
using Xunit;
using ApexPack;

namespace ApexPack.Tests;

public class StringUtf16EdgeCasesTest
{
    [Fact]
    public void Utf16Strings_JapaneseAndEmojiAndLongStrings_PreserveExactCharacters()
    {
        string japaneseText = "日本語シリアライザテスト：漢字 ひらがな カタカナ 濁点（がぎぐげご）半濁点（ぱぴぷぺぽ）！";
        string emojiText = "🚀✨🎉🔥🍣🌸👘🗾👨‍💻🧙‍♂️🦄";
        string longText = new string('A', 50_000);

        var model = new StringEdgeCasesModel
        {
            NullString = null,
            EmptyString = "",
            JapaneseString = japaneseText,
            EmojiString = emojiText,
            LongString = longText
        };

        byte[] bytes = Serializer.Serialize(model);
        var restored = Serializer.Deserialize<StringEdgeCasesModel>(bytes);

        Assert.Null(restored.NullString);
        Assert.Equal("", restored.EmptyString);
        Assert.Equal(japaneseText, restored.JapaneseString);
        Assert.Equal(emojiText, restored.EmojiString);
        Assert.Equal(longText, restored.LongString);
    }

    [Fact]
    public void Latin1Strings_BoundaryLengthsIncludingVector128Path_RoundTripExact()
    {
        for (int len = 0; len <= 130; len++)
        {
            RunCheck(len);
        }
        RunCheck(256);
        RunCheck(1024);

        static void RunCheck(int len)
        {
            var chars = new char[len];
            for (int i = 0; i < len; i++)
            {
                chars[i] = (char)(0x20 + (i % 95));
            }
            string expected = new(chars);
            byte[] payload = Serializer.Serialize(expected);
            string? actual = Serializer.Deserialize<string>(payload);
            Assert.Equal(expected, actual);
        }
    }
}
