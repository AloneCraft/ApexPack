using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ApexPack.BenchmarkGui.Services;
using Upstream.Runner;

namespace ApexPack.BenchmarkGui;

internal sealed class DesktopUpstreamComparisonService : IUpstreamComparisonService
{
    public string? RepositoryRoot { get; }

    public bool CanExecute => RepositoryRoot is not null;

    public bool CanBuild => CanExecute;

    public string? Notice => CanExecute ? null : StatusHint;

    public string CompletionNote => "結果を保存しました。";

    public string StatusHint => RepositoryRoot is not null
        ? "「ビルドして実行」で両側のテストを実行します(数分かかります)。"
        : "リポジトリ(ApexPack.slnx)が見つかりません。実行はできません。保存済みの結果は開けます。";

    public DesktopUpstreamComparisonService()
    {
        RepositoryRoot = UpstreamComparison.FindRepositoryRoot(AppContext.BaseDirectory)
            ?? UpstreamComparison.FindRepositoryRoot(Environment.CurrentDirectory);
    }

    public async Task<LoadedComparisonReport?> TryLoadDefaultReportAsync(CancellationToken cancellationToken = default)
    {
        if (RepositoryRoot is null)
        {
            return null;
        }

        string saved = GetDefaultReportPath(RepositoryRoot);
        if (!File.Exists(saved))
        {
            return null;
        }

        string json = await File.ReadAllTextAsync(saved, cancellationToken);
        return new LoadedComparisonReport(saved, ParseReportJson(json));
    }

    public async Task<ComparisonReport> ExecuteAsync(
        bool build,
        bool timing,
        IProgress<UpstreamComparison.Progress> progress,
        CancellationToken cancellationToken = default)
    {
        if (RepositoryRoot is null)
        {
            throw new InvalidOperationException("リポジトリルート (ApexPack.slnx) が見つかりません。");
        }

        var report = await Task.Run(async () =>
        {
            if (build)
            {
                await UpstreamComparison.BuildAsync(RepositoryRoot, progress, cancellationToken);
            }
            return await UpstreamComparison.RunAsync(RepositoryRoot, timing, null, progress, cancellationToken);
        }, cancellationToken);

        report.Save(GetDefaultReportPath(RepositoryRoot));
        return report;
    }

    public ComparisonReport ParseReportJson(string json)
        => JsonSerializer.Deserialize(json, UpstreamJsonContext.Default.ComparisonReport)
           ?? throw new InvalidDataException("比較結果 JSON を読み取れませんでした。");

    public string SerializeReportJson(ComparisonReport report)
        => JsonSerializer.Serialize(report, UpstreamJsonContext.Default.ComparisonReport);

    private static string GetDefaultReportPath(string root) => Path.Combine(root, "upstream_report.json");
}
