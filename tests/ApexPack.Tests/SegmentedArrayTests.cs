using System.Buffers;
using Xunit;

namespace ApexPack.Tests;

public class SegmentedArrayTests
{
    private sealed class Segment : ReadOnlySequenceSegment<byte>
    {
        private Segment(ReadOnlyMemory<byte> data) => Memory = data;

        public static ReadOnlySequence<byte> Split(byte[] bytes, int at)
        {
            var first = new Segment(bytes.AsMemory(0, at));
            var last = new Segment(bytes.AsMemory(at));
            last.RunningIndex = at;
            first.Next = last;
            return new(first, 0, last, last.Memory.Length);
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(1024)]
    [InlineData(65536)]
    public void SplitHeaderOrElement_MatchesContiguous(int length)
    {
        Check(length < 0 ? null : Enumerable.Range(0, length).Select(i => (byte)i).ToArray());
        Check(length < 0 ? null : Enumerable.Range(0, length).Select(i => i * 127).ToArray());

        static void Check<T>(T[]? value)
        {
            byte[] bytes = ApexPackSerializer.Serialize(value);
            foreach (int at in Enumerable.Range(0, Math.Min(12, bytes.Length + 1)).Append(bytes.Length))
            {
                var split = Segment.Split(bytes, at);
                Assert.Equal(value, ApexPackSerializer.Deserialize<T[]?>(split));
            }
        }
    }

    [Fact]
    public void MalformedHeaderOrBody_MatchesContiguousFailure()
    {
        byte[][] inputs = [[], [0xFD], [0xFE, 2], [0xFF], [0xFE, 255, 255, 255, 255], [3, 1, 2]];
        foreach (var bytes in inputs)
        {
            var expected = Record.Exception(() => ApexPackSerializer.Deserialize<int[]>(bytes));
            Assert.NotNull(expected);
            var split = Segment.Split(bytes, bytes.Length / 2);
            var actual = Record.Exception(() => ApexPackSerializer.Deserialize<int[]>(split));
            Assert.Equal(expected.GetType(), actual?.GetType());
        }
    }
}
