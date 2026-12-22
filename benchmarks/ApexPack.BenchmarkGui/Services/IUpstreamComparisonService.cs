using System;
using System.Threading;
using System.Threading.Tasks;
using Upstream.Runner;

namespace ApexPack.BenchmarkGui.Services;

public sealed record LoadedComparisonReport(string SourceLabel, ComparisonReport Report);

public interface IUpstreamComparisonService
{
    bool CanExecute { get; }

    /// <summary>実行の前にテストをビルドできるか(ブラウザー版はビルド済みのテストを一緒に配る)。</summary>
    bool CanBuild { get; }

    /// <summary>実行や表示の前に知らせること。なければ null。</summary>
    string? Notice { get; }

    /// <summary>実行が終わったときの、結果の保存についての案内。</summary>
    string CompletionNote { get; }

    string? RepositoryRoot { get; }
    string StatusHint { get; }

    Task<LoadedComparisonReport?> TryLoadDefaultReportAsync(CancellationToken cancellationToken = default);
    Task<ComparisonReport> ExecuteAsync(bool build, bool timing, IProgress<UpstreamComparison.Progress> progress, CancellationToken cancellationToken = default);
    ComparisonReport ParseReportJson(string json);
    string SerializeReportJson(ComparisonReport report);
}
