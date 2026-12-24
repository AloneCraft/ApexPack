using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Xunit;

namespace ApexPack.Tests;

public interface IInitialUnion
{
}

[Packable]
public partial class InitialUnionA : IInitialUnion
{
    public int Value { get; set; }
}

[Packable]
public partial class InitialUnionB : IInitialUnion
{
    public int Value { get; set; }
}

[Packable]
public partial class InitialUnionC : IInitialUnion
{
    public int Value { get; set; }
}

[Packable]
public partial class InitialUnionD : IInitialUnion
{
    public int Value { get; set; }
}

/// <summary>型引数の組み合わせで、多数の具象型を用意するための型。</summary>
[Packable]
public partial class InitialUnionMany<T1, T2> : IInitialUnion
{
    public int Value { get; set; }
}

/// <summary>
/// 不変条件: <see cref="DynamicUnionFormatter{T}"/> の初期登録は、空の状態から先頭の組より順に
/// <see cref="DynamicUnionFormatter{T}.Add"/> した場合と、結果も例外も同じになる。
/// </summary>
public class DynamicUnionInitialRegistrationTests
{
    private static readonly Type A = typeof(InitialUnionA);
    private static readonly Type B = typeof(InitialUnionB);
    private static readonly Type C = typeof(InitialUnionC);
    private static readonly Type D = typeof(InitialUnionD);

    private static DynamicUnionFormatter<IInitialUnion> Create(params (ushort Tag, Type Type)[] cases) => new(cases);

    /// <summary>タグの見出し(CompactUInt(タグ + 1))。</summary>
    private static byte[] Header(ushort tag)
    {
        uint value = (uint)tag + 1;
        if (value <= 0xFC) return new[] { (byte)value };
        if (value <= 0xFFFF) return new byte[] { 0xFD, (byte)value, (byte)(value >> 8) };
        return new byte[] { 0xFE, (byte)value, (byte)(value >> 8), (byte)(value >> 16), (byte)(value >> 24) };
    }

    private static byte[] Write(DynamicUnionFormatter<IInitialUnion> formatter, Type type)
    {
        var value = (IInitialUnion)Activator.CreateInstance(type)!;
        type.GetProperty("Value")!.SetValue(value, 0x01020304);
        return formatter.SerializeToArray(in value);
    }

    /// <summary>タグの見出しに、値が 0 の本体(null でない印の 1 と int)を続けて読む。</summary>
    private static Type ReadType(DynamicUnionFormatter<IInitialUnion> formatter, ushort tag)
        => formatter.Deserialize(Header(tag).Concat(new byte[] { 1, 0, 0, 0, 0 }).ToArray(), out _).GetType();

    /// <summary>型がこのタグで書かれ、このタグが同じ型に読めることを確かめる。</summary>
    private static void AssertRegistered(DynamicUnionFormatter<IInitialUnion> formatter, ushort tag, Type type)
    {
        Assert.Equal(Header(tag).Concat(new byte[] { 1, 4, 3, 2, 1 }).ToArray(), Write(formatter, type));
        Assert.Equal(type, ReadType(formatter, tag));
    }

    private static void AssertTypeUnregistered(DynamicUnionFormatter<IInitialUnion> formatter, Type type)
        => Assert.Throws<InvalidOperationException>(() => Write(formatter, type));

    private static void AssertTagUnregistered(DynamicUnionFormatter<IInitialUnion> formatter, ushort tag)
        => Assert.Throws<InvalidOperationException>(() => ReadType(formatter, tag));

    private static string NotAssignable(Type type) => $"{type} is not assignable to {typeof(IInitialUnion)}.";

    private static string Duplicate(ushort tag) => $"Union tag {tag} is already registered.";

    [Fact]
    public void NullArray_ThrowsNullReferenceException()
        => Assert.Throws<NullReferenceException>(() => new DynamicUnionFormatter<IInitialUnion>(null!));

