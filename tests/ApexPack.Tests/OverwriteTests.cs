extern alias Compat;

using System.Collections;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Text;
using ApexPack.Tests.CompatModels;
using Xunit;
using CompatException = Compat::MemoryPack.MemoryPackSerializationException;
using CompatReader = Compat::MemoryPack.MemoryPackReader;
using CompatSerializer = Compat::MemoryPack.MemoryPackSerializer;

namespace ApexPack.Tests;

/// <summary>不変条件: 互換層で値の入った変数へ読むと、MemoryPack と同じ規則で、使い回せるインスタンスに中身を入れる。</summary>
public class OverwriteTests
{
    private static OverwriteItem Item(int x, int note = 0) => OverwriteItem.Create(x, note);

    /// <summary>4 つの入口(配列、分割入力、Type 指定、reader)で同じように読めることを確かめる。</summary>
    private static void Read<T>(T source, Func<T> existing, Action<T, T> check)
    {
        byte[] bytes = CompatSerializer.Serialize(source);

        T before = existing();
        T? value = before;
        Assert.Equal(bytes.Length, CompatSerializer.Deserialize(bytes, ref value));
        check(before, value!);

        before = existing();
        value = before;
        Assert.Equal(bytes.Length, CompatSerializer.Deserialize(Segments.Create(bytes[..1], bytes[1..]), ref value));
        check(before, value!);

        before = existing();
        object? box = before;
        Assert.Equal(bytes.Length, CompatSerializer.Deserialize(typeof(T), bytes, ref box));
        check(before, (T)box!);

        before = existing();
        value = before;
        var reader = new CompatReader(bytes, null);
        reader.ReadValue(ref value);
        check(before, value!);
    }

    // ---- 配列と List ----

    [Fact]
    public void Array_IsReusedOnlyWhenLengthMatches()
    {
        Read<OverwriteItem?[]>([Item(1), null], () => [Item(8, 8), Item(9, 9)], (before, after) =>
        {
            Assert.Same(before, after);
            Assert.Equal((1, "t1", 8), (after[0]!.X, after[0]!.Text, after[0]!.Note)); // 要素も使い回す
            Assert.Null(after[1]);
        });
        Read<OverwriteItem?[]>([Item(1)], () => [Item(8, 8), Item(9, 9)], (before, after) =>
        {
            Assert.NotSame(before, after);
            Assert.Equal((1, 0), (Assert.Single(after)!.X, after[0]!.Note));
            Assert.Equal(8, before[0]!.X);
        });
        Read<int[]>([1, 2], () => [8, 9], (before, after) => { Assert.Same(before, after); Assert.Equal([1, 2], after); });
        Read<int[]>([1, 2, 3], () => [8, 9], (before, after) => { Assert.Equal([8, 9], before); Assert.Equal([1, 2, 3], after); });
        Read<int?[]>([1, null], () => [8, 9], (before, after) => { Assert.Same(before, after); Assert.Equal([1, null], after); });
    }

    [Fact]
    public void MultiDimensionalArray_IsReusedOnlyWhenEveryLengthMatches()
    {
        Read(new[,] { { Item(1) }, { Item(2) } }, () => new[,] { { Item(8, 8) }, { Item(9, 9) } }, (before, after) =>
        {
            Assert.Same(before, after);
            Assert.Equal((1, 8, 2, 9), (after[0, 0].X, after[0, 0].Note, after[1, 0].X, after[1, 0].Note));
        });
        Read(new[,] { { 1, 2 } }, () => new[,] { { 8 }, { 9 } }, (before, after) => { Assert.NotSame(before, after); Assert.Equal(new[,] { { 1, 2 } }, after); });
        Read(new int[1, 1, 2] { { { 1, 2 } } }, () => new int[1, 1, 2], (before, after) => { Assert.Same(before, after); Assert.Equal(2, after[0, 0, 1]); });
        Read(new int[1, 1, 1, 2] { { { { 1, 2 } } } }, () => new int[1, 1, 1, 2], (before, after) => { Assert.Same(before, after); Assert.Equal(2, after[0, 0, 0, 1]); });
    }

