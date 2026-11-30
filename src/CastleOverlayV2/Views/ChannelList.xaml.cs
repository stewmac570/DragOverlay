using CastleOverlayV2.Models;
using CastleOverlayV2.Services;
using CastleOverlayV2.Utils;
using StewMac.Theme;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Drawing = System.Drawing;

namespace CastleOverlayV2.Views
{
    /// <summary>
    /// Channel list down the left of the Logs page. One row per channel, grouped by source (ESC, GPS,
    /// Mini Logger). Each row has: tick (show on chart), colour box, B (bold line), line size, a pane
    /// number when the chart has more than one pane, the name (click to show the channel in the cursor
    /// box and give it the visible Y axis) and the value at the cursor for runs 1, 2 and 3. Hovering a
    /// row shows each run's max and average.
    /// </summary>
    public partial class ChannelList : UserControl
    {
        private const double CollapsedWidth = 32;
        private const double MinPanelWidth = 420;
        private const double MaxPanelWidth = 900;
        private const double MinChartWidth = 300;

        // ---- Public surface ---------------------------------------------------
        public event Action<string, bool>? ChannelVisibilityChanged;
        public event Action<bool>? RpmModeChanged;
        public event Action<string>? ChannelFocused;
        /// <summary>Colour picked for a channel; null means back to the default colour.</summary>
        public event Action<string, Drawing.Color?>? ChannelColorChanged;
        public event Action<string, bool>? ChannelBoldChanged;
        /// <summary>Line size changed: channel, height (0.1..1), position (0 bottom..1 top).</summary>
        public event Action<string, double, double>? ChannelBandChanged;
        public event Action<int>? PaneCountChanged;
        public event Action? BySourcePanesRequested;
        /// <summary>Channel and user-facing pane number (1..3).</summary>
        public event Action<string, int>? ChannelPaneChanged;
        /// <summary>The set of channels picked for the cursor box changed.</summary>
        public event Action<IReadOnlyCollection<string>>? CursorChannelsChanged;
        /// <summary>The user finished dragging the list's right edge to this width.</summary>
        public event Action<int>? PanelWidthChanged;

        // ---- State ----------------------------------------------------------
        // User-facing pane number (1..3) -> focused channel. More than one row can be focused.
        private readonly Dictionary<int, string> _focusedChannels = new();
        private bool _isFourPole;
        private readonly Dictionary<string, Row> _rows = new();
        private readonly Dictionary<ChannelGroup, GroupHeader> _groups = new();
        private readonly Dictionary<string, Drawing.Color> _colors = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _bold = new(StringComparer.OrdinalIgnoreCase);
        // Channels picked (by clicking their row) to show in the box that follows the chart cursor.
        private readonly HashSet<string> _picked = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, (double Height, double Position)> _bands = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _channelPanes = new(StringComparer.OrdinalIgnoreCase);
        private int _paneCount = 1;
        private double _expandedWidth = 420;
        private bool _collapsed;
        private bool _dragging;
        private double _dragStartX;
        private double _dragStartWidth;

        public ChannelList(List<string> channelNames, Dictionary<string, bool> initialStates)
        {
            InitializeComponent();
            Width = _expandedWidth;
            AutomationProperties.SetName(CollapseButton, "Hide the channel list");
            AutomationProperties.SetName(ExpandButton, "Show the channel list");

            BuildKeyRow();

            // GPS and Mini Logger sections show from the start, empty until a log loads.
            foreach (var group in new[] { ChannelGroup.Esc, ChannelGroup.Gps, ChannelGroup.Logger })
                EnsureGroup(group);

            foreach (var ch in channelNames)
            {
                bool visible = initialStates.TryGetValue(ch, out var v) && v;
                AddChannel(ch, visible);
            }

            // Default colours follow the theme: repaint the boxes when light and dark switch.
            Loaded += (_, _) => ThemeService.Changed += OnThemeChanged;
            Unloaded += (_, _) => ThemeService.Changed -= OnThemeChanged;
        }

        private void OnThemeChanged(bool dark)
        {
            foreach (var (name, row) in _rows)
                row.SetColor(ColorFor(name));
        }

        // ============================================================
        // Public API
        // ============================================================

