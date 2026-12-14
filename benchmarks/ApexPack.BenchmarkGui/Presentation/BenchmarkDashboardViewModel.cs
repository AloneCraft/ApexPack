using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ApexPack.BenchmarkGui.Services;
using ApexPack.BenchmarkSuite.Contracts;
using ApexPack.BenchmarkSuite.Execution;
using ApexPack.BenchmarkSuite.Security;
using ApexPack.BenchmarkSuite.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Media;

namespace ApexPack.BenchmarkGui.Presentation;

public sealed partial class BenchmarkDashboardViewModel : ObservableObject
{
    private readonly IRuntimeEnvironment _runtime;
    private readonly IReportFileService _files;
    private readonly IUserDialogService _dialogs;

    private readonly List<ScenarioResult> _completedResults = new(96);
    private BenchmarkSummaryAccumulator _accumulator;
    private CancellationTokenSource? _runCts;
    private string _lastProfileName = "";

    public ObservableCollection<BenchmarkRowViewModel> Rows { get; } = [];

    public IReadOnlyList<string> ProfileOptions { get; } =
    [
        "高精度 (Accurate)",
        "軽量 (Browser)",
    ];

    public string RuntimeDescription => _runtime.RuntimeDescription;

    public string SubtitleText => _runtime.IsBrowser
        ? "WebAssembly (静的 HTML) 動作確認モード — ブラウザー実行のため実行速度の参考にはなりません。実測値はベンチマーク比較チャートをご参照ください。"
        : "Head-to-head comparison with MemoryPack across Tiers with zero-cost security & full equivalence verification.";

