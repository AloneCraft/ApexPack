using ApexPack.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace ApexPack.Tests;

public class GeneratorAttributeDiagnosticTests
{
    [Theory]
    [InlineData("APX015", "[Packable] partial class C { [Ignore, Include] public int X; }", "Include")]
    [InlineData("APX015", "[Packable] partial class C { [Include, Ignore] private int X { get; set; } }", "Include")]
    [InlineData("APX016", "[Packable] partial class C { [Constructor] public C() {} [Constructor] public C(int x) {} }", "Constructor")]
    [InlineData("APX017", "[Packable] partial class C { [OnSerializing] void M(int x) {} }", "OnSerializing")]
    [InlineData("APX017", "[Packable] partial class C { [OnSerialized] static void M(int x) {} }", "OnSerialized")]
    [InlineData("APX017", "[Packable] partial class C { [OnDeserializing] static void M(int x) {} }", "OnDeserializing")]
    [InlineData("APX017", "[Packable] partial class C { [OnDeserialized] void M(int x) {} }", "OnDeserialized")]
    [InlineData("APX018", "[Packable(GenerateType = GenerateType.Collection), Union(0, typeof(Child))] partial interface C {} sealed class Child : C {}",
        "GenerateType = GenerateType.Collection")]
    [InlineData("APX018", "[Packable(GenerateType = GenerateType.Collection), Union(0, typeof(Child))] abstract partial class C {} sealed class Child : C {}",
        "GenerateType = GenerateType.Collection")]
    [InlineData("APX019", "[Packable, Union(0, typeof(string))] abstract partial class C {}", "typeof(string)")]
    [InlineData("APX019", "[Packable, Union(derivedType: typeof(Outsider), tag: 0)] partial interface C {} sealed class Outsider {}",
        "typeof(Outsider)")]
    [InlineData("APX019", "[Packable, Union(0, typeof(Outsider<>))] partial interface C<T> {} sealed class Outsider<T> {}",
        "typeof(Outsider<>)")]
    public void InvalidAttribute_ReportsErrorAtUserDeclaration(string expectedId, string declaration, string expectedSite)
    {
        string source = "using ApexPack;\n" + declaration;
        var tree = CSharpSyntaxTree.ParseText(source, path: "UserModel.cs");
        string[] platformPaths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var references = platformPaths.Where(path => Path.GetFileName(path) is "System.Private.CoreLib.dll" or "System.Runtime.dll")
            .Append(typeof(PackableAttribute).Assembly.Location)
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("ApexPackDiagnosticFixture", [tree], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new ApexPackGenerator().AsSourceGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var updated, out var diagnostics);

        var error = Assert.Single(diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        Assert.Equal(expectedId, error.Id);
        Assert.Same(tree, error.Location.SourceTree);
        var expectedSpan = new TextSpan(source.LastIndexOf(expectedSite, StringComparison.Ordinal), expectedSite.Length);
        Assert.Equal(expectedSpan, error.Location.SourceSpan);
        Assert.Empty(driver.GetRunResult().GeneratedTrees);
        Assert.DoesNotContain(updated.GetDiagnostics(), diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }
}
