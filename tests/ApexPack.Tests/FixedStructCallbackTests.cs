extern alias Compat;

using ApexPack.Buffers;
using ApexPack.Tests.CompatModels;
using Xunit;
using CompatSerializer = Compat::MemoryPack.MemoryPackSerializer;

namespace ApexPack.Tests;

/// <summary>
/// 不変条件: 固定長メンバーだけの構造体でも、置かれた場所によらず、値 1 つにつきコールバックを 1 回ずつ呼ぶ。
/// バイト列は、コールバックのない同じ形の構造体と変わらない。書込の直前に変えた値は、可変長の構造体でも書く。
/// </summary>
public class FixedStructCallbackTests
{
    private static readonly string[] WriteOnce = ["static serializing", "serializing 1", "static serialized", "serialized 1"];
    private static readonly string[] ReadOnce = ["deserializing", "static deserialized", "deserialized 1"];

    [Fact]
    public void Root_CallsEveryCallbackInOrder()
        => Check(new CallbackPoint(1), new PlainPoint(1), 1);

    [Fact]
    public void Padded_And_Bool_And_Empty_CallCallbacks()
    {
        Check(new CallbackPadded { Id = 5, Tag = 1 }, new PlainPadded { Id = 5, Tag = 1 }, 1);
        Check(new[] { new CallbackPadded { Id = 5, Tag = 1 } }, new[] { new PlainPadded { Id = 5, Tag = 1 } }, 1);
        Check(new CallbackFlag { On = true, Tag = 1 }, new PlainFlag { On = true, Tag = 1 }, 1);
        Assert.Equal(new[] { "empty" }, Record(() => Serializer.Serialize(new CallbackEmpty())));
        Assert.Equal(new[] { "empty" }, Record(() => Serializer.SerializeByRef(new CallbackEmpty())));
    }

    [Fact]
    public void Members_CallCallbacks()
    {
        Check(new CallbackHolder { Head = 7, Point = new(1), Text = "a", Maybe = new(1) },
            new PlainHolder { Head = 7, Point = new(1), Text = "a", Maybe = new(1) }, 2);
        Check(new CallbackHolder { Head = 7, Point = new(1), Text = "a" }, new PlainHolder { Head = 7, Point = new(1), Text = "a" }, 1);
        // 入れ子の中にだけコールバックがある null 許容のメンバー
        Check(new CallbackNullables { Tail = 3 }, new PlainNullables { Tail = 3 }, 0);
        Check(new CallbackNullables { Outer = new() { Point = new(1) }, Tail = 3 }, new PlainNullables { Outer = new() { Point = new(1) }, Tail = 3 }, 1);
        // 固定長のメンバーだけのクラスと、入れ子の構造体。どちらも、まとめて写す経路の対象になり得る形
        Check(new CallbackFixedClass { Head = 7, Point = new(1) }, new PlainFixedClass { Head = 7, Point = new(1) }, 1);
        Check(new CallbackOuter { Head = 7, Point = new(1) }, new PlainOuter { Head = 7, Point = new(1) }, 1);
        Check(new[] { new CallbackOuter { Head = 7, Point = new(1) } }, new[] { new PlainOuter { Head = 7, Point = new(1) } }, 1);
        Check(new GenericBox<CallbackPoint> { Head = 7, Item = new(1) }, new GenericBox<PlainPoint> { Head = 7, Item = new(1) }, 1);
    }

    [Fact]
    public void Elements_CallCallbacksOncePerValue()
    {
        foreach (int count in new[] { 0, 1, 3, 20, 300, 5000 })
        {
            var points = Enumerable.Repeat(new CallbackPoint(1), count).ToArray();
            var plain = Enumerable.Repeat(new PlainPoint(1), count).ToArray();
            Check(points, plain, count);
            Check(points.ToList(), plain.ToList(), count);
            Check(new Queue<CallbackPoint>(points), new Queue<PlainPoint>(plain), count);
            Check(points.Select((p, i) => (p, i)).ToArray(), plain.Select((p, i) => (p, i)).ToArray(), count);
            Check(points.Select((p, i) => (p, i)).ToDictionary(x => x.i, x => x.p), plain.Select((p, i) => (p, i)).ToDictionary(x => x.i, x => x.p), count);
        }
        Check(new[,] { { new CallbackPoint(1), new CallbackPoint(1) } }, new[,] { { new PlainPoint(1), new PlainPoint(1) } }, 2);
    }