    [Fact]
    public void EmptyArray_StartsWithNoCases_AndAcceptsAdd()
    {
        foreach (var formatter in new[] { new DynamicUnionFormatter<IInitialUnion>(), Create(Array.Empty<(ushort, Type)>()) })
        {
            AssertTypeUnregistered(formatter, A);
            AssertTagUnregistered(formatter, 0);
            Assert.False(formatter.Remove(A));
            Assert.Equal(new byte[] { 0 }, formatter.SerializeToArray(null!));

            formatter.Add(0, A);
            AssertRegistered(formatter, 0, A);
        }

        // 空の対応表は共有されるので、ほかのインスタンスの登録が見えないことも確かめる
        AssertTypeUnregistered(new DynamicUnionFormatter<IInitialUnion>(), A);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(251)]   // 見出しが 1 バイトに収まる最大のタグ
    [InlineData(252)]
    [InlineData(1023)]  // タグを配列で引く最大のタグ
    [InlineData(1024)]
    [InlineData(65535)]
    public void SingleCase_IsRegistered(int tag)
    {
        var formatter = Create(((ushort)tag, A));
        AssertRegistered(formatter, (ushort)tag, A);
        AssertTypeUnregistered(formatter, B);
        AssertTagUnregistered(formatter, (ushort)(tag ^ 1));
    }

    [Theory]
    [InlineData(16, 0)]
    [InlineData(1024, 0)]
    [InlineData(1024, 1)]     // 最大のタグだけ配列の上限を超える
    [InlineData(1024, 64512)] // 最大のタグが 65535
    public void ManyCases_AreAllRegistered(int count, int firstTag)
    {
        var types = ManyTypes(count);
        var formatter = Create(types.Select((type, i) => ((ushort)(firstTag + i), type)).ToArray());
        for (int i = 0; i < count; i++) AssertRegistered(formatter, (ushort)(firstTag + i), types[i]);
    }

    [Fact]
    public void SameType_MovesToTheLastTag_AndReleasesThePreviousTag()
    {
        var formatter = Create((0, A), (1, B), (2, A), (3, A));
        AssertRegistered(formatter, 3, A);
        AssertRegistered(formatter, 1, B);
        AssertTagUnregistered(formatter, 0);
        AssertTagUnregistered(formatter, 2);

        // 1 回外せば、以前の登録も残らない
        Assert.True(formatter.Remove(A));
        AssertTypeUnregistered(formatter, A);
        Assert.False(formatter.Remove(A));
    }

    [Fact]
    public void ReleasedTag_CanBeReusedByALaterCase()
    {
        var formatter = Create((0, A), (1, A), (0, B), (2, B), (0, A), (1, C));
        AssertRegistered(formatter, 0, A);
        AssertRegistered(formatter, 1, C);
        AssertRegistered(formatter, 2, B);
    }

    [Fact]
    public void SameTypeWithTheSameTag_IsADuplicate()
    {
        Assert.Equal(Duplicate(7), Assert.Throws<ArgumentException>(() => Create((7, A), (7, A))).Message);

        // タグを外したあとなら、同じ型と同じタグの組をもう一度渡せる
        AssertRegistered(Create((7, A), (8, A), (7, A)), 7, A);
    }

    [Fact]
    public void FirstInvalidCase_DecidesTheException()
    {
        // それぞれの不正な組が先頭側にあるとき、後ろの不正な組は見ない
        AssertNullType(() => Create((0, A), (1, null!), (2, typeof(string)), (0, B)));
        AssertMessage(NotAssignable(typeof(string)), () => Create((0, A), (1, typeof(string)), (2, null!), (0, B)));
        AssertMessage(Duplicate(0), () => Create((0, A), (0, B), (1, null!), (2, typeof(string))));

        // 1 つの組の中では、null、代入の可否、タグの重複の順に調べる
        AssertNullType(() => Create((0, A), (0, null!)));
        AssertMessage(NotAssignable(typeof(string)), () => Create((0, A), (0, typeof(string))));

        // 1 件だけの場合
        AssertNullType(() => Create((0, null!)));
        AssertMessage(NotAssignable(typeof(string)), () => Create((0, typeof(string))));

        static void AssertNullType(Action action)
            => Assert.Equal("type", Assert.Throws<ArgumentNullException>(action).ParamName);

        static void AssertMessage(string expected, Action action)
            => Assert.Equal(expected, Assert.Throws<ArgumentException>(action).Message);
    }

