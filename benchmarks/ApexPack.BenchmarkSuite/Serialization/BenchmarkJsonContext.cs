using System.Text.Json.Serialization;
using ApexPack.BenchmarkSuite.Contracts;
using ApexPack.BenchmarkSuite.Security;

namespace ApexPack.BenchmarkSuite.Serialization;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(BenchmarkReport))]
[JsonSerializable(typeof(SecurityProbeReport))]
public sealed partial class BenchmarkJsonContext : JsonSerializerContext;
