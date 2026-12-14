using System;
using System.Threading;
using System.Threading.Tasks;
using Upstream.Runner;

namespace ApexPack.BenchmarkGui.Services;

public sealed record LoadedComparisonReport(string SourceLabel, ComparisonReport Report);

public interface IUpstreamComparisonService
{
    bool CanExecute { get; }
    string? RepositoryRoot { get; }
    string StatusHint { get; }

    Task<LoadedComparisonReport?> TryLoadDefaultReportAsync(CancellationToken cancellationToken = default);
    Task<ComparisonReport> ExecuteAsync(bool build, bool timing, IProgress<UpstreamComparison.Progress> progress, CancellationToken cancellationToken = default);
    ComparisonReport ParseReportJson(string json);
    string SerializeReportJson(ComparisonReport report);
}
