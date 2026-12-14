using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ApexPack.BenchmarkGui.Services;

public interface IUserDialogService
{
    void AttachXamlRoot(Func<XamlRoot?> xamlRootProvider);
    Task ShowMessageAsync(string title, string message);
}

internal sealed class ContentDialogService : IUserDialogService
{
    private Func<XamlRoot?>? _xamlRootProvider;

    public void AttachXamlRoot(Func<XamlRoot?> xamlRootProvider)
    {
        _xamlRootProvider = xamlRootProvider;
    }

    public async Task ShowMessageAsync(string title, string message)
    {
        var xamlRoot = _xamlRootProvider?.Invoke();
        if (xamlRoot is null)
        {
            return;
        }

        var dialog = new ContentDialog
        {
            Title = title,
            Content = new ScrollViewer
            {
                MaxHeight = 420,
                Content = new TextBlock
                {
                    Text = message,
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true,
                },
            },
            CloseButtonText = "閉じる",
            XamlRoot = xamlRoot,
        };

        await dialog.ShowAsync();
    }
}
