using System.Buffers;
using MemoryPack;

namespace ApexPack.Tests.CompatModels;

/// <summary>書く前後に自分の値を変える構造体(可変長のメンバーあり)。</summary>
[MemoryPackable]
public partial struct CompatChangingStruct
{
    public int X;
    public string? Text;
    [MemoryPackIgnore] public int Note;

    [MemoryPackOnSerializing] private void Before() => X += 10;
    [MemoryPackOnSerialized] private void After() => X += 1000;
    [MemoryPackOnDeserializing] private readonly void Reading() => StructCallbackLog.Entries.Add($"{X}/{Note}");
}

/// <summary>書く前に自分の値を変える構造体(固定長のメンバーだけ)。</summary>
[MemoryPackable]
public partial struct CompatChangingFixedStruct
{
    public int X;
    [MemoryPackIgnore] public string? Note;

    [MemoryPackOnSerializing] private void Before() => X += 10;
    [MemoryPackOnDeserializing] private readonly void Reading() => StructCallbackLog.Entries.Add($"{X}/{Note}");
}

/// <summary>書く前に、別のインスタンスへ差し替えるクラス。</summary>
[MemoryPackable]
public partial class CompatReplacingClass
{
    public int X;

    [MemoryPackOnSerializing]
    private static void Replace<TBufferWriter>(ref MemoryPackWriter<TBufferWriter> writer, ref CompatReplacingClass? value)
        where TBufferWriter : IBufferWriter<byte>
        => value = new() { X = (value?.X ?? 0) + 10 };
}

[MemoryPackable]
public partial struct CompatChangingHolder
{
    public CompatChangingStruct Field;
    public CompatChangingFixedStruct Fixed;
    public CompatReplacingClass? Class;
    public (int, CompatChangingStruct) Tuple;
    public CompatChangingStruct? Nullable;
    public CompatChangingStruct Property { get; set; }
}

/// <summary>コールバックを持たないが、メンバーのコールバックで中身が変わる構造体。</summary>
[MemoryPackable]
public partial struct CompatGenericHolder<T>
{
    public T Item;
    public string? Text;
}

/// <summary>読込前のコールバックが、読込先のインスタンスを入れるクラス。</summary>
[MemoryPackable]
public partial class CompatPooledClass
{
    [ThreadStatic] public static CompatPooledClass? Next;

    public int X;
    public string? Text;
    public int Kept { get; init; }
    public int[]? Items;
    public CompatPooledClass? Child;
    [MemoryPackIgnore] public int Note;

    [MemoryPackOnDeserializing]
    private static void Rent(ref MemoryPackReader reader, ref CompatPooledClass? value)
    {
        value = Next;
        Next = null;
    }
}

/// <summary>インスタンスを入れられるが、コンストラクタの引数で値を受け取るので作り直すクラス。</summary>
[MemoryPackable]
public partial class CompatPooledConstructorClass(int x)
{
    [ThreadStatic] public static CompatPooledConstructorClass? Next;

    public int X { get; } = x;

    [MemoryPackOnDeserializing]
    private static void Rent(ref MemoryPackReader reader, ref CompatPooledConstructorClass? value) => value = Next;
}

/// <summary>循環参照を保つ、読込先のインスタンスを入れるクラス。</summary>
[MemoryPackable(MemoryPack.GenerateType.CircularReference)]
public partial class CompatPooledNode
{
    [ThreadStatic] public static CompatPooledNode? NextNode;

    [MemoryPackOrder(0)] public int X;
    [MemoryPackOrder(1)] public CompatPooledNode? Link;

    [MemoryPackOnDeserializing]
    private static void Rent(ref MemoryPackReader reader, ref CompatPooledNode? value)
    {
        value = NextNode;
        NextNode = null;
    }
}

/// <summary>コールバックやプロパティで例外を投げるクラス。</summary>
[MemoryPackable]
public partial class CompatThrowingClass
{
    [ThreadStatic] public static string? Stage;

    public int X;
    public string? Text { get => Check("getter"); set => Check("setter"); }

    [MemoryPackOnSerializing] private void A() => Check("OnSerializing");
    [MemoryPackOnSerialized] private void B() => Check("OnSerialized");
    [MemoryPackOnDeserializing] private static void C() => Check("OnDeserializing");
    [MemoryPackOnDeserialized] private void D() => Check("OnDeserialized");

    private static string? Check(string stage) => stage == Stage ? throw new InvalidOperationException(stage) : null;
}
