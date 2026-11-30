using CastleOverlayV2.Models;
using CastleOverlayV2.Plot;
using CastleOverlayV2.Services;
using CastleOverlayV2.Utils;
using ScottPlot.Plottables;
using ScottPlot.WPF;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;

namespace CastleOverlayV2.Tests;

public sealed class PlotManagerPaneTests
{
    [Fact]
    public void By_source_uses_first_visible_loaded_channel_as_each_pane_default() => Sta.Run(() =>
    {
        var firstPlot = new WpfPlot();
        var manager = new PlotManager(firstPlot);

        manager.ApplyBySourcePanes();
        LoadAllSources(manager);

        Assert.Equal("RPM", manager.GetFocusedChannel(1));
        Assert.Equal("RaceBox Speed", manager.GetFocusedChannel(2));
        Assert.Equal(MiniLoggerLoader.RpmChannel, manager.GetFocusedChannel(3));
    });

    [Fact]
    public void No_pane_shows_a_side_scale() => Sta.Run(() =>
    {
        var firstPlot = new WpfPlot();
        var manager = new PlotManager(firstPlot);
        manager.ApplyBySourcePanes();
        LoadAllSources(manager);
        manager.PlotRuns(new Dictionary<int, RunData>(manager.Runs));

        WpfPlot[] plots = Descendants(manager.ChartHost).OfType<WpfPlot>().ToArray();
        Assert.Equal(3, plots.Length);
        foreach (string channel in new[] { "RPM", "Voltage", "RaceBox Speed", MiniLoggerLoader.SlipChannel })
        {
            manager.SetFocusedChannel(channel);
            Assert.All(plots, plot => Assert.DoesNotContain(
                plot.Plot.Axes.GetAxes(ScottPlot.Edge.Left).Concat(plot.Plot.Axes.GetAxes(ScottPlot.Edge.Right)),
                axis => axis.IsVisible || axis.Label.IsVisible || axis.TickLabelStyle.IsVisible));
        }
    });

    [Fact]
    public void Focusing_a_channel_does_not_move_other_traces() => Sta.Run(() =>
    {
        var firstPlot = new WpfPlot();
        var manager = new PlotManager(firstPlot);
        LoadAllSources(manager);
        manager.PlotRuns(new Dictionary<int, RunData>(manager.Runs));

        WpfPlot plotControl = Assert.Single(Descendants(manager.ChartHost).OfType<WpfPlot>());
        Scatter voltage = Assert.Single(plotControl.Plot.GetPlottables<Scatter>(),
            scatter => scatter.LegendText == "Voltage");
        manager.SetFocusedChannel("Voltage");
        plotControl.Plot.RenderInMemory(1400, 400);
        ScottPlot.Pixel voltagePixel = plotControl.Plot.GetPixel(
            new ScottPlot.Coordinates(0, 7), voltage.Axes.XAxis, voltage.Axes.YAxis);

        manager.SetFocusedChannel("RaceBox Speed");
        plotControl.Plot.RenderInMemory(1400, 400);
        ScottPlot.Pixel voltagePixelAfterFocusChange = plotControl.Plot.GetPixel(
            new ScottPlot.Coordinates(0, 7), voltage.Axes.XAxis, voltage.Axes.YAxis);

        Assert.Equal(voltagePixel.X, voltagePixelAfterFocusChange.X, 3);
        Assert.Equal(voltagePixel.Y, voltagePixelAfterFocusChange.Y, 3);
    });

    [Fact]
    public void Focusing_a_channel_changes_only_its_own_pane() => Sta.Run(() =>
    {
        var firstPlot = new WpfPlot();
        var manager = new PlotManager(firstPlot);
        manager.ApplyBySourcePanes();
        LoadAllSources(manager);

        manager.SetFocusedChannel("Voltage");

        Assert.Equal("Voltage", manager.GetFocusedChannel(1));
        Assert.Equal("RaceBox Speed", manager.GetFocusedChannel(2));
        Assert.Equal(MiniLoggerLoader.RpmChannel, manager.GetFocusedChannel(3));

        manager.SetFocusedChannel("RaceBox Distance");

        Assert.Equal("Voltage", manager.GetFocusedChannel(1));
        Assert.Equal("RaceBox Distance", manager.GetFocusedChannel(2));
        Assert.Equal(MiniLoggerLoader.RpmChannel, manager.GetFocusedChannel(3));
    });

