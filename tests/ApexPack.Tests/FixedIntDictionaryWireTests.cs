using System.Buffers;
using System.Buffers.Binary;
using ApexPack.Buffers;
using Xunit;

namespace ApexPack.Tests;

public class FixedIntDictionaryWireTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(253)]
    [InlineData(254)]
    [InlineData(1024)]
    public void WritesKeyThenValueInEnumerationOrder(int count)
    {
        var dictionary = new Dictionary<int, int>();
        var sorted = new SortedDictionary<int, int>();
        for (int index = count - 1; index >= 0; index--)
        {
            int key = index - count / 2;
            dictionary.Add(key, unchecked(key * 16777619));
            sorted.Add(key, dictionary[key]);
        }

        AssertWire(dictionary, dictionary);
        AssertWire(sorted, sorted);
    }

    private static void AssertWire<T>(T input, IReadOnlyCollection<KeyValuePair<int, int>> pairs)
    {
        uint countHeader = (uint)pairs.Count + 1;
        int headerSize = ApexWire.CompactSize(countHeader);
        var expected = new byte[headerSize + pairs.Count * 8];
        ApexWire.WriteCompact(ref expected[0], countHeader, le: true);
        int offset = headerSize;
        foreach (var pair in pairs)
        {
            BinaryPrimitives.WriteInt32LittleEndian(expected.AsSpan(offset), pair.Key);
            BinaryPrimitives.WriteInt32LittleEndian(expected.AsSpan(offset + 4), pair.Value);
            offset += 8;
        }
        Assert.Equal(expected, ApexPackSerializer.Serialize(input));
        var buffer = new ArrayBufferWriter<byte>();
        ApexPackSerializer.Serialize(buffer, input);
        Assert.Equal(expected, buffer.WrittenSpan.ToArray());
        var exact = new byte[expected.Length];
        Assert.Equal(expected.Length, ApexPackSerializer.Serialize(exact.AsSpan(), input));
        Assert.Equal(expected, exact);
        Assert.Equal(expected, ApexPackSerializer.Serialize(ApexPackSerializer.Deserialize<T>(expected)));
    }
}
