using ScottPlot.WPF;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CastleOverlayV2.Controls
{
    /// <summary>Hosts one to three plot controls in vertically resizable panes (native WPF, drag bars between).</summary>
    internal sealed class ChartStack : Grid
    {
        private const double MinPaneHeight = 60;

        private readonly WpfPlot[] _plots;
        // Each plot lives in its own cell for good, so the cursor box can sit over whichever one is hovered.
        private readonly Grid[] _cells;
        private double[] _heights = { 1.0 };
        private bool _applyingLayout;

        public ChartStack(WpfPlot firstPlot)
        {
            ArgumentNullException.ThrowIfNull(firstPlot);

            _plots = new[] { firstPlot, new WpfPlot(), new WpfPlot() };
            _cells = _plots.Select(plot =>
            {
                // The chart has no keyboard function, so it is not a tab stop; a screen reader still names it.
                plot.IsTabStop = false;
                System.Windows.Automation.AutomationProperties.SetName(plot, "Chart");
                var cell = new Grid();
                cell.Children.Add(plot);
                return cell;
            }).ToArray();
            SetPaneCount(1);
        }

        public event Action<IReadOnlyList<double>>? PaneHeightsChanged;

        public int PaneCount { get; private set; }
        public IReadOnlyList<WpfPlot> PaneControls => _plots.Take(PaneCount).ToArray();
        public IReadOnlyList<double> PaneHeights => _heights.ToArray();

        public WpfPlot GetPaneControl(int paneIndex) => _plots[paneIndex];

        /// <summary>The panel that holds the pane's plot. Overlays (the cursor box) go in here.</summary>
        public Grid GetPaneCell(int paneIndex) => _cells[paneIndex];

        public void SetPaneCount(int paneCount)
        {
            if (paneCount is < 1 or > 3)
                throw new ArgumentOutOfRangeException(nameof(paneCount));
            if (PaneCount == paneCount && Children.Count > 0)
                return;

            PaneCount = paneCount;
            _heights = Enumerable.Repeat(1.0 / paneCount, paneCount).ToArray();
            RebuildLayout();
        }

        public void SetPaneHeights(IEnumerable<double>? heights)
        {
            double[] values = heights?.Take(PaneCount).ToArray() ?? Array.Empty<double>();
            if (values.Length != PaneCount || values.Any(value => !double.IsFinite(value) || value <= 0))
                values = Enumerable.Repeat(1.0 / PaneCount, PaneCount).ToArray();

            double total = values.Sum();
            _heights = values.Select(value => value / total).ToArray();
            ApplyHeights();
        }

        private void RebuildLayout()
        {
            _applyingLayout = true;
            try
            {
                Children.Clear();
                RowDefinitions.Clear();
                for (int i = 0; i < PaneCount; i++)
                {
                    if (i > 0)
                    {
                        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                        var splitter = new GridSplitter
                        {
                            ResizeDirection = GridResizeDirection.Rows,
                            ResizeBehavior = GridResizeBehavior.PreviousAndNext,
                            HorizontalAlignment = HorizontalAlignment.Stretch,
                            VerticalAlignment = VerticalAlignment.Center,
                            Height = 8,
                        };
                        splitter.SetResourceReference(StyleProperty, "BrandSplitter");
                        System.Windows.Automation.AutomationProperties.SetName(splitter, "Resize chart panes");
                        splitter.DragCompleted += (_, _) => CaptureHeights();
                        SetRow(splitter, RowDefinitions.Count - 1);
                        Children.Add(splitter);
                    }

                    RowDefinitions.Add(new RowDefinition { MinHeight = MinPaneHeight });
                    Grid cell = _cells[i];
                    SetRow(cell, RowDefinitions.Count - 1);
                    Children.Add(cell);
                }
            }
            finally
            {
                _applyingLayout = false;
            }
            ApplyHeights();
        }

        private void ApplyHeights()
        {
            if (_applyingLayout) return;
            int pane = 0;
            foreach (RowDefinition row in RowDefinitions)
            {
                if (row.Height.IsAuto) continue;
                row.Height = new GridLength(_heights[Math.Min(pane, _heights.Length - 1)], GridUnitType.Star);
                pane++;
            }
        }

        private void CaptureHeights()
        {
            var actual = RowDefinitions.Where(row => !row.Height.IsAuto)
                .Select(row => Math.Max(row.ActualHeight, 1.0)).ToArray();
            if (actual.Length != PaneCount) return;

            double total = actual.Sum();
            _heights = actual.Select(h => Math.Max(h / total, 0.001)).ToArray();
            double sum = _heights.Sum();
            _heights = _heights.Select(h => h / sum).ToArray();
            ApplyHeights();
            PaneHeightsChanged?.Invoke(PaneHeights);
        }
    }
}