    [Fact]
    public void Moving_the_focused_channel_to_an_empty_pane_moves_its_focus() => Sta.Run(() =>
    {
        var firstPlot = new WpfPlot();
        var manager = new PlotManager(firstPlot);
        manager.SetPaneCount(2);
        manager.SetRun(1, CastleRun());
        manager.SetFocusedChannel("Voltage");

        manager.SetChannelPane("Voltage", 2);

        Assert.Equal("RPM", manager.GetFocusedChannel(1));
        Assert.Equal("Voltage", manager.GetFocusedChannel(2));
    });

    [Fact]
    public void Hiding_a_panes_focused_channel_falls_back_in_channel_order() => Sta.Run(() =>
    {
        var firstPlot = new WpfPlot();
        var manager = new PlotManager(firstPlot);
        manager.SetRun(1, CastleRun());
        manager.SetFocusedChannel("Voltage");

        manager.SetChannelVisibility("Voltage", false);

        Assert.Equal("RPM", manager.GetFocusedChannel(1));
    });

    [Fact]
    public void Pane_state_without_saved_focus_uses_defaults_after_data_loads() => Sta.Run(() =>
    {
        var firstPlot = new WpfPlot();
        var manager = new PlotManager(firstPlot);

        manager.ApplyPaneState(
            3,
            BySourceAssignments(),
            new[] { 1.0 / 3, 1.0 / 3, 1.0 / 3 });
        LoadAllSources(manager);

        Assert.Equal("RPM", manager.GetFocusedChannel(1));
        Assert.Equal("RaceBox Speed", manager.GetFocusedChannel(2));
        Assert.Equal(MiniLoggerLoader.RpmChannel, manager.GetFocusedChannel(3));
    });

    [Fact]
    public void Saved_pane_focus_waits_for_its_data_then_restores() => Sta.Run(() =>
    {
        var firstPlot = new WpfPlot();
        var manager = new PlotManager(firstPlot);
        var savedFocus = new Dictionary<int, string>
        {
            [1] = "Voltage",
            [2] = "RaceBox Distance",
            [3] = MiniLoggerLoader.WheelSpeedChannel
        };

        manager.ApplyPaneState(
            3,
            BySourceAssignments(),
            new[] { 1.0 / 3, 1.0 / 3, 1.0 / 3 },
            savedFocus);

        Assert.Empty(manager.PaneFocusedChannels);
        Assert.Equal(savedFocus, manager.SavedPaneFocusedChannels);

        LoadAllSources(manager);

        Assert.Equal("Voltage", manager.GetFocusedChannel(1));
        Assert.Equal("RaceBox Distance", manager.GetFocusedChannel(2));
        Assert.Equal(MiniLoggerLoader.WheelSpeedChannel, manager.GetFocusedChannel(3));
    });

    [Fact]
    public void Three_panes_link_time_axis_in_every_direction_and_survive_reset() => Sta.Run(() =>
    {
        var firstPlot = new WpfPlot();
        var manager = new PlotManager(firstPlot);
        manager.SetPaneCount(3);
        WpfPlot[] plots = Descendants(manager.ChartHost).OfType<WpfPlot>().ToArray();

        Assert.Equal(3, plots.Length);

        plots[2].Plot.Axes.SetLimitsX(2.0, 4.0);
        plots[2].Plot.Axes.ApplyLinkedAxisRules();
        Assert.All(plots, plot =>
        {
            var limits = plot.Plot.Axes.GetLimits();
            Assert.Equal(2.0, limits.Left, 6);
            Assert.Equal(4.0, limits.Right, 6);
        });

        manager.ResetEmptyPlot();
        plots[0].Plot.Axes.SetLimitsX(-1.0, 1.0);
        plots[0].Plot.Axes.ApplyLinkedAxisRules();
        Assert.All(plots, plot =>
        {
            var limits = plot.Plot.Axes.GetLimits();
            Assert.Equal(-1.0, limits.Left, 6);
            Assert.Equal(1.0, limits.Right, 6);
        });
    });

