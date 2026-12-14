using System.Collections.Specialized;
using ApexPack.BenchmarkGui.Presentation;
using Microsoft.UI.Xaml.Controls;

namespace ApexPack.BenchmarkGui.Views;

public sealed partial class BenchmarkDashboardView : UserControl
{
    public BenchmarkDashboardViewModel ViewModel { get; }

    public BenchmarkDashboardView()
    {
        ViewModel = App.Services.BenchmarkViewModel;
        InitializeComponent();
        ViewModel.Rows.CollectionChanged += OnRowsCollectionChanged;
    }

    private void OnRowsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add && e.NewItems is { Count: > 0 } added)
        {
            ResultsList.ScrollIntoView(added[^1]);
        }
    }
}