    /// <summary>null の要素では呼ばないこと。</summary>
    [Fact]
    public void NullableElements_CallCallbacksOnlyForValues()
    {
        Check<CallbackPoint?, PlainPoint?>(new CallbackPoint(1), new PlainPoint(1), 1);
        Check<CallbackPoint?, PlainPoint?>(null, null, 0);
        var points = Enumerable.Range(0, 100).Select(i => i % 3 == 0 ? new CallbackPoint(1) : (CallbackPoint?)null).ToArray();
        var plain = Enumerable.Range(0, 100).Select(i => i % 3 == 0 ? new PlainPoint(1) : (PlainPoint?)null).ToArray();
        Check(points, plain, 34);
        Check(points.ToList(), plain.ToList(), 34);
    }

    [Fact]
    public void OtherEntryPoints_CallCallbacks()
    {
        var value = new CallbackPoint(1);
        byte[] expected = Serializer.Serialize(new PlainPoint(1));

        byte[] bytes = [];
        Assert.Equal(WriteOnce, Record(() => bytes = Serializer.SerializeByRef(in value)));
        Assert.Equal(expected, bytes);

        // バイトを反転する経路
        byte[] reversed = new byte[expected.Length];
        Assert.Equal(WriteOnce, Record(() =>
        {
            var writer = new BigEndianSimWriter(reversed);
            CallbackPoint.Serialize(ref writer, in value);
        }));
        Assert.Equal(ReadOnce, Record(() =>
        {
            var reader = new BigEndianSimReader(reversed);
            CallbackPoint.Deserialize(ref reader, out var read);
            Assert.Equal(1, read.Tag);
        }));
    }

    /// <summary>書込の直前に変えた値を書き、読込の直後に変えた値を返すこと。元の値は変えない。</summary>
    [Fact]
    public void ChangesMadeByCallbacks_AreKept()
    {
        var value = new CallbackMutation { Value = 1 };
        Assert.Equal(new byte[] { 11, 0, 0, 0 }, Serializer.Serialize(value));
        Assert.Equal(1, value.Value);
        Assert.Equal(111, Serializer.Deserialize<CallbackMutation>(new byte[] { 11, 0, 0, 0 }).Value);

        var values = new[] { value, value };
        Assert.Equal(new byte[] { 3, 11, 0, 0, 0, 11, 0, 0, 0 }, Serializer.Serialize(values));
        Assert.Equal(1, values[0].Value);
    }

    /// <summary>可変長のメンバーがある構造体でも、書込の直前に変えた値を書くこと。どの種類のメンバーでも、どこに置かれても同じ。</summary>
    [Fact]
    public void ChangesMadeByCallbacks_AreWritten_ForVariableLengthStructs()
    {
        var value = new VariableMutation { X = 1, Y = 2, Flag = false, Maybe = null, Text = "a", Items = [1] };
        var plain = new PlainVariable { X = 11, Y = 12, Flag = true, Maybe = 5, Text = "ab", Items = [1, 2] };
        CheckMutation(value, plain, 1);
        CheckMutation(new[] { value, value }, new[] { plain, plain }, 2);
        CheckMutation(new List<VariableMutation> { value }, new List<PlainVariable> { plain }, 1);
        CheckMutation<VariableMutation?, PlainVariable?>(value, plain, 1);
        CheckMutation(new VariableMutationHolder { Item = value }, new PlainVariableHolder { Item = plain }, 1);
        CheckMutation(new GenericMutation<string> { X = 1, Item = "a" }, new GenericBox<string> { Head = 11, Item = "a" }, 1);
        CheckMutation(new GenericMutation<int> { X = 1, Item = 3 }, new GenericBox<int> { Head = 11, Item = 3 }, 1);

        // 呼び出し元の値は変えない
        Assert.Equal((1, 2, false, null, "a", 1), (value.X, value.Y, value.Flag, value.Maybe, value.Text, value.Items.Length));

        static void CheckMutation<T, TPlain>(T value, TPlain plain, int count)
        {
            byte[] bytes = [];
            // 直後のコールバックからも、変えた後の値が見える
            Assert.Equal(Enumerable.Repeat("serialized 11", count), Record(() => bytes = Serializer.Serialize(value)));
            Assert.Equal(Serializer.Serialize(plain), bytes);
        }
    }

