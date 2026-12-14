using System;
using System.Runtime.InteropServices;
using ApexPack.BenchmarkSuite.Contracts;

namespace ApexPack.BenchmarkGui.Services;

public interface IRuntimeEnvironment
{
    string RuntimeDescription { get; }
    bool IsBrowser { get; }
    BenchmarkProfile DefaultBenchmarkProfile { get; }
}

internal sealed class RuntimeEnvironment : IRuntimeEnvironment
{
    public bool IsBrowser { get; } = OperatingSystem.IsBrowser();

    public string RuntimeDescription { get; }
        = $"{RuntimeInformation.FrameworkDescription} ({RuntimeInformation.RuntimeIdentifier})";

    public BenchmarkProfile DefaultBenchmarkProfile
        => IsBrowser ? BenchmarkProfile.Browser : BenchmarkProfile.Accurate;
}
