using ApexPack.BenchmarkGui.Presentation;

namespace ApexPack.BenchmarkGui.Services;

/// <summary>
/// Explicit, reflection-free composition root wiring platform services and ViewModels.
/// </summary>
internal sealed class AppServices
{
    public IRuntimeEnvironment Runtime { get; }
    public IReportFileService Files { get; }
    public IUpstreamComparisonService Upstream { get; }
    public IUserDialogService Dialogs { get; }

    public BenchmarkDashboardViewModel BenchmarkViewModel { get; }
    public UpstreamComparisonViewModel UpstreamViewModel { get; }
    public MainViewModel MainViewModel { get; }

    public AppServices()
    {
        Runtime = new RuntimeEnvironment();
        Files = PlatformServicesFactory.CreateReportFileService();
        Upstream = PlatformServicesFactory.CreateUpstreamComparisonService();
        Dialogs = new ContentDialogService();

        BenchmarkViewModel = new BenchmarkDashboardViewModel(Runtime, Files, Dialogs);
        UpstreamViewModel = new UpstreamComparisonViewModel(Upstream, Files, Dialogs);
        MainViewModel = new MainViewModel(Runtime, BenchmarkViewModel, UpstreamViewModel);
    }
}