    /// <summary>MemoryPack 互換の属性でも同じ。構造体では OnDeserializing のインスタンスメソッドも呼ぶ(MemoryPack と同じ)。</summary>
    [Fact]
    public void Compat_CallsCallbacksInOrder()
    {
        byte[] bytes = [];
        Assert.Equal(new[] { "A", "B", "C11", "A", "B", "C12" }, RecordCompat(() => bytes = CompatSerializer.Serialize(
            new[] { new CompatCallbackStruct { X = 1 }, new CompatCallbackStruct { X = 2 } })));
        Assert.Equal(new byte[] { 3, 11, 0, 0, 0, 12, 0, 0, 0 }, bytes);
        Assert.Equal(new[] { "D0", "E", "F", "D0", "E", "F" }, RecordCompat(()
            => Assert.Equal(new[] { 111, 112 }, CompatSerializer.Deserialize<CompatCallbackStruct[]>(bytes)!.Select(v => v.X))));

        Assert.Equal(new[] { "A", "B", "C11" }, RecordCompat(() => bytes = CompatSerializer.Serialize(new CompatVariableCallbackStruct { X = 1, Text = "" })));
        Assert.Equal(new[] { "D0", "E", "F" }, RecordCompat(()
            => Assert.Equal(111, CompatSerializer.Deserialize<CompatVariableCallbackStruct>(bytes).X)));
    }

    /// <summary>コールバックが書き足したデータが、本体の前の長さ付きの塊として残り、読込のコールバックへ渡ること。</summary>
    [Fact]
    public void Compat_KeepsDataWrittenByCallbacks()
    {
        byte[] item = [4, 0x51, 0, 0, 0, 1, 0, 0, 0];
        CheckStream(new CompatStreamCallbackStruct { X = 1 }, item, 1, v => Assert.Equal(1, v.X));
        CheckStream(new[] { new CompatStreamCallbackStruct { X = 1 }, new CompatStreamCallbackStruct { X = 1 } }, [3, .. item, .. item], 2,
            v => Assert.Equal(new[] { 1, 1 }, v.Select(e => e.X)));
        CheckStream(new CompatStreamCallbackHolder { Head = 7, Item = new() { X = 1 }, Tail = 8 }, [1, 7, 0, 0, 0, 8, 0, 0, 0, .. item], 1,
            v => Assert.Equal((7, 1, 8), (v.Head, v.Item.X, v.Tail)));

        static void CheckStream<T>(T value, byte[] expected, int count, Action<T> verify)
        {
            Assert.Equal(expected, CompatSerializer.Serialize(value));
            Assert.Equal(Enumerable.Repeat("51", count), RecordCompat(() => verify(CompatSerializer.Deserialize<T>(expected)!)));
        }
    }

    private static void Check<T, TPlain>(T value, TPlain plain, int count)
    {
        byte[] bytes = [];
        Assert.Equal(Enumerable.Repeat(WriteOnce, count).SelectMany(x => x), Record(() => bytes = Serializer.Serialize(value)));
        Assert.Equal(Serializer.Serialize(plain), bytes);

        T? read = default;
        Assert.Equal(Enumerable.Repeat(ReadOnce, count).SelectMany(x => x), Record(() => read = Serializer.Deserialize<T>(bytes)));
        Assert.Equal(bytes, Serializer.Serialize(read!));
    }

    private static List<string> Record(Action action)
    {
        CallbackLog.Entries.Clear();
        action();
        return [.. CallbackLog.Entries];
    }

    private static List<string> RecordCompat(Action action)
    {
        StructCallbackLog.Entries.Clear();
        action();
        return [.. StructCallbackLog.Entries];
    }
}

internal static class CallbackLog
{
    [ThreadStatic] private static List<string>? s_entries;
    public static List<string> Entries => s_entries ??= [];
}

[Packable]
public partial struct CallbackPoint(int tag)
{
    public int Tag = tag;
    public int Other = 2;

    [OnSerializing] private static void BeforeWriteStatic() => CallbackLog.Entries.Add("static serializing");
    [OnSerializing] private readonly void BeforeWrite() => CallbackLog.Entries.Add($"serializing {Tag}");
    [OnSerialized] private static void AfterWriteStatic() => CallbackLog.Entries.Add("static serialized");
    [OnSerialized] private readonly void AfterWrite() => CallbackLog.Entries.Add($"serialized {Tag}");
    [OnDeserializing] private static void BeforeRead() => CallbackLog.Entries.Add("deserializing");
    [OnDeserialized] private static void AfterReadStatic() => CallbackLog.Entries.Add("static deserialized");
    [OnDeserialized] private readonly void AfterRead() => CallbackLog.Entries.Add($"deserialized {Tag}");
}

[Packable]
public partial struct PlainPoint(int tag)
{
    public int Tag = tag;
    public int Other = 2;
}

[Packable]
public partial struct CallbackPadded
{
    public long Id;
    public int Tag;

