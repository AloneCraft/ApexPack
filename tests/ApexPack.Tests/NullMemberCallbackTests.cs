extern alias Compat;

using ApexPack.Tests.CompatModels;
using Xunit;
using CompatSerializer = Compat::MemoryPack.MemoryPackSerializer;

namespace ApexPack.Tests;

/// <summary>不変条件: MemoryPack 互換のクラスの static コールバックは、クラスや構造体のメンバーが null のときも呼ぶ(MemoryPack と同じ)。</summary>
public class NullMemberCallbackTests
{
    [Fact]
    public void NullMember_CallsStaticCallbacksOnly()
    {
        CheckNull(new CompatStaticHolder { Head = 7, Tail = 8 }, v => Assert.Equal((7, null, 8), (v.Head, v.Item, v.Tail)));
        CheckNull(new CompatStaticStructHolder { Head = 7, Tail = 8 }, v => Assert.Equal((7, null, 8), (v.Head, v.Item, v.Tail)));

        static void CheckNull<T>(T value, Action<T> verify)
        {
            byte[] bytes = [];
            Assert.Equal(new[] { "A", "C" }, Record(() => bytes = CompatSerializer.Serialize(value)));
            Assert.Equal(new[] { "D", "E" }, Record(() => verify(CompatSerializer.Deserialize<T>(bytes)!)));
        }
    }

    /// <summary>引数なしのコールバックだけなら、保存形式はコールバックのない型と同じ。</summary>
    [Fact]
    public void ParameterlessCallbacks_DoNotChangeBytes()
    {
        Assert.Equal(CompatSerializer.Serialize(new CompatPlainHolder { Head = 7, Tail = 8 }),
            CompatSerializer.Serialize(new CompatStaticHolder { Head = 7, Tail = 8 }));

        byte[] bytes = [];
        Assert.Equal(new[] { "A", "B", "C" }, Record(() => bytes = CompatSerializer.Serialize(new CompatStaticHolder { Head = 7, Item = new() { X = 1 }, Tail = 8 })));
        Assert.Equal(CompatSerializer.Serialize(new CompatPlainHolder { Head = 7, Item = new() { X = 1 }, Tail = 8 }), bytes);
        Assert.Equal(new[] { "D", "E", "F" }, Record(() => Assert.Equal(1, CompatSerializer.Deserialize<CompatStaticHolder>(bytes)!.Item!.X)));
    }

    /// <summary>null のときに書き足したデータも残り、読込のコールバックが入れた値を返すこと。</summary>
    [Fact]
    public void NullMember_KeepsDataWrittenByCallbacks()
    {
        // [マスク][Head][Tail] + [前の塊][null][後の塊]
        byte[] expected = [1, 7, 0, 0, 0, 8, 0, 0, 0, 4, 0x50, 0, 0, 0, 0, 0];
        Assert.Equal(expected, CompatSerializer.Serialize(new CompatStreamHolder { Head = 7, Tail = 8 }));
        Assert.Equal(new[] { "50" }, Record(() =>
        {
            var read = CompatSerializer.Deserialize<CompatStreamHolder>(expected)!;
            Assert.Equal((7, -1, 8), (read.Head, read.Item!.X, read.Tail));
        }));

        byte[] bytes = CompatSerializer.Serialize(new CompatStreamHolder { Head = 7, Item = new() { X = 1 }, Tail = 8 });
        Assert.Equal(new[] { "51" }, Record(() => Assert.Equal(1, CompatSerializer.Deserialize<CompatStreamHolder>(bytes)!.Item!.X)));
    }

    /// <summary>コールバックを持つ型が別のアセンブリにあり、private のコールバックが見えなくても呼ぶこと。</summary>
    [Fact]
    public void NullMember_FromAnotherAssembly_CallsCallbacks()
    {
        byte[] bytes = [];
        Assert.Equal(new[] { "A", "C" }, Record(() => bytes = Serializer.Serialize(new OtherAssemblyHolder { Tail = 8 })));
        Assert.Equal(new[] { "D", "E", "50" }, Record(() =>
        {
            var read = Serializer.Deserialize<OtherAssemblyHolder>(bytes);
            Assert.Null(read.Item);
            Assert.Equal((-1, 8), (read.Stream!.X, read.Tail));
        }));
    }

    private static List<string> Record(Action action)
    {
        StructCallbackLog.Entries.Clear();
        action();
        return [.. StructCallbackLog.Entries];
    }
}

[Packable]
public partial class OtherAssemblyHolder
{
    public CompatStaticCallbackClass? Item;
    public CompatStreamCallbackClass? Stream;
    public int Tail;
}
