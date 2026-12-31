extern alias Compat;

using System.Buffers;
using ApexPack.Tests.CompatModels;
using Xunit;
using CompatReader = Compat::MemoryPack.MemoryPackReader;
using CompatSerializer = Compat::MemoryPack.MemoryPackSerializer;

namespace ApexPack.Tests;

/// <summary>
/// 不変条件: 循環参照の型を含む型でも、MemoryPackWriter.WriteValue は MemoryPackSerializer.Serialize と同じバイト列を書き、
/// MemoryPackReader.ReadValue はそれを正しく読む。
/// </summary>
public class CompatReaderWriterReferenceTests
{
    private static OverwriteNode Cycle()
    {
        var node = new OverwriteNode { X = 1 };
        node.Next = new OverwriteNode { X = 2, Next = node };
        return node;
    }

    private static void CheckCycle(OverwriteNode? node)
    {
        Assert.Equal((1, 2), (node!.X, node.Next!.X));
        Assert.Same(node, node.Next.Next);
    }

    private static byte[] Write<T>(params T[] values)
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new Compat::MemoryPack.MemoryPackWriter<ArrayBufferWriter<byte>>(ref buffer, null);
        foreach (var value in values) writer.WriteValue(value);
        writer.Flush();
        return buffer.WrittenSpan.ToArray();
    }

    private static void Check<T>(T value, Action<T> check)
    {
        byte[] bytes = CompatSerializer.Serialize(value);
        Assert.Equal(bytes, Write(value));

        // 続けて 2 つ読んで、読み終わりの位置も確かめる
        byte[] twice = Write(value, value);
        Assert.Equal([.. bytes, .. bytes], twice);
        foreach (int split in new[] { 0, 1, bytes.Length / 2 })
        {
            var reader = split == 0 ? new CompatReader(twice, null) : new CompatReader(Segments.Create(twice[..split], twice[split..]), null);
            check(reader.ReadValue<T>()!);
            T? second = default;
            reader.ReadValue(ref second);
            check(second!);
            Assert.Equal(0, reader.Remaining);
        }
    }

    [Fact]
    public void Class_KeepsValuesAndSharedInstance()
    {
        var node = Cycle();
        Check(new ReferenceHolder { X = 7, A = node, B = node }, read =>
        {
            Assert.Equal(7, read.X);
            CheckCycle(read.A);
            Assert.Same(read.A, read.B);
        });
        Check(new ReferenceHolder { X = 7 }, read => Assert.Equal((7, null, null), (read.X, read.A, read.B)));
        Check<ReferenceHolder?>(null, Assert.Null);
    }

    [Fact]
    public void StructAndCollections_KeepSharedInstance()
    {
        var node = Cycle();
        Check(new ReferenceHolderStruct { A = node, B = node }, read => { CheckCycle(read.A); Assert.Same(read.A, read.B); });
        Check<OverwriteNode?[]>([node, node, null], read => { CheckCycle(read[0]); Assert.Same(read[0], read[1]); Assert.Null(read[2]); });
        Check(new List<ReferenceHolder> { new() { A = node }, new() { B = node } }, read => { CheckCycle(read[0].A); Assert.Same(read[0].A, read[1].B); });
        Check(new Dictionary<int, OverwriteNode> { [1] = node, [2] = node }, read => { CheckCycle(read[1]); Assert.Same(read[1], read[2]); });
        Check((node, node), read => { CheckCycle(read.Item1); Assert.Same(read.Item1, read.Item2); });
    }

    [Fact]
    public void ReadValue_ReusesExistingInstances()
    {
        var node = Cycle();
        byte[] bytes = CompatSerializer.Serialize(new ReferenceHolder { X = 7, A = node, B = node });
        var existing = new ReferenceHolder { A = new() { X = 9 } };
        var (holder, inner) = (existing, existing.A);
        new CompatReader(bytes, null).ReadValue(ref existing);
        Assert.Same(holder, existing);
        Assert.Same(inner, existing!.A);
        CheckCycle(existing.A);
        Assert.Same(existing.A, existing.B);
    }
}