    /// <summary>件数が違えば重なる位置の要素を使い回し、同じなら空にしてから読む(MemoryPack の動き)。</summary>
    [Theory]
    [InlineData(0, 2, 0)]
    [InlineData(1, 2, 1)]
    [InlineData(3, 2, 2)]
    [InlineData(2, 2, 0)]
    public void List_IsReused(int count, int existing, int reusedElements)
    {
        Read(Enumerable.Range(0, count).Select(i => Item(i)).ToList(), () => Enumerable.Range(0, existing).Select(i => Item(8, 8)).ToList(), (before, after) =>
        {
            Assert.Same(before, after);
            Assert.Equal(Enumerable.Range(0, count), after.Select(v => v.X));
            Assert.Equal(reusedElements, after.Count(v => v.Note == 8));
        });
        Read(Enumerable.Range(0, count).ToList(), () => Enumerable.Repeat(9, existing).ToList(),
            (before, after) => { Assert.Same(before, after); Assert.Equal(Enumerable.Range(0, count), after); });
        Read(Enumerable.Range(0, count).Select(i => (int?)i).ToList(), () => Enumerable.Repeat<int?>(9, existing).ToList(),
            (before, after) => { Assert.Same(before, after); Assert.Equal(Enumerable.Range(0, count).Select(i => (int?)i), after); });
    }

    // ---- ほかのコレクション ----

    [Fact]
    public void OtherCollections_AreClearedAndRefilled()
    {
        Refills<Stack<int>>(new([1, 2, 3]), () => new([9]));
        Refills<Queue<int>>(new([1, 2, 3]), () => new([9]));
        Refills<LinkedList<int>>(new([1, 2, 3]), () => new([9]));
        Refills<HashSet<int>>([1, 2, 3], () => [9]);
        Refills<SortedSet<int>>([1, 2, 3], () => [9]);
        Refills<Collection<int>>([1, 2, 3], () => [9]);
        Refills<ObservableCollection<int>>([1, 2, 3], () => [9]);
        Refills<ConcurrentQueue<int>>(new([1, 2, 3]), () => new([9]));
        Refills<ConcurrentStack<int>>(new([1, 2, 3]), () => new([9]));
        Refills<Dictionary<string, int>>(new() { ["a"] = 1 }, () => new() { ["a"] = 9, ["b"] = 9 });
        Refills<SortedDictionary<string, int>>(new() { ["a"] = 1 }, () => new() { ["a"] = 9, ["b"] = 9 });
        Refills<SortedDictionary<int, int>>(new() { [1] = 1 }, () => new() { [1] = 9, [2] = 9 });
        Refills<SortedList<string, int>>(new() { ["a"] = 1 }, () => new() { ["a"] = 9, ["b"] = 9 });
        Refills<ConcurrentDictionary<string, int>>(new([new("a", 1)]), () => new([new("a", 9), new("b", 9)]));

        Read(new ConcurrentBag<int> { 1, 2 }, () => new() { 9 }, (before, after) => { Assert.Same(before, after); Assert.Equal([1, 2], after.Order()); });
        Read(new StringBuilder("abc"), () => new("xyz9"), (before, after) => { Assert.Same(before, after); Assert.Equal("abc", after.ToString()); });
        Read(new PriorityQueue<string, int>([("b", 2), ("a", 1)]), () => new([("z", 0)]), (before, after) =>
        {
            Assert.Same(before, after);
            Assert.Equal((2, "a"), (after.Count, after.Peek()));
        });

        static void Refills<T>(T source, Func<T> existing) where T : class, IEnumerable
            => Read(source, existing, (before, after) => { Assert.Same(before, after); Assert.Equal(source, after); });
    }

    [Fact]
    public void Comparer_IsKept()
    {
        Read(new Dictionary<string, int> { ["a"] = 1 }, () => new(StringComparer.OrdinalIgnoreCase) { ["Z"] = 9 },
            (_, after) => { Assert.Equal(1, after["A"]); Assert.Single(after); });
        Read(new SortedSet<int> { 1, 2 }, () => new(Comparer<int>.Create((a, b) => b - a)), (_, after) => Assert.Equal([2, 1], after));
    }

