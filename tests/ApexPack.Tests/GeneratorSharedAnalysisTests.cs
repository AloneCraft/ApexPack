using System.Collections;
using System.Reflection;
using ApexPack.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace ApexPack.Tests;

/// <summary>1回の解析の中で型名と属性の照合結果を使い回しても、出力・診断・差分更新が変わらないことを確かめる。</summary>
public class GeneratorSharedAnalysisTests
{
    /// <summary>同じ型のメンバーを2つ並べても、2つ目(控えた名前を使う側)の型名と読み書きの方法が、1つだけのときと同じになること。</summary>
    [Theory]
    [InlineData("int")]
    [InlineData("string?")]
    [InlineData("System.Guid")]
    [InlineData("System.Guid?")]
    [InlineData("System.Collections.Generic.List<string>")]
    [InlineData("System.Collections.Generic.List<string?>?")]
    [InlineData("System.Collections.Generic.Dictionary<string, (int A, System.Guid B)>")]
    [InlineData("Leaf")]
    [InlineData("Leaf?[]")]
    [InlineData("Point?")]
    public void RepeatedMemberTypes_AreAnalyzedTheSameWay(string type)
    {
        string source = $$"""
            #nullable enable
            [ApexPack.Packable] public partial class Leaf { public int X; }
            [ApexPack.Packable] public partial struct Point { public int X; public int Y; }
            [ApexPack.Packable] public partial class Once { public {{type}} V { get; set; } = default!; public int Tail { get; set; } }
            [ApexPack.Packable] public partial class Twice { public {{type}} V { get; set; } = default!; public {{type}} W { get; set; } = default!; public int Tail { get; set; } }
            """;
        var driver = Fresh().RunGenerators(Compile(source));
        Assert.Empty(driver.GetRunResult().Diagnostics);
        var once = Members("Once");
        var twice = Members("Twice");
        Assert.Equal(["V", "Tail"], once.Select(m => m.Name));
        Assert.Equal(["V", "W", "Tail"], twice.Select(m => m.Name));
        Assert.NotEmpty(once[0].Analysis);
        Assert.Equal(once[0].Analysis, twice[0].Analysis);
        Assert.Equal(once[0].Analysis, twice[1].Analysis);

        // メンバーの名前・順番・ビット位置のほかは、すべて型から決まる
        List<(string Name, string Analysis)> Members(string model)
        {
            var (_, value) = Models(driver).Single(m => m.Hint == model + ".ApexPack.g.cs");
            return ((IEnumerable)Field(value, "Members")!).Cast<object>().Select(m => ((string)Field(m, "Name")!,
                string.Join("\n", m.GetType().GetFields().Where(f => f.Name is not ("Name" or "Order" or "Bit"))
                    .Select(f => $"{f.Name}={f.GetValue(m)}")))).ToList();
        }
        static object? Field(object target, string name) => target.GetType().GetField(name)!.GetValue(target);
    }

    [Fact]
    public void RepeatedUnresolvedTypes_ReportEveryMember()
    {
        const string source = """
            public class Unknown {}
            public struct Raw { public int A; public long B; }
            [ApexPack.Packable] public partial class C
            {
                public Unknown A;
                public Raw B;
                public Unknown D;
                public Raw E;
                public System.Collections.Generic.List<Unknown> F;
            }
            """;
        var diagnostics = Fresh().RunGenerators(Compile(source)).GetRunResult().Diagnostics;
        Assert.Equal(
            [("APX003", 4, "Unknown"), ("APX004", 5, "Raw"), ("APX003", 6, "Unknown"), ("APX004", 7, "Raw"), ("APX003", 8, "Unknown")],
            diagnostics.Select(d => (d.Id, d.Location.GetLineSpan().StartLinePosition.Line,
                d.GetMessage().Contains("'global::Unknown'") ? "Unknown" : d.GetMessage().Contains("'global::Raw'") ? "Raw" : d.GetMessage())));
    }

