extern alias OnApexPack;
extern alias OnMemoryPack;

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ApexPack.BenchmarkGui.Services;
using Upstream.Harness;
using Upstream.Runner;
using ApexPackTests = OnApexPack::Upstream.Harness.HarnessProgram;
using MemoryPackTests = OnMemoryPack::Upstream.Harness.HarnessProgram;

namespace ApexPack.BenchmarkGui;

internal sealed class BrowserUpstreamComparisonService : IUpstreamComparisonService
{
    public bool CanExecute => true;

    public bool CanBuild => false;

    public string? Notice => StatusHint;

    public string CompletionNote => "残すときは「JSON 保存」を押してください。";

    public string? RepositoryRoot => null;

    public string StatusHint =>
        "「実行」を押すと、このブラウザーの中で両側のテストを動かします。2〜3 分(時間を測らなければ 1 分ほど)かかり、途中で画面が十数秒止まることがあります。別のタブに移ると遅くなるので、開いたままにしてください。時間は参考値です(PC 版とは傾向が違います)。";

    public Task<LoadedComparisonReport?> TryLoadDefaultReportAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<LoadedComparisonReport?>(null);

    /// <summary>
    /// ブラウザーでは時間を測らないテスト(判定とサイズは出す)。MemoryPack が ManyMembers 用に生成する Deserialize はとても長く、
    /// くり返し呼ぶと .NET 10 のインタープリターが最適化し直すときに内部エラー(transform.c の assertion)でプロセスごと落ちる。
    /// </summary>
    private const string UntimedTest = "GeneratorTest.ManyMemebrs";

    /// <summary>
    /// ApexPack 側をページごとに 1 回しか動かせないテスト。フォーマッタを登録するテストで、ApexPack は一度使った型の登録を固定する。
    /// Desktop は毎回別プロセスなので問題ないが、ブラウザーでは 2 回目から「使った後の差し替え」になり、判定が変わってしまう。
    /// </summary>
    private const string OncePerPageTest = "UnionTest.Dynamic";

    /// <summary><see cref="OncePerPageTest"/> の ApexPack 側の結果(計測つき)。ページを開いている間、使い回す。</summary>
    private HarnessRun? _oncePerPage;

    public async Task<ComparisonReport> ExecuteAsync(
        bool build,
        bool timing,
        IProgress<UpstreamComparison.Progress> progress,
        CancellationToken cancellationToken = default)
    {
        // 中止で結果を失うと二度と得られないので、ここだけは中止を受け付けない(1 テストだけなのですぐ終わる)
        _oncePerPage ??= UpstreamComparison.ParseRun(await ApexPackTests.RunToJsonAsync(static id => id == OncePerPageTest, true, null, CancellationToken.None));

        // まず全テストの判定だけを行う。MemoryPack → ApexPack の順に 1 つずつ動かすのは Desktop と同じ
        var memoryPack = await RunAsync(MemoryPackTests.RunToJsonAsync, "MemoryPack", null, false);
        var apexPack = await RunAsync(ApexPackTests.RunToJsonAsync, "ApexPack", null, false);
        Replace(apexPack, _oncePerPage);
        var report = Compare();
        if (!timing) return report;

        // 記録した呼び出しの大半は比較に使わない(対象外のテストの)もの。ブラウザーは遅いので、比べられるテストだけをもう一度動かして測る
        var measured = report.Rows.Where(static r => r.IsMeasured && r.Id != UntimedTest).Select(static r => r.Id).ToHashSet();
        Replace(memoryPack, await RunAsync(MemoryPackTests.RunToJsonAsync, "MemoryPack", measured.Contains, true));
        Replace(apexPack, await RunAsync(ApexPackTests.RunToJsonAsync, "ApexPack", id => id != OncePerPageTest && measured.Contains(id), true));
        report = Compare();
        foreach (var row in report.Rows.Where(static r => r.Id == UntimedTest))
        {
            row.Reason = "時間は測っていない(ブラウザー用の .NET の不具合で、くり返し呼ぶと全体が落ちるため)";
        }
        return report;

        ComparisonReport Compare()
        {
            var compared = UpstreamComparison.Compare(memoryPack, apexPack, timing);
            foreach (var row in compared.Rows.Where(static r => r.Verdict == Verdicts.BothFailed))
            {
                row.Reason = "ブラウザー用の .NET では、MemoryPack 側も合格しない(参考)";
            }
            return compared;
        }

        async Task<HarnessRun> RunAsync(RunTests run, string side, Func<string, bool>? include, bool measure)
            => UpstreamComparison.ParseRun(await run(
                include,
                measure,
                (done, total, message) => progress.Report(new UpstreamComparison.Progress(side, done, total, message)),
                cancellationToken));

        static void Replace(HarnessRun target, HarnessRun source)
        {
            var byId = source.Tests.ToDictionary(static t => t.Id);
            for (int i = 0; i < target.Tests.Count; i++)
            {
                if (byId.TryGetValue(target.Tests[i].Id, out var test)) target.Tests[i] = test;
            }
        }
    }

    private delegate Task<string> RunTests(Func<string, bool>? include, bool timing, Action<int, int, string>? progress, CancellationToken cancellationToken);

    public ComparisonReport ParseReportJson(string json)
        => JsonSerializer.Deserialize(json, UpstreamJsonContext.Default.ComparisonReport)
           ?? throw new InvalidDataException("比較結果 JSON を読み取れませんでした。");

    public string SerializeReportJson(ComparisonReport report)
        => JsonSerializer.Serialize(report, UpstreamJsonContext.Default.ComparisonReport);
}
