using System;
using System.Runtime.InteropServices;
using ApexPack.Buffers;
using Xunit;

namespace ApexPack.Tests;

public class BufferGrowthTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4)]
    public void GrowthPreservesWrittenBytes(int growths)
    {
        byte[] initial = new byte[8];
        var writer = new ApexBufferWriter(initial);
        try
        {
            int size = initial.Length;
            for (int i = 0; i <= growths; i++)
            {
                MemoryMarshal.CreateSpan(ref writer.GetSpanRef(size), size).Fill((byte)(i + 1));
                size *= 4;
            }
            byte[] bytes = writer.ToArray();
            int position = 0;
            size = initial.Length;
            for (int i = 0; i <= growths; i++)
            {
                Assert.True(bytes.AsSpan(position, size).IndexOfAnyExcept((byte)(i + 1)) < 0);
                position += size;
                size *= 4;
            }
            Assert.Equal(position, writer.BytesWritten);
            Assert.True(writer.WrittenSpan.SequenceEqual(bytes));
            Assert.True(writer.WrittenMemory.Span.SequenceEqual(bytes));
        }
        finally
        {
            writer.Dispose();
        }
    }

    [Fact]
    public void GrowBeforeFirstWrite()
    {
        var writer = new ApexBufferWriter(64);
        try
        {
            writer.Reserve(1024);
            Assert.Empty(writer.ToArray());
            writer.GetSpanRef(1) = 42;
            Assert.Equal(new byte[] { 42 }, writer.ToArray());
        }
        finally
        {
            writer.Dispose();
        }
    }
}