    [Fact]
    public void ReadOnlyAndInterfaceCollections_AreCreatedAgain()
    {
        Creates(new ReadOnlyCollection<int>([1]), () => new([9]));
        Creates<IList<int>>([1], () => new List<int> { 9 });
        Creates<IReadOnlyList<int>>([1], () => new List<int> { 9 });
        Creates(new BitArray([true]), () => new([false]));
        Creates(new OverwriteCollection { 1 }, () => [9]);
        Creates("a", () => "b");
        Creates(new Version(1, 2), () => new(3, 4));

        static void Creates<T>(T source, Func<T> existing) where T : class
            => Read(source, existing, (before, after) => { Assert.NotSame(before, after); Assert.Equal(source, after); });
    }

    // ---- 生成した型 ----

    [Fact]
    public void Class_IsFilledTogetherWithItsMembers()
    {
        var source = new OverwriteHolder
        {
            X = 1, Text = "a", Item = Item(2), List = [Item(3), Item(4)], Array = [Item(5)], Numbers = [6], Map = new() { ["k"] = 7 },
            Struct = new() { X = 8, Item = Item(9) }, Union = new OverwriteUnionA { X = 10, Item = Item(11) },
        };
        Read(source, () => new OverwriteHolder
        {
            X = 9, Item = Item(9, 1), List = [Item(9, 2)], Array = [Item(9, 3)], Numbers = [9], Map = new() { ["z"] = 9 },
            Struct = new() { X = 9, Item = Item(9, 4) }, Union = new OverwriteUnionA { Item = Item(9, 5) }, Note = 6,
        }, (before, after) =>
        {
            Assert.Same(before, after);
            Assert.Equal((1, "a", 6), (after.X, after.Text, after.Note));
            Assert.Equal((2, 1), (after.Item!.X, after.Item.Note));
            Assert.Equal([(3, 2), (4, 0)], after.List!.Select(v => (v.X, v.Note)));
            Assert.Equal((5, 3), (after.Array![0].X, after.Array[0].Note));
            Assert.Equal([6], after.Numbers!);
            Assert.Equal(7, Assert.Single(after.Map!).Value);
            Assert.Equal((8, 9, 0), (after.Struct.X, after.Struct.Item!.X, after.Struct.Item.Note)); // 構造体は作り直す
            var union = Assert.IsType<OverwriteUnionA>(after.Union);
            Assert.Equal((10, 11, 5), (union.X, union.Item!.X, union.Item.Note));
        });
    }

    /// <summary>使い回すメンバーは、読む前にあったインスタンスそのもの。</summary>
    [Fact]
    public void Class_KeepsMemberInstances()
    {
        byte[] bytes = CompatSerializer.Serialize(new OverwriteHolder { Item = Item(1), List = [Item(2)], Array = [Item(3)], Numbers = [4], Map = new() { ["k"] = 5 } });
        OverwriteHolder? value = new() { Item = Item(9), List = [], Array = [Item(9)], Numbers = [9], Map = [] };
        object[] before = [value.Item!, value.List!, value.Array!, value.Array![0], value.Numbers!, value.Map!];
        CompatSerializer.Deserialize(bytes, ref value);
        object[] after = [value!.Item!, value.List!, value.Array!, value.Array![0], value.Numbers!, value.Map!];
        Assert.All(before.Zip(after), pair => Assert.Same(pair.First, pair.Second));
    }

    [Fact]
    public void NullData_ClearsTheReference()
    {
        Read<OverwriteHolder?>(null, () => new() { X = 9 }, (before, after) => { Assert.Null(after); Assert.Equal(9, before!.X); });
        Read<List<int>?>(null, () => [9], (before, after) => { Assert.Null(after); Assert.Equal([9], before!); });
        Read<int[]?>(null, () => [9], (_, after) => Assert.Null(after));
        Read(new OverwriteHolder { X = 1 }, () => new() { Item = Item(9), List = [Item(9)], Numbers = [9] },
            (before, after) => { Assert.Same(before, after); Assert.Null(after.Item); Assert.Null(after.List); Assert.Null(after.Numbers); });
    }

    [Fact]
    public void Union_IsReusedOnlyWhenTypeMatches()
    {
        Read<IOverwriteUnion>(new OverwriteUnionA { X = 1 }, () => new OverwriteUnionA { X = 9 },
            (before, after) => { Assert.Same(before, after); Assert.Equal(1, ((OverwriteUnionA)after).X); });
        Read<IOverwriteUnion>(new OverwriteUnionA { X = 1 }, () => new OverwriteUnionB { Text = "z" },
            (before, after) => { Assert.Equal(1, ((OverwriteUnionA)after).X); Assert.Equal("z", ((OverwriteUnionB)before).Text); });
    }