        public void AddChannel(string channelName, bool initialVisible)
        {
            if (_rows.ContainsKey(channelName)) return;

            EnsureGroup(GroupOf(channelName));

            var row = new Row(channelName, initialVisible);
            row.SetColor(ColorFor(channelName));
            row.SetBold(_bold.Contains(channelName));
            row.SetBandActive(_bands.ContainsKey(channelName));
            row.SetFocused(_focusedChannels.Values.Contains(channelName, StringComparer.OrdinalIgnoreCase));
            row.SetPicked(_picked.Contains(channelName));
            int paneNumber = _channelPanes.TryGetValue(channelName, out int savedPane) ? savedPane : 1;
            _channelPanes[channelName] = paneNumber;
            row.SetPane(paneNumber, _paneCount);
            row.VisibilityToggled += (n, v) => ChannelVisibilityChanged?.Invoke(n, v);
            row.NameClicked += TogglePicked;
            row.ColorClicked += PickColor;
            row.ColorResetClicked += n =>
            {
                _colors.Remove(n);
                _rows[n].SetColor(ColorFor(n));
                ChannelColorChanged?.Invoke(n, null);
            };
            row.BoldClicked += n =>
            {
                bool bold = !_bold.Contains(n);
                if (bold) _bold.Add(n); else _bold.Remove(n);
                _rows[n].SetBold(bold);
                ChannelBoldChanged?.Invoke(n, bold);
            };
            row.BandClicked += ShowBandPopup;
            row.PaneSelected += (name, selectedPane) =>
            {
                _channelPanes[name] = selectedPane;
                row.SetPane(selectedPane, _paneCount);
                ChannelPaneChanged?.Invoke(name, selectedPane);
            };
            _rows[channelName] = row;

            RebuildList();
        }

        /// <summary>Focus a channel in the pane to which that channel is assigned.</summary>
        public void SetFocusedChannel(string channelName)
        {
            int paneNumber = _channelPanes.TryGetValue(channelName, out int assignedPane) ? assignedPane : 1;
            _focusedChannels[paneNumber] = channelName;
            RefreshFocusedRows();
        }

        public void SetFocusedChannels(IReadOnlyDictionary<int, string>? focusedChannels)
        {
            _focusedChannels.Clear();
            if (focusedChannels != null)
            {
                foreach ((int paneNumber, string channel) in focusedChannels)
                    if (paneNumber >= 1 && paneNumber <= _paneCount && !string.IsNullOrWhiteSpace(channel))
                        _focusedChannels[paneNumber] = channel;
            }
            RefreshFocusedRows();
        }

        /// <summary>Saved cursor-box picks. Also applied to channels added later.</summary>
        public void SetCursorChannels(IEnumerable<string> channels)
        {
            _picked.Clear();
            foreach (var c in channels) _picked.Add(c);
            foreach (var (name, row) in _rows) row.SetPicked(_picked.Contains(name));
        }

        public IReadOnlyCollection<string> CursorChannels => _picked;

        public int PaneCount => _paneCount;

        public void SetPaneCount(int paneCount)
        {
            _paneCount = Math.Clamp(paneCount, 1, 3);

            foreach (string channel in _channelPanes.Keys.ToList())
                if (_channelPanes[channel] > _paneCount)
                    _channelPanes[channel] = 1;
            foreach (int paneNumber in _focusedChannels.Keys.Where(number => number > _paneCount).ToList())
                _focusedChannels.Remove(paneNumber);
            foreach ((string name, Row row) in _rows)
                row.SetPane(_channelPanes.TryGetValue(name, out int pane) ? pane : 1, _paneCount);
            RefreshFocusedRows();
        }

        public void ApplyChannelPanes(IReadOnlyDictionary<string, int>? channelPanes)
        {
            if (channelPanes != null)
                foreach ((string channel, int paneNumber) in channelPanes)
                    _channelPanes[channel] = paneNumber >= 1 && paneNumber <= _paneCount ? paneNumber : 1;

            foreach ((string name, Row row) in _rows)
                row.SetPane(_channelPanes.TryGetValue(name, out int pane) ? pane : 1, _paneCount);
            RefreshFocusedRows();
        }