    /// <summary>型名の末尾だけが同じ属性(別の名前空間、入れ子、ジェネリック)は ApexPack の属性として扱わない。</summary>
    [Fact]
    public void LookalikeAttributes_AreIgnored()
    {
        const string members = """
            {
                {0} public int A { get; set; }
                {1} public int B { get; set; }
                {2} private int C { get; set; }
            }
            """;
        const string attributes = """
            namespace Other { public class IgnoreAttribute : System.Attribute {} public class OrderAttribute(int order) : System.Attribute {} }
            namespace Deep.ApexPack { public class IgnoreAttribute : System.Attribute {} }
            public static class Holder { public class IncludeAttribute : System.Attribute {} }
            namespace Generic { public class IgnoreAttribute<T> : System.Attribute {} }
            """;
        string Build(string a, string b, string c) => "[ApexPack.Packable] public partial class C\n"
            + members.Replace("{0}", a).Replace("{1}", b).Replace("{2}", c) + attributes;

        var plain = Fresh().RunGenerators(Compile(Build("", "", "")));
        var lookalike = Fresh().RunGenerators(Compile(Build(
            "[Other.Ignore, Other.Order(1)]", "[Deep.ApexPack.Ignore, Generic.Ignore<int>]", "[Holder.Include]")));
        Assert.Empty(lookalike.GetRunResult().Diagnostics);
        Assert.Equal(Sources(plain), Sources(lookalike));

        var real = Fresh().RunGenerators(Compile(Build("[ApexPack.Order(2)]", "[ApexPack.Ignore]", "[ApexPack.Include, ApexPack.Order(1)]")));
        var text = Sources(real)["C.ApexPack.g.cs"];
        Assert.True(text.IndexOf("value.C", StringComparison.Ordinal) < text.IndexOf("value.A", StringComparison.Ordinal));
        Assert.DoesNotContain("value.B", text);
    }

    [Fact]
    public void UnrelatedEdit_ReusesEveryModel_AndModelsHoldNoSymbols()
    {
        var models = Enumerable.Range(0, 100).Select(i => Tree($"S{i}.cs", $$"""
            #nullable enable
            [ApexPack.Packable] public partial class S{{i}}
            {
                [ApexPack.Order(1)] public int Id { get; set; }
                [ApexPack.Order(0)] public string? Name { get; set; }
                [ApexPack.Order(2)] public System.Collections.Generic.List<int> Items { get; set; } = null!;
                [ApexPack.OnSerializing] void Before() {}
            }
            """)).ToArray();
        var other = Tree("Other.cs", "class Other {}");
        var compilation = Compile([other, .. models]);
        var driver = Fresh().RunGenerators(compilation);
        var before = Sources(driver);
        Assert.Equal(101, before.Count);

        driver = driver.RunGenerators(compilation.ReplaceSyntaxTree(other, Tree("Other.cs", "class Other { int x; }")));
        Assert.Equal(before, Sources(driver));
        var outputs = ModelSteps(driver).ToList();
        Assert.Equal(100, outputs.Count);
        Assert.All(outputs, o => Assert.True(o.Reason is IncrementalStepRunReason.Unchanged or IncrementalStepRunReason.Cached));

        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var output in outputs) AssertNoRoslynObjects(output.Value, "model", visited);
        Assert.True(visited.Count > 100);
    }

    private static void AssertNoRoslynObjects(object? value, string path, HashSet<object> visited)
    {
        if (value is null or string || value.GetType().IsPrimitive || value.GetType().IsEnum || !visited.Add(value)) return;
        Assert.False(value is ISymbol or Compilation or SyntaxNode or SyntaxTree or SemanticModel or AttributeData, $"{path}: {value.GetType()}");
        if (value is IEnumerable items)
        {
            foreach (var item in items) AssertNoRoslynObjects(item, path + "[]", visited);
            return;
        }
        foreach (var field in value.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            AssertNoRoslynObjects(field.GetValue(value), $"{path}.{field.Name}", visited);
        }
    }

    private static IEnumerable<(object Value, IncrementalStepRunReason Reason)> ModelSteps(GeneratorDriver driver)
        => driver.GetRunResult().Results.Single().TrackedSteps["ApexPack.TypeModel"].SelectMany(s => s.Outputs);

    private static IEnumerable<(string Hint, object Model)> Models(GeneratorDriver driver)
        => ModelSteps(driver).Select(o => (System.Runtime.CompilerServices.ITuple)o.Value).Select(o => ((string)o[0]!, o[1]!));

    private static SyntaxTree Tree(string name, string text) => CSharpSyntaxTree.ParseText(text, path: name);

    private static CSharpCompilation Compile(string source) => Compile([Tree("Model.cs", source)]);

    private static CSharpCompilation Compile(SyntaxTree[] trees)
    {
        string[] paths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var references = paths
            .Where(p => Path.GetFileName(p) is "System.Private.CoreLib.dll" or "System.Runtime.dll" or "System.Collections.dll")
            .Append(typeof(PackableAttribute).Assembly.Location).Select(p => MetadataReference.CreateFromFile(p));
        return CSharpCompilation.Create("Fixture", trees, references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static GeneratorDriver Fresh() => CSharpGeneratorDriver.Create(
        [new ApexPackGenerator().AsSourceGenerator()], driverOptions: new GeneratorDriverOptions(default, true));

    private static SortedDictionary<string, string> Sources(GeneratorDriver driver)
        => new(driver.GetRunResult().Results.Single().GeneratedSources.ToDictionary(s => s.HintName, s => s.SourceText.ToString()));
}
