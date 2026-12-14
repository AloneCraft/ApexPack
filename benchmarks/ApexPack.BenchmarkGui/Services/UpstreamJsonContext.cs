using System.Text.Json.Serialization;
using Upstream.Runner;

namespace ApexPack.BenchmarkGui.Services;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(ComparisonReport))]
internal sealed partial class UpstreamJsonContext : JsonSerializerContext;
