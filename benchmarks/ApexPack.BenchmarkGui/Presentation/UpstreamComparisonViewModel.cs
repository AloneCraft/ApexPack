using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ApexPack.BenchmarkGui.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Upstream.Runner;

namespace ApexPack.BenchmarkGui.Presentation;

public sealed partial class UpstreamComparisonViewModel : ObservableObject
{
    public const string AllVerdicts = "すべて";

    private readonly IUpstreamComparisonService _service;
    private readonly IReportFileService _files;
    private readonly IUserDialogService _dialogs;

    private ComparisonReport? _report;
    private CancellationTokenSource? _runCts;
    private bool _initialized;

    public IReadOnlyList<string> VerdictOptions { get; } = [AllVerdicts, .. Verdicts.All];

    public ObservableCollection<UpstreamVerdictCountItem> VerdictCounts { get; } = [];
    public ObservableCollection<UpstreamRowViewModel> FilteredRows { get; } = [];

    public bool CanExecuteOnPlatform => _service.CanExecute;

    public bool CanBuildOnPlatform => _service.CanBuild;

    public bool ShowPlatformBanner => _service.Notice is not null;

    public string PlatformBannerText => _service.Notice ?? "";

    [ObservableProperty]
    private bool _measureTiming = true;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(BuildAndRunCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenJsonCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveJsonCommand))]
    private bool _isRunning;

    [ObservableProperty]
    private bool _isProgressIndeterminate = true;

    [ObservableProperty]
    private double _progressValue;

    [ObservableProperty]
    private double _progressMaximum = 1;

    [ObservableProperty]
    private string _progressText = "";

    [ObservableProperty]
    private string _serializeSpeedupText = "---";

    [ObservableProperty]
    private string _deserializeSpeedupText = "---";

    [ObservableProperty]
    private string _totalTimeRatioText = "---";

    [ObservableProperty]
    private string _totalSizeRatioText = "---";

    [ObservableProperty]
    private string _measuredNoteText = "MemoryPack ÷ ApexPack(1 より大きいと ApexPack が小さい)";

    [ObservableProperty]
    private string _selectedVerdict = AllVerdicts;

    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMeasured))]
    private bool _showUnmeasured;

    public bool ShowMeasured => !ShowUnmeasured;

    [ObservableProperty]
    private string _measuredTabLabel = "比較できた項目 —";

    [ObservableProperty]
    private string _unmeasuredTabLabel = "比較できない項目 —";

    [ObservableProperty]
    private string _rowCountText = "";

    [ObservableProperty]
    private UpstreamRowViewModel? _selectedRow;

    [ObservableProperty]
    private string _detailText = "行を選ぶと、判定の理由・例外・記録した呼び出しの内訳を表示します。";

    [ObservableProperty]
    private string _statusText;

    public UpstreamComparisonViewModel(
        IUpstreamComparisonService service,
        IReportFileService files,
        IUserDialogService dialogs)
    {
        _service = service;
        _files = files;
        _dialogs = dialogs;
        _statusText = service.StatusHint;
    }

    public async Task InitializeAsync()
    {
        if (_initialized)
        {
            return;
        }
        _initialized = true;

        try
        {
            var loaded = await _service.TryLoadDefaultReportAsync();
            if (loaded is not null)
            {
                ApplyReport(loaded.Report);
                StatusText = $"前回の結果を表示しています: {loaded.SourceLabel}";
            }
        }
        catch (Exception ex)
        {
            StatusText = $"前回の結果を読めませんでした: {ex.Message}";
        }
    }

    partial void OnSelectedVerdictChanged(string value) => ApplyFilter();
    partial void OnSearchTextChanged(string value) => ApplyFilter();
    partial void OnShowUnmeasuredChanged(bool value) => ApplyFilter();

    partial void OnSelectedRowChanged(UpstreamRowViewModel? value)
    {
        DetailText = value is null
            ? "行を選ぶと、判定の理由・例外・記録した呼び出しの内訳を表示します。"
            : BuildDetailText(value.Source);
    }

    private bool CanStartExecution() => _service.CanExecute && !IsRunning;
    private bool CanStartBuild() => _service.CanBuild && !IsRunning;
    private bool CanCancelExecution() => IsRunning;
    private bool CanOpenFile() => !IsRunning;
    private bool CanSaveFile() => !IsRunning && _report is not null;

    [RelayCommand(CanExecute = nameof(CanStartBuild))]
    private Task BuildAndRunAsync() => ExecuteInternalAsync(build: true);

    [RelayCommand(CanExecute = nameof(CanStartExecution))]
    private Task RunAsync() => ExecuteInternalAsync(build: false);

    [RelayCommand(CanExecute = nameof(CanCancelExecution))]
    private void Cancel()
    {
        StatusText = "中止を要求しています...";
        _runCts?.Cancel();
    }

    [RelayCommand(CanExecute = nameof(CanOpenFile))]
    private async Task OpenJsonAsync()
    {
        try
        {
            var file = await _files.OpenJsonAsync(_service.RepositoryRoot);
            if (file is null)
            {
                return;
            }

            var report = _service.ParseReportJson(file.Content);
            ApplyReport(report);
            StatusText = $"開きました: {file.Name} ({report.Rows.Count} 件)";
        }
        catch (Exception ex)
        {
            await _dialogs.ShowMessageAsync("読み込みエラー", ex.Message);
        }
    }

    [RelayCommand(CanExecute = nameof(CanSaveFile))]
    private async Task SaveJsonAsync()
    {
        if (_report is null)
        {
            await _dialogs.ShowMessageAsync("通知", "保存する結果がありません。先に実行または読み込みを行ってください。");
            return;
        }

        string json = _service.SerializeReportJson(_report);
        string? saved = await _files.SaveJsonAsync("upstream_report.json", json, _service.RepositoryRoot);
        if (saved is not null)
        {
            StatusText = $"保存しました: {saved}";
        }
    }

    [RelayCommand]
    private void SelectMeasuredTab() => ShowUnmeasured = false;

    [RelayCommand]
    private void SelectUnmeasuredTab() => ShowUnmeasured = true;

    [RelayCommand]
    private void SelectVerdictPill(UpstreamVerdictCountItem? item)
    {
        if (item is { IsFilterable: true })
        {
            SelectedVerdict = item.Verdict;
        }
    }

    private async Task ExecuteInternalAsync(bool build)
    {
        IsRunning = true;
        IsProgressIndeterminate = true;
        ProgressValue = 0;
        ProgressText = "";
        _runCts?.Dispose();
        _runCts = new CancellationTokenSource();

        var progress = new Progress<UpstreamComparison.Progress>(p =>
        {
            // 進捗は後から届くことがある。終わった後の表示(完了・中止)を上書きしない
            if (!IsRunning) return;
            if (p.Total > 0)
            {
                IsProgressIndeterminate = false;
                ProgressMaximum = p.Total;
                ProgressValue = p.Done;
                ProgressText = $"{p.Side} {p.Done}/{p.Total}";
                StatusText = $"{p.Side} 側を実行中: {p.Message}";
            }
            else
            {
                IsProgressIndeterminate = true;
                ProgressText = p.Side;
                StatusText = $"{p.Side}: {p.Message}";
            }
        });

        try
        {
            var report = await _service.ExecuteAsync(build, MeasureTiming, progress, _runCts.Token);
            ApplyReport(report);
            StatusText = $"完了: {report.Rows.Count} 件。{_service.CompletionNote}";
        }
        catch (OperationCanceledException)
        {
            StatusText = "中止しました。";
        }
        catch (Exception ex)
        {
            StatusText = "エラーで止まりました。";
            await _dialogs.ShowMessageAsync("比較の実行エラー", ex.Message);
        }
        finally
        {
            IsRunning = false;
            SaveJsonCommand.NotifyCanExecuteChanged();
        }
    }

    private void ApplyReport(ComparisonReport report)
    {
        _report = report;
        int measuredCount = report.Rows.Count(static r => r.IsMeasured);
        MeasuredTabLabel = $"比較できた項目 {measuredCount} 件";
        UnmeasuredTabLabel = $"比較できない項目 {report.Rows.Count - measuredCount} 件";

        VerdictCounts.Clear();
        foreach (string verdict in Verdicts.All)
        {
            int count = report.Count(verdict);
            if (count == 0 && verdict is not (Verdicts.Failed or Verdicts.Match))
            {
                continue;
            }
            VerdictCounts.Add(new UpstreamVerdictCountItem(
                verdict,
                $"{verdict} {count}",
                isFilterable: true,
                ToneBrushMap.Get(UpstreamRowViewModel.VerdictTone(verdict))));
        }

        VerdictCounts.Add(new UpstreamVerdictCountItem(
            Verdicts.Skipped,
            $"取り込み対象外 {Classification.ExcludedGeneratorTestMethods}",
            isFilterable: false,
            ToneBrushMap.Get(SemanticTone.Muted)));

        SerializeSpeedupText = FormatRatio(report.GeoMeanSerializeSpeedup);
        DeserializeSpeedupText = FormatRatio(report.GeoMeanDeserializeSpeedup);
        TotalTimeRatioText = FormatRatio(report.TotalTimeRatio);
        TotalSizeRatioText = FormatRatio(report.TotalSizeRatio);
        MeasuredNoteText = $"MemoryPack ÷ ApexPack(1 より大きいと ApexPack が小さい)。比べたテスト {report.Measured.Count()} 件"
                           + (report.Timing ? "" : "。時間は測っていない");

        SaveJsonCommand.NotifyCanExecuteChanged();
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        FilteredRows.Clear();
        if (_report is null)
        {
            RowCountText = "";
            return;
        }

        string verdict = SelectedVerdict ?? AllVerdicts;
        string search = (SearchText ?? "").Trim();
        bool wantMeasured = !ShowUnmeasured;

        int index = 0;
        foreach (var row in _report.Rows)
        {
            if (verdict != AllVerdicts && row.Verdict != verdict) continue;
            if (row.IsMeasured != wantMeasured) continue;
            if (search.Length > 0 &&
                !row.Id.Contains(search, StringComparison.OrdinalIgnoreCase) &&
                !row.Reason.Contains(search, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            FilteredRows.Add(new UpstreamRowViewModel(row, (index & 1) == 1));
            index++;
        }

        RowCountText = $"{FilteredRows.Count} / {_report.Rows.Count} 件";
    }

    private static string FormatRatio(double? value)
        => value is null ? "---" : $"{value.Value.ToString("0.00", CultureInfo.InvariantCulture)}x";

    private static string BuildDetailText(ComparisonRow row)
    {
        var sb = new StringBuilder();
        sb.AppendLine(row.Id);
        sb.AppendLine($"判定: {row.Verdict}{(row.Reason.Length > 0 ? " — " + row.Reason : "")}");
        sb.AppendLine($"計測: {row.MeasurementNote}");
        sb.AppendLine($"MemoryPack: {UpstreamRowViewModel.FormatStatus(row.MemoryPackStatus)}{(row.MemoryPackError is null ? "" : " — " + row.MemoryPackError)}");
        sb.AppendLine($"ApexPack:   {UpstreamRowViewModel.FormatStatus(row.ApexPackStatus)}{(row.ApexPackError is null ? "" : " — " + row.ApexPackError)}");
        sb.AppendLine();

        int count = Math.Max(row.MemoryPackCalls.Count, row.ApexPackCalls.Count);
        if (count == 0)
        {
            sb.AppendLine("記録した呼び出しはありません。");
            return sb.ToString();
        }

        sb.AppendLine("記録した呼び出し(テスト後に再生して測定): 種類 / 型 / バイト数 MP→Apex / 直列化 ns MP→Apex / 逆直列化 ns MP→Apex / 再現性・往復(Apex)");
        for (int i = 0; i < count; i++)
        {
            var m = i < row.MemoryPackCalls.Count ? row.MemoryPackCalls[i] : null;
            var a = i < row.ApexPackCalls.Count ? row.ApexPackCalls[i] : null;
            var c = m ?? a!;
            sb.Append($"  {i + 1,2}. {c.Op,-11} {c.Type,-40} ");
            sb.Append($"{m?.Bytes.ToString("N0", CultureInfo.InvariantCulture) ?? "-",8} → {a?.Bytes.ToString("N0", CultureInfo.InvariantCulture) ?? "-",-8} ");
            sb.Append($"{Ns(m?.SerializeNs),10} → {Ns(a?.SerializeNs),-10} ");
            sb.Append($"{Ns(m?.DeserializeNs),10} → {Ns(a?.DeserializeNs),-10} ");
            sb.Append(a is null ? "" : $"{Mark(a.Deterministic)}{Mark(a.RoundTrip)}");
            var error = a?.ReplayError ?? m?.ReplayError;
            if (error is not null) sb.Append($"  再生エラー: {error}");
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static string Ns(double? value)
        => value is > 0 ? value.Value.ToString("N1", CultureInfo.InvariantCulture) : "-";

    private static string Mark(bool? value) => value switch
    {
        true => "○",
        false => "×",
        null => "-",
    };
}
