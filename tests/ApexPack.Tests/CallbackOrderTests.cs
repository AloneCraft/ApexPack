extern alias Compat;

using System.Buffers;
using ApexPack.Tests.CompatModels;
using Xunit;
using CompatProvider = Compat::MemoryPack.MemoryPackFormatterProvider;
using CompatReader = Compat::MemoryPack.MemoryPackReader;
using CompatSerializer = Compat::MemoryPack.MemoryPackSerializer;

namespace ApexPack.Tests;

/// <summary>不変条件: MemoryPack 互換の型の中のコールバックは宣言順に呼び、保存する並びはコールバックのない型と同じにする。</summary>
public class CallbackOrderTests
{
    [Fact]
    public void NestedCallbacks_RunInDeclarationOrderWithoutChangingBytes()
    {
        Check(new()
        {
            Text = "あ", A = new() { X = 1, Text = "a" }, B = new() { X = 2 }, Number = 3, C = new() { X = 4 }, D = [new() { X = 5 }, new() { X = 6 }],
            Flag = true, E = new() { X = 7 }, F = new() { X = 8 }, G = new() { X = 9 }, Tail = "z",
        }, "v1 f2 f4 v5 v6 f7 f8 v9");
        Check(new(), "v0 f0 f0");
        Check(new() { E = new() { X = 7 }, Tail = "z" }, "v0 f0 f7 f0");
        // 一時領域を伸ばす大きさ
        Check(new() { Text = new string('x', 5000), A = new() { X = 1, Text = new string('あ', 100_000) }, F = new() { X = 8 }, Tail = new string('y', 70_000) }, "v1 f0 f8");

        static void Check(CompatOrderHolder value, string order)
        {
            byte[] expected = CompatSerializer.Serialize(new CompatPlainOrderHolder
            {
                Text = value.Text, A = Plain(value.A), B = value.B is { } b ? new() { X = b.X } : null, Number = value.Number, C = new() { X = value.C.X },
                D = value.D?.Select(Plain).ToArray(), Flag = value.Flag, E = value.E is { } e ? new() { X = e.X } : null, F = new() { X = value.F.X },
                G = value.G is { } g ? Plain(g) : null, Tail = value.Tail,
            });
            byte[] bytes = [];
            Assert.Equal(order, Record(() => bytes = CompatSerializer.Serialize(value)));
            Assert.Equal(expected, bytes);
            var destination = new ArrayBufferWriter<byte>();
            Assert.Equal(order, Record(() => CompatSerializer.Serialize(destination, value)));
            Assert.Equal(expected, destination.WrittenSpan.ToArray());
            Assert.Equal(expected.Concat(expected), CompatSerializer.Serialize((value, value)));

            CompatOrderHolder read = null!;
            Assert.Equal(order, Record(() => read = CompatSerializer.Deserialize<CompatOrderHolder>(bytes)!));
            Assert.Equal(expected, CompatSerializer.Serialize(read));
            // 分かれた入力。先に読んだ固定長の領域を、ほかのメンバーを読んだ後で使えること
            byte[][] parts = bytes.Length > 1000 ? [bytes[..100], bytes[100..]] : [.. bytes.Select(b => new[] { b })];
            Assert.Equal(order, Record(() => read = new CompatReader(Segments.Create(parts), null).ReadValue<CompatOrderHolder>()!));
            Assert.Equal(expected, CompatSerializer.Serialize(read));
        }

        static CompatPlainVariable Plain(CompatOrderVariable value) => new() { X = value.X, Text = value.Text };
    }

    [Fact]
    public void OtherShapes_RunInDeclarationOrder()
    {
        Check(new CompatOrderGeneric<CompatOrderFixed> { A = new() { X = 1 }, B = new() { X = 2 }, C = new() { X = 3 } }, "f1 f2 f3");
        Check(new CompatOrderGeneric<CompatOrderVariable> { A = new() { X = 1 }, B = new() { X = 2 }, C = new() { X = 3 } }, "v1 f2 v3");
        Check(new CompatOrderGeneric<int> { A = 1, B = new() { X = 2 }, C = 3 }, "f2");
        Check(new CompatOrderRecord(new() { X = 1 }, new() { X = 2 }, new() { X = 3 }), "v1 f2 v3");
        Assert.Equal<byte>([2, 0, 0, 0, 1, 0, 0, 0, 3, 0, 0, 0],
            CompatSerializer.Serialize(new CompatOrderGeneric<CompatOrderFixed> { A = new() { X = 1 }, B = new() { X = 2 }, C = new() { X = 3 } }));

        static void Check<T>(T value, string order)
        {
            byte[] bytes = [];
            Assert.Equal(order, Record(() => bytes = CompatSerializer.Serialize(value)));
            T? read = default;
            Assert.Equal(order, Record(() => read = CompatSerializer.Deserialize<T>(bytes)));
            Assert.Equal(value, read);
        }
    }