    [OnSerializing] private static void BeforeWriteStatic() => CallbackLog.Entries.Add("static serializing");
    [OnSerializing] private readonly void BeforeWrite() => CallbackLog.Entries.Add($"serializing {Tag}");
    [OnSerialized] private static void AfterWriteStatic() => CallbackLog.Entries.Add("static serialized");
    [OnSerialized] private readonly void AfterWrite() => CallbackLog.Entries.Add($"serialized {Tag}");
    [OnDeserializing] private static void BeforeRead() => CallbackLog.Entries.Add("deserializing");
    [OnDeserialized] private static void AfterReadStatic() => CallbackLog.Entries.Add("static deserialized");
    [OnDeserialized] private readonly void AfterRead() => CallbackLog.Entries.Add($"deserialized {Tag}");
}

[Packable]
public partial struct PlainPadded
{
    public long Id;
    public int Tag;
}

/// <summary>bool は固定長構造体の中では 1 バイト。通常の型の書き方(ビット)に変わらないことを見る。</summary>
[Packable]
public partial struct CallbackFlag
{
    public bool On { get; set; }
    public int Tag { get; set; }

    [OnSerializing] private static void BeforeWriteStatic() => CallbackLog.Entries.Add("static serializing");
    [OnSerializing] private readonly void BeforeWrite() => CallbackLog.Entries.Add($"serializing {Tag}");
    [OnSerialized] private static void AfterWriteStatic() => CallbackLog.Entries.Add("static serialized");
    [OnSerialized] private readonly void AfterWrite() => CallbackLog.Entries.Add($"serialized {Tag}");
    [OnDeserializing] private static void BeforeRead() => CallbackLog.Entries.Add("deserializing");
    [OnDeserialized] private static void AfterReadStatic() => CallbackLog.Entries.Add("static deserialized");
    [OnDeserialized] private readonly void AfterRead() => CallbackLog.Entries.Add($"deserialized {Tag}");
}

[Packable]
public partial struct PlainFlag
{
    public bool On { get; set; }
    public int Tag { get; set; }
}

[Packable]
public partial struct CallbackEmpty
{
    [OnSerializing] private static void BeforeWrite() => CallbackLog.Entries.Add("empty");
}

[Packable]
public partial struct CallbackMutation
{
    public int Value;

    [OnSerializing] private void BeforeWrite() => Value += 10;
    [OnDeserialized] private void AfterRead() => Value += 100;
}

[Packable]
public partial struct VariableMutation
{
    public int X;
    public int Y;
    public bool Flag;
    public int? Maybe;
    public string Text;
    public int[] Items;

    [OnSerializing]
    private void BeforeWrite()
    {
        X += 10;
        Y += 10;
        Flag = true;
        Maybe = 5;
        Text += "b";
        Items = [.. Items, 2];
    }

    [OnSerialized] private readonly void AfterWrite() => CallbackLog.Entries.Add($"serialized {X}");
}

[Packable]
public partial struct PlainVariable
{
    public int X;
    public int Y;
    public bool Flag;
    public int? Maybe;
    public string Text;
    public int[] Items;
}

[Packable]
public partial class VariableMutationHolder
{
    public VariableMutation Item { get; set; }
}

[Packable]
public partial class PlainVariableHolder
{
    public PlainVariable Item { get; set; }
}

[Packable]
public partial struct GenericMutation<T>
{
    public int X;
    public T Item;

    [OnSerializing] private void BeforeWrite() => X += 10;
    [OnSerialized] private readonly void AfterWrite() => CallbackLog.Entries.Add($"serialized {X}");
}

[Packable]
public partial class CallbackHolder
{
    public CallbackPoint Point { get; set; }
    public string Text { get; set; } = "";
    public CallbackPoint? Maybe { get; set; }
    public int Head { get; set; }
}

[Packable]
public partial class PlainHolder
{
    public PlainPoint Point { get; set; }
    public string Text { get; set; } = "";
    public PlainPoint? Maybe { get; set; }
    public int Head { get; set; }
}

[Packable]
public partial struct CallbackNullables
{
    public CallbackOuter? Outer;
    public int? Tail;
}

[Packable]
public partial struct PlainNullables
{
    public PlainOuter? Outer;
    public int? Tail;
}

[Packable]
public partial class CallbackFixedClass
{
    public int Head;
    public CallbackPoint Point;
    public int Tail;
}

[Packable]
public partial class PlainFixedClass
{
    public int Head;
    public PlainPoint Point;
    public int Tail;
}

[Packable]
public partial struct CallbackOuter
{
    public int Head;
    public CallbackPoint Point;
}

[Packable]
public partial struct PlainOuter
{
    public int Head;
    public PlainPoint Point;
}

[Packable]
public partial struct GenericBox<T>
{
    public int Head;
    public T Item;
}
