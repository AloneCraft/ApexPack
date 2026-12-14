using ApexPack.BenchmarkGui.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ApexPack.BenchmarkGui.Presentation;

public sealed partial class MainViewModel : ObservableObject
{
    public BenchmarkDashboardViewModel Benchmark { get; }
    public UpstreamComparisonViewModel Upstream { get; }
    public string RuntimeBadgeText { get; }

    [ObservableProperty]
    private int _activeTabIndex;

    public bool IsBenchmarkTabActive => ActiveTabIndex == 0;
    public bool IsUpstreamTabActive => ActiveTabIndex == 1;

    public MainViewModel(
        IRuntimeEnvironment runtime,
        BenchmarkDashboardViewModel benchmark,
        UpstreamComparisonViewModel upstream)
    {
        Benchmark = benchmark;
        Upstream = upstream;
        RuntimeBadgeText = runtime.IsBrowser
            ? $"Browser WASM · {runtime.RuntimeDescription}"
            : $"Desktop · {runtime.RuntimeDescription}";
    }

    partial void OnActiveTabIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsBenchmarkTabActive));
        OnPropertyChanged(nameof(IsUpstreamTabActive));
    }

    [RelayCommand]
    private void SelectBenchmarkTab() => ActiveTabIndex = 0;

    [RelayCommand]
    private void SelectUpstreamTab() => ActiveTabIndex = 1;
}
