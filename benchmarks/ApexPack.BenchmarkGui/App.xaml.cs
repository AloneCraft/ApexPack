using ApexPack.BenchmarkGui.Services;
using ApexPack.BenchmarkGui.Views;
using Microsoft.UI.Xaml;

namespace ApexPack.BenchmarkGui;

public partial class App : Application
{
    internal static Window? CurrentWindow { get; private set; }
    internal static AppServices Services { get; private set; } = null!;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Services = new AppServices();

        var window = new Window
        {
            Title = "ApexPack vs MemoryPack - Performance and Verification Dashboard",
        };
        CurrentWindow = window;

        var rootPage = new MainPage(Services.MainViewModel);
        Services.Dialogs.AttachXamlRoot(() => rootPage.XamlRoot);

        window.Content = rootPage;
        window.Activate();
    }
}