    [Fact]
    public void Pane_assignments_and_heights_are_exposed_as_user_facing_state() => Sta.Run(() =>
    {
        var firstPlot = new WpfPlot();
        var manager = new PlotManager(firstPlot);
        manager.SetPaneCount(3);

        manager.SetChannelPane("RaceBox Speed", 2);
        manager.SetPaneHeights(new[] { 0.5, 0.3, 0.2 });

        Assert.Equal(2, manager.ChannelPanes["RaceBox Speed"]);
        Assert.Equal(new[] { 0.5, 0.3, 0.2 }, manager.PaneHeights);
    });

    [Fact]
    public void Three_panes_apply_equal_and_saved_heights_after_layout_and_resize() => Sta.Run(() =>
    {
        var window = new Window
        {
            WindowStyle = WindowStyle.None,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -32000,
            Top = -32000,
            Width = 1500,
            Height = 900
        };
        try
        {
            var firstPlot = new WpfPlot();
            var manager = new PlotManager(firstPlot);
            int heightChangeEvents = 0;
            manager.PaneHeightsChanged += _ => heightChangeEvents++;
            window.Content = manager.ChartHost;
            window.Show();

            manager.SetPaneCount(3);
            Sta.Flush();
            AssertPaneShares(manager.ChartHost, new[] { 1.0 / 3, 1.0 / 3, 1.0 / 3 });

            manager.SetPaneHeights(new[] { 0.5, 0.3, 0.2 });
            window.Width = 1200;
            window.Height = 720;
            Sta.Flush();
            AssertPaneShares(manager.ChartHost, new[] { 0.5, 0.3, 0.2 });
            Assert.Equal(0, heightChangeEvents);
        }
        finally
        {
            window.Close();
        }
    });

    private static void AssertPaneShares(FrameworkElement chartHost, IReadOnlyList<double> expected)
    {
        double[] heights = Descendants(chartHost).OfType<WpfPlot>()
            .Select(plot => plot.ActualHeight)
            .ToArray();
        Assert.Equal(expected.Count, heights.Length);

        double total = heights.Sum();
        for (int index = 0; index < heights.Length; index++)
            Assert.InRange(heights[index] / total, expected[index] - 0.01, expected[index] + 0.01);
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        foreach (object child in LogicalTreeHelper.GetChildren(parent))
        {
            if (child is not DependencyObject element) continue;
            yield return element;
            foreach (DependencyObject descendant in Descendants(element))
                yield return descendant;
        }
    }

    private static void LoadAllSources(PlotManager manager)
    {
        manager.SetRun(1, CastleRun());
        manager.SetRun(RunSlots.Gps(1), ChannelRun(isMiniLogger: false));
        manager.SetRun(RunSlots.DataLog(1), ChannelRun(isMiniLogger: true));
    }

    private static RunData CastleRun() => new()
    {
        DataPoints = new List<DataPoint>
        {
            new() { Time = 0, Speed = 10 },
            new() { Time = 1, Speed = 20 }
        }
    };

    private static RunData ChannelRun(bool isMiniLogger)
    {
        var run = new RunData
        {
            IsRaceBox = !isMiniLogger,
            IsMiniLogger = isMiniLogger,
            DataPoints = new List<DataPoint>
            {
                new() { Time = 0 },
                new() { Time = 1 }
            }
        };
        IEnumerable<string> channels = isMiniLogger
            ? MiniLoggerLoader.Channels
            : new[] { "RaceBox Speed", "RaceBox Distance", "RaceBox G-Force X" };
        foreach (string channel in channels)
        {
            run.Data[channel] = new List<DataPoint>
            {
                new() { Time = 0, Y = 1 },
                new() { Time = 1, Y = 2 }
            };
        }
        return run;
    }

    private static Dictionary<string, int> BySourceAssignments() =>
        ChannelText.Order.ToDictionary(
            channel => channel,
            channel => channel.StartsWith("RaceBox ", StringComparison.OrdinalIgnoreCase) ? 2
                : channel.StartsWith("Logger ", StringComparison.OrdinalIgnoreCase) ? 3
                : 1,
            StringComparer.OrdinalIgnoreCase);
}
