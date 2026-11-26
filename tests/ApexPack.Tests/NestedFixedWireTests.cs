using System.Buffers.Binary;
using Xunit;

namespace ApexPack.Tests;

[ApexPackable]
public partial struct RankedPair { public int Left; public int Right; }

[ApexPackable]
public partial struct RankedPadded { public byte Tag; public int Value; }

[ApexPackable]
public partial class RankedBlock { public RankedPair First; public RankedPair Second; }

[ApexPackable]
public partial class RankedPaddedBlock { public RankedPadded First; public RankedPadded Second; }

[ApexPackable]
public partial class RankedGetter
{
    [ApexIgnore] public Action? OnRead;
    private int _value;

    public int Value
    {
        get { OnRead?.Invoke(); return _value; }
        set => _value = value;
    }
}

public class NestedFixedWireTests
{
    [Fact]
    public void SlotChangingToNullDuringSerializationWritesNoTrailingBytes()
    {
        RankedGetter[] values = [new() { Value = 42 }, new() { Value = 27 }];
        values[0].OnRead = () => values[1] = null!;
        var bytes = ApexPackSerializer.Serialize(values);
        Assert.Equal(new byte[] { 3, 1, 42, 0, 0, 0, 0 }, bytes);
        var copy = ApexPackSerializer.Deserialize<RankedGetter[]>(bytes, out int consumed);
        Assert.Equal(bytes.Length, consumed);
        Assert.Equal(42, copy[0].Value);
        Assert.Null(copy[1]);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(253)]
    [InlineData(254)]
    [InlineData(1024)]
    public void DenseAndSparseArraysMatchBufferedOutput(int count)
    {
        var values = Enumerable.Range(0,count).Select(i => new RankedBlock { First = new() { Left = i, Right = -i } }).ToArray();
        for (int pass = 0; pass < 2; pass++)
        {
            if (pass == 1) values[count / 2] = null!;
            var target = new System.Buffers.ArrayBufferWriter<byte>();
            ApexPackSerializer.Serialize(target, values);
            var bytes = ApexPackSerializer.Serialize(values);
            Assert.Equal(target.WrittenSpan.ToArray(), bytes);
            var decoded = ApexPackSerializer.Deserialize<RankedBlock[]>(bytes);
            Assert.Equal(values[^1]?.First.Right, decoded[^1]?.First.Right);
        }
    }
    [Fact]
    public void ArrayMatchesExistingLittleEndianFormat()
    {
        RankedBlock[] values = [new() { First = new() { Left = -1, Right = 2 }, Second = new() { Left = 3, Right = 4 } }, null!];
        byte[] expected = new byte[19];
        expected[0] = 3;
        expected[1] = 1;
        for (int i = 0; i < 4; i++)
            BinaryPrimitives.WriteInt32LittleEndian(expected.AsSpan(2 + 4 * i), i == 0 ? -1 : i + 1);
        Assert.Equal(expected, ApexPackSerializer.Serialize(values));
        var decoded = ApexPackSerializer.Deserialize<RankedBlock[]>(expected);
        Assert.Equal(-1, decoded[0].First.Left);
        Assert.Equal(4, decoded[0].Second.Right);
        Assert.Null(decoded[1]);
        Assert.ThrowsAny<Exception>(() => ApexPackSerializer.Deserialize<RankedBlock[]>(expected[..^1]));
    }

    [Fact]
    public void NestedPaddingRemainsAbsentFromWire()
    {
        var value = new RankedPaddedBlock { First = new() { Tag = 2, Value = 3 }, Second = new() { Tag = 4, Value = -1 } };
        byte[] expected = [1,2,3,0,0,0,4,255,255,255,255];
        Assert.Equal(expected, ApexPackSerializer.Serialize(value));
        Assert.Equal(-1, ApexPackSerializer.Deserialize<RankedPaddedBlock>(expected).Second.Value);
    }
}
