using MemoryPack;

namespace ApexPack.Tests.CompatModels;

/// <summary>要素やメンバーに使うクラス。Note は保存しないので、読んだ後も残っていれば使い回したと分かる。</summary>
[MemoryPackable]
public partial class OverwriteItem
{
    public int X;
    public string? Text;
    [MemoryPackIgnore] public int Note;

    public static OverwriteItem Create(int x, int note = 0) => new() { X = x, Text = "t" + x, Note = note };
}

[MemoryPackable]
public partial struct OverwriteStruct
{
    public int X;
    public OverwriteItem? Item;
}

/// <summary>参照のメンバーを一通り持つクラス。</summary>
[MemoryPackable]
public partial class OverwriteHolder
{
    public int X;
    public string? Text;
    public OverwriteItem? Item;
    public List<OverwriteItem>? List;
    public OverwriteItem[]? Array;
    public int[]? Numbers;
    public Dictionary<string, int>? Map;
    public OverwriteStruct Struct;
    public IOverwriteUnion? Union;
    [MemoryPackIgnore] public int Note;
}

[MemoryPackable]
[MemoryPackUnion(0, typeof(OverwriteUnionA))]
[MemoryPackUnion(1, typeof(OverwriteUnionB))]
public partial interface IOverwriteUnion;

[MemoryPackable]
public partial class OverwriteUnionA : IOverwriteUnion
{
    public int X;
    public OverwriteItem? Item;
}

[MemoryPackable]
public partial class OverwriteUnionB : IOverwriteUnion
{
    public string? Text;
}

[MemoryPackable]
public partial class OverwriteInit
{
    public int X;
    public OverwriteItem? Item { get; init; }
    public required int Needed { get; set; }
}

[MemoryPackable]
public partial record OverwriteRecord(int X, OverwriteItem? Item);

[MemoryPackable(global::MemoryPack.GenerateType.CircularReference)]
public partial class OverwriteNode
{
    [MemoryPackOrder(0)] public int X;
    [MemoryPackOrder(1)] public OverwriteNode? Next;
}

[MemoryPackable(global::MemoryPack.GenerateType.Collection)]
public partial class OverwriteCollection : List<int>;

/// <summary>読込前のコールバックを、既存のインスタンスに対して呼ぶ型。</summary>
[MemoryPackable]
public partial class OverwriteCallback
{
    public int X;

    [MemoryPackOnDeserializing] private void Before() => StructCallbackLog.Entries.Add("before " + X);
    [MemoryPackOnDeserialized] private void After() => StructCallbackLog.Entries.Add("after " + X);
}

[MemoryPackable]
public partial class OverwriteCallbackHolder
{
    public OverwriteCallback? A;
    public OverwriteCallback? B;
}

/// <summary>ApexPack 独自の属性の型。既存のインスタンスへの上書きは対象外。</summary>
[Packable]
public partial class OverwriteNative
{
    public int X;
}

[MemoryPackable]
public partial class OverwriteNativeHolder
{
    public OverwriteNative? Native;
}

/// <summary>循環参照の型をメンバーに持つが、自身は循環参照の型ではないクラス。</summary>
[MemoryPackable]
public partial class ReferenceHolder
{
    public int X;
    public OverwriteNode? A;
    public OverwriteNode? B;
}

[MemoryPackable]
public partial struct ReferenceHolderStruct
{
    public OverwriteNode? A;
    public OverwriteNode? B;
}
