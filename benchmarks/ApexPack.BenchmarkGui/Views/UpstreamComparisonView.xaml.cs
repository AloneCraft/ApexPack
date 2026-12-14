using ApexPack.BenchmarkGui.Presentation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ApexPack.BenchmarkGui.Views;

public sealed partial class UpstreamComparisonView : UserControl
{
    public UpstreamComparisonViewModel ViewModel { get; }

    public UpstreamComparisonView()
    {
        ViewModel = App.Services.UpstreamViewModel;
        InitializeComponent();
    }

    private void OnVerdictPillClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: UpstreamVerdictCountItem item })
        {
            ViewModel.SelectVerdictPillCommand.Execute(item);
        }
    }
}
