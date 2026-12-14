using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace ApexPack.BenchmarkGui.Presentation;

/// <summary>
/// Lazy-cached SolidColorBrush palette avoiding per-cell brush allocations and reflection IValueConverters.
/// </summary>
internal static class ToneBrushMap
{
    private static readonly SolidColorBrush?[] s_toneCache = new SolidColorBrush?[9];
    private static SolidColorBrush? s_rowEven;
    private static SolidColorBrush? s_rowOdd;

    public static SolidColorBrush Get(SemanticTone tone)
    {
        int index = (int)tone;
        return s_toneCache[index] ??= new SolidColorBrush(ColorFor(tone));
    }

    public static SolidColorBrush RowBackground(bool isAlternate)
    {
        if (isAlternate)
        {
            return s_rowOdd ??= new SolidColorBrush(Color.FromArgb(255, 30, 30, 46)); // #1E1E2E
        }
        return s_rowEven ??= new SolidColorBrush(Color.FromArgb(255, 24, 24, 37)); // #181825
    }

    private static Color ColorFor(SemanticTone tone) => tone switch
    {
        SemanticTone.Positive => Color.FromArgb(255, 166, 227, 161), // #A6E3A1 Green
        SemanticTone.Info => Color.FromArgb(255, 137, 180, 250),     // #89B4FA Blue
        SemanticTone.Accent => Color.FromArgb(255, 203, 166, 247),   // #CBA6F7 Mauve
        SemanticTone.Teal => Color.FromArgb(255, 148, 226, 213),     // #94E2D5 Teal
        SemanticTone.Warning => Color.FromArgb(255, 249, 226, 175),  // #F9E2AF Yellow
        SemanticTone.Peach => Color.FromArgb(255, 250, 179, 135),    // #FAB387 Peach
        SemanticTone.Negative => Color.FromArgb(255, 243, 139, 168), // #F38BA8 Red
        SemanticTone.Muted => Color.FromArgb(255, 147, 153, 178),    // #9399B2 Overlay2
        _ => Color.FromArgb(255, 205, 214, 244),                     // #CDD6F4 Text
    };
}
