using CastleOverlayV2.Models;
using CastleOverlayV2.Services;
using Microsoft.Win32;
using ScottPlot.WPF;
using StewMac.Theme;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace CastleOverlayV2.Controls;

/// <summary>A log opened with the TC tab's own Load log button. Id keeps repeat files apart.</summary>
public sealed record TcSourceRun(int Id, RunData Run)
{
    /// <summary>The piece of the log the curve is built from, trimmed by hand on the TC chart.</summary>
    public TcTrim Trim { get; } = new();

    public override string ToString() => $"{(Run.IsMiniLogger ? "Data Log" : "Castle")} · {Run.FileName}";
}

/// <summary>Hand trim of one TC log, in the run's own time. Null means not trimmed at that end.</summary>
public sealed class TcTrim
{
    public double? Start { get; set; }
    public double? End { get; set; }
    public Stack<(double? Start, double? End)> History { get; } = new();
}

/// <summary>One of the TC page's notices or questions. The page shows it; the preview draws the same words.</summary>
internal sealed record TcDialog(string Title, string Message, MessageKind Kind, params string[] Buttons);

/// <summary>The words of every window the TC page raises. Failures start with "Could not"; buttons name the result.</summary>
internal static class TcDialogs
{
    public static TcDialog LoadFailed(string detail) => new("Could not load the log", detail, MessageKind.Warning, "Close");

    public static TcDialog MakeFailed(string detail) => new("Could not make the curve",
        detail + (detail.Contains("curve end", StringComparison.OrdinalIgnoreCase)
            ? "\n\nPick a shorter curve end, then Make curve again."
            : ""), MessageKind.Warning, "Close");

    public static TcDialog FixPoints(string detail) =>
        new("Fix the points list", detail + "\n\nFix that row, then send again.", MessageKind.Warning, "Close");

    public static TcDialog NeedHardCurve { get; } = new("Make the hard curve first",
        "The soft curve is sent with it.\n\nMake the hard curve, then send again.", MessageKind.Warning, "Close");

    public static TcDialog SendFailed(string detail) =>
        new("Could not send the curve", detail + FailureHint(detail, "send"), MessageKind.Error, "Close");

    public static TcDialog ClearConfirm { get; } = new("Clear the saved TC curves",
        "Clear the saved TC curves (hard and soft) from the logger?\n\nThe logger will have no curve until you send one.",
        MessageKind.Warning, "Keep curves", "Clear curves");

    public static TcDialog ClearFailed(string detail) => new("Could not clear the curve",
        detail + (FailureHint(detail, "clear") is { Length: > 0 } hint ? hint : "\n\nCheck the logger and try again."),
        MessageKind.Error, "Close");

    public static TcDialog UsbSafety { get; } = new("Mini Logger USB safety",
        "Switch the car off and unplug the logger's receiver lead.\n\n" +
        "Connect the logger by USB only after both are off.\n\n" +
        "The car's BEC can back-feed the USB cable if both are connected.",
        MessageKind.Warning, "Cancel", "Continue");

    // What to do next, for the two failures the logger reports most.
    private static string FailureHint(string message, string verb)
    {
        if (message.Contains("ACTIVE", StringComparison.OrdinalIgnoreCase))
            return $"\n\nWait for the pass to finish, then {verb} again.";
        if (message.Contains("No Mini Logger", StringComparison.OrdinalIgnoreCase))
            return $"\n\nPlug it in, then {verb} again.";
        return "";
    }
}

/// <summary>
/// TC curve creation, editing, and Mini Logger USB operations. Native WPF on the Stew Mac theme: a controls row,
/// one line for the launch time and the latest message, then the chart and the points list.
/// </summary>
public sealed class TcPanel : UserControl, IDisposable
{
    private sealed class PointRow
    {
        public string TimeMs { get; set; } = "";
        public string Rpm { get; set; } = "";

        public override string ToString() => $"{TimeMs} ms, {Rpm} RPM";
    }

    private readonly ConfigService _config;
    private readonly Func<IMiniLoggerUsbClient> _usbFactory;
    private readonly ComboBox _source = UiKit.Styled<ComboBox>("PlainComboBox");
    private readonly Button _loadLog;
    private readonly List<TcSourceRun> _fileRuns = new();
    private int _nextFileId = 1;
    private readonly TextBox _margin = UiKit.Styled<TextBox>("FieldBox");
    private readonly ComboBox _marginUnit = UiKit.Styled<ComboBox>("PlainComboBox");
    private readonly TextBox _curveEnd = UiKit.Styled<TextBox>("FieldBox");
    private readonly Button _makeCurve;
    private readonly Button _readLogger;
    private readonly Button _sendLogger;
    private readonly Button _clearLogger;
    private readonly Button _addPoint;
    private readonly Button _deletePoint;
    private readonly Button _fitChart;
    private readonly TextBlock _launchInfo = UiKit.Text("", "TableCellText");
    private readonly TextBlock _message = UiKit.Text("", "TableCellText");
    private readonly WpfPlot _chart = new();
    private readonly Grid _chartHost = new();
    private readonly ListBox _points = UiKit.Styled<ListBox>("BrandList");
    private readonly ObservableCollection<PointRow> _rows = new();
    private IReadOnlyList<TcRpmSample> _rpmTrace = Array.Empty<TcRpmSample>();
    private ScottPlot.Plottables.VerticalLine? _cursorLine;

    // Two curves (Stew, 4 Nov 2026): the throttle is pulled over the hard curve and pulses over
    // the soft curve. The points list and the dots on the chart are the curve picked in Curve;
    // the other one is kept here and drawn dashed.
    private const string HardLabel = "Hard (pull)";
    private const string SoftLabel = "Soft (pulse)";
    private readonly ComboBox _curveKind = UiKit.Styled<ComboBox>("PlainComboBox");
    private List<TcCurvePoint> _otherCurve = new();
    private bool _editingSoft;
    private bool _switchingCurve;
    // True while the constructor runs, so an early redraw can't overwrite the kept curves.
    private bool _restoringCurves = true;
    private readonly CursorReadout _readout = new() { ShowRunHeadings = false };
    // Chart time 0 in the selected run's own time: the hand-set start, else the detected launch.
    private double _zeroRunTime;
    private ScottPlot.AxisRules.LockedVertical? _rpmLock;
    private TcLoggerStatus? _sessionStatus;
    private bool _updatingGrid;
    private bool _updatingSources;
    private bool _busy;
    private int _dragPointIndex = -1;
    private bool _rightDownOnDot;
    private const double PointHitRadiusPixels = 8.0;

    // Curve colours from the theme: the run is copper, the hard curve teal, the soft curve gold.
    private static ScottPlot.Color RunColor => StewMacChart.Series(4);
    private static ScottPlot.Color HardColor => StewMacChart.Series(2);
    private static ScottPlot.Color SoftColor => StewMacChart.Series(1);

