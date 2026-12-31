extern alias Compat;

using System.Buffers;
using ApexPack.Tests.CompatModels;
using Xunit;
using CompatException = Compat::MemoryPack.MemoryPackSerializationException;
using CompatReader = Compat::MemoryPack.MemoryPackReader;
using CompatSerializer = Compat::MemoryPack.MemoryPackSerializer;

namespace ApexPack.Tests;

/// <summary>不変条件: MemoryPack 互換の型のコールバックが変えた値・渡された値・投げた例外は、MemoryPack と同じように扱う。</summary>
public class CallbackValueTests
{
    private static CompatChangingStruct Changing(int x) => new() { X = x };

    // ---- 書込: 元の値 ----

    [Fact]
    public void Write_ChangesCallersVariableAndFields()
    {
        var value = new CompatChangingHolder
        {
            Field = Changing(1), Fixed = new() { X = 1 }, Class = new() { X = 1 }, Tuple = (1, Changing(1)), Nullable = Changing(1), Property = Changing(1),
        };
        var read = CompatSerializer.Deserialize<CompatChangingHolder>(CompatSerializer.Serialize(in value));

        Assert.Equal((1011, 11, 11, 1011), (value.Field.X, value.Fixed.X, value.Class.X, value.Tuple.Item2.X));
        Assert.Equal((1, 1), (value.Nullable!.Value.X, value.Property.X)); // MemoryPack も写してから書く
        Assert.Equal((11, 11, 11, 11, 11, 11),
            (read.Field.X, read.Fixed.X, read.Class!.X, read.Tuple.Item2.X, read.Nullable!.Value.X, read.Property.X));

        CompatReplacingClass? root = null;
        CompatSerializer.Serialize(in root);
        Assert.Equal(10, root!.X);
    }

    [Fact]
    public void Write_ChangesArrayListAndTupleElements()
    {
        CompatChangingStruct[] array = [Changing(1), Changing(2)];
        CompatSerializer.Serialize(array);
        Assert.Equal([1011, 1012], array.Select(v => v.X));

        List<CompatChangingStruct> list = [Changing(1)];
        CompatSerializer.Serialize(list);
        Assert.Equal(1011, list[0].X);

        CompatReplacingClass?[] classes = [new() { X = 1 }, null];
        CompatSerializer.Serialize(classes);
        Assert.Equal([11, 10], classes.Select(v => v!.X));

        var pair = (Changing(1), 5, new CompatReplacingClass { X = 1 });
        CompatSerializer.Serialize(in pair);
        Assert.Equal((1011, 11), (pair.Item1.X, pair.Item3.X));

        var eight = (1, 2, 3, 4, 5, 6, 7, Changing(1));
        CompatSerializer.Serialize(in eight);
        Assert.Equal(1011, eight.Item8.X);
    }

    /// <summary>多次元配列と SortedList は、MemoryPack も要素を写してから書くので、元の値は変わらない。</summary>
    [Fact]
    public void Write_DoesNotChangeMultiDimensionalArrayAndSortedList()
    {
        Check(Changing(1), v => v.X);
        Check(new CompatChangingFixedStruct { X = 1 }, v => v.X);
        Check(new CompatReplacingClass { X = 1 }, v => v.X);
        Check((1, Changing(1)), v => v.Item2.X);
        Check(new CompatGenericHolder<CompatChangingStruct> { Item = Changing(1) }, v => v.Item.X);
        Check(new CompatGenericHolder<(int, CompatChangingFixedStruct)> { Item = (1, new() { X = 1 }) }, v => v.Item.Item2.X);

        static void Check<T>(T value, Func<T, int> number)
        {
            T[,] two = { { value, value } };
            var read = CompatSerializer.Deserialize<T[,]>(CompatSerializer.Serialize(two))!;
            Assert.Equal((1, 1, 11, 11), (number(two[0, 0]), number(two[0, 1]), number(read[0, 0]), number(read[0, 1])));

            T[,,,] four = { { { { value } } } };
            Assert.Equal(11, number(CompatSerializer.Deserialize<T[,,,]>(CompatSerializer.Serialize(four))![0, 0, 0, 0]));
            Assert.Equal(1, number(four[0, 0, 0, 0]));

            var list = new SortedList<int, T> { [1] = value };
            Assert.Equal(11, number(CompatSerializer.Deserialize<SortedList<int, T>>(CompatSerializer.Serialize(list))![1]));
            Assert.Equal(1, number(list[1]));
        }
    }