    [Fact]
    public void InitAndRequiredMembers_KeepTheirValues()
        => Read(new OverwriteInit { X = 1, Item = Item(2), Needed = 3 }, () => new OverwriteInit { X = 9, Item = Item(9, 9), Needed = 9 }, (before, after) =>
        {
            Assert.Same(before, after);
            Assert.Equal((1, 9), (after.X, after.Needed));
            Assert.Equal((2, 9), (after.Item!.X, after.Item.Note)); // 代入はしないが、そのインスタンスへは読む
        });

    [Fact]
    public void ConstructorType_IsCreatedAgainWithReusedMembers()
        => Read(new OverwriteRecord(1, Item(2)), () => new OverwriteRecord(9, Item(9, 9)), (before, after) =>
        {
            Assert.NotSame(before, after);
            Assert.Same(before.Item, after.Item);
            Assert.Equal((1, 2, 9), (after.X, after.Item!.X, after.Item.Note));
        });

    [Fact]
    public void CircularReference_IsRestoredOnExistingInstances()
    {
        var source = new OverwriteNode { X = 1 };
        source.Next = new OverwriteNode { X = 2, Next = source };
        Read(source, () => new OverwriteNode { X = 8, Next = new() { X = 9 } }, (before, after) =>
        {
            Assert.Same(before, after);
            Assert.Equal((1, 2), (after.X, after.Next!.X));
            Assert.Same(after, after.Next.Next);
        });
    }

    [Fact]
    public void InstanceCallback_SeesExistingInstance()
    {
        Assert.Equal(["before 8", "after 1", "before 9"], Run(new() { A = new() { X = 1 } }, new() { A = new() { X = 8 }, B = new() { X = 9 } }));
        Assert.Equal(["after 1"], Run(new() { A = new() { X = 1 } }, new()));

        static string[] Run(OverwriteCallbackHolder source, OverwriteCallbackHolder? existing)
        {
            byte[] bytes = CompatSerializer.Serialize(source);
            StructCallbackLog.Entries.Clear();
            CompatSerializer.Deserialize(bytes, ref existing);
            Assert.Null(existing!.B);
            return [.. StructCallbackLog.Entries];
        }
    }

    // ---- 対象外と誤り ----

    [Fact]
    public void NativePackableClass_IsNotSupported()
    {
        OverwriteNative? root = new() { X = 9 };
        byte[] bytes = CompatSerializer.Serialize(new OverwriteNative { X = 1 });
        Assert.Throws<FeatureNotSupportedException>(() => CompatSerializer.Deserialize(bytes, ref root));

        byte[] holder = CompatSerializer.Serialize(new OverwriteNativeHolder { Native = new() { X = 1 } });
        OverwriteNativeHolder? value = new() { Native = new() };
        Assert.Throws<FeatureNotSupportedException>(() => CompatSerializer.Deserialize(holder, ref value));

        value = new();
        CompatSerializer.Deserialize(holder, ref value);
        Assert.Equal(1, value!.Native!.X);
    }

    [Fact]
    public void ExistingValueOfAnotherType_Throws()
    {
        byte[] bytes = CompatSerializer.Serialize(Item(1));
        object? value = "text";
        Assert.Throws<InvalidCastException>(() => CompatSerializer.Deserialize(typeof(OverwriteItem), bytes, ref value));
        Assert.Equal("text", value);
    }

    [Fact]
    public void TruncatedData_Throws()
    {
        byte[] bytes = CompatSerializer.Serialize(new OverwriteHolder { X = 1, Text = "abc", Item = Item(2), List = [Item(3)], Numbers = [4, 5], Map = new() { ["k"] = 6 } });
        for (int length = 0; length < bytes.Length; length++)
        {
            OverwriteHolder? value = new() { Item = Item(9), List = [Item(9)], Numbers = [9, 9], Map = [] };
            Assert.Throws<CompatException>(() => CompatSerializer.Deserialize(bytes.AsSpan(0, length), ref value));
        }
    }
}
