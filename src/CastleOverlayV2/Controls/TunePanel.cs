using CastleOverlayV2.Models;
using CastleOverlayV2.Services;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CastleOverlayV2.Controls
{
    /// <summary>One column of the tune comparison: a loaded Castle run and its tune.</summary>
    /// <param name="Slot">Castle slot 1..3, or 0 for a tune previewed without a run.</param>
    public sealed record TuneRunColumn(int Slot, string LogName, TuneSettings? Tune);

    /// <summary>
    /// The Tune page: every loaded run's tune side by side, native WPF on the Stew Mac theme.
    /// Left: a settings table, one column per run, rows that differ marked amber, with "Show only differences".
    /// The groups used for tuning (radio throttle speed, boost, turbo) stay open; the rest start folded into a strip
    /// above the table with an amber count of what differs. The radio throttle speed rows are typed in per run.
    /// Right: the throttle and boost-by-throttle curves of every tune on one chart each.
    /// </summary>
    public sealed class TunePanel : UserControl
    {
        private const double ValueColumnMinWidth = 120;
        private const double SettingColumnWidth = 190; // labels wrap inside it
        private const string RadioKey = "Radio throttle speed";
        private const string RadioTitle = "Radio throttle speed (typed in, saved with the project)";
        private const string OtherKey = "Other settings";

        public event Action<int?>? AttachTuneRequested;
        public event Action<int, RadioTuneSettings>? RadioSettingsChanged;

        private readonly ConfigService? _config;
        private readonly CheckBox _onlyDiffs;
        private readonly Border _diffChip;
        private readonly TextBlock _diffText;
        private readonly Border _strip;
        private readonly WrapPanel _stripButtons;
        private readonly Border _tableCard;
        private readonly Border _emptyState;
        private readonly Grid _headerGrid = new();
        private readonly Grid _bodyGrid = new();
        private readonly ScrollViewer _bodyScroll;
        private readonly TuneCurvePreview _throttleCurve = new(seriesIndex: 1);
        private readonly TuneCurvePreview _boostCurve = new(seriesIndex: 2);

        private IReadOnlyList<TuneRunColumn> _columns = Array.Empty<TuneRunColumn>();
        private readonly List<GroupModel> _groups = new();
        // Working copy of each run's radio settings (slot -> settings), edited in place.
        private readonly Dictionary<int, RadioTuneSettings> _radio = new();
        // Open or folded choice per group, kept across rebuilds (and, with a config, across restarts).
        private readonly Dictionary<string, bool> _open = new(StringComparer.OrdinalIgnoreCase);

        // ---- Which .dat settings to show, grouped. Anything not listed lands in "Other settings". ----
        private static readonly (string Group, (string Key, string Label)[] Rows)[] SettingGroups =
        {
            ("Boost", new[]
            {
                ("Boost Mode Enable", "Boost on"),
                ("Boost Timing Mode", "Boost mode"),
                ("Boost Timing Amount", "Boost timing"),
                ("Boost RPM Activation Range - Start RPM", "Boost start RPM"),
                ("Boost RPM Activation Range - End RPM", "Boost end RPM"),
                ("Boost Throttle Activation Range - Start RPM", "Boost start throttle"),
                ("Boost Throttle Activation Range - End RPM", "Boost end throttle"),
            }),
            ("Turbo", new[]
            {
                ("Turbo Enable", "Turbo on"),
                ("Turbo Timing Amount", "Turbo timing"),
                ("Activation Throttle Percent", "Turbo activation throttle"),
                ("Acceleration Degrees Per Second", "Turbo ramp up (deg/s)"),
                ("Deceleration Degrees Per Second", "Turbo ramp down (deg/s)"),
            }),
            ("Power and throttle", new[]
            {
                ("Max Power", "Max power"),
                ("Punch Control", "Punch control"),
                ("Start Power", "Start power"),
                ("Start Power Hold Time", "Start power hold time"),
                ("Start Power Ramp Time", "Start power ramp time"),
                ("Throttle Dead Band", "Throttle dead band"),
                ("Current Limiting", "Current limiting"),
                ("RPM Limit", "RPM limit"),
                ("Torque Control Value", "Torque control"),
            }),
            ("Brake", new[]
            {
                ("Drag Brake", "Drag brake"),
                ("Drag Brake Ramp", "Drag brake ramp"),
                ("Brake Amount", "Brake amount"),
                ("Brake Lockout Time", "Brake lockout time"),
                ("Reverse Type", "Reverse type"),
            }),
            ("Device", new[]
            {
                ("Device Name", "Device"),
                ("Current Firmware", "Firmware"),
                ("Sample Frequency", "Sample frequency"),
                ("Motor Direction", "Motor direction"),
                ("Motor Type", "Motor type"),
                ("Cutoff Voltage", "Cutoff voltage"),
                ("Auto-Lipo Volts/Cell", "Auto-LiPo volts/cell"),
                ("BEC Voltage", "BEC voltage"),
            }),
        };

        // The groups used for tuning start open; everything else starts folded.
        private static bool OpenByDefault(string key) => key is RadioKey or "Boost" or "Turbo";

        private enum RadioField { Mode, Point1Position, Point1Speed, Point2Position, Point2Speed, Point3Speed }

        private static readonly (RadioField Field, string Label)[] RadioRows =
        {
            (RadioField.Mode, "Radio mode"),
            (RadioField.Point1Position, "Point 1 position"),
            (RadioField.Point1Speed, "Point 1 speed"),
            (RadioField.Point2Position, "Point 2 position"),
            (RadioField.Point2Speed, "Point 2 speed"),
            (RadioField.Point3Speed, "Point 3 speed"),
        };

        private sealed class RowModel
        {
            public string Label = "";
            /// <summary>The text for run column <c>index</c>; null when that run has nothing for this row.</summary>
            public Func<int, string?> Value = _ => null;
            public List<FrameworkElement> Cells = new();
            public List<UIElement> Pieces = new();
            public TextBlock? LabelBlock;
            public Border? Back;
            public bool IsDifferent;
        }

        private sealed class GroupModel
        {
            public string Key = "";
            public string Title = "";
            public List<RowModel> Rows = new();
            public Border? HeaderRow;
            public int DifferCount => Rows.Count(r => r.IsDifferent);
        }

        public TunePanel(ConfigService? config = null)
        {
            _config = config;
            if (config?.Config.TuneGroupOpen is { } saved)
                foreach (var pair in saved) _open[pair.Key] = pair.Value;

            var root = new Grid();
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star), MinWidth = 480 });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 300 });

            // ---- Left: bar, folded strip, table ----
            var left = new Grid();
            left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 8), VerticalAlignment = VerticalAlignment.Center };
            var title = UiKit.Text("Tune comparison", "SectionHeadingText", wrap: false);
            title.FontSize = 18;
            title.Margin = new Thickness(0, 0, 14, 0);
            title.VerticalAlignment = VerticalAlignment.Center;
            bar.Children.Add(title);
            _diffText = UiKit.Text("", "TableCellText", wrap: false);
            _diffChip = UiKit.Styled<Border>("RowChipWarn");
            _diffChip.Child = _diffText;
            _diffChip.Margin = new Thickness(0, 0, 16, 0);
            _diffChip.Visibility = Visibility.Collapsed;
            bar.Children.Add(_diffChip);
            _onlyDiffs = UiKit.Styled<CheckBox>("BrandCheck");
            _onlyDiffs.Content = "Show only differences";
            _onlyDiffs.VerticalAlignment = VerticalAlignment.Center;
            _onlyDiffs.Checked += (_, _) => ApplyRowFilter();
            _onlyDiffs.Unchecked += (_, _) => ApplyRowFilter();
            bar.Children.Add(_onlyDiffs);
            left.Children.Add(bar);

            _strip = new Border { Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed };
            var stripRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            var stripLabel = UiKit.Text("Folded, not used for tuning:", "FieldLabel", wrap: false);
            stripLabel.VerticalAlignment = VerticalAlignment.Center;
            stripLabel.Margin = new Thickness(0, 0, 10, 0);
            stripRow.Children.Add(stripLabel);
            _stripButtons = new WrapPanel();
            stripRow.Children.Add(_stripButtons);
            _strip.Child = stripRow;
            Grid.SetRow(_strip, 1);
            left.Children.Add(_strip);

            // Table: a fixed header row over a body that scrolls up and down. Both sit in one sideways scroller,
            // so a narrow window scrolls them together instead of cutting a column off.
            _bodyScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = _bodyGrid,
            };
            var tableInner = new Grid();
            tableInner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            tableInner.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            // The body's scroll bar is always there (10 wide in the theme), so the header leaves the same room.
            _headerGrid.Margin = new Thickness(0, 0, 10, 0);
            tableInner.Children.Add(_headerGrid);
            Grid.SetRow(_bodyScroll, 1);
            tableInner.Children.Add(_bodyScroll);
            var sideways = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = tableInner,
            };
            _tableCard = UiKit.Styled<Border>("CardFlat");
            _tableCard.Padding = new Thickness(0);
            _tableCard.ClipToBounds = true;
            _tableCard.Child = sideways;
            Grid.SetRow(_tableCard, 2);
            left.Children.Add(_tableCard);

            _emptyState = BuildEmptyState();
            Grid.SetRow(_emptyState, 2);
            left.Children.Add(_emptyState);

            // ---- Right: the two curve charts, both always inside the window ----
            var right = new Grid { Margin = new Thickness(12, 0, 0, 0) };
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 120 });
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(8) });
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 120 });
            right.Children.Add(_throttleCurve);
            Grid.SetRow(_boostCurve, 2);
            right.Children.Add(_boostCurve);
            Grid.SetColumn(right, 1);

            root.Children.Add(left);
            root.Children.Add(right);
            Content = root;

            SetRuns(Array.Empty<TuneRunColumn>());
        }

        // ---- Hooks for the --shots preview, which draws each state of this page ----
        internal void PreviewScrollTop() => _bodyScroll.ScrollToTop();

        internal void PreviewOnlyDifferences(bool on) => _onlyDiffs.IsChecked = on;

        internal void PreviewGroupOpen(string key, bool open)
        {
            SetOpen(key, open);
            RenderBody();
            RefreshStrip();
            ApplyRowFilter();
        }

        internal Window PreviewThrottlePopout() => _throttleCurve.BuildPopout();

        private Border BuildEmptyState()
        {
            var card = UiKit.Styled<Border>("Card");
            card.VerticalAlignment = VerticalAlignment.Top;
            var stack = new StackPanel();
            stack.Children.Add(UiKit.Text(
                "Load a Castle log on the Logs tab, then attach its Castle Link .dat tune to compare it here.",
                "TableCellText"));
            var preview = UiKit.Button("Preview a tune without a log…");
            preview.HorizontalAlignment = HorizontalAlignment.Left;
            preview.Margin = new Thickness(0, 12, 0, 0);
            preview.Click += (_, _) => AttachTuneRequested?.Invoke(null);
            stack.Children.Add(preview);
            card.Child = stack;
            return card;
        }

        /// <summary>Show these runs side by side. Called whenever runs or tunes change.</summary>
        public void SetRuns(IReadOnlyList<TuneRunColumn> columns)
        {
            _columns = columns;
            _radio.Clear();
            foreach (var col in columns.Where(c => c.Slot > 0))
                _radio[col.Slot] = (col.Tune?.Radio ?? new RadioTuneSettings()).Clone();
            RebuildTable();
            _bodyScroll.ScrollToTop();
            UpdateCurves();
        }

        // ============================================================
        // Model
        // ============================================================

        private bool IsOpen(string key) => _open.TryGetValue(key, out bool open) ? open : OpenByDefault(key);

        private void SetOpen(string key, bool open)
        {
            _open[key] = open;
            if (_config != null)
            {
                _config.Config.TuneGroupOpen = new Dictionary<string, bool>(_open);
                _config.Save();
            }
        }

        private static bool IsRawTable(string key) => key.Contains("65535") || key.Contains("65534");

        private void BuildModel()
        {
            _groups.Clear();
            if (_columns.Count == 0) return;

            if (_columns.Any(c => c.Slot > 0))
            {
                var radio = new GroupModel { Key = RadioKey, Title = RadioTitle };
                foreach (var (field, label) in RadioRows)
                    radio.Rows.Add(MakeRadioRow(field, label));
                _groups.Add(radio);
            }

            var tunes = _columns.Select(c => c.Tune).ToList();
            var shownKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (group, rows) in SettingGroups)
            {
                var present = rows.Where(r => tunes.Any(t => t?.Fields.ContainsKey(r.Key) == true)).ToList();
                if (present.Count == 0) continue;
                var model = new GroupModel { Key = group, Title = group };
                foreach (var (key, label) in present)
                {
                    shownKeys.Add(key);
                    model.Rows.Add(MakeValueRow(label, key));
                }
                _groups.Add(model);
            }

            // Everything else in the .dat file (skips the raw curve tables, which are charted).
            var otherKeys = tunes
                .Where(t => t != null)
                .SelectMany(t => t!.Fields.Keys)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(k => !shownKeys.Contains(k) && !IsRawTable(k))
                .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (otherKeys.Count > 0)
            {
                var other = new GroupModel { Key = OtherKey, Title = OtherKey };
                foreach (var key in otherKeys) other.Rows.Add(MakeValueRow(key, key));
                _groups.Add(other);
            }
        }

        private RowModel MakeValueRow(string label, string key) => new()
        {
            Label = label,
            Value = i => _columns[i].Tune != null && _columns[i].Tune!.Fields.TryGetValue(key, out var v) ? v : null,
        };

        private RowModel MakeRadioRow(RadioField field, string label) => new()
        {
            Label = label,
            Value = i =>
            {
                int slot = _columns[i].Slot;
                if (slot <= 0 || !_radio.TryGetValue(slot, out var radio)) return null;
                int mode = Math.Clamp(radio.Mode, 1, 3);
                if (field == RadioField.Mode) return $"Mode {mode}";
                if (!RadioFieldApplies(field, mode)) return null;
                double value = GetRadio(radio, field, mode) ?? 0;
                return $"{Math.Clamp(Math.Round(value), 0, 100)}%";
            },
        };

        // ============================================================
        // Table drawing
        // ============================================================

        private void RebuildTable()
        {
            BuildModel();
            bool empty = _columns.Count == 0;
            _tableCard.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
            _emptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            ComputeDiffs();
            RenderHeader();
            RenderBody();
            RefreshStrip();
            ApplyRowFilter();
        }

        private void DefineColumns(Grid grid)
        {
            grid.ColumnDefinitions.Clear();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SettingColumnWidth) });
            for (int i = 0; i < _columns.Count; i++)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = ValueColumnMinWidth });
        }

        private void RenderHeader()
        {
            _headerGrid.Children.Clear();
            _headerGrid.RowDefinitions.Clear();
            DefineColumns(_headerGrid);
            if (_columns.Count == 0) return;

            var back = UiKit.Styled<Border>("DoTableHeader");
            Grid.SetColumnSpan(back, _columns.Count + 1);
            _headerGrid.Children.Add(back);

            var setting = UiKit.Text("Setting", "TableCellBoldText");
            setting.Margin = new Thickness(10, 8, 12, 8);
            _headerGrid.Children.Add(setting);

            for (int i = 0; i < _columns.Count; i++)
            {
                var col = _columns[i];
                var cell = new StackPanel { Margin = new Thickness(8) };

                var top = new StackPanel { Orientation = Orientation.Horizontal };
                top.Children.Add(RunLineSample(Math.Max(0, col.Slot - 1)));
                var runTitle = UiKit.Text(col.Slot > 0 ? $"Run {col.Slot}" : "Preview", "TableCellBoldText", wrap: false);
                runTitle.Margin = new Thickness(8, 0, 0, 0);
                top.Children.Add(runTitle);
                cell.Children.Add(top);

                string tuneName = col.Tune?.SourceFileName is { Length: > 0 } name ? name : "no tune file";
                if (!string.IsNullOrEmpty(col.LogName))
                {
                    var log = UiKit.Text(col.LogName, "MonoText");
                    UiKit.Foreground(log, "TextSecondaryBrush");
                    log.Margin = new Thickness(0, 4, 0, 0);
                    cell.Children.Add(log);
                }
                var tune = UiKit.Text(tuneName, "MonoText");
                UiKit.Foreground(tune, "TextSecondaryBrush");
                tune.Margin = new Thickness(0, string.IsNullOrEmpty(col.LogName) ? 4 : 0, 0, 0);
                cell.Children.Add(tune);

                bool hasTune = col.Tune?.SourceFileName is { Length: > 0 };
                string runName = col.Slot > 0 ? $"Run {col.Slot}" : "the preview";
                var attach = UiKit.Button(hasTune ? "Change tune…" : "Attach tune…", "PlainButton",
                    $"{(hasTune ? "Change" : "Attach")} the tune for {runName}");
                attach.HorizontalAlignment = HorizontalAlignment.Left;
                attach.Margin = new Thickness(0, 8, 0, 0);
                int slot = col.Slot;
                attach.Click += (_, _) => AttachTuneRequested?.Invoke(slot > 0 ? slot : null);
                cell.Children.Add(attach);

                Grid.SetColumn(cell, i + 1);
                _headerGrid.Children.Add(cell);
            }
        }

        private static FrameworkElement RunLineSample(int runIndex)
        {
            var line = new Line { X1 = 0, X2 = 28, Y1 = 0, Y2 = 0, StrokeThickness = 2, VerticalAlignment = VerticalAlignment.Center };
            line.SetResourceReference(Shape.StrokeProperty, "TextPrimaryBrush");
            line.StrokeDashArray = (runIndex % 3) switch
            {
                1 => new DoubleCollection { 4, 3 },
                2 => new DoubleCollection { 1, 3 },
                _ => new DoubleCollection(),
            };
            return line;
        }

        private void RenderBody()
        {
            _bodyGrid.Children.Clear();
            _bodyGrid.RowDefinitions.Clear();
            DefineColumns(_bodyGrid);
            foreach (var group in _groups)
            {
                group.HeaderRow = null;
                foreach (var row in group.Rows) { row.Cells.Clear(); row.Pieces.Clear(); }
            }

            int span = _columns.Count + 1;
            foreach (var group in _groups.Where(g => IsOpen(g.Key)))
            {
                int gridRow = AddGridRow();
                var back = UiKit.Styled<Border>("DoGroupRow");
                Grid.SetRow(back, gridRow);
                Grid.SetColumnSpan(back, span);
                _bodyGrid.Children.Add(back);

                var fold = UiKit.Button($"▾  {group.Title}", "LinkButton", $"Fold {group.Key}");
                fold.HorizontalAlignment = HorizontalAlignment.Left;
                fold.Margin = new Thickness(6, 3, 6, 3);
                fold.ToolTip = "Fold this group away";
                string key = group.Key;
                fold.Click += (_, _) => { SetOpen(key, false); RenderBody(); RefreshStrip(); ApplyRowFilter(); };
                Grid.SetRow(fold, gridRow);
                Grid.SetColumnSpan(fold, span);
                _bodyGrid.Children.Add(fold);
                group.HeaderRow = back;
                back.Tag = fold; // the filter hides the button with its row

                foreach (var row in group.Rows) RenderRow(row, group);
            }
        }

        private int AddGridRow()
        {
            _bodyGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            return _bodyGrid.RowDefinitions.Count - 1;
        }

        private void RenderRow(RowModel row, GroupModel group)
        {
            int gridRow = AddGridRow();
            row.Back = UiKit.Styled<Border>("DoTableRow");
            Grid.SetRow(row.Back, gridRow);
            Grid.SetColumnSpan(row.Back, _columns.Count + 1);
            _bodyGrid.Children.Add(row.Back);
            row.Pieces.Add(row.Back);

            row.LabelBlock = UiKit.Text(row.Label, "TableCellText");
            row.LabelBlock.Margin = new Thickness(10, 5, 12, 5);
            row.LabelBlock.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(row.LabelBlock, gridRow);
            _bodyGrid.Children.Add(row.LabelBlock);
            row.Pieces.Add(row.LabelBlock);

            bool radioGroup = group.Key == RadioKey;
            for (int i = 0; i < _columns.Count; i++)
            {
                FrameworkElement? editor = radioGroup && _columns[i].Slot > 0 ? RadioEditor(row, group, i) : null;
                FrameworkElement cell = editor ?? ValueText(row.Value(i) ?? "");
                cell.Margin = new Thickness(8, 4, 8, 4);
                cell.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetRow(cell, gridRow);
                Grid.SetColumn(cell, i + 1);
                _bodyGrid.Children.Add(cell);
                row.Cells.Add(cell);
                row.Pieces.Add(cell);
            }
            StyleRow(row);
        }

        private static TextBlock ValueText(string text)
        {
            var block = UiKit.Text(text, "TableCellText");
            block.HorizontalAlignment = HorizontalAlignment.Left;
            return block;
        }

        private FrameworkElement? RadioEditor(RowModel row, GroupModel group, int index)
        {
            int slot = _columns[index].Slot;
            if (!_radio.TryGetValue(slot, out var radio)) return null;
            int mode = Math.Clamp(radio.Mode, 1, 3);
            var (field, label) = RadioRows[group.Rows.IndexOf(row)];
            string name = $"Run {slot} {label}";

            if (field == RadioField.Mode)
            {
                var combo = UiKit.Styled<ComboBox>("PlainComboBox");
                combo.Items.Add("Mode 1");
                combo.Items.Add("Mode 2");
                combo.Items.Add("Mode 3");
                combo.SelectedIndex = mode - 1;
                combo.MinWidth = 110;
                combo.HorizontalAlignment = HorizontalAlignment.Left;
                UiKit.Name(combo, name);
                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedIndex >= 0) RadioEdited(slot, field, combo.SelectedIndex + 1);
                };
                return combo;
            }

            // Not used in this mode: a blank cell.
            if (!RadioFieldApplies(field, mode)) return null;

            double? current = GetRadio(radio, field, mode);
            var box = UiKit.Styled<TextBox>("FieldBox");
            box.Text = (current.HasValue ? Math.Clamp(Math.Round(current.Value), 0, 100) : 0).ToString("0", CultureInfo.InvariantCulture);
            box.Width = 64;
            box.HorizontalContentAlignment = HorizontalAlignment.Right;
            UiKit.Name(box, name + " percent");
            box.TextChanged += (_, _) =>
            {
                if (TryPercent(box.Text, out int typed)) RadioEdited(slot, field, typed);
            };
            // A blank or out of range entry is put right when the box is left.
            box.LostFocus += (_, _) =>
            {
                if (TryPercent(box.Text, out _)) return;
                int.TryParse(box.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int typed);
                typed = Math.Clamp(typed, 0, 100);
                box.Text = typed.ToString("0", CultureInfo.InvariantCulture);
                RadioEdited(slot, field, typed);
            };
            box.GotKeyboardFocus += (_, _) => box.SelectAll();

            var holder = new StackPanel { Orientation = Orientation.Horizontal };
            holder.Children.Add(box);
            var percent = UiKit.Text("%", "TableCellText", wrap: false);
            percent.Margin = new Thickness(6, 0, 0, 0);
            percent.VerticalAlignment = VerticalAlignment.Center;
            holder.Children.Add(percent);
            return holder;
        }

        private static bool TryPercent(string text, out int value) =>
            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value is >= 0 and <= 100;

        private void RadioEdited(int slot, RadioField field, double value)
        {
            if (!_radio.TryGetValue(slot, out var radio)) return;

            if (field == RadioField.Mode)
            {
                if (radio.Mode == (int)value) return;
                radio.Mode = (int)value;
                radio.ThrottleSpeedMode = $"Mode {(int)value}";
            }
            else
            {
                SetRadio(radio, field, Math.Clamp(radio.Mode, 1, 3), value);
            }

            RadioSettingsChanged?.Invoke(slot, radio.Clone());

            // A mode change switches which point rows apply. Rebuild after the combo's own
            // event has finished, since the rebuild replaces the combo.
            if (field != RadioField.Mode)
                RefreshDiffs();
            else
                Dispatcher.BeginInvoke(new Action(RebuildTable));
        }

        // Points count up from the bottom of the stick: Mode 1 has one speed for the whole
        // travel; Mode 2 adds Point 1 (low zone, high zone); Mode 3 adds Point 2 (low,
        // middle, high). The top zone has no position of its own.
        private static bool RadioFieldApplies(RadioField field, int mode) => field switch
        {
            RadioField.Point1Position => mode >= 2,
            RadioField.Point1Speed => true,
            RadioField.Point2Position => mode == 3,
            RadioField.Point2Speed => mode >= 2,
            RadioField.Point3Speed => mode == 3,
            _ => true
        };

        private static double? GetRadio(RadioTuneSettings r, RadioField field, int mode) => field switch
        {
            RadioField.Point1Position => r.Point1Percent,
            RadioField.Point1Speed => mode == 1 ? r.AllTurnPercent ?? r.AllPercent : r.LowTurnPercent ?? r.LowPercent,
            RadioField.Point2Position => r.Point2Percent,
            RadioField.Point2Speed => mode == 2 ? r.HighTurnPercent ?? r.HighPercent : r.MiddleTurnPercent ?? r.MiddlePercent,
            RadioField.Point3Speed => r.HighTurnPercent ?? r.HighPercent,
            _ => null
        };

        private static void SetRadio(RadioTuneSettings r, RadioField field, int mode, double value)
        {
            switch (field)
            {
                case RadioField.Point1Position: r.Point1Percent = value; break;
                case RadioField.Point1Speed:
                    if (mode == 1) r.AllTurnPercent = value; else r.LowTurnPercent = value;
                    break;
                case RadioField.Point2Position: r.Point2Percent = value; break;
                case RadioField.Point2Speed:
                    if (mode == 2) r.HighTurnPercent = value; else r.MiddleTurnPercent = value;
                    break;
                case RadioField.Point3Speed: r.HighTurnPercent = value; break;
            }
        }

        // ============================================================
        // Differences, strip, filter
        // ============================================================

        private void ComputeDiffs()
        {
            foreach (var group in _groups)
                foreach (var row in group.Rows)
                {
                    var real = Enumerable.Range(0, _columns.Count).Select(row.Value).Where(v => v != null).ToList();
                    row.IsDifferent = real.Count >= 2 && real.Distinct().Count() > 1;
                }

            int differing = _groups.Sum(g => g.DifferCount);
            _diffChip.Visibility = _columns.Count >= 2 ? Visibility.Visible : Visibility.Collapsed;
            _diffText.Text = differing == 1 ? "1 setting differs" : $"{differing} settings differ";
        }

        /// <summary>A radio box was edited: recolour in place, so the box being typed in keeps focus.</summary>
        private void RefreshDiffs()
        {
            ComputeDiffs();
            foreach (var group in _groups)
                foreach (var row in group.Rows) StyleRow(row);
            RefreshStrip();
            ApplyRowFilter();
        }

        // A row that differs is amber and the value that changed from run 1 is amber and bold.
        private void StyleRow(RowModel row)
        {
            if (row.Back == null || row.LabelBlock == null) return;
            row.Back.SetResourceReference(Border.BackgroundProperty, row.IsDifferent ? "AmberBgBrush" : "CardBackgroundBrush");
            row.LabelBlock.Text = (row.IsDifferent ? "● " : "") + row.Label;
            row.LabelBlock.SetResourceReference(TextBlock.ForegroundProperty, row.IsDifferent ? "AmberTextBrush" : "TextSecondaryBrush");

            var values = Enumerable.Range(0, _columns.Count).Select(row.Value).ToList();
            string? first = values.Count > 0 ? values[0] : null;
            for (int i = 0; i < row.Cells.Count; i++)
            {
                bool changed = row.IsDifferent && i > 0 && values[i] != null && values[i] != first;
                var cell = row.Cells[i];
                if (cell is TextBlock text)
                {
                    text.SetResourceReference(TextBlock.ForegroundProperty, changed ? "AmberTextBrush" : "TextPrimaryBrush");
                    text.FontWeight = changed ? FontWeights.Bold : FontWeights.Normal;
                }
                Control? control = cell as Control ?? (cell as Panel)?.Children.OfType<Control>().FirstOrDefault();
                if (control != null)
                {
                    control.SetResourceReference(Control.ForegroundProperty, changed ? "AmberTextBrush" : "TextPrimaryBrush");
                    control.FontWeight = changed ? FontWeights.Bold : FontWeights.Normal;
                }
            }
        }

        // Folded groups show as buttons above the table, each with an amber count of what differs.
        private void RefreshStrip()
        {
            _stripButtons.Children.Clear();
            foreach (var group in _groups.Where(g => !IsOpen(g.Key)))
            {
                int differs = _columns.Count >= 2 ? group.DifferCount : 0;
                var content = new StackPanel { Orientation = Orientation.Horizontal };
                content.Children.Add(UiKit.Text($"▸ {group.Key}", "TableCellText", wrap: false));
                if (differs > 0)
                {
                    var chip = UiKit.Styled<Border>("RowChipWarn");
                    chip.Margin = new Thickness(8, 0, 0, 0);
                    chip.Child = UiKit.Text($"{differs} differs", "TableCellText", wrap: false);
                    content.Children.Add(chip);
                }
                var button = UiKit.Styled<Button>("PlainButton");
                button.Content = content;
                button.Margin = new Thickness(0, 0, 8, 0);
                UiKit.Name(button, differs > 0 ? $"Open {group.Key}, {differs} differ" : $"Open {group.Key}");
                button.ToolTip = "Open this group in the table";
                string key = group.Key;
                button.Click += (_, _) => { SetOpen(key, true); RenderBody(); RefreshStrip(); ApplyRowFilter(); };
                _stripButtons.Children.Add(button);
            }
            _strip.Visibility = _stripButtons.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ApplyRowFilter()
        {
            bool onlyDiffs = _onlyDiffs.IsChecked == true;
            foreach (var group in _groups)
            {
                bool anyShown = false;
                foreach (var row in group.Rows)
                {
                    bool show = !onlyDiffs || row.IsDifferent;
                    anyShown |= show;
                    foreach (var piece in row.Pieces)
                        piece.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                }
                if (group.HeaderRow != null)
                {
                    var visibility = anyShown ? Visibility.Visible : Visibility.Collapsed;
                    group.HeaderRow.Visibility = visibility;
                    if (group.HeaderRow.Tag is UIElement fold) fold.Visibility = visibility;
                }
            }
        }

        // ============================================================
        // Curves
        // ============================================================

        private void UpdateCurves()
        {
            var throttle = new (IReadOnlyList<TuneCurvePoint>? Points, bool Disabled)[3];
            var boost = new (IReadOnlyList<TuneCurvePoint>? Points, bool Disabled)[3];
            foreach (var col in _columns)
            {
                if (col.Tune == null) continue;
                int i = Math.Clamp(col.Slot - 1, 0, 2);
                throttle[i] = (col.Tune.ThrottleCurve, false);
                boost[i] = (col.Tune.BoostByThrottleCurve, !IsYes(col.Tune.BoostModeEnableText, col.Tune.BoostEnabled));
            }
            _throttleCurve.SetCurves("Throttle curve", throttle, "No throttle curve");
            _boostCurve.SetCurves("Boost by throttle", boost, "No boost curve", "Faded = boost off in that tune.");
        }

        private static bool IsYes(string text, bool fallback) =>
            string.IsNullOrWhiteSpace(text) ? fallback : text.Trim().StartsWith("Y", StringComparison.OrdinalIgnoreCase);
    }
}