    // ---- 読込: 既存の構造体 ----

    /// <summary>既存の値は読込前のコールバックに渡すだけで、結果には残さない。一番外側の値だけに渡す。</summary>
    [Fact]
    public void Read_PassesExistingStructToCallback()
    {
        Check(Changing(1), new() { X = 9, Note = 8 }, "9/8", v => (v.X, v.Note) == (11, 0));
        Check(new CompatChangingFixedStruct { X = 1 }, new() { X = 9, Note = "n" }, "9/n", v => (v.X, v.Note) == (11, null));
        Check(new CompatGenericHolder<CompatChangingStruct> { Item = Changing(1) }, new() { Item = Changing(9) }, "0/0", v => v.Item.X == 11);

        static void Check<T>(T stored, T existing, string seen, Func<T, bool> verify) where T : struct
        {
            byte[] bytes = CompatSerializer.Serialize(stored);
            Verify((ref T value) => CompatSerializer.Deserialize(bytes, ref value));
            Verify((ref T value) => CompatSerializer.Deserialize(Segments.Create(bytes[..1], bytes[1..]), ref value));
            Verify((ref T value) =>
            {
                object? box = value;
                int consumed = CompatSerializer.Deserialize(typeof(T), bytes, ref box);
                value = (T)box!;
                return consumed;
            });
            Verify((ref T value) =>
            {
                var reader = new CompatReader(bytes, null);
                reader.ReadValue(ref value);
                return reader.Consumed;
            });

            void Verify(Read<T> read)
            {
                T value = existing;
                StructCallbackLog.Entries.Clear();
                Assert.Equal(bytes.Length, read(ref value));
                Assert.Equal([seen], StructCallbackLog.Entries);
                Assert.True(verify(value));
            }
        }
    }

    private delegate int Read<T>(ref T value);

    [Fact]
    public void Read_KeepsExistingStructWhenInputIsBroken()
    {
        byte[] bytes = CompatSerializer.Serialize(new CompatChangingStruct { X = 1, Text = "abc" });
        var value = Changing(9);
        Assert.Throws<CompatException>(() => CompatSerializer.Deserialize(bytes.AsSpan(0, bytes.Length - 1), ref value));
        Assert.Equal(9, value.X);
        object? box = value;
        Assert.Throws<CompatException>(() => CompatSerializer.Deserialize(typeof(CompatChangingStruct), bytes.AsSpan(0, bytes.Length - 1), ref box));
        Assert.Equal(9, ((CompatChangingStruct)box!).X);
    }

    // ---- 読込: コールバックが入れたインスタンス ----

    [Fact]
    public void Read_FillsInstanceSetByCallback()
    {
        byte[] bytes = CompatSerializer.Serialize(new CompatPooledClass { X = 1, Text = "a", Kept = 2, Items = [3], Child = new() { X = 4 } });
        var instance = new CompatPooledClass { X = 9, Text = "z", Kept = 9, Note = 9 };
        CompatPooledClass.Next = instance;
        var read = CompatSerializer.Deserialize<CompatPooledClass>(bytes)!;
        Assert.Same(instance, read);
        Assert.Equal((1, "a", 4), (read.X, read.Text, read.Child!.X));
        Assert.Equal([3], read.Items!);
        Assert.Equal((9, 9), (read.Kept, read.Note)); // init のメンバーと対象外のメンバーは、元の値のまま(MemoryPack と同じ)

        CompatPooledClass.Next = instance;
        Assert.Null(CompatSerializer.Deserialize<CompatPooledClass>(CompatSerializer.Serialize<CompatPooledClass>(null)));

        CompatPooledClass.Next = new CompatPooledClass { X = 5 };
        var array = CompatSerializer.Deserialize<CompatPooledClass[]>(CompatSerializer.Serialize(new CompatPooledClass[] { new() { X = 1 }, new() { X = 2 } }))!;
        Assert.Equal([1, 2], array.Select(v => v.X));
    }

