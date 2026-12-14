using System.Threading;
using System.Threading.Tasks;

namespace ApexPack.BenchmarkGui.Services;

public sealed record OpenedTextFile(string Name, string Content);

public interface IReportFileService
{
    Task<string?> SaveJsonAsync(string suggestedFileName, string json, string? initialDirectory = null, CancellationToken cancellationToken = default);
    Task<OpenedTextFile?> OpenJsonAsync(string? initialDirectory = null, CancellationToken cancellationToken = default);
}
