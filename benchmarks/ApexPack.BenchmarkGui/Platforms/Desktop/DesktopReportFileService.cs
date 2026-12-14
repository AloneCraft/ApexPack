using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ApexPack.BenchmarkGui.Services;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace ApexPack.BenchmarkGui;

internal sealed class DesktopReportFileService : IReportFileService
{
    public async Task<string?> SaveJsonAsync(
        string suggestedFileName,
        string json,
        string? initialDirectory = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = Path.GetFileNameWithoutExtension(suggestedFileName),
            };
            picker.FileTypeChoices.Add("JSON ファイル", new List<string> { ".json" });
            AttachWindowIfNeeded(picker);

            StorageFile? file = await picker.PickSaveFileAsync();
            if (file is null)
            {
                return null;
            }

            await FileIO.WriteTextAsync(file, json);
            return string.IsNullOrWhiteSpace(file.Path) ? file.Name : file.Path;
        }
        catch
        {
            string directory = !string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory)
                ? initialDirectory
                : Environment.CurrentDirectory;
            string fallbackPath = Path.Combine(directory, suggestedFileName);
            await File.WriteAllTextAsync(fallbackPath, json, cancellationToken);
            return fallbackPath;
        }
    }

    public async Task<OpenedTextFile?> OpenJsonAsync(
        string? initialDirectory = null,
        CancellationToken cancellationToken = default)
    {
        var picker = new FileOpenPicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
        };
        picker.FileTypeFilter.Add(".json");
        AttachWindowIfNeeded(picker);

        StorageFile? file = await picker.PickSingleFileAsync();
        if (file is null)
        {
            return null;
        }

        string content = await FileIO.ReadTextAsync(file);
        string name = string.IsNullOrWhiteSpace(file.Path) ? file.Name : file.Path;
        return new OpenedTextFile(name, content);
    }

    private static void AttachWindowIfNeeded(object picker)
    {
        if (App.CurrentWindow is { } window)
        {
            nint hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
            if (hwnd != 0)
            {
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
            }
        }
    }
}
