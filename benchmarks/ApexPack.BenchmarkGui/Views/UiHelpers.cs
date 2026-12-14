using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace ApexPack.BenchmarkGui.Views;

/// <summary>
/// Compiled x:Bind helper functions replacing reflection-based IValueConverters.
/// </summary>
public static class UiHelpers
{
    private static SolidColorBrush? s_tabActiveBg;
    private static SolidColorBrush? s_tabInactiveBg;
    private static SolidColorBrush? s_tabActiveFg;
    private static SolidColorBrush? s_tabInactiveFg;
    private static SolidColorBrush? s_pillActiveBg;
    private static SolidColorBrush? s_pillInactiveBg;
    private static SolidColorBrush? s_pillActiveFg;
    private static SolidColorBrush? s_pillInactiveFg;

    public static Visibility VisibleWhen(bool condition)
        => condition ? Visibility.Visible : Visibility.Collapsed;

    public static SolidColorBrush TopTabBackground(bool isSelected)
        => isSelected
            ? (s_tabActiveBg ??= new SolidColorBrush(Color.FromArgb(255, 49, 50, 68)))   // #313244
            : (s_tabInactiveBg ??= new SolidColorBrush(Color.FromArgb(255, 24, 24, 37))); // #181825

    public static SolidColorBrush TopTabForeground(bool isSelected)
        => isSelected
            ? (s_tabActiveFg ??= new SolidColorBrush(Color.FromArgb(255, 205, 214, 244))) // #CDD6F4
            : (s_tabInactiveFg ??= new SolidColorBrush(Color.FromArgb(255, 166, 173, 200))); // #A6ADC8

    public static SolidColorBrush MeasurePillBackground(bool isSelected)
        => isSelected
            ? (s_pillActiveBg ??= new SolidColorBrush(Color.FromArgb(255, 166, 227, 161))) // #A6E3A1
            : (s_pillInactiveBg ??= new SolidColorBrush(Color.FromArgb(255, 49, 50, 68))); // #313244

    public static SolidColorBrush MeasurePillForeground(bool isSelected)
        => isSelected
            ? (s_pillActiveFg ??= new SolidColorBrush(Color.FromArgb(255, 17, 17, 27)))    // #11111B
            : (s_pillInactiveFg ??= new SolidColorBrush(Color.FromArgb(255, 249, 226, 175))); // #F9E2AF
}
