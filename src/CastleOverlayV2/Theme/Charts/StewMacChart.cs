using System;
using System.Windows;
using System.Windows.Media;

namespace StewMac.Theme;

// Styles a ScottPlot 5 chart from the live Stew Mac theme resources, so every
// chart looks the same and follows light and dark mode. Call Apply on a plot,
// use Series for the line colours, and StyleCursor for a cursor line.
public static class StewMacChart
{
    // Neutral fallbacks, used only when a colour key is missing from the theme.
    // They mean Apply never throws, whatever the tool has merged.
    static readonly ScottPlot.Color FallbackBackground = new(255, 255, 255);
    static readonly ScottPlot.Color FallbackGrid = new(218, 218, 218);
    static readonly ScottPlot.Color FallbackAxis = new(140, 140, 140);
    static readonly ScottPlot.Color FallbackText = new(0, 0, 0);
    static readonly ScottPlot.Color FallbackCard = new(255, 255, 255);
    static readonly ScottPlot.Color FallbackDivider = new(210, 210, 210);
    static readonly ScottPlot.Color FallbackCursor = new(198, 164, 75);

    static readonly ScottPlot.Color[] FallbackSeries =
    {
        new(198, 164, 75),
        new(14, 110, 110),
        new(44, 62, 88),
        new(166, 89, 31),
        new(90, 62, 122),
        new(58, 52, 44),
    };

    public static void Apply(ScottPlot.Plot plot)
    {
        var background = Lookup("ChartBackground", FallbackBackground);
        var grid = Lookup("ChartGrid", FallbackGrid);
        var axis = Lookup("ChartAxis", FallbackAxis);
        var text = Lookup("ChartText", FallbackText);
        var card = Lookup("CardBackground", FallbackCard);
        var divider = Lookup("Divider", FallbackDivider);

        plot.FigureBackground.Color = background;
        plot.DataBackground.Color = background;

        plot.Grid.MajorLineColor = grid;
        plot.Grid.MinorLineColor = grid;

        ScottPlot.IAxis[] axes = { plot.Axes.Left, plot.Axes.Right, plot.Axes.Bottom, plot.Axes.Top };
        foreach (var a in axes)
        {
            a.FrameLineStyle.Color = axis;
            a.MajorTickStyle.Color = axis;
            a.MinorTickStyle.Color = axis;
            a.TickLabelStyle.ForeColor = text;
            a.TickLabelStyle.FontName = "Segoe UI";
            a.Label.ForeColor = text;
            a.Label.FontName = "Segoe UI";
        }

        plot.Legend.IsVisible = true;
        plot.Legend.BackgroundColor = card;
        plot.Legend.FontColor = text;
        plot.Legend.FontName = "Segoe UI";
        plot.Legend.FontSize = 12;
        plot.Legend.OutlineColor = divider;
        plot.Legend.OutlineWidth = 1;
    }

    // Series 1 to 6, cycling, so index 7 returns series 1 again.
    public static ScottPlot.Color Series(int index)
    {
        int i = (index - 1) % 6;
        if (i < 0) i += 6;
        return Lookup("ChartSeries" + (i + 1), FallbackSeries[i]);
    }

    public static void StyleCursor(ScottPlot.Plottables.VerticalLine line)
    {
        line.Color = Lookup("ChartCursor", FallbackCursor);
        line.LineStyle.Pattern = ScottPlot.LinePattern.Dashed;
        line.LineWidth = 1.5f;
        line.LabelStyle.IsVisible = false;
    }

    static ScottPlot.Color Lookup(string key, ScottPlot.Color fallback)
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
