using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ApexPack.BenchmarkGui.Services;
using Upstream.Runner;

namespace ApexPack.BenchmarkGui;

internal sealed class BrowserUpstreamComparisonService : IUpstreamComparisonService
{
    public bool CanExecute => false;

    public string? RepositoryRoot => null;

    public string StatusHint =>
        "ブラウザー (WebAssembly) 環境では外部 dotnet テストプロセスを起動できません。「結果を開く」から保存済みの upstream_report.json を読み込んで閲覧・絞り込みできます。";

    public Task<LoadedComparisonReport?> TryLoadDefaultReportAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<LoadedComparisonReport?>(null);

    public Task<ComparisonReport> ExecuteAsync(
        bool build,
        bool timing,
        IProgress<UpstreamComparison.Progress> progress,
        CancellationToken cancellationToken = default)
        => throw new PlatformNotSupportedException("Browser WebAssembly では Upstream テストプロセスの実行はサポートされません。Desktop 版で実行してください。");

    public ComparisonReport ParseReportJson(string json)
        => JsonSerializer.Deserialize(json, UpstreamJsonContext.Default.ComparisonReport)
           ?? throw new InvalidDataException("比較結果 JSON を読み取れませんでした。");

    public string SerializeReportJson(ComparisonReport report)
        => JsonSerializer.Serialize(report, UpstreamJsonContext.Default.ComparisonReport);
}