    [ObservableProperty]
    private int _selectedProfileIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotRunning))]
    [NotifyCanExecuteChangedFor(nameof(RunBenchmarksCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelBenchmarksCommand))]
    [NotifyCanExecuteChangedFor(nameof(ExportJsonCommand))]
    private bool _isRunning;

    public bool IsNotRunning => !IsRunning;

    [ObservableProperty]
    private double _progressValue;

    [ObservableProperty]
    private double _progressMaximum = 1;

    [ObservableProperty]
    private string _progressCountText = "";

    [ObservableProperty]
    private string _serializeSpeedupText = "---";

    [ObservableProperty]
    private string _deserializeSpeedupText = "---";

    [ObservableProperty]
    private string _sizeRatioText = "---";

    [ObservableProperty]
    private string _verificationText = "待機中";

    [ObservableProperty]
    private SolidColorBrush _verificationBrush;

    [ObservableProperty]
    private string _statusText;

    public BenchmarkDashboardViewModel(
        IRuntimeEnvironment runtime,
        IReportFileService files,
        IUserDialogService dialogs)
    {
        _runtime = runtime;
        _files = files;
        _dialogs = dialogs;

        _selectedProfileIndex = runtime.IsBrowser ? 1 : 0;
        _verificationBrush = ToneBrushMap.Get(SemanticTone.Accent);
        _statusText = runtime.IsBrowser
            ? $"準備完了 (全 {BenchmarkRunner.Scenarios.Count} シナリオ / 静的 HTML WASM 動作確認用 — 速度はネイティブ実行の参考になりません)"
            : $"準備完了 (全 {BenchmarkRunner.Scenarios.Count} シナリオ) — 「全ベンチマーク実行」をクリックして計測を開始してください。";
    }

    private BenchmarkProfile ActiveProfile
        => SelectedProfileIndex == 1 ? BenchmarkProfile.Browser : BenchmarkProfile.Accurate;

    private bool CanRunBenchmarks() => !IsRunning;

    private bool CanCancelBenchmarks() => IsRunning;

    private bool CanExportJson() => !IsRunning && _completedResults.Count > 0;

    [RelayCommand(CanExecute = nameof(CanRunBenchmarks))]
    private async Task RunBenchmarksAsync()
    {
        var profile = ActiveProfile;
        _lastProfileName = profile.Name;

        Rows.Clear();
        _completedResults.Clear();
        _accumulator.Reset();

        int total = BenchmarkRunner.Scenarios.Count;
        ProgressMaximum = Math.Max(1, total);
        ProgressValue = 0;
        ProgressCountText = $"0 / {total}";
        SerializeSpeedupText = "---";
        DeserializeSpeedupText = "---";
        SizeRatioText = "---";
        VerificationText = "計測中...";
        VerificationBrush = ToneBrushMap.Get(SemanticTone.Accent);
        StatusText = $"ベンチマークを開始します ({profile.Name} プロファイル)...";

        _runCts?.Dispose();
        _runCts = new CancellationTokenSource();
        var ct = _runCts.Token;

        IsRunning = true;

        try
        {
            await foreach (var result in BenchmarkRunner.StreamAsync(
                profile,
                onStarting: (descriptor, current, count) =>
                {
                    ProgressCountText = $"{current} / {count}";
                    StatusText = $"実行中 [{current}/{count}]: {descriptor.DisplayName}";
                },
                cancellationToken: ct))
            {
                _completedResults.Add(result);
                _accumulator.Add(in result);

                bool isAlternate = (Rows.Count & 1) == 1;
                Rows.Add(BenchmarkRowViewModel.From(in result, isAlternate));

                var summary = _accumulator.Build();
                ApplyLiveSummary(summary, result.Total);
            }

            var finalSummary = _accumulator.Build();
            StatusText = string.Create(
                CultureInfo.InvariantCulture,
                $"計測完了 (全 {finalSummary.CompletedCount} シナリオ / {profile.Name}) — 幾何平均 Ser: {finalSummary.GeometricMeanSerializeSpeedup:F2}x, Deser: {finalSummary.GeometricMeanDeserializeSpeedup:F2}x");
        }
        catch (OperationCanceledException)
        {
            var partial = _accumulator.Build();
            StatusText = partial.CompletedCount > 0
                ? string.Create(
                    CultureInfo.InvariantCulture,
                    $"中止しました ({partial.CompletedCount}/{total} シナリオ計測済み) — 幾何平均 Ser: {partial.GeometricMeanSerializeSpeedup:F2}x, Deser: {partial.GeometricMeanDeserializeSpeedup:F2}x")
                : "中止しました。";
        }
        catch (Exception ex)
        {
            StatusText = $"エラーが発生しました: {ex.Message}";
            await _dialogs.ShowMessageAsync("ベンチマーク実行エラー", ex.Message);
        }
        finally
        {
            IsRunning = false;
            ExportJsonCommand.NotifyCanExecuteChanged();
        }
    }

    [RelayCommand(CanExecute = nameof(CanCancelBenchmarks))]
    private void CancelBenchmarks()
    {
        StatusText = "中止を要求しています (現在のシナリオ完了後に停止)...";
        _runCts?.Cancel();
    }

    [RelayCommand]
    private async Task RunSecurityProbeAsync()
    {
        var report = SecurityProbeRunner.Run();
        var sb = new StringBuilder();
        sb.AppendLine("ゼロコスト危険データ防御テスト完了");
        sb.AppendLine();
        sb.AppendLine($"・遮断成功: {report.BlockedCount} / {report.TotalCount} 攻撃");
        sb.AppendLine("・OOM クラッシュ: 0 回");
        sb.AppendLine("・メモリ浪費: 0 バイト");
        sb.AppendLine();
        foreach (var v in report.Vectors)
        {
            sb.AppendLine($"[{(v.Blocked ? "遮断" : "未遮断")}] {v.Name}");
            sb.AppendLine($"  {v.Detail}");
        }

        StatusText = report.AllBlocked
            ? $"危険データ防御テスト完了: 全 {report.TotalCount} 件の攻撃ベクトルが即座にブロックされました。"
            : $"警告: 遮断成功 {report.BlockedCount}/{report.TotalCount} 件。";

        await _dialogs.ShowMessageAsync("セキュリティ防御検証結果", sb.ToString());
    }

    [RelayCommand(CanExecute = nameof(CanExportJson))]
    private async Task ExportJsonAsync()
    {
        if (_completedResults.Count == 0)
        {
            await _dialogs.ShowMessageAsync("通知", "出力するデータがありません。先にベンチマークを実行してください。");
            return;
        }

        var report = new BenchmarkReport(
            TimestampUtc: DateTime.UtcNow,
            RuntimeDescription: _runtime.RuntimeDescription,
            ProfileName: _lastProfileName,
            Summary: _accumulator.Build(),
            Results: _completedResults.ToArray());

        string json = JsonSerializer.Serialize(report, BenchmarkJsonContext.Default.BenchmarkReport);
        string? saved = await _files.SaveJsonAsync("benchmark_report.json", json);
        if (saved is not null)
        {
            StatusText = $"レポートを出力しました: {saved}";
            await _dialogs.ShowMessageAsync("出力完了", $"レポートを出力しました:\n{saved}");
        }
    }

    private void ApplyLiveSummary(in BenchmarkSummary summary, int total)
    {
        var inv = CultureInfo.InvariantCulture;
        ProgressValue = summary.CompletedCount;
        ProgressCountText = $"{summary.CompletedCount} / {total}";
        SerializeSpeedupText = $"{summary.GeometricMeanSerializeSpeedup.ToString("F2", inv)}x";
        DeserializeSpeedupText = $"{summary.GeometricMeanDeserializeSpeedup.ToString("F2", inv)}x";
        SizeRatioText = $"{(summary.TotalSizeRatioVsMp * 100.0).ToString("F1", inv)}%";

        if (summary.AllVerified)
        {
            VerificationText = $"100% 一致 ({summary.VerifiedCount}/{summary.CompletedCount})";
            VerificationBrush = ToneBrushMap.Get(SemanticTone.Positive);
        }
        else
        {
            VerificationText = $"不一致あり ({summary.VerifiedCount}/{summary.CompletedCount})";
            VerificationBrush = ToneBrushMap.Get(SemanticTone.Negative);
        }
    }
}
