using ApexPack.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace ApexPack.Tests;

public class IncrementalGenerationTests
{
    [Fact]
    public void EditsReuseIndependentSourcesAndMatchCleanGeneration()
    {
        static SyntaxTree Tree(string name, string text) => CSharpSyntaxTree.ParseText(text, path: name);
        var child = Tree("Child.cs", "[ApexPack.ApexPackable] public partial struct Child { public int X; }");
        var parent = Tree("Parent.cs", "[ApexPack.ApexPackable] public partial class Parent { public Child Value; }");
        var other = Tree("Other.cs", "class Other {}");
        var stable = Tree("Stable.cs", "[ApexPack.ApexPackable] public partial class Stable { public int X; }");
        string[] paths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var references = paths.Where(p => Path.GetFileName(p) is "System.Private.CoreLib.dll" or "System.Runtime.dll")
            .Append(typeof(ApexPackableAttribute).Assembly.Location).Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("Fixture", [child, parent, other, stable], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        static GeneratorDriver Fresh() => CSharpGeneratorDriver.Create(
            [new ApexPackGenerator().AsSourceGenerator()], driverOptions: new GeneratorDriverOptions(default, true));
        var driver = Fresh().RunGenerators(compilation);
        var original = Sources(driver);

        void Update(CSharpCompilation next)
        {
            compilation = next;
            driver = driver.RunGenerators(compilation);
            var clean = Fresh().RunGenerators(compilation);
            Assert.Equal(Sources(clean), Sources(driver));
            Assert.Equal(clean.GetRunResult().Diagnostics.Select(d => d.ToString()),
                driver.GetRunResult().Diagnostics.Select(d => d.ToString()));
        }

        static SortedDictionary<string, string> Sources(GeneratorDriver d) =>
            new(d.GetRunResult().Results.Single().GeneratedSources.ToDictionary(s => s.HintName, s => s.SourceText.ToString()));

        Update(compilation.ReplaceSyntaxTree(other, Tree("Other.cs", "class Other { int x; }")));
        var steps = driver.GetRunResult().Results.Single().TrackedSteps["ApexPack.TypeModel"];
        Assert.Equal(3, steps.SelectMany(s => s.Outputs).Count());
        Assert.All(steps.SelectMany(s => s.Outputs), output =>
            Assert.True(output.Reason is IncrementalStepRunReason.Unchanged or IncrementalStepRunReason.Cached));

        var editedStable = Tree("Stable.cs", "[ApexPack.ApexPackable] public partial class Stable { public long X; }");
        Update(compilation.ReplaceSyntaxTree(stable, editedStable));
        steps = driver.GetRunResult().Results.Single().TrackedSteps["ApexPack.TypeModel"];
        Assert.Single(steps.SelectMany(s => s.Outputs), o => o.Reason == IncrementalStepRunReason.Modified);
        Assert.NotEqual(original["Stable.ApexPack.g.cs"], Sources(driver)["Stable.ApexPack.g.cs"]);
        Update(compilation.ReplaceSyntaxTree(editedStable, stable));

        var extension = Tree("Child.Partial.cs", "public partial struct Child { public long Extra; }");
        Update(compilation.AddSyntaxTrees(extension));
        Assert.NotEqual(original["Parent.ApexPack.g.cs"], Sources(driver)["Parent.ApexPack.g.cs"]);
        Assert.Equal(original["Stable.ApexPack.g.cs"], Sources(driver)["Stable.ApexPack.g.cs"]);
        Update(compilation.RemoveSyntaxTrees(extension, stable));
        Assert.DoesNotContain("Stable.ApexPack.g.cs", Sources(driver).Keys);

        var inheritance = Tree("Base.cs", "[ApexPack.ApexPackable] public partial class Base { public int A; }");
        var derived = Tree("Derived.cs", "[ApexPack.ApexPackable] public partial class Derived : Base { public int B; }");
        Update(compilation.AddSyntaxTrees(inheritance, derived));
        var initialDerived = Sources(driver)["Derived.ApexPack.g.cs"];
        Update(compilation.ReplaceSyntaxTree(inheritance,
            Tree("Base.cs", "[ApexPack.ApexPackable] public partial class Base { public long A; }")));
        Assert.NotEqual(initialDerived, Sources(driver)["Derived.ApexPack.g.cs"]);

        var union = Tree("Union.cs", "[ApexPack.ApexPackable, ApexPack.ApexUnion(0, typeof(Case))] public partial interface IUnion {}");
        var concrete = Tree("Case.cs", "[ApexPack.ApexPackable] public partial class Case : IUnion { public int X; }");
        Update(compilation.AddSyntaxTrees(union, concrete));
        Update(compilation.ReplaceSyntaxTree(concrete,
            Tree("Case.cs", "[ApexPack.ApexPackable] public partial class Case { public int X; }")));
        Assert.Contains(driver.GetRunResult().Diagnostics, d => d.Id == "APX019");
        Update(compilation.RemoveSyntaxTrees(union));

        var invalid = Tree("Invalid.cs", "[ApexPack.ApexPackable] class Invalid {}");
        Update(compilation.AddSyntaxTrees(invalid));
        Update(compilation.ReplaceSyntaxTree(invalid, Tree("Invalid.cs", "\n[ApexPack.ApexPackable] class Invalid {}")));
        Assert.Equal(1, Assert.Single(driver.GetRunResult().Diagnostics).Location.GetLineSpan().StartLinePosition.Line);
    }
}
