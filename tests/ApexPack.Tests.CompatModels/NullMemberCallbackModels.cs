using System.Buffers;
using MemoryPack;

namespace ApexPack.Tests.CompatModels;

/// <summary>引数なしのコールバックを、static とインスタンスの両方で持つクラス。</summary>
[MemoryPackable]
public partial class CompatStaticCallbackClass
{
    public int X;

    [MemoryPackOnSerializing] private static void A() => StructCallbackLog.Entries.Add("A");
    [MemoryPackOnSerializing] private void B() => StructCallbackLog.Entries.Add("B");
    [MemoryPackOnSerialized] private static void C() => StructCallbackLog.Entries.Add("C");
    [MemoryPackOnDeserializing] private static void D() => StructCallbackLog.Entries.Add("D");
    [MemoryPackOnDeserialized] private static void E() => StructCallbackLog.Entries.Add("E");
    [MemoryPackOnDeserialized] private void F() => StructCallbackLog.Entries.Add("F");
}

/// <summary>コールバックのない、<see cref="CompatStaticCallbackClass"/> と同じ形のクラス。</summary>
[MemoryPackable]
public partial class CompatPlainClass
{
    public int X;
}

/// <summary>値が null でもデータを書き足すクラス。読込の後に、書き足したデータから値を作り直す。</summary>
[MemoryPackable]
public partial class CompatStreamCallbackClass
{
    public int X;

    [MemoryPackOnSerializing]
    private static void Write<TBufferWriter>(ref MemoryPackWriter<TBufferWriter> writer, ref CompatStreamCallbackClass? value)
        where TBufferWriter : IBufferWriter<byte>
        => writer.WriteUnmanaged(value is null ? 0x50 : 0x51);

    [MemoryPackOnDeserializing]
    private static void Read(ref MemoryPackReader reader, ref CompatStreamCallbackClass? value)
    {
        reader.ReadUnmanaged(out int extra);
        StructCallbackLog.Entries.Add($"{extra:X}");
    }

    [MemoryPackOnDeserialized]
    private static void Restore(ref MemoryPackReader reader, ref CompatStreamCallbackClass? value) => value ??= new() { X = -1 };
}

[MemoryPackable]
public partial class CompatStaticHolder
{
    public int Head;
    public CompatStaticCallbackClass? Item;
    public int Tail;
}

[MemoryPackable]
public partial struct CompatStaticStructHolder
{
    public int Head;
    public CompatStaticCallbackClass? Item;
    public int Tail;
}

[MemoryPackable]
public partial class CompatPlainHolder
{
    public int Head;
    public CompatPlainClass? Item;
    public int Tail;
}

[MemoryPackable]
public partial class CompatStreamHolder
{
    public int Head;
    public CompatStreamCallbackClass? Item;
    public int Tail;
}
