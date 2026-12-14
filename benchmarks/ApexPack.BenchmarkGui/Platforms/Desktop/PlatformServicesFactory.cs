using ApexPack.BenchmarkGui.Services;

namespace ApexPack.BenchmarkGui;

internal static class PlatformServicesFactory
{
    public static IReportFileService CreateReportFileService() => new DesktopReportFileService();

    public static IUpstreamComparisonService CreateUpstreamComparisonService() => new DesktopUpstreamComparisonService();
}