    [Fact]
    public void InputArray_CanBeChangedAfterRegistration()
    {
        var cases = new (ushort, Type)[] { (0, A), (1, B) };
        var formatter = Create(cases);
        cases[0] = (5, C);
        AssertRegistered(formatter, 0, A);
        AssertTypeUnregistered(formatter, C);
    }

    /// <summary>不正な組と重複を混ぜた多数の並びで、空の状態から順に Add した場合と比べる。</summary>
    [Fact]
    public void InitialRegistration_MatchesAddingInOrder()
    {
        // open generic と TypeDelegator は、代入の検査を通ったあと、具象型ごとの処理を作るところで失敗する
        var validTypes = new[] { A, B, C, D, typeof(InitialUnionMany<int, int>) };
        var invalidTypes = new Type?[] { null, typeof(string), typeof(InitialUnionMany<,>), new TypeDelegator(A) };
        var tags = new ushort[] { 0, 1, 2, 3, 4, 5, 6, 1023, 1024, 65535 };
        var random = new Random(15);
        int succeeded = 0, failed = 0, replaced = 0;

        for (int n = 0; n < 5000; n++)
        {
            var cases = new (ushort Tag, Type Type)[random.Next(0, 9)];
            for (int i = 0; i < cases.Length; i++)
            {
                var type = random.Next(24) == 0 ? invalidTypes[random.Next(invalidTypes.Length)] : validTypes[random.Next(validTypes.Length)];
                cases[i] = (tags[random.Next(tags.Length)], type!);
            }

            var expected = Capture(() => AddInOrder(cases), out var expectedFormatter);
            var actual = Capture(() => Create(cases), out var actualFormatter);
            Assert.Equal(expected, actual);
            if (expectedFormatter is null)
            {
                failed++;
                continue;
            }

            succeeded++;
            if (cases.Select(c => c.Type).Distinct().Count() < cases.Length) replaced++;
            Assert.Equal(Describe(expectedFormatter, validTypes, tags), Describe(actualFormatter!, validTypes, tags));

            // 初期登録のあとの Add と Remove も同じ結果になる
            foreach (var type in validTypes)
            {
                ushort tag = tags[random.Next(tags.Length)];
                if (random.Next(2) == 0)
                {
                    Assert.Equal(expectedFormatter.Remove(type), actualFormatter!.Remove(type));
                }
                else
                {
                    Assert.Equal(
                        Capture(() => { expectedFormatter.Add(tag, type); return expectedFormatter; }, out _),
                        Capture(() => { actualFormatter!.Add(tag, type); return actualFormatter; }, out _));
                }
            }
            Assert.Equal(Describe(expectedFormatter, validTypes, tags), Describe(actualFormatter!, validTypes, tags));
        }

        // 比較が一方の結果に偏っていないこと
        Assert.True(succeeded > 500 && failed > 500 && replaced > 100, $"{succeeded}, {failed}, {replaced}");
    }

    private static DynamicUnionFormatter<IInitialUnion> AddInOrder((ushort Tag, Type Type)[] cases)
    {
        var formatter = new DynamicUnionFormatter<IInitialUnion>();
        foreach (var (tag, type) in cases) formatter.Add(tag, type);
        return formatter;
    }

    /// <summary>例外の種類と文面(成功なら空文字列)。</summary>
    private static string Capture(Func<DynamicUnionFormatter<IInitialUnion>> create, out DynamicUnionFormatter<IInitialUnion>? formatter)
    {
        try
        {
            formatter = create();
            return "";
        }
        catch (Exception error)
        {
            formatter = null;
            return $"{error.GetType()}: {error.Message}";
        }
    }

