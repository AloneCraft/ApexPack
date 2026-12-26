using System.Buffers;
using MemoryPack;

namespace ApexPack.Tests.CompatModels;

/// <summary>固定長メンバーだけの、互換属性の構造体。引数なしのコールバックを持つ。</summary>
[MemoryPackable]
public partial struct CompatCallbackStruct
{
    public int X;

    [MemoryPackOnSerializing] private static void A() => StructCallbackLog.Entries.Add("A");
    [MemoryPackOnSerializing] private void B() { X += 10; StructCallbackLog.Entries.Add("B"); }
    [MemoryPackOnSerialized] private readonly void C() => StructCallbackLog.Entries.Add($"C{X}");
    [MemoryPackOnDeserializing] private readonly void D() => StructCallbackLog.Entries.Add($"D{X}");
    [MemoryPackOnDeserializing] private static void E() => StructCallbackLog.Entries.Add("E");
    [MemoryPackOnDeserialized] private void F() { X += 100; StructCallbackLog.Entries.Add("F"); }
}

/// <summary>可変長のメンバーがある場合。呼ばれ方は <see cref="CompatCallbackStruct"/> と同じになる。</summary>
[MemoryPackable]
public partial struct CompatVariableCallbackStruct
{
    public int X;
    public string Text;

    [MemoryPackOnSerializing] private static void A() => StructCallbackLog.Entries.Add("A");
    [MemoryPackOnSerializing] private void B() { X += 10; StructCallbackLog.Entries.Add("B"); }
    [MemoryPackOnSerialized] private readonly void C() => StructCallbackLog.Entries.Add($"C{X}");
    [MemoryPackOnDeserializing] private readonly void D() => StructCallbackLog.Entries.Add($"D{X}");
    [MemoryPackOnDeserializing] private static void E() => StructCallbackLog.Entries.Add("E");
    [MemoryPackOnDeserialized] private void F() { X += 100; StructCallbackLog.Entries.Add("F"); }
}

/// <summary>コールバックが自分のデータを書き足す構造体。本物の MemoryPack では、対象外の参照型メンバーがある場合だけ書ける。</summary>
[MemoryPackable]
public partial struct CompatStreamCallbackStruct
{
    public int X;
    [MemoryPackIgnore] public string? Note;

    [MemoryPackOnSerializing]
    private static void Write<TBufferWriter>(ref MemoryPackWriter<TBufferWriter> writer, ref CompatStreamCallbackStruct value)
        where TBufferWriter : class, IBufferWriter<byte>
        => writer.WriteUnmanaged(value.X + 0x50);

    [MemoryPackOnDeserializing]
    private static void Read(ref MemoryPackReader reader, ref CompatStreamCallbackStruct value)
    {
        reader.ReadUnmanaged(out int extra);
        StructCallbackLog.Entries.Add($"{extra:X}");
    }
}

[MemoryPackable]
public partial class CompatStreamCallbackHolder
{
    public int Head;
    public CompatStreamCallbackStruct Item;
    public int Tail;
}

public static class StructCallbackLog
{
    [ThreadStatic] private static List<string>? s_entries;
    public static List<string> Entries => s_entries ??= [];
}
