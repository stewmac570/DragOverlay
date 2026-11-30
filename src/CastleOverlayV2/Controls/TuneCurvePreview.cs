using CastleOverlayV2.Models;
using CastleOverlayV2.Services;
using ScottPlot.WPF;
using StewMac.Theme;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace CastleOverlayV2.Controls
{
    /// <summary>
    /// One tune curve chart: the curve of every run's tune on one chart, in the theme's chart style.
    /// Run 1 is solid, run 2 dashed, run 3 dotted. Enlarge (or a click on the chart) opens it in its own window.
    /// </summary>
    public sealed class TuneCurvePreview : Border
    {
        private readonly bool _interactive;
        private readonly int _seriesIndex;
        private readonly WpfPlot _plot = new();
        private readonly TextBlock _title;
        private readonly TextBlock _hint;
        private readonly Button? _enlarge;

        // One curve per run (index 0..2 = run 1..3). A null entry means that run has no curve; Disabled draws it faded.
        private readonly List<(IReadOnlyList<TuneCurvePoint>? Points, bool Disabled)> _curves = new();
        private string _titleText = "";
        private string _hintText = "";
        private string _emptyText = "No curve";

        private bool HasCurve => _curves.Any(c => c.Points is { Count: >= 2 });

        /// <param name="seriesIndex">Theme chart series colour: 1 is gold (throttle), 2 is teal (boost).</param>
        public TuneCurvePreview(int seriesIndex = 1) : this(interactive: true, seriesIndex) { }

        private TuneCurvePreview(bool interactive, int seriesIndex)
        {
            _interactive = interactive;
            _seriesIndex = seriesIndex;
            SetResourceReference(StyleProperty, interactive ? "CardCompact" : "DoChartCard");
            if (!interactive) Padding = new Thickness(0);

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            _title = UiKit.Text("", "SectionHeadingText", wrap: false);
            _title.VerticalAlignment = VerticalAlignment.Center;
            _title.TextTrimming = TextTrimming.None;
            if (interactive)
            {
                var header = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 4) };
                _enlarge = UiKit.Button("⤢ Enlarge", "LinkButton");
                _enlarge.Click += (_, _) => OpenPopout();
                DockPanel.SetDock(_enlarge, Dock.Right);
                header.Children.Add(_enlarge);
                header.Children.Add(_title);
                grid.Children.Add(header);
            }

            _hint = UiKit.Text("", "HintText");
            _hint.Margin = new Thickness(0, 0, 0, 4);
            _hint.Visibility = Visibility.Collapsed;
            Grid.SetRow(_hint, 1);
            if (interactive) grid.Children.Add(_hint);

            _plot.IsTabStop = false;
            Grid.SetRow(_plot, 2);
            grid.Children.Add(_plot);
            Child = grid;

            _plot.UserInputProcessor.Disable();
            try { _plot.Menu?.Clear(); } catch { }
            if (interactive)
                _plot.MouseLeftButtonUp += (_, _) => { if (HasCurve) OpenPopout(); };

            Loaded += (_, _) => { ThemeService.Changed += OnThemeChanged; Redraw(); };
            Unloaded += (_, _) => ThemeService.Changed -= OnThemeChanged;
            Redraw();
        }

        private void OnThemeChanged(bool dark) => Redraw();

        public void SetCurve(string title, IReadOnlyList<TuneCurvePoint> points, string emptyText) =>
            SetCurves(title, new[] { ((IReadOnlyList<TuneCurvePoint>?)points.ToList(), false) }, emptyText);

        /// <summary>Overlay one curve per run, in run order.</summary>
        public void SetCurves(
            string title,
            IReadOnlyList<(IReadOnlyList<TuneCurvePoint>? Points, bool Disabled)> curvesByRun,
            string emptyText,
            string hint = "")
        {
            _titleText = title;
            _hintText = hint;
            _emptyText = emptyText;
            _curves.Clear();
            _curves.AddRange(curvesByRun);
            _title.Text = title;
            _hint.Text = hint;
            _hint.Visibility = hint.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_enlarge != null)
            {
                _enlarge.IsEnabled = HasCurve;
                ToolTipService.SetShowOnDisabled(_enlarge, true);
                _enlarge.ToolTip = HasCurve ? "Open this chart in its own window" : "There is no curve to enlarge";
                UiKit.Name(_enlarge, "Enlarge " + title);
            }
            UiKit.Name(_plot, title);
            _plot.Cursor = _interactive && HasCurve ? Cursors.Hand : Cursors.Arrow;
            Redraw();
        }

        private void OpenPopout() => BuildPopout().ShowDialog();

        /// <summary>The enlarged chart in its own window, not yet shown. The preview draws it too.</summary>
        internal Window BuildPopout()
        {
            var enlarged = new TuneCurvePreview(interactive: false, _seriesIndex);
            enlarged.SetCurves(_titleText, _curves.ToList(), _emptyText, _hintText);

            var window = new Window
            {
                Title = string.IsNullOrWhiteSpace(_titleText) ? "Tune curve" : _titleText,
                Width = 900,
                Height = 620,
                MinWidth = 420,
                MinHeight = 320,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = enlarged,
            };
            if (UiKit.OwnerOf(this) is { } owner && owner.IsVisible) window.Owner = owner;
            window.SetResourceReference(Window.BackgroundProperty, "PageBackgroundBrush");
            ThemeService.Register(window);
            window.KeyDown += (_, args) =>
            {
                if (args.Key is Key.Escape or Key.Enter) window.Close();
            };
            return window;
        }

        private void Redraw()
        {
            var plot = _plot.Plot;
            plot.Clear();
            StewMacChart.Apply(plot);
            plot.Legend.IsVisible = false;

            plot.Axes.SetLimits(0, 100, 0, 100);
            plot.Axes.Bottom.TickGenerator = new ScottPlot.TickGenerators.NumericFixedInterval(25);
            plot.Axes.Left.TickGenerator = new ScottPlot.TickGenerators.NumericFixedInterval(25);
            plot.Axes.Bottom.Label.Text = _interactive ? "" : "Input %";
            plot.Axes.Left.Label.Text = _interactive ? "" : "Output %";

            if (!HasCurve)
            {
                StyleNote(plot.Add.Annotation(_emptyText, ScottPlot.Alignment.MiddleCenter));
                _plot.Refresh();
                return;
            }

            var color = StewMacChart.Series(_seriesIndex);
            for (int i = 0; i < _curves.Count; i++)
            {
                var (points, disabled) = _curves[i];
                if (points is not { Count: >= 2 }) continue;
                var line = plot.Add.Scatter(
                    points.Select(p => Math.Clamp(p.InputPercent, 0, 100)).ToArray(),
                    points.Select(p => Math.Clamp(p.OutputPercent, 0, 100)).ToArray());
                line.Color = disabled ? color.WithAlpha(90) : color;
                line.LineWidth = 2.5f;
                line.MarkerSize = 0;
                line.LinePattern = i switch { 1 => ScottPlot.LinePattern.Dashed, 2 => ScottPlot.LinePattern.Dotted, _ => ScottPlot.LinePattern.Solid };
            }

            // Identical curves draw on top of each other, so say so.
            var present = _curves.Where(c => c.Points is { Count: >= 2 }).Select(c => c.Points!).ToList();
            if (present.Count >= 2 && present.All(c => c.SequenceEqual(present[0])))
            {
                string same = present.Count == 2 ? "same in both tunes" : $"same in all {present.Count} tunes";
                StyleNote(plot.Add.Annotation(same, ScottPlot.Alignment.LowerRight));
            }

            if (_curves.Where(c => c.Points is { Count: >= 2 }).All(c => c.Disabled))
                StyleNote(plot.Add.Annotation("Boost disabled in tune", ScottPlot.Alignment.MiddleCenter));

            _plot.Refresh();
        }

        private static void StyleNote(ScottPlot.Plottables.Annotation note)
        {
            note.LabelFontName = "Segoe UI";
            note.LabelFontSize = 12;
            note.LabelFontColor = StewMacChart.Series(6);
            note.LabelBackgroundColor = ScottPlot.Colors.Transparent;
            note.LabelBorderColor = ScottPlot.Colors.Transparent;
            note.LabelShadowColor = ScottPlot.Colors.Transparent;
        }
    }
}
