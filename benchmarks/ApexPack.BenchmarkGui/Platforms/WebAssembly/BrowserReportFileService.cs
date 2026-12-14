using System;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ApexPack.BenchmarkGui.Services;

namespace ApexPack.BenchmarkGui;

[SupportedOSPlatform("browser")]
internal sealed partial class BrowserReportFileService : IReportFileService
{
    private const string ModuleName = "apexFileInterop";
    private bool _moduleLoaded;

    public async Task<string?> SaveJsonAsync(
        string suggestedFileName,
        string json,
        string? initialDirectory = null,
        CancellationToken cancellationToken = default)
    {
        await EnsureModuleLoadedAsync();
        DownloadTextFile(suggestedFileName, json, "application/json;charset=utf-8");
        return $"{suggestedFileName} (ブラウザーからダウンロード)";
    }

    public async Task<OpenedTextFile?> OpenJsonAsync(
        string? initialDirectory = null,
        CancellationToken cancellationToken = default)
    {
        await EnsureModuleLoadedAsync();
        string? payloadJson = await PickTextFileAsync(".json,application/json");
        if (string.IsNullOrEmpty(payloadJson))
        {
            return null;
        }

        using var doc = JsonDocument.Parse(payloadJson);
        string name = doc.RootElement.GetProperty("name").GetString() ?? "report.json";
        string content = doc.RootElement.GetProperty("content").GetString() ?? "";
        return new OpenedTextFile(name, content);
    }

    private async Task EnsureModuleLoadedAsync()
    {
        if (_moduleLoaded)
        {
            return;
        }

        await JSHost.ImportAsync(ModuleName, "../fileInterop.js");
        _moduleLoaded = true;
    }

    [JSImport("downloadTextFile", ModuleName)]
    private static partial void DownloadTextFile(string fileName, string content, string mimeType);

    [JSImport("pickTextFile", ModuleName)]
    private static partial Task<string?> PickTextFileAsync(string accept);
}