    [Fact]
    public void Read_OverwritesMembersOfInstanceSetByCallback()
    {
        byte[] bytes = CompatSerializer.Serialize(new CompatPooledClass { X = 1, Items = [3] });
        int[] items = [9];
        CompatPooledClass.Next = new CompatPooledClass { Items = items };
        Assert.Same(items, CompatSerializer.Deserialize<CompatPooledClass>(bytes)!.Items);
        Assert.Equal([3], items);
    }

    [Fact]
    public void Read_RecreatesInstanceWithConstructorParameters()
    {
        byte[] bytes = CompatSerializer.Serialize(new CompatPooledConstructorClass(1));
        var instance = CompatPooledConstructorClass.Next = new CompatPooledConstructorClass(9);
        var read = CompatSerializer.Deserialize<CompatPooledConstructorClass>(bytes)!;
        CompatPooledConstructorClass.Next = null;
        Assert.NotSame(instance, read);
        Assert.Equal((1, 9), (read.X, instance.X));
    }

    [Fact]
    public void Read_FillsInstanceInCircularGraph()
    {
        var node = new CompatPooledNode { X = 1 };
        node.Link = new CompatPooledNode { X = 2, Link = node };
        byte[] bytes = CompatSerializer.Serialize(node);
        var instance = CompatPooledNode.NextNode = new CompatPooledNode { X = 9 };
        var read = CompatSerializer.Deserialize<CompatPooledNode>(bytes)!;
        Assert.Same(instance, read);
        Assert.Equal((1, 2), (read.X, read.Link!.X));
        Assert.Same(read, read.Link.Link);
    }

    // ---- 例外 ----

    [Fact]
    public void UserException_IsNotWrapped()
    {
        byte[] bytes = CompatSerializer.Serialize(new CompatThrowingClass());
        try
        {
            foreach (string stage in new[] { "OnSerializing", "getter", "OnSerialized" })
            {
                CompatThrowingClass.Stage = stage;
                Check(() => CompatSerializer.Serialize(new CompatThrowingClass()));
                Check(() => CompatSerializer.Serialize(new CompatThrowingClass[] { new() }));
                Check(() => CompatSerializer.Serialize(typeof(CompatThrowingClass), new CompatThrowingClass()));
                Check(() => CompatSerializer.Serialize(new ArrayBufferWriter<byte>(), new CompatThrowingClass()));
                Check(() => CompatSerializer.Serialize(typeof(CompatThrowingClass), new ArrayBufferWriter<byte>(), new CompatThrowingClass()));
            }
            foreach (string stage in new[] { "OnDeserializing", "setter", "OnDeserialized" })
            {
                CompatThrowingClass.Stage = stage;
                Check(() => CompatSerializer.Deserialize<CompatThrowingClass>(bytes));
                Check(() => CompatSerializer.Deserialize(typeof(CompatThrowingClass), bytes));
                Check(() => CompatSerializer.Deserialize<CompatThrowingClass>(Segments.Create(bytes[..1], bytes[1..])));
            }
        }
        finally
        {
            CompatThrowingClass.Stage = null;
        }

        static void Check(Action action) => Assert.Equal(CompatThrowingClass.Stage, Assert.Throws<InvalidOperationException>(action).Message);
    }

    /// <summary>ApexPack が投げた例外は、型が利用者の例外と同じでも、これまでどおり包む。</summary>
    [Fact]
    public void OwnException_IsWrapped()
    {
        Check<InvalidOperationException>(() => CompatSerializer.Deserialize<CompatThrowingClass>([]));
        Check<PackSecurityException>(() => CompatSerializer.Deserialize<string>([0xFF, 1]));
        Check<ArgumentOutOfRangeException>(() => CompatSerializer.Deserialize<DateTimeOffset>([.. Enumerable.Repeat((byte)0xFF, 10)]));
        Check<NotSupportedException>(() => CompatSerializer.Serialize(new Unregistered()));

        static void Check<T>(Action action) where T : Exception
            => Assert.IsType<T>(Assert.Throws<CompatException>(action).InnerException);
    }

    private sealed class Unregistered;
}
