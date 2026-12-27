using System.Buffers;
using MemoryPack;

namespace ApexPack.Tests.CompatModels;

[MemoryPackable]
public partial struct CompatOrderVariable
{
    public int X;
    public string? Text;

    [MemoryPackOnSerializing] private readonly void Before() => StructCallbackLog.Entries.Add($"v{X}");
    [MemoryPackOnDeserialized] private readonly void After() => StructCallbackLog.Entries.Add($"v{X}");
}

[MemoryPackable]
public partial struct CompatOrderFixed
{
    public int X;

    [MemoryPackOnSerializing] private readonly void Before() => StructCallbackLog.Entries.Add($"f{X}");
    [MemoryPackOnDeserialized] private readonly void After() => StructCallbackLog.Entries.Add($"f{X}");
}

/// <summary><see cref="CompatOrderVariable"/> と同じ形の、コールバックのない構造体。</summary>
[MemoryPackable]
public partial struct CompatPlainVariable
{
    public int X;
    public string? Text;
}

/// <summary><see cref="CompatOrderFixed"/> と同じ形の、コールバックのない構造体。</summary>
[MemoryPackable]
public partial struct CompatPlainFixed
{
    public int X;
}

/// <summary>保存する並び(固定長 → null を取り得る固定長 → 可変長)と、宣言順が食い違うクラス。</summary>
[MemoryPackable]
public partial class CompatOrderHolder
{
    public string? Text;
    public CompatOrderVariable A;
    public CompatOrderFixed? B;
    public long Number;
    public CompatOrderFixed C;
    public CompatOrderVariable[]? D;
    public bool Flag;
    public CompatOrderFixed? E;
    public CompatOrderFixed F;
    public CompatOrderVariable? G;
    public string? Tail;
}

/// <summary><see cref="CompatOrderHolder"/> と同じ形で、コールバックがないもの。</summary>
[MemoryPackable]
public partial class CompatPlainOrderHolder
{
    public string? Text;
    public CompatPlainVariable A;
    public CompatPlainFixed? B;
    public long Number;
    public CompatPlainFixed C;
    public CompatPlainVariable[]? D;
    public bool Flag;
    public CompatPlainFixed? E;
    public CompatPlainFixed F;
    public CompatPlainVariable? G;
    public string? Tail;
}

/// <summary>型引数が固定長なら、全体が固定長になる構造体。</summary>
[MemoryPackable]
public partial struct CompatOrderGeneric<T>
{
    public T A;
    public CompatOrderFixed B;
    public T C;
}

[MemoryPackable]
public partial record CompatOrderRecord(CompatOrderVariable A, CompatOrderFixed B, CompatOrderVariable C);

/// <summary>手書きのフォーマッタで読み書きする構造体とクラス。</summary>
public struct CompatHandWrittenStruct
{
    public int X;
    public string? Note;
}

public class CompatHandWrittenClass
{
    public int X;
}

/// <summary>書くときに、渡された値を変えるフォーマッタ。</summary>
public sealed class CompatHandWrittenStructFormatter : MemoryPackFormatter<CompatHandWrittenStruct>
{
    public override void Serialize<TBufferWriter>(ref MemoryPackWriter<TBufferWriter> writer, scoped ref CompatHandWrittenStruct value)
    {
        value.X += 10;
        writer.WriteUnmanaged(value.X);
    }

    public override void Deserialize(ref MemoryPackReader reader, scoped ref CompatHandWrittenStruct value)
    {
        StructCallbackLog.Entries.Add($"{value.X}/{value.Note}");
        value.X = reader.ReadUnmanaged<int>();
    }
}

public sealed class CompatHandWrittenClassFormatter : MemoryPackFormatter<CompatHandWrittenClass>
{
    public override void Serialize<TBufferWriter>(ref MemoryPackWriter<TBufferWriter> writer, scoped ref CompatHandWrittenClass? value)
    {
        value = new() { X = (value?.X ?? 0) + 10 };
        writer.WriteUnmanaged(value.X);
    }

    public override void Deserialize(ref MemoryPackReader reader, scoped ref CompatHandWrittenClass? value)
        => value = new() { X = reader.ReadUnmanaged<int>() };
}

#pragma warning disable APX003 // 実行時に登録するフォーマッタを使う
[MemoryPackable]
public partial struct CompatHandWrittenHolder
{
    [MemoryPackAllowSerialize] public CompatHandWrittenStruct Struct;
    [MemoryPackAllowSerialize] public CompatHandWrittenClass? Class;
    [MemoryPackAllowSerialize] public (int, CompatHandWrittenStruct) Tuple;
    [MemoryPackAllowSerialize] public CompatHandWrittenStruct Property { get; set; }
}
#pragma warning restore APX003
