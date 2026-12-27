extern alias Compat;

using System.Globalization;
using System.Text.RegularExpressions;
using ApexPack.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace ApexPack.Tests;

/// <summary>1つの型の出力の中で、ビットのメンバーとコールバックの分類を使い回しても、生成コードが変わらないことを確かめる。</summary>
public class GeneratorSharedEmissionTests
{
    /// <summary>ビットを使うメンバーが64ビットの語をまたいでも、それぞれ1回だけ、宣言順のビットに入ること。</summary>
    [Theory]
    [InlineData("struct", 0)]
    [InlineData("struct", 1)]
    [InlineData("struct", 64)]
    [InlineData("struct", 65)]
    [InlineData("struct", 256)]
    [InlineData("class", 0)]
    [InlineData("class", 1)]
    [InlineData("class", 64)]
    [InlineData("class", 65)]
    [InlineData("class", 256)]
    public void MaskWords_ContainEveryBitMemberOnce(string kind, int count)
    {
        // ビットを使わないメンバーを間に挟み、メンバーの番号とビットの番号をずらす
        var members = Enumerable.Range(0, count).Select(i => (i % 3) switch
        {
            0 => $"public bool M{i}; public string S{i};",
            1 => $"public int? M{i}; public int F{i};",
            _ => $"public string? M{i};",
        });
        string text = Generate($$"""
            #nullable enable
            [ApexPack.Packable] public partial {{kind}} C { public int Head; public string Text; {{string.Join("\n", members)}} }
            """)["C.ApexPack.g.cs"];

        // クラスにマスクがあるときは、ビット0が「非 null」の印になる
        int marker = kind == "class" && count > 0 ? 1 : 0;
        var words = Regex.Matches(text, @"ulong __mask(\d+) = (.*);").Select(m => m.Groups[2].Value)
            .Where(value => !value.Contains("__p")).ToList(); // 書込側だけを見る
        Assert.Equal((count + marker + 63) / 64, words.Count);

        // 書込の順番(ローカル変数の番号)ではなく、変数がどのメンバーかで照合する
        var memberOf = Regex.Matches(text, @"var (__m\d+) = value\.(\w+);").ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
        var actual = new List<(string Member, int Bit)>();
        for (int word = 0; word < words.Count; word++)
        {
            Assert.Equal(word == 0 && marker == 1, words[word].StartsWith("1UL", StringComparison.Ordinal));
            foreach (Match term in Regex.Matches(words[word], @"\(\((__m\d+)[^)]*\) \? (\d+)UL : 0UL\)"))
            {
                ulong bit = ulong.Parse(term.Groups[2].Value, CultureInfo.InvariantCulture);
                Assert.True(ulong.IsPow2(bit));
                actual.Add((memberOf[term.Groups[1].Value], word * 64 + (int)ulong.TrailingZeroCount(bit)));
            }
        }
        Assert.Equal(Enumerable.Range(0, count).Select(i => ($"M{i}", i + marker)), actual);
    }

    /// <summary>互換層のコールバック用の塊は、writer / reader を受け取るコールバックがある段階にだけ、読み書き両方へ出ること。</summary>
    [Theory]
    [InlineData("", false, false)]
    [InlineData("[MemoryPackOnSerializing] void A() {} [MemoryPackOnDeserialized] void B() {}", false, false)]
    [InlineData("[MemoryPackOnSerializing] static void A<T>(ref MemoryPackWriter<T> w, ref C v) where T : class, System.Buffers.IBufferWriter<byte> {}", true, false)]
    [InlineData("[MemoryPackOnDeserializing] static void A(ref MemoryPackReader r, ref C v) {}", true, false)]
    [InlineData("[MemoryPackOnSerialized] static void A<T>(ref MemoryPackWriter<T> w, ref C v) where T : class, System.Buffers.IBufferWriter<byte> {}", false, true)]
    [InlineData("[MemoryPackOnDeserialized] static void A(ref MemoryPackReader r, ref C v) {}", false, true)]
    [InlineData("[MemoryPackOnSerializing] void A() {} [MemoryPackOnDeserializing] static void B(ref MemoryPackReader r, ref C v) {} [MemoryPackOnDeserialized] static void D(ref MemoryPackReader r, ref C v) {}", true, true)]
    public void CompatCallbackBlobs_AppearOnlyInTheirStage(string callbacks, bool pre, bool post)
    {
        // 固定長のメンバーだけの構造体は別の出力経路を通るので、string を含める
        foreach (var (kind, entries) in new[] { ("class", 2), ("struct", 1) })
        {
            string text = Generate($$"""
                using MemoryPack;
                [MemoryPackable] public partial {{kind}} C { public int X { get; set; } public string S { get; set; } {{callbacks}} }
                """)["C.ApexPack.g.cs"];
            Assert.Equal(callbacks.Length > 0, text.Contains("__ApexCoreSerializeWithTracker"));
            // クラスは通常と非 null の2つの入口、構造体は1つの入口を持つ。
            // 既存の値へ読む入口も同じ数だけ持つ。構造体は、読込前のコールバックが値を受け取るときだけ
            int over = kind == "class" || callbacks.Contains("[MemoryPackOnDeserializing] static") ? entries : 0;
            Assert.Equal(over, Regex.Count(text, "public static C ApexReadOver(NonNull)?<"));
            Assert.Equal(pre ? entries : 0, Regex.Count(text, "var __preBuffer = "));
            Assert.Equal(pre ? entries + over : 0, Regex.Count(text, "var __pre = new global::MemoryPack.MemoryPackReader"));
            Assert.Equal(post ? entries : 0, Regex.Count(text, "var __postBuffer = "));
            Assert.Equal(post ? entries + over : 0, Regex.Count(text, "var __post = new global::MemoryPack.MemoryPackReader"));
        }
    }

    private static Dictionary<string, string> Generate(string source)
    {
        string[] paths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var references = paths.Where(p => Path.GetFileName(p) is "System.Private.CoreLib.dll" or "System.Runtime.dll" or "System.Memory.dll")
            .Append(typeof(PackableAttribute).Assembly.Location)
            .Append(typeof(Compat::MemoryPack.MemoryPackableAttribute).Assembly.Location)
            .Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("Fixture", [CSharpSyntaxTree.ParseText(source, path: "Model.cs")], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var result = CSharpGeneratorDriver.Create(new ApexPackGenerator().AsSourceGenerator()).RunGenerators(compilation).GetRunResult();
        Assert.Empty(result.Diagnostics);
        return result.Results.Single().GeneratedSources.ToDictionary(s => s.HintName, s => s.SourceText.ToString());
    }
}
