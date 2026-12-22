using System.Reflection;
using Xunit;

namespace ApexPack.Tests;

public class IntDictionaryBuilderTests
{
    [Fact]
    public void DirectConstructionIsEnabledOnSupportedRuntimes()
    {
        // 内部構造の変化で高速経路が外れても結果は正しいままなので、外れたことをここで知らせる。
        var builder = typeof(Serializer).Assembly.GetType("ApexPack.IntDictionaryBuilder", throwOnError: true)!;
        Assert.Equal(true, builder.GetField("IsSupported", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(250)]
    [InlineData(1024)]
    [InlineData(100_000)]
    public void RestoredDictionaryBehavesLikeOneBuiltThroughThePublicApi(int count)
    {
        CheckAll(Enumerable.Range(0, count));
        CheckAll(Enumerable.Range(0, count).Select(i => -i));
        CheckAll(Enumerable.Range(0, count).Select(i => unchecked(i * 1_640_531_527)));
        CheckAll(Enumerable.Range(0, count).Select(i => i % 2 == 0 ? int.MinValue + i : int.MaxValue - i));
    }

    [Fact]
    public void KeysThatShareOneBucketAreAllFound()
    {
        // 容量 64 の辞書は、64 以上の最小の素数表の値(71)個のバケットを持つ。
        int[] keys = [.. Enumerable.Range(0, 64).Select(i => i * 71)];
        CheckAll(keys);
        CheckAll(keys.Reverse());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(15)]
    [InlineData(31)]
    public void DuplicateKeysThrowTheSameExceptionAsAdd(int duplicateIndex)
    {
        var pairs = Enumerable.Range(0, 32).Select(i => new KeyValuePair<int, int>(i, -i)).ToArray();
        pairs[duplicateIndex] = new KeyValuePair<int, int>(0, 99);
        byte[] bytes = Serializer.Serialize(pairs);
        var expected = Assert.Throws<ArgumentException>(() => new Dictionary<int, int> { { 0, 0 } }.Add(0, 99));
        var actual = Assert.Throws<ArgumentException>(() => Serializer.Deserialize<Dictionary<int, int>>(bytes));
        Assert.Equal(expected.Message, actual.Message);
    }

    [Fact]
    public void TruncationAndLimitsAreStillRejected()
    {
        byte[] bytes = Serializer.Serialize(Enumerable.Range(0, 32).ToDictionary(i => i, i => i));
        for (int length = 0; length < bytes.Length; length++)
        {
            byte[] shortened = bytes[..length];
            Assert.ThrowsAny<Exception>(() => Serializer.Deserialize<Dictionary<int, int>>(shortened));
        }
        var limits = new SecurityOptions { MaxCollectionLength = 31, MaxTotalElements = 1000, MaxDepth = 4 };
        Assert.Throws<PackSecurityException>(() => Serializer.DeserializeSafe<Dictionary<int, int>>(bytes, in limits));
    }

    private static void CheckAll(IEnumerable<int> keys)
    {
        var expected = new Dictionary<int, int>();
        foreach (int key in keys) expected.Add(key, ~key);
        byte[] bytes = Serializer.Serialize(expected);
        var actual = Serializer.Deserialize<Dictionary<int, int>>([.. bytes, 42], out int consumed);
        Assert.Equal(bytes.Length, consumed);

        Assert.Equal(expected.Count, actual.Count);
        Assert.Equal(expected.ToArray(), actual.ToArray());
        foreach (var (key, value) in expected) Assert.True(actual.TryGetValue(key, out int found) && found == value);
        Assert.False(actual.ContainsKey(123_456_789));

        // 読み込んだ後も、削除・空きの再利用・拡張が通常の辞書と同じように働くこと。
        foreach (int key in expected.Keys.Where((_, i) => i % 3 == 0).ToArray())
        {
            Assert.Equal(expected.Remove(key), actual.Remove(key));
        }
        for (int i = 0; i < expected.Count / 2 + 40; i++)
        {
            expected[700_000_000 + i] = i;
            actual[700_000_000 + i] = i;
        }
        Assert.Equal(expected.ToArray(), actual.ToArray());
        Assert.Throws<ArgumentException>(() => actual.Add(700_000_000, 0));
        actual.TrimExcess();
        Assert.Equal(expected.Count, actual.Count);
        Assert.All(expected, pair => Assert.Equal(pair.Value, actual[pair.Key]));
        actual.Clear();
        Assert.Empty(actual);
    }
}