        public IReadOnlyDictionary<string, int> GetChannelPanes() =>
            new Dictionary<string, int>(_channelPanes, StringComparer.OrdinalIgnoreCase);

        private void RefreshFocusedRows()
        {
            foreach ((string name, Row row) in _rows)
                row.SetFocused(_focusedChannels.Values.Contains(name, StringComparer.OrdinalIgnoreCase));
        }

        // Clicking a row adds it to the cursor box (and gives it the chart's Y axis);
        // clicking it again takes it off.
        private void TogglePicked(string channelName)
        {
            bool picked = !_picked.Contains(channelName);
            if (picked) _picked.Add(channelName); else _picked.Remove(channelName);
            _rows[channelName].SetPicked(picked);
            CursorChannelsChanged?.Invoke(_picked);
            if (picked) ChannelFocused?.Invoke(channelName);
        }

        /// <summary>Apply visibility states from a project. Unknown channels are ignored.</summary>
        public void ApplyChannelVisibility(IReadOnlyDictionary<string, bool> visibility)
        {
            foreach (var (name, vis) in visibility)
                if (_rows.TryGetValue(name, out var row))
                    row.SetChannelVisible(vis);
        }

        public Dictionary<string, bool> GetChannelStates() =>
            _rows.ToDictionary(kv => kv.Key, kv => kv.Value.IsChannelVisible);

        /// <summary>Per-run max/avg for a channel, shown in the row's hover tip.</summary>
        public void UpdateChannelStats(string channelName, IReadOnlyList<ChannelRunStats> stats)
        {
            if (_rows.TryGetValue(channelName, out var row))
                row.SetStats(stats.Select(s =>
                    $"{s.DisplayLabel}:  max {Format(channelName, s.Max)}   avg {Format(channelName, s.Avg)}"));
        }

        /// <summary>Per-run values at the cursor. Index 0..2 = run 1..3 (or GPS/Logger 1..3).</summary>
        public void UpdateCursorValues(Dictionary<string, double?[]> values)
        {
            foreach (var (name, vals) in values)
                if (_rows.TryGetValue(name, out var row))
                    row.SetValues(vals.Select(v => v.HasValue ? Format(name, v.Value) : "–").ToArray());
        }

        public bool IsCollapsed => _collapsed;

        /// <summary>Restore a saved list width.</summary>
        public void SetPanelWidth(int width)
        {
            _expandedWidth = Math.Clamp(width, MinPanelWidth, MaxPanelWidth);
            if (!_collapsed) Width = _expandedWidth;
        }

        /// <summary>Slide the list in to a thin strip (true) or back out to full width.</summary>
        public void SetCollapsed(bool collapsed)
        {
            _collapsed = collapsed;
            OpenPane.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
            ClosedPane.Visibility = collapsed ? Visibility.Visible : Visibility.Collapsed;
            Width = collapsed ? CollapsedWidth : _expandedWidth;
        }

        public void SetRpmMode(bool isFourPole) => _isFourPole = isFourPole;

        public bool IsFourPole => _isFourPole;

        // Picks from the View menu, raised as if the user changed them here.
        public void RequestPaneCount(int paneCount)
        {
            SetPaneCount(paneCount);
            PaneCountChanged?.Invoke(_paneCount);
        }

        public void RequestBySourcePanes() => BySourcePanesRequested?.Invoke();

        public void RequestRpmMode(bool isFourPole)
        {
            if (isFourPole == _isFourPole) return;
            SetRpmMode(isFourPole);
            RpmModeChanged?.Invoke(_isFourPole);
        }

        /// <summary>Saved colour / bold / line size choices. Also applied to channels added later.</summary>
        public void ApplyDisplaySettings(
            IReadOnlyDictionary<string, Drawing.Color> colors,
            IEnumerable<string> boldChannels,
            IReadOnlyDictionary<string, (double Height, double Position)> bands)
        {
            foreach (var (name, color) in colors) _colors[name] = color;
            foreach (var name in boldChannels) _bold.Add(name);
            foreach (var (name, band) in bands) _bands[name] = band;

            foreach (var (name, row) in _rows)
            {
                row.SetColor(ColorFor(name));
                row.SetBold(_bold.Contains(name));
                row.SetBandActive(_bands.ContainsKey(name));
            }
        }

