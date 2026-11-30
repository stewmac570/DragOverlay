using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CastleOverlayV2.Controls
{
    /// <summary>
    /// Small box that sits beside the chart cursor and moves with it: the time, then one
    /// line per visible channel with its colour and its value for runs 1, 2 and 3.
    /// Mouse events pass through it to the chart underneath. Native WPF; every colour comes from the theme.
    /// </summary>
    public sealed class CursorReadout : Border
    {
        public sealed record Line(string Name, System.Windows.Media.Color Color, string[] Values);

        private const double Offset = 16; // gap between the cursor and the box
        private const double NameWidth = 96;
        private const double ValueWidth = 62;

        private readonly Grid _grid = new();

        /// <summary>The "run 1, run 2, run 3" headings over the value columns. The TC chart has no runs, so it turns them off.</summary>
        public bool ShowRunHeadings { get; set; } = true;

        public CursorReadout()
        {
            SetResourceReference(StyleProperty, "DoReadout");
            IsHitTestVisible = false;
            HorizontalAlignment = HorizontalAlignment.Left;
            VerticalAlignment = VerticalAlignment.Top;
            Visibility = Visibility.Collapsed;
            Child = _grid;
        }

        /// <summary>Show the box beside the cursor at DIP position (x, y) inside a host of the given size.</summary>
        public void ShowAt(double x, double y, double hostWidth, double hostHeight, double timeSeconds, IReadOnlyList<Line> lines)
        {
            if (lines.Count == 0)
            {
                Visibility = Visibility.Collapsed;
                return;
            }

            int columns = 1;
            foreach (var line in lines)
                for (int i = line.Values.Length - 1; i >= 0; i--)
                    if (line.Values[i] != "–") { columns = Math.Max(columns, i + 1); break; }

            Build(timeSeconds, lines, columns);
            Visibility = Visibility.Visible;
            Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double width = DesiredSize.Width;
            double height = DesiredSize.Height;

            // Right of the cursor, or left when it would run off the chart.
            double left = x + Offset;
            if (left + width > hostWidth) left = x - Offset - width;
            double top = Math.Clamp(y - height / 2, 0, Math.Max(0, hostHeight - height));
            Margin = new Thickness(Math.Max(0, left), top, 0, 0);
        }

        public void Hide() => Visibility = Visibility.Collapsed;

        private void Build(double timeSeconds, IReadOnlyList<Line> lines, int columns)
        {
            _grid.Children.Clear();
            _grid.RowDefinitions.Clear();
            _grid.ColumnDefinitions.Clear();
            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NameWidth) });
            for (int i = 0; i < columns; i++)
                _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ValueWidth) });

            AddRow();
            var time = Text("DoReadoutTimeText", $"{timeSeconds:0.000} s");
            Grid.SetColumn(time, 0);
            Grid.SetColumnSpan(time, 2);
            _grid.Children.Add(time);
            if (ShowRunHeadings)
                for (int i = 0; i < columns; i++)
                    AddCell(0, 2 + i, Text("DoReadoutDimText", $"run {i + 1}", right: true));

            for (int row = 0; row < lines.Count; row++)
            {
                var line = lines[row];
                AddRow();
                var swatch = new Border
                {
                    Width = 9, Height = 9, Margin = new Thickness(0, 0, 6, 0),
                    Background = new SolidColorBrush(line.Color),
                    VerticalAlignment = VerticalAlignment.Center
                };
                AddCell(row + 1, 0, swatch);
                var name = Text("DoReadoutText", line.Name);
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                AddCell(row + 1, 1, name);
                for (int i = 0; i < columns && i < line.Values.Length; i++)
                    AddCell(row + 1, 2 + i, Text("DoReadoutText", line.Values[i], right: true));
            }
        }

        private void AddRow() => _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        private void AddCell(int row, int column, UIElement element)
        {
            Grid.SetRow(element, row);
            Grid.SetColumn(element, column);
            _grid.Children.Add(element);
        }

        private static TextBlock Text(string style, string text, bool right = false)
        {
            var block = new TextBlock { Text = text, Margin = new Thickness(0, 1, 0, 1) };
            block.SetResourceReference(FrameworkElement.StyleProperty, style);
            if (right) block.TextAlignment = TextAlignment.Right;
            return block;
        }
    }
}