    /// <summary>型ごとに書いたバイト列と、タグごとに読んだ型を並べる。</summary>
    private static string Describe(DynamicUnionFormatter<IInitialUnion> formatter, Type[] types, ushort[] tags)
    {
        var lines = new List<string>();
        foreach (var type in types)
        {
            try { lines.Add($"{type}: {Convert.ToHexString(Write(formatter, type))}"); }
            catch (InvalidOperationException error) { lines.Add(error.Message); }
        }
        foreach (var tag in tags)
        {
            try { lines.Add($"{tag}: {ReadType(formatter, tag)}"); }
            catch (InvalidOperationException error) { lines.Add(error.Message); }
        }
        return string.Join("\n", lines);
    }

    private static Type[] ManyTypes(int count)
    {
        var arguments = new[]
        {
            typeof(bool), typeof(byte), typeof(sbyte), typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long),
            typeof(ulong), typeof(float), typeof(double), typeof(decimal), typeof(char), typeof(string), typeof(Guid), typeof(DateTime),
        };
        arguments = arguments.Concat(arguments.Select(type => type.MakeArrayType())).ToArray();
        var types = new Type[count];
        for (int i = 0; i < count; i++)
        {
            types[i] = typeof(InitialUnionMany<,>).MakeGenericType(arguments[i / arguments.Length], arguments[i % arguments.Length]);
        }
        return types;
    }
}

/// <summary>
/// 不変条件: 初期登録で渡したプラグインの型は、<see cref="DynamicUnionFormatter{T}.Remove"/> で外せば、
/// フォーマッタが生きたままでも解放できる。
/// </summary>
[Collection(nameof(UnloadabilityTests))] // GC を強制するので、ほかの解放の試験と並列にしない
public class DynamicUnionInitialRegistrationUnloadTests
{
    private sealed class PluginContext : AssemblyLoadContext
    {
        public PluginContext() : base("ApexPackInitialUnionUnloadTest", isCollectible: true) { }

        protected override Assembly? Load(AssemblyName assemblyName) => null;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RegisterAndUnload(int caseCount, bool remove, out DynamicUnionFormatter<object> formatter)
    {
        var context = new PluginContext();
        var assembly = context.LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, "plugin", "ApexPack.Tests.Plugin.dll"));
        var child = assembly.GetType("ApexPack.Tests.Plugin.PluginChild", throwOnError: true)!;
        var dynamicCase = assembly.GetType("ApexPack.Tests.Plugin.PluginDynamicCase", throwOnError: true)!;

        // 複数件の場合は、置き換えで外れる登録も含める
        formatter = caseCount == 1
            ? new DynamicUnionFormatter<object>((0, child))
            : new DynamicUnionFormatter<object>((0, child), (1, dynamicCase), (2, child), (0, typeof(InitialUnionA)));

        object value = Activator.CreateInstance(child)!;
        Assert.IsType(child, formatter.Deserialize(formatter.SerializeToArray(in value), out _));

        if (remove)
        {
            Assert.True(formatter.Remove(child));
            Assert.Equal(caseCount != 1, formatter.Remove(dynamicCase));
        }
        context.Unload();
        return new WeakReference(context);
    }

    private static bool WaitForUnload(WeakReference reference)
    {
        for (int i = 0; i < 20 && reference.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        return !reference.IsAlive;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void RemovedPluginTypes_AreReleased_WhileTheFormatterIsAlive(int caseCount)
    {
        var reference = RegisterAndUnload(caseCount, remove: true, out var formatter);
        Assert.True(WaitForUnload(reference), "The initial registration kept a reference to a removed plugin type.");
        GC.KeepAlive(formatter);
    }

    [Fact]
    public void NegativeControl_RegisteredPluginType_PreventsUnload()
    {
        var reference = RegisterAndUnload(4, remove: false, out var formatter);
        Assert.False(WaitForUnload(reference), "The leak detector failed to observe a registered plugin type.");
        GC.KeepAlive(formatter);
    }
}
