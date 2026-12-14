using System;
using ApexPack.BenchmarkGui.Services;

namespace ApexPack.BenchmarkGui;

internal static class PlatformServicesFactory
{
    public static IReportFileService CreateReportFileService()
    {
        if (!OperatingSystem.IsBrowser())
        {
            throw new PlatformNotSupportedException("BrowserReportFileService requires the browser runtime.");
        }
        return new BrowserReportFileService();
    }

    public static IUpstreamComparisonService CreateUpstreamComparisonService() => new BrowserUpstreamComparisonService();
}