    // ---- 手書きのフォーマッタ ----

    static CallbackOrderTests()
    {
        CompatProvider.Register(new CompatHandWrittenStructFormatter());
        CompatProvider.Register(new CompatHandWrittenClassFormatter());
    }

    [Fact]
    public void HandWrittenFormatter_ChangesSourceLikeCallbacks()
    {
        var root = new CompatHandWrittenStruct { X = 1 };
        CompatSerializer.Serialize(in root);
        Assert.Equal(11, root.X);

        CompatHandWrittenStruct[] array = [new() { X = 1 }];
        CompatSerializer.Serialize(array);
        Assert.Equal(11, array[0].X);

        List<CompatHandWrittenClass> list = [new() { X = 1 }];
        CompatSerializer.Serialize(list);
        Assert.Equal(11, list[0].X);

        var holder = new CompatHandWrittenHolder { Struct = new() { X = 1 }, Class = new() { X = 1 }, Tuple = (0, new() { X = 1 }), Property = new() { X = 1 } };
        var read = CompatSerializer.Deserialize<CompatHandWrittenHolder>(CompatSerializer.Serialize(in holder));
        Assert.Equal((11, 11, 11, 1), (holder.Struct.X, holder.Class.X, holder.Tuple.Item2.X, holder.Property.X));
        Assert.Equal((11, 11, 11, 11), (read.Struct.X, read.Class!.X, read.Tuple.Item2.X, read.Property.X));
    }

    [Fact]
    public void HandWrittenFormatter_DoesNotChangeCopiedElements()
    {
        Check(new CompatHandWrittenStruct { X = 1 }, v => v.X);
        Check(new CompatHandWrittenClass { X = 1 }, v => v.X);
        Check((0, new CompatHandWrittenStruct { X = 1 }), v => v.Item2.X);
        Check(new CompatHandWrittenHolder { Struct = new() { X = 1 } }, v => v.Struct.X);

        static void Check<T>(T value, Func<T, int> number)
        {
            T[,] array = { { value } };
            Assert.Equal(11, number(CompatSerializer.Deserialize<T[,]>(CompatSerializer.Serialize(array))![0, 0]));
            Assert.Equal(1, number(array[0, 0]));
            var list = new SortedList<int, T> { [1] = value };
            Assert.Equal(11, number(CompatSerializer.Deserialize<SortedList<int, T>>(CompatSerializer.Serialize(list))![1]));
            Assert.Equal(1, number(list[1]));
        }
    }

    [Fact]
    public void HandWrittenFormatter_ReceivesExistingStruct()
    {
        byte[] bytes = CompatSerializer.Serialize(new CompatHandWrittenStruct { X = 1 });
        var value = new CompatHandWrittenStruct { X = 9, Note = "n" };
        object? box = value;
        Assert.Equal("9/n 9/n 9/n", Record(() =>
        {
            Assert.Equal(4, CompatSerializer.Deserialize(typeof(CompatHandWrittenStruct), bytes, ref box));
            var viaReader = value;
            new CompatReader(bytes, null).ReadValue(ref viaReader);
            Assert.Equal((11, "n"), (viaReader.X, viaReader.Note));
            Assert.Equal(4, CompatSerializer.Deserialize(bytes, ref value));
        }));
        Assert.Equal((11, "n"), (value.X, value.Note));
        Assert.Equal(value, box);
        Assert.Equal("0/", Record(() => CompatSerializer.Deserialize<CompatHandWrittenStruct>(bytes)));
    }

    private static string Record(Action action)
    {
        StructCallbackLog.Entries.Clear();
        action();
        return string.Join(" ", StructCallbackLog.Entries);
    }
}
