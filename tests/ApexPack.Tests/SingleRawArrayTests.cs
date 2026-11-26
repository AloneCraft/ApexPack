using Xunit;

namespace ApexPack.Tests;

public class SingleRawArrayTests
{
    [Fact]
    public void SixteenAndOneHundredTwentyEightByteArraysMatchSpanSerialization()
    {
        var pair = new ShortArrayPair { First = -7, Second = 987654321 };
        Check(pair, 16);
        Check(new ShortArrayBlock { A = pair, H = pair }, 128);
    }

    private static void Check<T>(T value, int size)
    {
        T[] values = [value];
        byte[] bytes = ApexPackSerializer.Serialize(values);
        var expected = new byte[size + 1];
        Assert.Equal(expected.Length, ApexPackSerializer.Serialize(expected.AsSpan(), values));
        Assert.Equal(expected, bytes);
        Assert.Equal(2, bytes[0]);
        Assert.Equal(values, ApexPackSerializer.Deserialize<T[]>(bytes));
    }
}

[ApexPackable]
public partial struct ShortArrayPair
{
    public long First;
    public long Second;
}

[ApexPackable]
public partial struct ShortArrayBlock
{
    public ShortArrayPair A, B, C, D, E, F, G, H;
}
