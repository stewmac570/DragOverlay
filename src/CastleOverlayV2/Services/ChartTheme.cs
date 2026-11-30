using System.Windows;
using System.Windows.Media;

namespace CastleOverlayV2.Services
{
    /// <summary>Reads theme colours for chart code. Charts take ScottPlot colours, not WPF brushes.</summary>
    public static class ChartTheme
    {
        /// <summary>The colour behind the key, e.g. "ChartGrid" or "TextSecondary". Falls back when the theme is not loaded (tests).</summary>
        public static ScottPlot.Color Get(string key, ScottPlot.Color fallback)
        {
            var app = Application.Current;
            if (app != null)
            {
                if (app.TryFindResource(key + "Color") is System.Windows.Media.Color c)
                    return new ScottPlot.Color(c.R, c.G, c.B, c.A);
                if (app.TryFindResource(key + "Brush") is SolidColorBrush b)
                    return new ScottPlot.Color(b.Color.R, b.Color.G, b.Color.B, b.Color.A);
            }
            return fallback;
        }
    }
}