        // ============================================================
        // Layout: collapse, resize grip, key row
        // ============================================================

        private void Collapse_Click(object sender, RoutedEventArgs e) => SetCollapsed(true);
        private void Expand_Click(object sender, RoutedEventArgs e) => SetCollapsed(false);

        private void Grip_MouseDown(object sender, MouseButtonEventArgs e)
        {
            _dragging = true;
            _dragStartX = e.GetPosition(this).X;
            _dragStartWidth = Width;
            Grip.CaptureMouse();
            e.Handled = true;
        }

        private void Grip_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_dragging) return;
            // Leave room for the chart: the list can take what the page has left, up to the maximum.
            double page = (Parent as FrameworkElement)?.ActualWidth ?? 0;
            double max = page > 0 ? Math.Min(MaxPanelWidth, page - MinChartWidth) : MaxPanelWidth;
            double width = _dragStartWidth + e.GetPosition(this).X - _dragStartX;
            _expandedWidth = Width = Math.Clamp(width, MinPanelWidth, Math.Max(MinPanelWidth, max));
        }

        private void Grip_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_dragging) return;
            _dragging = false;
            Grip.ReleaseMouseCapture();
            PanelWidthChanged?.Invoke((int)Math.Round(Width));
        }

        // Keep the run key lined up with the value columns when the scroll bar shows.
        private void Scroller_ScrollChanged(object sender, ScrollChangedEventArgs e) => UpdateKeyInset();

        private void UpdateKeyInset()
        {
            double bar = Scroller.ComputedVerticalScrollBarVisibility == Visibility.Visible ? SystemParameters.VerticalScrollBarWidth : 0;
            KeyRow.Padding = new Thickness(10, 3, 6 + bar, 3);
        }

        private void BuildKeyRow()
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < 3; i++)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "V" + i, MinWidth = 46 });

            var label = new TextBlock { Text = "Value at cursor  ·  run", FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiaryBrush");
            grid.Children.Add(label);

            for (int i = 0; i < 3; i++)
            {
                var key = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 4, 0) };
                var line = new Line { X1 = 0, X2 = 16, Y1 = 0, Y2 = 0, StrokeThickness = 2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
                line.SetResourceReference(Shape.StrokeProperty, "TextSecondaryBrush");
                line.StrokeDashArray = RunDash(i);
                var number = new TextBlock { Text = (i + 1).ToString(), FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
                number.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
                key.Children.Add(line);
                key.Children.Add(number);
                Grid.SetColumn(key, i + 1);
                grid.Children.Add(key);
            }
            KeyRow.Child = grid;
        }

        // Run 1 solid, run 2 dashed, run 3 dotted: the same as the lines on the chart.
        private static DoubleCollection RunDash(int index) => index switch
        {
            1 => new DoubleCollection { 3, 2 },
            2 => new DoubleCollection { 1, 1.5 },
            _ => new DoubleCollection()
        };

        // ============================================================
        // Groups and rows
        // ============================================================

        private enum ChannelGroup { Esc, Gps, Logger }

        private static ChannelGroup GroupOf(string channelName) =>
            channelName.StartsWith("RaceBox", StringComparison.Ordinal) ? ChannelGroup.Gps
            : channelName.StartsWith("Logger", StringComparison.Ordinal) ? ChannelGroup.Logger
            : ChannelGroup.Esc;

        private static string GroupTitle(ChannelGroup group) => group switch
        {
            ChannelGroup.Gps => "GPS (RaceBox)",
            ChannelGroup.Logger => "Mini Logger",
            _ => "ESC (Castle)"
        };

        private void EnsureGroup(ChannelGroup group)
        {
            if (_groups.ContainsKey(group)) return;
            var header = new GroupHeader(GroupTitle(group));
            header.Click += (_, _) =>
            {
                header.Expanded = !header.Expanded;
                RebuildList();
            };
            _groups[group] = header;
            RebuildList();
        }

        private void RebuildList()
        {
            List.Children.Clear();
            foreach (var group in new[] { ChannelGroup.Esc, ChannelGroup.Gps, ChannelGroup.Logger })
            {
                if (!_groups.TryGetValue(group, out var header)) continue;
                var rows = _rows.Values.Where(r => GroupOf(r.ChannelName) == group).ToList();
                header.SetCount(rows.Count);
                List.Children.Add(header);
                if (!header.Expanded) continue;
                foreach (var row in rows)
                    List.Children.Add(row);
            }
        }

        private Drawing.Color ColorFor(string channelName)
        {
            if (_colors.TryGetValue(channelName, out var c)) return c;
            var sc = ChannelColorMap.GetColor(channelName);
            return Drawing.Color.FromArgb(sc.R, sc.G, sc.B);
        }

        private void PickColor(string channelName)
        {
            using var dlg = new System.Windows.Forms.ColorDialog { Color = ColorFor(channelName), FullOpen = true, AnyColor = true };
            var owner = Window.GetWindow(this);
            var result = owner != null ? dlg.ShowDialog(new Win32Owner(owner)) : dlg.ShowDialog();
            if (result != System.Windows.Forms.DialogResult.OK) return;
            _colors[channelName] = dlg.Color;
            _rows[channelName].SetColor(dlg.Color);
            ChannelColorChanged?.Invoke(channelName, dlg.Color);
        }

        private void ShowBandPopup(string channelName, FrameworkElement anchor)
        {
            var (height, position) = _bands.TryGetValue(channelName, out var b) ? b : (1.0, 0.0);
            var popup = new BandPopup(DisplayName(channelName), ColorFor(channelName), height, position, anchor);
            popup.BandChanged += (h, p) =>
            {
                if (h >= 1.0) _bands.Remove(channelName);
                else _bands[channelName] = (h, p);
                _rows[channelName].SetBandActive(h < 1.0);
                ChannelBandChanged?.Invoke(channelName, h, p);
            };
            popup.IsOpen = true;
        }

        internal static string DisplayName(string channelName) => ChannelText.DisplayName(channelName);

        private static string Format(string channelName, double v) => ChannelText.Format(channelName, v);

        private static SolidColorBrush Brush(Drawing.Color c) => new(Color.FromRgb(c.R, c.G, c.B));

        // ============================================================
        // Nested: group header
        // ============================================================
        private sealed class GroupHeader : Button
        {
            private readonly string _title;
            private int _count;
            private bool _expanded = true;

            public bool Expanded
            {
                get => _expanded;
                set { _expanded = value; UpdateText(); }
            }

            public GroupHeader(string title)
            {
                _title = title;
                this.SetResourceReference(StyleProperty, "DoGroupHeader");
                UpdateText();
            }

            public void SetCount(int count)
            {
                _count = count;
                UpdateText();
            }

            private void UpdateText()
            {
                string text = _count == 0
                    ? $"▸  {_title}   (no log loaded)"
                    : $"{(_expanded ? "▾" : "▸")}  {_title}   ({_count})";
                Content = text;
                AutomationProperties.SetName(this, _count == 0 ? $"{_title}, no log loaded"
                    : $"{_title}, {_count} channels, {(_expanded ? "open" : "closed")}");
            }
        }

        // ============================================================
        // Nested: one channel row
        // ============================================================
        private sealed class Row : Border
        {
            public string ChannelName { get; }
            public bool IsChannelVisible { get; private set; }

            public event Action<string, bool>? VisibilityToggled;
            public event Action<string>? NameClicked;
            public event Action<string>? ColorClicked;
            public event Action<string>? ColorResetClicked;
            public event Action<string>? BoldClicked;
            public event Action<string, FrameworkElement>? BandClicked;
            public event Action<string, int>? PaneSelected;

            private readonly CheckBox _tick = new();
            private readonly Button _swatch = new();
            private readonly ToggleButton _bold = new() { Content = "B" };
            private readonly ToggleButton _band = new() { Content = "↕" };
            private readonly Button _pane = new() { Content = "1" };
            private readonly Button _nameButton = new();
            private readonly TextBlock _name = new();
            private readonly TextBlock[] _values = new TextBlock[3];
            private bool _focused;
            private bool _picked;
            private bool _bandActive;
            private bool _boldOn;
            private int _paneCount = 1;
            private int _paneNumber = 1;

            public Row(string channelName, bool initialVisible)
            {
                ChannelName = channelName;
                IsChannelVisible = initialVisible;
                string shown = DisplayName(channelName);

                BorderThickness = new Thickness(0, 0, 0, 1);
                Padding = new Thickness(0, 3, 6, 3);
                Cursor = Cursors.Hand;
                this.SetResourceReference(BorderBrushProperty, "DividerBrush");
                MouseLeftButtonUp += (_, e) =>
                {
                    // A click on one of the row's own buttons is theirs; the rest of the row picks the channel.
                    if (e.OriginalSource is DependencyObject d && InsideButton(d)) return;
                    NameClicked?.Invoke(ChannelName);
                };

                var grid = new Grid();
                for (int i = 0; i < 5; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                for (int i = 0; i < 3; i++)
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "V" + i, MinWidth = 46 });

                _tick.SetResourceReference(StyleProperty, "BrandCheck");
                _tick.IsChecked = initialVisible;
                _tick.VerticalAlignment = VerticalAlignment.Center;
                _tick.Margin = new Thickness(4, 0, 8, 0);
                _tick.ToolTip = "Show on the chart";
                AutomationProperties.SetName(_tick, $"Show {shown} on the chart");
                _tick.Click += (_, _) =>
                {
                    SetChannelVisible(_tick.IsChecked == true);
                    VisibilityToggled?.Invoke(ChannelName, IsChannelVisible);
                };

                _swatch.SetResourceReference(StyleProperty, "DoSwatch");
                _swatch.VerticalAlignment = VerticalAlignment.Center;
                _swatch.Margin = new Thickness(0, 0, 6, 0);
                _swatch.ToolTip = "Click to pick a colour. Right-click for the default colour.";
                AutomationProperties.SetName(_swatch, $"Colour of {shown}");
                _swatch.Click += (_, _) => ColorClicked?.Invoke(ChannelName);
                _swatch.MouseRightButtonUp += (_, e) =>
                {
                    ColorResetClicked?.Invoke(ChannelName);
                    e.Handled = true;
                };

                _bold.SetResourceReference(StyleProperty, "DoMiniToggle");
                _bold.Margin = new Thickness(0, 0, 4, 0);
                _bold.ToolTip = "Bold line";
                AutomationProperties.SetName(_bold, $"Bold line for {shown}");
                _bold.Click += (_, _) =>
                {
                    _bold.IsChecked = _boldOn; // the list decides; it calls SetBold back
                    BoldClicked?.Invoke(ChannelName);
                };

                _band.SetResourceReference(StyleProperty, "DoMiniToggle");
                _band.Margin = new Thickness(0, 0, 4, 0);
                _band.ToolTip = "Line size: squeeze this channel into part of the chart";
                AutomationProperties.SetName(_band, $"Line size for {shown}");
                _band.Click += (_, _) =>
                {
                    _band.IsChecked = _bandActive;
                    BandClicked?.Invoke(ChannelName, _band);
                };

                _pane.SetResourceReference(StyleProperty, "DoMiniButton");
                _pane.Margin = new Thickness(0, 0, 4, 0);
                _pane.ToolTip = "Move this channel to another chart pane. Left-click goes to the next, right-click picks one.";
                AutomationProperties.SetName(_pane, $"Chart pane of {shown}");
                _pane.Click += (_, _) => PaneSelected?.Invoke(ChannelName, _paneNumber % _paneCount + 1);
                _pane.MouseRightButtonUp += (_, e) =>
                {
                    var menu = new ContextMenu();
                    menu.SetResourceReference(StyleProperty, "BrandContextMenu");
                    for (int n = 1; n <= _paneCount; n++)
                    {
                        int selected = n;
                        var item = new MenuItem { Header = $"Pane {n}", IsChecked = n == _paneNumber };
                        item.Click += (_, _) => PaneSelected?.Invoke(ChannelName, selected);
                        menu.Items.Add(item);
                    }
                    menu.PlacementTarget = _pane;
                    menu.Placement = PlacementMode.Bottom;
                    menu.IsOpen = true;
                    e.Handled = true;
                };

                _name.Text = shown;
                _name.FontSize = 12;
                _nameButton.Content = _name;
                _nameButton.SetResourceReference(StyleProperty, "DoChipButton");
                _nameButton.HorizontalAlignment = HorizontalAlignment.Left;
                _nameButton.Padding = new Thickness(2, 0, 2, 0);
                AutomationProperties.SetName(_nameButton, $"{shown}: show in the cursor box");
                _nameButton.Click += (_, _) => NameClicked?.Invoke(ChannelName);

                var visual = new UIElement[] { _tick, _swatch, _bold, _band, _pane, _nameButton };
                for (int i = 0; i < visual.Length; i++)
                {
                    Grid.SetColumn(visual[i], i);
                    grid.Children.Add(visual[i]);
                }

                for (int i = 0; i < 3; i++)
                {
                    _values[i] = new TextBlock
                    {
                        FontSize = 12,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(4, 0, 4, 0),
                    };
                    Grid.SetColumn(_values[i], 6 + i);
                    grid.Children.Add(_values[i]);
                }

                var dock = new DockPanel { LastChildFill = true };
                DockPanel.SetDock(_bar, Dock.Left);
                _bar.Margin = new Thickness(0, -3, 5, -3);
                dock.Children.Add(_bar);
                dock.Children.Add(grid);
                Child = dock;
                SetStats(Array.Empty<string>());
                ApplyVisibleState();
                ApplyPickedLook();
            }

            private static bool InsideButton(DependencyObject d)
            {
                while (d != null)
                {
                    if (d is ButtonBase) return true;
                    d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
                }
                return false;
            }

            public void SetChannelVisible(bool visible)
            {
                IsChannelVisible = visible;
                _tick.IsChecked = visible;
                ApplyVisibleState();
            }

            public void SetPicked(bool picked)
            {
                _picked = picked;
                ApplyPickedLook();
            }

            public void SetFocused(bool focused)
            {
                _focused = focused;
                _name.FontWeight = focused ? FontWeights.Bold : FontWeights.Normal;
                ApplyVisibleState();
            }

            public void SetColor(Drawing.Color color) => _swatch.Background = Brush(color);
            public void SetBold(bool bold) { _boldOn = bold; _bold.IsChecked = bold; }
            public void SetBandActive(bool active) { _bandActive = active; _band.IsChecked = active; }

            public void SetPane(int paneNumber, int paneCount)
            {
                _paneCount = Math.Clamp(paneCount, 1, 3);
                _paneNumber = Math.Clamp(paneNumber, 1, _paneCount);
                _pane.Content = _paneNumber.ToString();
                _pane.Visibility = _paneCount > 1 ? Visibility.Visible : Visibility.Collapsed;
            }

            public void SetValues(string[] values)
            {
                for (int i = 0; i < 3; i++)
                {
                    string text = i < values.Length ? values[i] : "";
                    if (_values[i].Text != text)
                        _values[i].Text = text;
                }
            }

            public void SetStats(IEnumerable<string> lines)
            {
                string tip = DisplayName(ChannelName) + "  (click the row to show it in the cursor box)";
                var list = lines.ToList();
                if (list.Count > 0)
                    tip += Environment.NewLine + string.Join(Environment.NewLine, list);
                _nameButton.ToolTip = tip;
                foreach (var v in _values) v.ToolTip = tip;
            }

            private void ApplyVisibleState()
            {
                string nameBrush = !IsChannelVisible ? "TextDisabledBrush" : _focused ? "MainDeepBrush" : "TextPrimaryBrush";
                _name.SetResourceReference(TextBlock.ForegroundProperty, nameBrush);
                foreach (var v in _values)
                    v.SetResourceReference(TextBlock.ForegroundProperty, IsChannelVisible ? "TextPrimaryBrush" : "TextDisabledBrush");
            }

            // A picked row (shown in the cursor box) gets the gold tint and a gold bar on its left edge.
            private void ApplyPickedLook()
            {
                if (_picked) this.SetResourceReference(BackgroundProperty, "MainTintBrush");
                else ClearValue(BackgroundProperty);
                if (_picked) _bar.SetResourceReference(Border.BackgroundProperty, "MainBrush");
                else _bar.ClearValue(Border.BackgroundProperty);
            }

            private readonly Border _bar = new() { Width = 3 };
        }

        // ============================================================
        // Nested: line size popup (Height + Position sliders)
        // ============================================================
        private sealed class BandPopup : Popup
        {
            public event Action<double, double>? BandChanged;

            private readonly Slider _height;
            private readonly Slider _position;
            private readonly TextBlock _heightValue;
            private readonly TextBlock _positionValue;

            public BandPopup(string channelTitle, Drawing.Color channelColor, double height, double position, FrameworkElement anchor)
            {
                PlacementTarget = anchor;
                Placement = PlacementMode.Right;
                StaysOpen = false;
                AllowsTransparency = true;

                var panel = new Grid { Margin = new Thickness(0) };
                panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });
                panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 56 });
                for (int i = 0; i < 4; i++) panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
                titleRow.Children.Add(new Border { MinWidth = 14, MinHeight = 14, CornerRadius = new CornerRadius(3), Background = Brush(channelColor), Margin = new Thickness(0, 0, 8, 0) });
                var title = new TextBlock { Text = $"{channelTitle}: line size", FontWeight = FontWeights.SemiBold, FontSize = 12 };
                title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
                titleRow.Children.Add(title);
                Grid.SetColumnSpan(titleRow, 3);
                panel.Children.Add(titleRow);

                _height = MakeSlider(10, 100, (int)Math.Round(height * 100), "Line height");
                _position = MakeSlider(0, 100, (int)Math.Round(position * 100), "Line position");
                _heightValue = MakeValue();
                _positionValue = MakeValue();
                AddRow(panel, 1, "Height", _height, _heightValue);
                AddRow(panel, 2, "Position", _position, _positionValue);

                var reset = new Button { Content = "Reset to full", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
                reset.SetResourceReference(StyleProperty, "PlainButton");
                reset.Height = double.NaN;
                reset.MinHeight = 28;
                Grid.SetRow(reset, 3);
                Grid.SetColumnSpan(reset, 3);
                reset.Click += (_, _) =>
                {
                    _height.Value = 100;
                    _position.Value = 0;
                };
                panel.Children.Add(reset);

                var card = new Border { Padding = new Thickness(12), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Child = panel, Margin = new Thickness(4) };
                card.SetResourceReference(Border.BackgroundProperty, "CardBackgroundBrush");
                card.SetResourceReference(Border.BorderBrushProperty, "FieldBorderBrush");
                card.SetResourceReference(UIElement.EffectProperty, "MenuShadow");
                Child = card;

                _height.ValueChanged += (_, _) => Changed();
                _position.ValueChanged += (_, _) => Changed();
                UpdateLabels();
            }

            private static void AddRow(Grid grid, int row, string caption, Slider slider, TextBlock value)
            {
                var label = new TextBlock { Text = caption, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
                label.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
                Grid.SetRow(label, row);
                Grid.SetRow(slider, row);
                Grid.SetColumn(slider, 1);
                Grid.SetRow(value, row);
                Grid.SetColumn(value, 2);
                grid.Children.Add(label);
                grid.Children.Add(slider);
                grid.Children.Add(value);
            }

            private void Changed()
            {
                UpdateLabels();
                BandChanged?.Invoke(_height.Value / 100.0, _position.Value / 100.0);
            }

            private void UpdateLabels()
            {
                int h = (int)_height.Value, p = (int)_position.Value;
                _heightValue.Text = $"{h}%";
                _position.IsEnabled = h < 100;
                _positionValue.Text = h >= 100 ? "–"
                    : p <= 5 ? "Bottom"
                    : p >= 95 ? "Top"
                    : p is >= 45 and <= 55 ? "Middle"
                    : $"{p}%";
            }

            private static Slider MakeSlider(int min, int max, int value, string name)
            {
                var slider = new Slider
                {
                    Minimum = min,
                    Maximum = max,
                    Value = Math.Clamp(value, min, max),
                    SmallChange = 5,
                    LargeChange = 10,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 4, 0, 4),
                };
                AutomationProperties.SetName(slider, name);
                return slider;
            }

            private static TextBlock MakeValue()
            {
                var text = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
                text.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
                return text;
            }
        }
    }
}