    public TcPanel(ConfigService config, Func<IMiniLoggerUsbClient>? usbFactory = null)
    {
        _config = config;
        _usbFactory = usbFactory ?? (() => new MiniLoggerUsb());
        Focusable = false;

        // ---- Controls row ----
        var left = new WrapPanel { VerticalAlignment = VerticalAlignment.Bottom };
        _source.MinWidth = 240;
        UiKit.Name(_source, "Source run");
        left.Children.Add(Field("Source run", _source));
        _loadLog = UiKit.Button("Load log…", "ToolButton");
        _loadLog.Click += (_, _) => LoadLogFromFile();
        left.Children.Add(Field("", _loadLog));
        _curveKind.MinWidth = 120;
        UiKit.Name(_curveKind, "Curve");
        left.Children.Add(Field("Curve", _curveKind));
        _margin.Width = 70;
        UiKit.Name(_margin, "Margin");
        left.Children.Add(Field("Margin", _margin));
        _marginUnit.MinWidth = 64;
        UiKit.Name(_marginUnit, "Unit");
        left.Children.Add(Field("Unit", _marginUnit));
        _curveEnd.Width = 80;
        UiKit.Name(_curveEnd, "Curve end in seconds");
        left.Children.Add(Field("Curve end (s)", _curveEnd));
        _makeCurve = UiKit.Button("Make curve", "ToolButton");
        _makeCurve.Click += (_, _) => MakeCurve();
        left.Children.Add(Field("", _makeCurve));

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
        _readLogger = UiKit.Button("Read logger", "ToolButton");
        _sendLogger = UiKit.Button("Send to logger", "ToolPrimaryButton");
        _clearLogger = UiKit.Button("Clear logger curve", "ToolButton");
        _readLogger.Click += async (_, _) => await ReadLoggerAsync();
        _sendLogger.Click += async (_, _) => await SendCurveAsync();
        _clearLogger.Click += async (_, _) => await ClearCurveAsync();
        right.Children.Add(Field("", _readLogger));
        right.Children.Add(Field("", _sendLogger));
        right.Children.Add(Field("", _clearLogger));
        foreach (var button in new[] { _loadLog, _makeCurve, _readLogger, _sendLogger, _clearLogger })
            ToolTipService.SetShowOnDisabled(button, true);

        var controls = UiKit.Styled<Border>("CardCompact");
        var controlsGrid = new Grid();
        controlsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        controlsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        controlsGrid.Children.Add(left);
        Grid.SetColumn(right, 1);
        controlsGrid.Children.Add(right);
        controls.Child = controlsGrid;

        _source.SelectionChanged += (_, _) => SourceChanged();
        _curveKind.Items.Add(HardLabel);
        _curveKind.Items.Add(SoftLabel);
        _curveKind.SelectedIndex = 0;
        _curveKind.SelectionChanged += (_, _) => CurveKindChanged();
        _marginUnit.Items.Add("RPM");
        _marginUnit.Items.Add("%");
        _marginUnit.SelectedIndex = _config.Config.TcCurveMarginIsPercent == true ? 1 : 0;
        _marginUnit.SelectionChanged += (_, _) => InputsChanged();
        _margin.Text = _config.Config.TcCurveMargin?.ToString("0.###", CultureInfo.InvariantCulture) ?? "";
        _curveEnd.Text = _config.Config.TcCurveEndSeconds?.ToString("0.###", CultureInfo.InvariantCulture) ?? "";
        _margin.TextChanged += (_, _) => InputsChanged();
        _curveEnd.TextChanged += (_, _) => InputsChanged();

        // ---- One line: launch text on the left, the latest message on the right ----
        var info = new Grid { Margin = new Thickness(2, 10, 2, 10) };
        info.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        info.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        UiKit.Foreground(_launchInfo, "TextSecondaryBrush");
        _launchInfo.Margin = new Thickness(0, 0, 12, 0);
        UiKit.Foreground(_message, "TextPrimaryBrush");
        _message.TextAlignment = TextAlignment.Right;
        _message.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(_message, 1);
        info.Children.Add(_launchInfo);
        info.Children.Add(_message);
        _launchInfo.Text = "Click Load log… to open a Castle or data log.";

        // ---- Chart and points ----
        ConfigureChart();
        ConfigureGrid();

        var chartCard = UiKit.Styled<Border>("CardFlat");
        chartCard.Padding = new Thickness(0);
        chartCard.ClipToBounds = true;
        var chartPanel = new Grid();
        chartPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 120 });
        chartPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _chartHost.Children.Add(_chart);
        _chartHost.Children.Add(_readout);
        chartPanel.Children.Add(_chartHost);

        var footer = UiKit.Styled<Border>("FooterStrip");
        var footerRow = new DockPanel { LastChildFill = true };
        _fitChart = UiKit.Button("Fit");
        _fitChart.Click += (_, _) => FitChart();
        _fitChart.Margin = new Thickness(10, 0, 0, 0);
        DockPanel.SetDock(_fitChart, Dock.Right);
        footerRow.Children.Add(_fitChart);
        var hint = UiKit.Text(
            "Right-click the chart to trim the log (Ctrl+Z undoes) · left-drag pans · double-click to add a dot · " +
            "drag a dot to move it · right-click a dot to delete it", "HintText");
        hint.VerticalAlignment = VerticalAlignment.Center;
        footerRow.Children.Add(hint);
        footer.Child = footerRow;
        Grid.SetRow(footer, 1);
        chartPanel.Children.Add(footer);
        chartCard.Child = chartPanel;

        var pointsCard = UiKit.Styled<Border>("CardFlat");
        pointsCard.Padding = new Thickness(0);
        pointsCard.ClipToBounds = true;
        var pointsPanel = new Grid();
        pointsPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 120 });
        pointsPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        // A header over the list, then one row per point with two boxes to type in.
        var pointsHeader = new Grid { Margin = new Thickness(12, 8, 12, 4) };
        pointsHeader.ColumnDefinitions.Add(new ColumnDefinition());
        pointsHeader.ColumnDefinitions.Add(new ColumnDefinition());
        var timeHeader = UiKit.Text("Time (ms)", "TableCellBoldText", wrap: false);
        var rpmHeader = UiKit.Text("RPM", "TableCellBoldText", wrap: false);
        Grid.SetColumn(rpmHeader, 1);
        rpmHeader.Margin = new Thickness(8, 0, 0, 0);
        pointsHeader.Children.Add(timeHeader);
        pointsHeader.Children.Add(rpmHeader);
        var pointsBody = new Grid();
        pointsBody.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        pointsBody.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        pointsBody.Children.Add(pointsHeader);
        Grid.SetRow(_points, 1);
        pointsBody.Children.Add(_points);
        pointsPanel.Children.Add(pointsBody);
        var pointButtons = UiKit.Styled<Border>("FooterStrip");
        var pointButtonRow = new WrapPanel();
        _addPoint = UiKit.Button("Add point");
        _deletePoint = UiKit.Button("Delete row");
        _deletePoint.Margin = new Thickness(8, 0, 0, 0);
        _addPoint.Click += (_, _) => AddPoint();
        _deletePoint.Click += (_, _) => DeletePoints();
        pointButtonRow.Children.Add(_addPoint);
        pointButtonRow.Children.Add(_deletePoint);
        pointButtons.Child = pointButtonRow;
        Grid.SetRow(pointButtons, 1);
        pointsPanel.Children.Add(pointButtons);
        pointsCard.Child = pointsPanel;

        var main = new Grid();
        main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5, GridUnitType.Star), MinWidth = 360 });
        main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star), MinWidth = 260 });
        main.Children.Add(chartCard);
        Grid.SetColumn(pointsCard, 2);
        main.Children.Add(pointsCard);

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(controls);
        Grid.SetRow(info, 1);
        root.Children.Add(info);
        Grid.SetRow(main, 2);
        root.Children.Add(main);
        Content = root;

        PreviewKeyDown += OnPreviewKeyDown;
        Loaded += (_, _) => { ThemeService.Changed += OnThemeChanged; RestyleChart(); };
        Unloaded += (_, _) => ThemeService.Changed -= OnThemeChanged;

        // Bring back the curves this tab had when DragOverlay was last closed (Stew, 22 Nov 2026).
        _otherCurve = (_config.Config.TcTabSoftCurve ?? new List<TcCurvePoint>()).ToList();
        _restoringCurves = false;
        SetCurvePoints(_config.Config.TcTabHardCurve ?? new List<TcCurvePoint>(), fitView: true);
    }

    public void Dispose() => ThemeService.Changed -= OnThemeChanged;

    private void OnThemeChanged(bool dark) => RestyleChart();

    private void RestyleChart()
    {
        StewMacChart.Apply(_chart.Plot);
        StyleChartLegend();
        RedrawChart();
    }

    // ---- Hooks for the --shots preview, which draws each state of this page ----
    internal void PreviewLoad(RunData run) => AddLoadedRun(run);
    internal void PreviewInputs(string margin, string curveEnd) { _margin.Text = margin; _curveEnd.Text = curveEnd; }
    internal void PreviewMakeCurve() => MakeCurve();
    internal void PreviewBusy(bool busy, string? message) => SetBusy(busy, message);
    internal void PreviewLoggerRead(TcLoggerStatus status, IReadOnlyList<TcCurvePoint> hard, IReadOnlyList<TcCurvePoint> soft) =>
        ApplyLoggerRead(status, hard, soft);
    internal void PreviewCursor(double fractionAcross) =>
        UpdateCursorLine(new System.Windows.Point(_chartHost.ActualWidth * fractionAcross, _chartHost.ActualHeight / 2));
    internal void PreviewHideCursor() => HideCursorLine();
    internal ContextMenu PreviewTrimMenu() =>
        CreateTrimMenu((TcSourceRun)_source.SelectedItem, _zeroRunTime + 1.0);

    private static FrameworkElement Field(string label, FrameworkElement input)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        var caption = UiKit.Text(label.Length > 0 ? label : " ", "FieldLabel", wrap: false);
        caption.Margin = new Thickness(0, 0, 0, 3);
        panel.Children.Add(caption);
        panel.Children.Add(input);
        return panel;
    }

    // ============================================================
    // Messages: the latest one is a line on the page; the full detail goes to the debug log.
    // ============================================================

    private void SetMessage(string text)
    {
        _message.Text = text;
        Logger.Log("TC: " + text);
    }

    private Window? Owner => UiKit.OwnerOf(this);

    private string? Show(TcDialog dialog) =>
        StewMacMessage.Show(Owner, dialog.Title, dialog.Message, dialog.Kind, dialog.Buttons);

    // The TC tab only works on logs opened here; it never uses the runs loaded on the Logs tab.
    private void RefreshSources(int selectId)
    {
        _updatingSources = true;
        _source.Items.Clear();
        foreach (TcSourceRun item in _fileRuns) _source.Items.Add(item);
        _source.SelectedIndex = _fileRuns.FindIndex(item => item.Id == selectId);
        _updatingSources = false;
        ShowSelectedRun();
    }

    /// <summary>Opens a Castle or Mini Logger CSV into the TC tab's own log list.</summary>
    private void LoadLogFromFile()
    {
        string folder = _config.Config.CastleLogDirectory ?? "";
        var dialog = new OpenFileDialog
        {
            Title = "Open a Castle or data log to build the curve from",
            Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
        };
        if (Directory.Exists(folder)) dialog.InitialDirectory = folder;
        if (dialog.ShowDialog(Owner) == true)
            AddLogFile(dialog.FileName);
    }

    private void AddLogFile(string path)
    {
        LoadResult<RunData> result;
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            result = MiniLoggerLoader.IsMiniLoggerCsv(path)
                ? MiniLoggerLoader.Load(path, keepFullLog: true)
                : new CsvLoader(_config).Load(path, trimForDrag: true, keepFullLog: true);
        }
        catch (Exception ex)
        {
            result = LoadResult<RunData>.Error("Load log", ex.Message);
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }

        if (!result.Ok || result.Value is null)
        {
            Show(TcDialogs.LoadFailed(result.Message ?? "The log could not be loaded."));
            return;
        }

        AddLoadedRun(result.Value);
    }

    private void AddLoadedRun(RunData run)
    {
        var item = new TcSourceRun(_nextFileId++, run);
        _fileRuns.Insert(0, item);
        RefreshSources(item.Id);
        SetMessage($"Loaded {run.FileName}. Enter a margin and curve end, then Make curve.");
    }

    private void SourceChanged()
    {
        if (_updatingSources) return;
        ShowSelectedRun();
    }

    /// <summary>
    /// Clears any curve and draws the picked log's whole RPM trace, trimmed to the hand-set
    /// start and end if there are any. Time 0 is the hand-set start, else the detected launch.
    /// </summary>
    private void ShowSelectedRun()
    {
        _rpmTrace = Array.Empty<TcRpmSample>();
        if (_source.SelectedItem is not TcSourceRun source)
        {
            _launchInfo.Text = "Click Load log… to open a Castle or data log.";
        }
        else
        {
            const string trimHint = " Right-click the chart to trim the log.";
            try
            {
                string zeroText;
                if (source.Trim.Start is double start)
                {
                    _zeroRunTime = start;
                    zeroText = TcCurveBuilder.ManualLaunch(start).Description;
                }
                else
                {
                    TcLaunchResult launch = TcCurveBuilder.FindLaunch(source.Run, _sessionStatus);
                    _zeroRunTime = launch.TimeSeconds;
                    zeroText = launch.Description;
                }
                _rpmTrace = TrimmedTrace(source);
                _launchInfo.Text = zeroText + trimHint;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                // No launch found: still show the whole log, so the start can be set by hand.
                try
                {
                    _zeroRunTime = TcCurveBuilder.RunTime(source.Run).First;
                    _rpmTrace = TrimmedTrace(source);
                    _launchInfo.Text = "No launch found (" + ex.Message.TrimEnd('.') + ")." + trimHint;
                }
                catch (Exception inner) when (inner is ArgumentException or InvalidOperationException or IndexOutOfRangeException)
                {
                    _launchInfo.Text = "Can't show this log's RPM: " + ex.Message;
                }
            }
        }
        // A new log or a new trim moves time zero, so both curves start again.
        _otherCurve = new List<TcCurvePoint>();
        SetCurvePoints(Array.Empty<TcCurvePoint>(), fitView: true);
    }

    /// <summary>Swaps which curve the points list and the chart dots are editing.</summary>
    private void CurveKindChanged()
    {
        if (_switchingCurve) return;
        bool wantSoft = _curveKind.SelectedIndex == 1;
        if (wantSoft == _editingSoft) return;
        if (!TryReadCurve(out var editing, out string error, allowEmpty: true))
        {
            // Keep editing the current curve until its list is fixed.
            _switchingCurve = true;
            _curveKind.SelectedIndex = _editingSoft ? 1 : 0;
            _switchingCurve = false;
            SetMessage("Fix the points list first: " + error);
            return;
        }
        List<TcCurvePoint> next = _otherCurve;
        _otherCurve = editing;
        _editingSoft = wantSoft;
        SetCurvePoints(next);
        SetMessage(_editingSoft
            ? "Editing the soft curve: over it the throttle pulses. Make curve or click to add dots."
            : "Editing the hard curve: over it the throttle is pulled. Make curve or click to add dots.");
    }

    private IReadOnlyList<TcRpmSample> TrimmedTrace(TcSourceRun source)
    {
        double zero = _zeroRunTime;
        return TcCurveBuilder.FullTrace(source.Run, zero, _config.Config.IsFourPoleMode)
            .Where(sample => (source.Trim.Start is not double start || sample.TimeSeconds + zero >= start) &&
                             (source.Trim.End is not double end || sample.TimeSeconds + zero <= end))
            .ToList();
    }

    private void ShowTrimMenu(System.Windows.Point location)
    {
        if (_source.SelectedItem is not TcSourceRun source || _rpmTrace.Count == 0) return;
        double chartTime = _chart.Plot.GetCoordinates(ToPixel(location)).X;
        var (first, last) = TcCurveBuilder.RunTime(source.Run);
        double runTime = Math.Clamp(chartTime + _zeroRunTime, first, last);

        var menu = CreateTrimMenu(source, runTime);
        menu.PlacementTarget = _chart;
        menu.Placement = PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    // Same words as the Logs tab trim menu. What is left after the trim is what the curve is built from.
    private ContextMenu CreateTrimMenu(TcSourceRun source, double runTime)
    {
        var menu = new ContextMenu();
        menu.SetResourceReference(FrameworkElement.StyleProperty, "BrandContextMenu");
        menu.Items.Add(MenuEntry("Remove data before here", () => SetTrim(source, runTime, source.Trim.End)));
        menu.Items.Add(MenuEntry("Remove data after here", () => SetTrim(source, source.Trim.Start, runTime)));
        menu.Items.Add(new Separator());
        var undo = MenuEntry("Undo last trim", () => UndoTrim());
        undo.InputGestureText = "Ctrl+Z";
        undo.IsEnabled = source.Trim.History.Count > 0;
        menu.Items.Add(undo);
        var reset = MenuEntry("Reset trim", () => SetTrim(source, null, null));
        reset.IsEnabled = source.Trim.Start is not null || source.Trim.End is not null;
        menu.Items.Add(reset);
        return menu;
    }

    private static MenuItem MenuEntry(string header, Action click)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => click();
        return item;
    }

    private void SetTrim(TcSourceRun source, double? start, double? end)
    {
        double zero = start ?? _zeroRunTime;
        if (end is double e && e <= zero)
        {
            SetMessage("That would remove all the data. Pick a point after the start.");
            return;
        }
        source.Trim.History.Push((source.Trim.Start, source.Trim.End));
        source.Trim.Start = start;
        source.Trim.End = end;
        ApplyTrim(source);
    }

    /// <summary>Undoes the selected log's last trim. False when there is nothing to undo.</summary>
    private bool UndoTrim()
    {
        if (_source.SelectedItem is not TcSourceRun source || source.Trim.History.Count == 0) return false;
        (source.Trim.Start, source.Trim.End) = source.Trim.History.Pop();
        ApplyTrim(source);
        return true;
    }

    private void ApplyTrim(TcSourceRun source)
    {
        ShowSelectedRun();
        // The trimmed end is the curve end, measured from the curve start.
        if (source.Trim.End is double end)
            _curveEnd.Text = (end - _zeroRunTime).ToString("0.###", CultureInfo.InvariantCulture);
        SetMessage(source.Trim.Start is null && source.Trim.End is null
            ? "Trim cleared. The curve starts at the detected launch."
            : "Log trimmed. Enter a margin, then Make curve builds from the part you kept.");
    }

    // Ctrl+Z undoes a trim, except while typing in a box or a point cell.
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Z || Keyboard.Modifiers != ModifierKeys.Control) return;
        bool typing = Keyboard.FocusedElement is TextBox;
        if (!typing && UndoTrim()) e.Handled = true;
    }

    private void InputsChanged()
    {
        if (TryPositiveOrZero(_margin.Text, out double margin))
        {
            _config.Config.TcCurveMargin = margin;
            _config.Config.TcCurveMarginIsPercent = _marginUnit.SelectedIndex == 1;
            _config.Save();
        }
        if (TryPositive(_curveEnd.Text, out double end))
        {
            _config.Config.TcCurveEndSeconds = end;
            _config.Save();
        }
        UpdateEnabledState();
    }

    private void MakeCurve()
    {
        if (_source.SelectedItem is not TcSourceRun source ||
            !TryPositiveOrZero(_margin.Text, out double margin) ||
            !TryPositive(_curveEnd.Text, out double end))
            return;

        try
        {
            TcCurveBuildResult result = TcCurveBuilder.Build(
                source.Run,
                margin,
                _marginUnit.SelectedIndex == 1 ? TcMarginUnit.Percent : TcMarginUnit.Rpm,
                end,
                _sessionStatus,
                _config.Config.IsFourPoleMode,
                source.Trim.Start);
            // The chart keeps showing the trimmed log; the curve is drawn over it.
            SetCurvePoints(result.Points, fitView: true);
            string rpmMode = source.Run.IsMiniLogger
                ? "RPM: logger motor RPM (pole setting does not apply)."
                : $"Castle RPM: {(_config.Config.IsFourPoleMode ? "4-pole (halved once)" : "2-pole (as logged)")}.";
            _launchInfo.Text = result.Launch.Description + " " + rpmMode;
            SetMessage($"{(_editingSoft ? "Soft" : "Hard")} curve made: {result.Points.Count} points. " +
                       "Edit the list before sending if needed.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OverflowException)
        {
            Show(TcDialogs.MakeFailed(ex.Message));
        }
    }

    // One line for the page; the full status text goes to the debug log.
    private static string LoggerSummary(TcLoggerStatus status) =>
        $"Logger: TC {status.StateText.ToLowerInvariant()} · hard curve {status.CurvePointCount} points · " +
        (status.SoftCurvePointCount is int soft ? $"soft curve {soft} points" : "no soft curve in this firmware");

    private async Task ReadLoggerAsync()
    {
        if (!ConfirmUsbSafety()) return;
        SetBusy(true, "Looking for the Mini Logger…");
        try
        {
            var (status, hard, soft) = await Task.Run(() =>
            {
                using IMiniLoggerUsbClient usb = _usbFactory();
                EnsureConnected(usb);
                TcLoggerStatus s = usb.ReadTcStatus();
                if (!s.IsTcLogger) return (s, (IReadOnlyList<TcCurvePoint>?)null, (IReadOnlyList<TcCurvePoint>?)null);
                return (s, usb.ReadTcCurve(soft: false), usb.ReadTcCurve(soft: true));
            });
            if (!status.IsTcLogger)
            {
                _sessionStatus = null;
                SetMessage("This is a plain Mini Logger, not a TC logger (tc status returned Commands:).");
                return;
            }
            ApplyLoggerRead(status, hard, soft);
        }
        catch (Exception ex)
        {
            SetMessage("Read failed: " + ex.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void ApplyLoggerRead(TcLoggerStatus status, IReadOnlyList<TcCurvePoint>? hard, IReadOnlyList<TcCurvePoint>? soft)
    {
        _sessionStatus = status;
        Logger.Log("TC logger status: " + FormatStatus(status));
        // Put the logger's curves on this tab so they can be adjusted and sent back (Stew, 20 Nov 2026).
        if (hard is null)
        {
            SetMessage("This logger's firmware can't report its curve. Update the logger to read it here. " +
                       LoggerSummary(status));
            return;
        }
        List<TcCurvePoint> hardList = hard.ToList(), softList = (soft ?? Array.Empty<TcCurvePoint>()).ToList();
        // This is what the logger holds, so it is also the "last sent" fallback for the Logs chart.
        SaveSentCurves(hardList, softList);
        _otherCurve = _editingSoft ? hardList : softList;
        SetCurvePoints(_editingSoft ? softList : hardList, fitView: true);
        SetMessage(LoggerSummary(status));
    }

    private async Task SendCurveAsync()
    {
        if (!TryReadCurve(out var editing, out string error, allowEmpty: _editingSoft))
        {
            Show(TcDialogs.FixPoints(error));
            return;
        }
        List<TcCurvePoint> hard = _editingSoft ? _otherCurve : editing;
        List<TcCurvePoint> soft = _editingSoft ? editing : _otherCurve;
        if (hard.Count == 0)
        {
            Show(TcDialogs.NeedHardCurve);
            return;
        }
        if (!ConfirmUsbSafety()) return;

        SetBusy(true, "Sending curves to logger…");
        try
        {
            // An empty soft curve clears the logger's soft curve, so an old one is never left behind.
            TcCurveTransferResult result = await Task.Run(() =>
            {
                using IMiniLoggerUsbClient usb = _usbFactory();
                EnsureConnected(usb);
                return usb.SendTcCurve(hard, soft);
            });
            if (result.Status?.IsTcLogger == true)
            {
                _sessionStatus = result.Status;
                Logger.Log("TC logger status: " + FormatStatus(result.Status));
            }
            SetMessage(result.Message);
            if (result.Success)
                SaveSentCurves(hard, soft);
            else
                Show(TcDialogs.SendFailed(result.Message));
        }
        catch (Exception ex)
        {
            SetMessage("Send failed: " + ex.Message);
            Show(TcDialogs.SendFailed(ex.Message));
        }
        finally
        {
            SetBusy(false);
        }
    }

    // The curve on this tab is what the Logs chart draws over a TC run (Stew, 19 Nov 2026). With no
    // curve here, the Logs chart falls back to the one last sent to the logger.
    private void PublishCurves()
    {
        if (!TryReadCurve(out var editing, out _, allowEmpty: true)) return;
        List<TcCurvePoint> hard = _editingSoft ? _otherCurve : editing;
        List<TcCurvePoint> soft = _editingSoft ? editing : _otherCurve;
        SaveTabCurves(hard, soft);
        if (hard.Count == 0 && soft.Count == 0)
            TcCurveStore.Set(
                (IReadOnlyList<TcCurvePoint>?)_config.Config.TcSentHardCurve ?? Array.Empty<TcCurvePoint>(),
                (IReadOnlyList<TcCurvePoint>?)_config.Config.TcSentSoftCurve ?? Array.Empty<TcCurvePoint>());
        else
            TcCurveStore.Set(hard, soft);
    }

    // Keeps this tab's curves in the config, so they come back when DragOverlay is opened again.
    // Saves only when they change, because this runs on every redraw.
    private void SaveTabCurves(List<TcCurvePoint> hard, List<TcCurvePoint> soft)
    {
        if (_restoringCurves) return;
        if ((_config.Config.TcTabHardCurve ?? new List<TcCurvePoint>()).SequenceEqual(hard) &&
            (_config.Config.TcTabSoftCurve ?? new List<TcCurvePoint>()).SequenceEqual(soft))
            return;
        _config.Config.TcTabHardCurve = hard.ToList();
        _config.Config.TcTabSoftCurve = soft.ToList();
        _config.Save();
    }

    // What the logger now holds: kept in the config so the Logs chart can draw it over a TC run,
    // even after DragOverlay has been closed (Stew, 19 Nov 2026).
    private void SaveSentCurves(List<TcCurvePoint> hard, List<TcCurvePoint> soft)
    {
        _config.Config.TcSentHardCurve = hard.ToList();
        _config.Config.TcSentSoftCurve = soft.ToList();
        _config.Save();
        TcCurveStore.Set(hard, soft);
    }

    private async Task ClearCurveAsync()
    {
        if (Show(TcDialogs.ClearConfirm) != "Clear curves")
            return;
        if (!ConfirmUsbSafety()) return;

        SetBusy(true, "Clearing logger curve…");
        try
        {
            TcCurveTransferResult result = await Task.Run(() =>
            {
                using IMiniLoggerUsbClient usb = _usbFactory();
                EnsureConnected(usb);
                return usb.ClearTcCurve();
            });
            if (result.Status?.IsTcLogger == true) _sessionStatus = result.Status;
            SetMessage(result.Message);
            if (result.Success)
                SaveSentCurves(new List<TcCurvePoint>(), new List<TcCurvePoint>());
            else
                Show(TcDialogs.ClearFailed(result.Message));
        }
        catch (Exception ex)
        {
            SetMessage("Clear failed: " + ex.Message);
            Show(TcDialogs.ClearFailed(ex.Message));
        }
        finally
        {
            SetBusy(false);
        }
    }

    private static void EnsureConnected(IMiniLoggerUsbClient usb)
    {
        MiniLoggerConnectResult connection = usb.Connect();
        if (connection.Status == MiniLoggerConnectStatus.PortBusy)
            throw new IOException("The Mini Logger USB port is busy. Close Serial Monitor and try again.");
        if (connection.Status != MiniLoggerConnectStatus.Connected)
            throw new IOException("No Mini Logger was found. Plug it in by USB and try again.");
    }

    private bool ConfirmUsbSafety() => Show(TcDialogs.UsbSafety) == "Continue";

    // The whole status text, for the debug log only.
    private static string FormatStatus(TcLoggerStatus status)
    {
        string settings = string.Join(Environment.NewLine,
            status.Settings.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .Select(pair => string.Create(CultureInfo.InvariantCulture, $"  {pair.Key} {pair.Value:g}")));
        return string.Format(CultureInfo.InvariantCulture,
            "TC {0} | in {1} us | out {2} us | rpm {3:0} | hard curve {4} points | {8}\r\n" +
            "neutral {5} us | full {6} us | brake {7} us\r\n",
            status.StateText, status.InputUs, status.OutputUs, status.MotorRpm,
            status.CurvePointCount, status.NeutralUs, status.FullUs, status.BrakeUs,
            status.SoftCurvePointCount is int soft
                ? $"soft curve {soft} points"
                : "no soft curve in this firmware") +
            settings + (settings.Length > 0 ? "\r\n" : "") + status.Firmware;
    }

    private void ConfigureGrid()
    {
        _points.ItemsSource = _rows;
        _points.SelectionMode = SelectionMode.Extended;
        _points.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        _points.ItemTemplate = (DataTemplate)System.Windows.Markup.XamlReader.Parse(
            "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" +
            "<Grid><Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition/></Grid.ColumnDefinitions>" +
            "<TextBox Style='{DynamicResource FieldBox}' AutomationProperties.Name='Point time in ms' " +
            "Text='{Binding TimeMs, UpdateSourceTrigger=PropertyChanged}'/>" +
            "<TextBox Grid.Column='1' Margin='8,0,0,0' Style='{DynamicResource FieldBox}' AutomationProperties.Name='Point RPM' " +
            "Text='{Binding Rpm, UpdateSourceTrigger=PropertyChanged}'/></Grid></DataTemplate>");
        UiKit.Name(_points, "Curve points");
        // Typing in a box updates the curve and the chart; clicking a box also picks its row.
        _points.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) =>
            Dispatcher.BeginInvoke(new Action(GridEdited))));
        _points.AddHandler(UIElement.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.None || e.NewFocus is not DependencyObject focused) return;
            for (DependencyObject? node = focused; node != null; node = System.Windows.Media.VisualTreeHelper.GetParent(node))
                if (node is ListBoxItem item)
                {
                    if (!item.IsSelected) { _points.SelectedItems.Clear(); item.IsSelected = true; }
                    break;
                }
        }));
        _points.SelectionChanged += (_, _) =>
        {
            if (!_busy) _deletePoint.IsEnabled = _points.SelectedItems.Count > 0;
        };
    }

    private void ConfigureChart()
    {
        _chart.IsTabStop = false;
        UiKit.Name(_chart, "RPM chart with the TC curves");
        StewMacChart.Apply(_chart.Plot);
        _chart.Plot.Axes.Bottom.Label.Text = "Time from curve start (s)";
        _chart.Plot.Axes.Left.Label.Text = "Motor RPM";
        StyleChartLegend();
        // Left-drag pans time, like the Logs chart (the RPM scale stays locked). Double-click adds a
        // dot, so ScottPlot's own double-click (its benchmark overlay) is taken off.
        _chart.UserInputProcessor.LeftClickDragPan(enable: true, horizontal: true, vertical: false);
        _chart.UserInputProcessor.UserActionResponses.RemoveAll(response =>
            response is ScottPlot.Interactivity.UserActionResponses.DoubleClickBenchmark);
        try { _chart.Menu?.Clear(); } catch { }
        _chart.MouseDown += ChartMouseDown;
        _chart.MouseMove += ChartMouseMove;
        _chart.MouseUp += ChartMouseUp;
        _chart.MouseLeave += (_, _) =>
        {
            if (_dragPointIndex < 0) _chart.Cursor = Cursors.Arrow;
            HideCursorLine();
        };
        FitAndLockRpm();
    }

    // The legend sits inside the plot, top right, clear of the axis labels.
    private void StyleChartLegend()
    {
        _chart.Plot.Legend.Alignment = ScottPlot.Alignment.UpperRight;
    }

    // ScottPlot 5 takes pixels, WPF mouse positions are device independent units.
    private ScottPlot.Pixel ToPixel(System.Windows.Point position)
    {
        float scale = _chart.DisplayScale;
        return new ScottPlot.Pixel(position.X * scale, position.Y * scale);
    }

    private void SetCurvePoints(IEnumerable<TcCurvePoint> points, bool fitView = false)
    {
        _updatingGrid = true;
        _rows.Clear();
        foreach (TcCurvePoint point in points)
            _rows.Add(new PointRow
            {
                TimeMs = point.TimeMs.ToString(CultureInfo.InvariantCulture),
                Rpm = point.Rpm.ToString(CultureInfo.InvariantCulture),
            });
        _updatingGrid = false;
        RedrawChart(fitView);
        UpdateEnabledState();
    }

    private void GridEdited()
    {
        if (_updatingGrid) return;
        if (TryReadCurve(out _, out _)) RedrawChart();
        UpdateEnabledState();
    }

    private bool TryReadCurve(
        out List<TcCurvePoint> curve,
        out string error,
        bool allowEmpty = false)
    {
        curve = new List<TcCurvePoint>();
        for (int index = 0; index < _rows.Count; index++)
        {
            PointRow row = _rows[index];
            if (!int.TryParse(row.TimeMs, NumberStyles.Integer, CultureInfo.InvariantCulture, out int timeMs) ||
                !int.TryParse(row.Rpm, NumberStyles.Integer, CultureInfo.InvariantCulture, out int rpm))
            {
                error = $"Row {index + 1} must contain a whole time in ms and a whole RPM.";
                return false;
            }
            curve.Add(new TcCurvePoint(timeMs, rpm));
        }
        if (allowEmpty && curve.Count == 0)
        {
            error = "";
            return true;
        }
        try
        {
            TcCurveBuilder.Validate(curve);
            error = "";
            return true;
        }
        catch (InvalidOperationException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private void RedrawChart(bool fitView = false)
    {
        PublishCurves();
        _chart.Plot.Clear();
        if (_rpmTrace.Count > 1)
        {
            var raw = _chart.Plot.Add.Scatter(
                _rpmTrace.Select(sample => sample.TimeSeconds).ToArray(),
                _rpmTrace.Select(sample => sample.Rpm).ToArray());
            raw.LegendText = "Run RPM";
            raw.Color = RunColor;
            raw.MarkerSize = 0;
            raw.LineWidth = 1.5f;
        }
        // The curve not being edited: dashed, no dots.
        if (_otherCurve.Count > 0)
        {
            var other = _chart.Plot.Add.Scatter(
                _otherCurve.Select(point => point.TimeMs / 1000.0).ToArray(),
                _otherCurve.Select(point => (double)point.Rpm).ToArray());
            other.LegendText = _editingSoft ? "Hard curve" : "Soft curve";
            other.Color = _editingSoft ? HardColor : SoftColor;
            other.LinePattern = ScottPlot.LinePattern.Dashed;
            other.LineWidth = 2f;
            other.MarkerSize = 0;
        }
        if (TryReadCurve(out var curve, out _) && curve.Count > 0)
        {
            var line = _chart.Plot.Add.Scatter(
                curve.Select(point => point.TimeMs / 1000.0).ToArray(),
                curve.Select(point => (double)point.Rpm).ToArray());
            line.LegendText = _editingSoft ? "Soft curve" : "Hard curve";
            line.Color = _editingSoft ? SoftColor : HardColor;
            line.LineWidth = 2.5f;
            line.MarkerSize = 6;
        }
        // The same dashed gold cursor line as the Logs chart. It follows the mouse.
        _cursorLine = _chart.Plot.Add.VerticalLine(0);
        StewMacChart.StyleCursor(_cursorLine);
        _cursorLine.IsVisible = false;
        _chart.Plot.Legend.IsVisible = _rpmTrace.Count > 0;
        if (fitView) FitAndLockRpm();
        _chart.Refresh();
    }

    /// <summary>
    /// Moves the cursor line to the mouse and shows the box beside it, like the Logs chart:
    /// the time, the run's RPM and the TC curve's RPM there.
    /// </summary>
    private void UpdateCursorLine(System.Windows.Point mouse)
    {
        if (_cursorLine is null || _rpmTrace.Count == 0)
        {
            HideCursorLine();
            return;
        }
        double time = _chart.Plot.GetCoordinates(ToPixel(mouse)).X;
        _cursorLine.X = time;
        _cursorLine.IsVisible = true;

        var lines = new List<CursorReadout.Line>();
        if (RpmAt(_rpmTrace, time) is double runRpm)
            lines.Add(new CursorReadout.Line("Run RPM", Wpf(RunColor),
                new[] { runRpm.ToString("N0", CultureInfo.InvariantCulture) }));
        TryReadCurve(out var editing, out _, allowEmpty: true);
        List<TcCurvePoint> hard = _editingSoft ? _otherCurve : editing;
        List<TcCurvePoint> soft = _editingSoft ? editing : _otherCurve;
        if (hard.Count > 0 && CurveRpmAt(hard, time) is double hardRpm)
            lines.Add(new CursorReadout.Line("Hard curve", Wpf(HardColor),
                new[] { hardRpm.ToString("N0", CultureInfo.InvariantCulture) }));
        if (soft.Count > 0 && CurveRpmAt(soft, time) is double softRpm)
            lines.Add(new CursorReadout.Line("Soft curve", Wpf(SoftColor),
                new[] { softRpm.ToString("N0", CultureInfo.InvariantCulture) }));
        _readout.ShowAt(mouse.X, mouse.Y, _chartHost.ActualWidth, _chartHost.ActualHeight, time, lines);
        _chart.Refresh();
    }

    private static System.Windows.Media.Color Wpf(ScottPlot.Color color) =>
        System.Windows.Media.Color.FromArgb(color.A, color.R, color.G, color.B);

    private void HideCursorLine()
    {
        _readout.Hide();
        if (_cursorLine is null || !_cursorLine.IsVisible) return;
        _cursorLine.IsVisible = false;
        _chart.Refresh();
    }

    /// <summary>RPM of the trace sample nearest <paramref name="time"/>; null outside the trace.</summary>
    private static double? RpmAt(IReadOnlyList<TcRpmSample> trace, double time)
    {
        if (trace.Count == 0 || time < trace[0].TimeSeconds || time > trace[^1].TimeSeconds) return null;
        int low = 0, high = trace.Count - 1;
        while (high - low > 1)
        {
            int middle = (low + high) / 2;
            if (trace[middle].TimeSeconds <= time) low = middle; else high = middle;
        }
        return time - trace[low].TimeSeconds <= trace[high].TimeSeconds - time ? trace[low].Rpm : trace[high].Rpm;
    }

    /// <summary>The curve's RPM at <paramref name="time"/>, straight between points; null outside it.</summary>
    private static double? CurveRpmAt(IReadOnlyList<TcCurvePoint> curve, double time)
    {
        double ms = time * 1000.0;
        if (ms < curve[0].TimeMs || ms > curve[^1].TimeMs) return null;
        for (int i = 1; i < curve.Count; i++)
        {
            if (ms > curve[i].TimeMs) continue;
            double span = curve[i].TimeMs - curve[i - 1].TimeMs;
            double fraction = span <= 0 ? 1 : (ms - curve[i - 1].TimeMs) / span;
            return curve[i - 1].Rpm + (curve[i].Rpm - curve[i - 1].Rpm) * fraction;
        }
        return curve[^1].Rpm;
    }

    private void FitChart()
    {
        FitAndLockRpm();
        _chart.Refresh();
    }

    // Like the Logs chart: the RPM scale is locked so the scroll wheel only zooms time.
    // Fit re-reads the data and locks the new RPM range.
    private void FitAndLockRpm()
    {
        if (_rpmLock is not null) _chart.Plot.Axes.Rules.Remove(_rpmLock);
        _chart.Plot.Axes.AutoScale();
        var limits = _chart.Plot.Axes.GetLimits();
        _rpmLock = new ScottPlot.AxisRules.LockedVertical(_chart.Plot.Axes.Left, limits.Bottom, limits.Top);
        _chart.Plot.Axes.Rules.Add(_rpmLock);
    }

    private void ChartMouseDown(object sender, MouseButtonEventArgs e)
    {
        var position = e.GetPosition(_chart);

        // Double-click adds a dot to the curve being edited.
        if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2)
        {
            AddDotAt(position);
            return;
        }

        if (_busy || !TryReadCurve(out var curve, out _, allowEmpty: true)) return;
        int hit = HitTestCurve(curve, position);

        if (e.ChangedButton == MouseButton.Right && hit >= 0)
        {
            _rightDownOnDot = true;
            TcCurveEditor.Delete(curve, hit);
            SetCurvePoints(curve);
            SetMessage("Point deleted.");
            return;
        }

        // Left button: grabbing a dot moves it; anywhere else ScottPlot pans the chart.
        if (e.ChangedButton != MouseButton.Left || hit < 0) return;
        _dragPointIndex = hit;
        _chart.CaptureMouse();
        _chart.Cursor = Cursors.SizeAll;
        _chart.UserInputProcessor.Disable(); // no panning while a dot is dragged
    }

    private void AddDotAt(System.Windows.Point position)
    {
        if (_busy || !TryReadCurve(out var curve, out _, allowEmpty: true)) return;
        if (HitTestCurve(curve, position) >= 0) return;

        ScottPlot.Coordinates coordinates = _chart.Plot.GetCoordinates(ToPixel(position));
        if (coordinates.X < 0)
        {
            SetMessage("A point cannot be added before 0 ms.");
            return;
        }

        int timeMs;
        int rpm;
        try
        {
            timeMs = checked((int)Math.Round(coordinates.X * 1000.0, MidpointRounding.AwayFromZero));
            rpm = checked((int)Math.Round(coordinates.Y, MidpointRounding.AwayFromZero));
        }
        catch (OverflowException)
        {
            SetMessage("That chart position is outside the curve range.");
            return;
        }

        if (!TcCurveEditor.TryInsert(curve, timeMs, rpm, out string error))
        {
            SetMessage(error);
            return;
        }
        SetCurvePoints(curve);
        SetMessage(string.Create(CultureInfo.InvariantCulture,
            $"Point added at {timeMs} ms, {Math.Max(1, rpm)} RPM."));
    }

    private void ChartMouseMove(object sender, MouseEventArgs e)
    {
        var position = e.GetPosition(_chart);
        UpdateCursorLine(position);
        if (_dragPointIndex >= 0)
        {
            if (!TryReadCurve(out var curve, out _) || _dragPointIndex >= curve.Count) return;
            ScottPlot.Coordinates coordinates = _chart.Plot.GetCoordinates(ToPixel(position));
            int timeMs = ToEditorInt(coordinates.X * 1000.0);
            int rpm = ToEditorInt(coordinates.Y);
            TcCurvePoint moved = TcCurveEditor.Move(curve, _dragPointIndex, timeMs, rpm);
            SetCurvePoints(curve);
            SetMessage(string.Create(CultureInfo.InvariantCulture,
                $"Point moved to {moved.TimeMs} ms, {moved.Rpm} RPM."));
            return;
        }

        if (_busy || !TryReadCurve(out var current, out _, allowEmpty: true))
        {
            _chart.Cursor = Cursors.Arrow;
            return;
        }
        _chart.Cursor = HitTestCurve(current, position) >= 0 ? Cursors.Hand : Cursors.Arrow;
    }

    private void ChartMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Right)
        {
            // A right-click on a dot deleted it; any other right-click opens the trim menu.
            if (_rightDownOnDot) { _rightDownOnDot = false; return; }
            ShowTrimMenu(e.GetPosition(_chart));
            return;
        }
        if (e.ChangedButton != MouseButton.Left || _dragPointIndex < 0) return;
        _dragPointIndex = -1;
        _chart.ReleaseMouseCapture();
        _chart.Cursor = Cursors.Arrow;
        _chart.UserInputProcessor.Enable();
    }

    private int HitTestCurve(IReadOnlyList<TcCurvePoint> curve, System.Windows.Point mouse)
    {
        var pixels = new TcEditorPixel[curve.Count];
        for (int i = 0; i < curve.Count; i++)
        {
            ScottPlot.Pixel pixel = _chart.Plot.GetPixel(
                new ScottPlot.Coordinates(curve[i].TimeMs / 1000.0, curve[i].Rpm));
            pixels[i] = new TcEditorPixel(pixel.X, pixel.Y);
        }
        ScottPlot.Pixel mousePixel = ToPixel(mouse);
        return TcCurveEditor.HitTest(pixels, new TcEditorPixel(mousePixel.X, mousePixel.Y), PointHitRadiusPixels);
    }

    private static int ToEditorInt(double value)
    {
        if (!double.IsFinite(value)) return 0;
        double rounded = Math.Round(value, MidpointRounding.AwayFromZero);
        return rounded <= int.MinValue ? int.MinValue
            : rounded >= int.MaxValue ? int.MaxValue
            : (int)rounded;
    }

    private void AddPoint()
    {
        if (_rows.Count >= TcCurveBuilder.MaximumPoints) return;
        int time = 0;
        int rpm = 1;
        if (_rows.Count > 0)
        {
            int.TryParse(_rows[^1].TimeMs, NumberStyles.Integer, CultureInfo.InvariantCulture, out time);
            int.TryParse(_rows[^1].Rpm, NumberStyles.Integer, CultureInfo.InvariantCulture, out rpm);
            time += 10;
            rpm = Math.Max(1, rpm);
        }
        _rows.Add(new PointRow
        {
            TimeMs = time.ToString(CultureInfo.InvariantCulture),
            Rpm = rpm.ToString(CultureInfo.InvariantCulture),
        });
        GridEdited();
    }

    private void DeletePoints()
    {
        foreach (PointRow row in _points.SelectedItems.OfType<PointRow>().ToList())
            _rows.Remove(row);
        GridEdited();
    }

    private void SetBusy(bool busy, string? message = null)
    {
        _busy = busy;
        if (message is not null) SetMessage(message);
        UpdateEnabledState();
    }

    private void UpdateEnabledState()
    {
        bool inputsValid = _source.SelectedItem is TcSourceRun &&
                           TryPositiveOrZero(_margin.Text, out _) &&
                           TryPositive(_curveEnd.Text, out _);
        _makeCurve.IsEnabled = !_busy && inputsValid;
        _makeCurve.ToolTip = _makeCurve.IsEnabled ? "Build the curve from the log" : "Load a log, then enter a margin and a curve end";
        _readLogger.IsEnabled = !_busy;
        bool canSend = !_busy && (_editingSoft
            ? _otherCurve.Count > 0 && TryReadCurve(out _, out _, allowEmpty: true)
            : TryReadCurve(out _, out _));
        _sendLogger.IsEnabled = canSend;
        _sendLogger.ToolTip = canSend ? "Send the hard and soft curves to the logger" : "Make or fix the curve first";
        _curveKind.IsEnabled = !_busy;
        _clearLogger.IsEnabled = !_busy;
        _fitChart.IsEnabled = !_busy;
        _addPoint.IsEnabled = !_busy && _rows.Count < TcCurveBuilder.MaximumPoints;
        _deletePoint.IsEnabled = !_busy && _points.SelectedItems.Count > 0;
        _source.IsEnabled = !_busy;
        _loadLog.IsEnabled = !_busy;
        _margin.IsEnabled = !_busy;
        _marginUnit.IsEnabled = !_busy;
        _curveEnd.IsEnabled = !_busy;
        _points.IsEnabled = !_busy;
    }

    private static bool TryPositive(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
        double.IsFinite(value) && value > 0;

    private static bool TryPositiveOrZero(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
        double.IsFinite(value) && value >= 0;
}
