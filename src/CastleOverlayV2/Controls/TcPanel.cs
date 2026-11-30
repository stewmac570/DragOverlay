using System.IO;
using System.Windows.Forms;
using System.Drawing;
using CastleOverlayV2.Models;
using CastleOverlayV2.Services;
using ScottPlot.WinForms;
using System.Globalization;

namespace CastleOverlayV2.Controls;

/// <summary>A log opened with the TC tab's own Load log button. Id keeps repeat files apart.</summary>
public sealed record TcSourceRun(int Id, RunData Run)
{
    /// <summary>The piece of the log the curve is built from, trimmed by hand on the TC chart.</summary>
    public TcTrim Trim { get; } = new();

    public override string ToString() => $"{(Run.IsMiniLogger ? "Data Log" : "Castle")} — {Run.FileName}";
}

/// <summary>Hand trim of one TC log, in the run's own time. Null means not trimmed at that end.</summary>
public sealed class TcTrim
{
    public double? Start { get; set; }
    public double? End { get; set; }
    public Stack<(double? Start, double? End)> History { get; } = new();
}

/// <summary>TC curve creation, editing, and Mini Logger USB operations.</summary>
public sealed class TcPanel : UserControl
{
    private static readonly Color Window = Color.FromArgb(0x13, 0x17, 0x1E);
    private static readonly Color Card = Color.FromArgb(0x1A, 0x1F, 0x27);
    private static readonly Color Input = Color.FromArgb(0x20, 0x26, 0x31);
    private static readonly Color TextPrimary = Color.FromArgb(0xE6, 0xE9, 0xEF);
    private static readonly Color TextSecond = Color.FromArgb(0x9A, 0xA3, 0xB2);
    private static readonly Color Border = Color.FromArgb(0x29, 0x2F, 0x39);
    private static readonly Color Accent = Color.FromArgb(0x2D, 0x6C, 0xB5);

    private readonly ConfigService _config;
    private readonly Func<IMiniLoggerUsbClient> _usbFactory;
    private readonly ComboBox _source = new();
    private readonly Button _loadLog;
    private readonly List<TcSourceRun> _fileRuns = new();
    private int _nextFileId = 1;
    private readonly TextBox _margin = new();
    private readonly ComboBox _marginUnit = new();
    private readonly TextBox _curveEnd = new();
    private readonly Button _makeCurve;
    private readonly Button _readLogger;
    private readonly Button _sendLogger;
    private readonly Button _clearLogger;
    private readonly Button _addPoint;
    private readonly Button _deletePoint;
    private readonly Button _fitChart;
    private readonly Label _launchInfo = new();
    private readonly TextBox _status = new();
    private readonly FormsPlot _chart = new();
    private readonly DataGridView _points = new();
    private IReadOnlyList<TcRpmSample> _rpmTrace = Array.Empty<TcRpmSample>();
    private ScottPlot.Plottables.VerticalLine? _cursorLine;

    // Two curves (Stew, 4 Nov 2026): the throttle is pulled over the hard curve and pulses over
    // the soft curve. The points list and the dots on the chart are the curve picked in Curve;
    // the other one is kept here and drawn dashed.
    private const string HardLabel = "Hard (pull)";
    private const string SoftLabel = "Soft (pulse)";
    private static readonly ScottPlot.Color HardColor = new(0x66, 0xE0, 0xFF);
    private static readonly ScottPlot.Color SoftColor = new(0xFF, 0xD1, 0x66);
    private readonly ComboBox _curveKind = new();
    private List<TcCurvePoint> _otherCurve = new();
    private bool _editingSoft;
    private bool _switchingCurve;
    // True while the constructor runs, so an early redraw can't overwrite the kept curves.
    private bool _restoringCurves = true;
    private readonly LegacyCursorReadout _readout = new();
    // Chart time 0 in the selected run's own time: the hand-set start, else the detected launch.
    private double _zeroRunTime;
    private ScottPlot.AxisRules.LockedVertical? _rpmLock;
    private TcLoggerStatus? _sessionStatus;
    private bool _updatingGrid;
    private bool _updatingSources;
    private bool _busy;
    private int _dragPointIndex = -1;
    private const double PointHitRadiusPixels = 8.0;

    public TcPanel(ConfigService config, Func<IMiniLoggerUsbClient>? usbFactory = null)
    {
        _config = config;
        _usbFactory = usbFactory ?? (() => new MiniLoggerUsb());
        Dock = DockStyle.Fill;
        BackColor = Window;
        ForeColor = TextPrimary;
        Padding = new Padding(14);

        var top = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 76,
            AutoSize = false,
            WrapContents = true,
            BackColor = Card,
            Padding = new Padding(12, 10, 12, 8)
        };
        top.Controls.Add(Field("Source run", _source, 250));
        _loadLog = MakeButton("Load log…", accent: false, 90);
        _loadLog.Margin = new Padding(4, 20, 12, 0);
        _loadLog.Click += (_, _) => LoadLogFromFile();
        top.Controls.Add(_loadLog);
        top.Controls.Add(Field("Curve", _curveKind, 150));
        top.Controls.Add(Field("Margin", _margin, 90));
        top.Controls.Add(Field("Unit", _marginUnit, 74));
        top.Controls.Add(Field("Curve end (s)", _curveEnd, 95));
        _makeCurve = MakeButton("Make curve", accent: true, 108);
        _makeCurve.Margin = new Padding(10, 20, 4, 0);
        _makeCurve.Click += (_, _) => MakeCurve();
        top.Controls.Add(_makeCurve);

        _source.DropDownStyle = ComboBoxStyle.DropDownList;
        _source.SelectedIndexChanged += (_, _) => SourceChanged();
        _curveKind.DropDownStyle = ComboBoxStyle.DropDownList;
        _curveKind.Items.AddRange(new object[] { HardLabel, SoftLabel });
        _curveKind.SelectedIndex = 0;
        _curveKind.SelectedIndexChanged += (_, _) => CurveKindChanged();
        _marginUnit.DropDownStyle = ComboBoxStyle.DropDownList;
        _marginUnit.Items.AddRange(new object[] { "RPM", "%" });
        _marginUnit.SelectedIndex = _config.Config.TcCurveMarginIsPercent == true ? 1 : 0;
        _marginUnit.SelectedIndexChanged += (_, _) => InputsChanged();
        _margin.Text = _config.Config.TcCurveMargin?.ToString("0.###", CultureInfo.InvariantCulture) ?? "";
        _curveEnd.Text = _config.Config.TcCurveEndSeconds?.ToString("0.###", CultureInfo.InvariantCulture) ?? "";
        _margin.TextChanged += (_, _) => InputsChanged();
        _curveEnd.TextChanged += (_, _) => InputsChanged();

        _launchInfo.Dock = DockStyle.Top;
        _launchInfo.Height = 48;
        _launchInfo.Padding = new Padding(4, 8, 4, 0);
        _launchInfo.ForeColor = TextSecond;
        _launchInfo.Text = "Click Load log… to open a Castle or data log.";

        ConfigureChart();
        ConfigureGrid();
        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Width = 1200,
            Orientation = Orientation.Vertical,
            SplitterWidth = 6,
            SplitterDistance = 760,
            BackColor = Border,
            Panel1MinSize = 360,
            Panel2MinSize = 280
        };
        var chartFooter = new Panel { Dock = DockStyle.Bottom, Height = 32, BackColor = Card };
        var chartHint = new Label
        {
            Dock = DockStyle.Fill,
            Text = "Right-click the chart to trim the log (Ctrl+Z undoes) · " +
                   "left-drag pans · double-click to add a dot · drag a dot to move it · right-click a dot to delete it",
            ForeColor = TextSecond,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(8, 0, 0, 0)
        };
        _fitChart = MakeButton("Fit", false, 54);
        _fitChart.Dock = DockStyle.Right;
        _fitChart.Height = 28;
        _fitChart.Margin = new Padding(2);
        _fitChart.Click += (_, _) => FitChart();
        chartFooter.Controls.Add(chartHint);
        chartFooter.Controls.Add(_fitChart);
        split.Panel1.Controls.Add(_chart);
        split.Panel1.Controls.Add(chartFooter);

        var pointButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 42,
            BackColor = Card,
            Padding = new Padding(6)
        };
        _addPoint = MakeButton("Add point", false, 92);
        _deletePoint = MakeButton("Delete row", false, 96);
        _addPoint.Click += (_, _) => AddPoint();
        _deletePoint.Click += (_, _) => DeletePoints();
        pointButtons.Controls.Add(_addPoint);
        pointButtons.Controls.Add(_deletePoint);
        split.Panel2.Controls.Add(_points);
        split.Panel2.Controls.Add(pointButtons);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 136, BackColor = Card, Padding = new Padding(10) };
        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 38,
            BackColor = Card,
            WrapContents = false
        };
        _readLogger = MakeButton("Read logger", false, 104);
        _sendLogger = MakeButton("Send to logger", true, 118);
        _clearLogger = MakeButton("Clear logger curve", false, 138);
        _readLogger.Click += async (_, _) => await ReadLoggerAsync();
        _sendLogger.Click += async (_, _) => await SendCurveAsync();
        _clearLogger.Click += async (_, _) => await ClearCurveAsync();
        actions.Controls.Add(_readLogger);
        actions.Controls.Add(_sendLogger);
        actions.Controls.Add(_clearLogger);

        _status.Dock = DockStyle.Fill;
        _status.Multiline = true;
        _status.ReadOnly = true;
        _status.ScrollBars = ScrollBars.Vertical;
        _status.BackColor = Input;
        _status.ForeColor = TextPrimary;
        _status.BorderStyle = BorderStyle.FixedSingle;
        _status.Text = "Read logger shows its TC state and settings here.";
        bottom.Controls.Add(_status);
        bottom.Controls.Add(actions);

        Controls.Add(split);
        Controls.Add(bottom);
        Controls.Add(_launchInfo);
        Controls.Add(top);

        // Bring back the curves this tab had when DragOverlay was last closed (Stew, 22 Nov 2026).
        _otherCurve = (_config.Config.TcTabSoftCurve ?? new List<TcCurvePoint>()).ToList();
        _restoringCurves = false;
        SetCurvePoints(_config.Config.TcTabHardCurve ?? new List<TcCurvePoint>(), fitView: true);
    }

    // The TC tab only works on logs opened here; it never uses the runs loaded on the Logs tab.
    private void RefreshSources(int selectId)
    {
        _updatingSources = true;
        _source.BeginUpdate();
        _source.Items.Clear();
        foreach (TcSourceRun item in _fileRuns) _source.Items.Add(item);
        _source.EndUpdate();
        _source.SelectedIndex = _fileRuns.FindIndex(item => item.Id == selectId);
        _updatingSources = false;
        ShowSelectedRun();
    }

    /// <summary>Opens a Castle or Mini Logger CSV into the TC tab's own log list.</summary>
    private void LoadLogFromFile()
    {
        string folder = _config.Config.CastleLogDirectory ?? "";
        using var ofd = new OpenFileDialog
        {
            Title = "Open a Castle or data log to build the curve from",
            Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
            InitialDirectory = Directory.Exists(folder) ? folder : ""
        };
        if (ofd.ShowDialog(this) == DialogResult.OK)
            AddLogFile(ofd.FileName);
    }

    private void AddLogFile(string path)
    {
        LoadResult<RunData> result;
        try
        {
            Cursor = Cursors.WaitCursor;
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
            Cursor = Cursors.Default;
        }

        if (!result.Ok || result.Value is null)
        {
            MessageBox.Show(this, result.Message ?? "The log could not be loaded.", result.Title ?? "Load log",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var item = new TcSourceRun(_nextFileId++, result.Value);
        _fileRuns.Insert(0, item);
        RefreshSources(item.Id);
        _status.Text = $"Loaded {result.Value.FileName}. Enter a margin and curve end, then Make curve.";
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
            _status.Text = "Fix the points list first: " + error;
            return;
        }
        List<TcCurvePoint> next = _otherCurve;
        _otherCurve = editing;
        _editingSoft = wantSoft;
        SetCurvePoints(next);
        _status.Text = _editingSoft
            ? "Editing the soft curve: over it the throttle pulses. Make curve or click to add dots."
            : "Editing the hard curve: over it the throttle is pulled. Make curve or click to add dots.";
    }

    private IReadOnlyList<TcRpmSample> TrimmedTrace(TcSourceRun source)
    {
        double zero = _zeroRunTime;
        return TcCurveBuilder.FullTrace(source.Run, zero, _config.Config.IsFourPoleMode)
            .Where(sample => (source.Trim.Start is not double start || sample.TimeSeconds + zero >= start) &&
                             (source.Trim.End is not double end || sample.TimeSeconds + zero <= end))
            .ToList();
    }

    private void ShowTrimMenu(Point location)
    {
        if (_source.SelectedItem is not TcSourceRun source || _rpmTrace.Count == 0) return;
        double chartTime = _chart.Plot.GetCoordinates(new ScottPlot.Pixel(location.X, location.Y)).X;
        var (first, last) = TcCurveBuilder.RunTime(source.Run);
        double runTime = Math.Clamp(chartTime + _zeroRunTime, first, last);

        // Same words as the Logs tab trim menu. What is left after the trim is what the curve is built from.
        var menu = new ContextMenuStrip();
        menu.Items.Add("Remove data before here", null, (_, _) => SetTrim(source, runTime, source.Trim.End));
        menu.Items.Add("Remove data after here", null, (_, _) => SetTrim(source, source.Trim.Start, runTime));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Undo last trim", null, (_, _) => UndoTrim())
        {
            ShortcutKeyDisplayString = "Ctrl+Z",
            Enabled = source.Trim.History.Count > 0
        });
        menu.Items.Add(new ToolStripMenuItem("Reset trim", null, (_, _) => SetTrim(source, null, null))
        {
            Enabled = source.Trim.Start is not null || source.Trim.End is not null
        });
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        menu.Show(_chart, location);
    }

    private void SetTrim(TcSourceRun source, double? start, double? end)
    {
        double zero = start ?? _zeroRunTime;
        if (end is double e && e <= zero)
        {
            _status.Text = "That would remove all the data. Pick a point after the start.";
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
        _status.Text = source.Trim.Start is null && source.Trim.End is null
            ? "Trim cleared. The curve starts at the detected launch."
            : "Log trimmed. Enter a margin, then Make curve builds from the part you kept.";
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // Ctrl+Z undoes a trim, except while typing in a box or a point cell.
        bool typing = _margin.Focused || _curveEnd.Focused || _points.IsCurrentCellInEditMode;
        if (keyData == (Keys.Control | Keys.Z) && !typing && UndoTrim())
            return true;
        return base.ProcessCmdKey(ref msg, keyData);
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
            _status.Text = $"{(_editingSoft ? "Soft" : "Hard")} curve made: {result.Points.Count} points. " +
                           "Edit the list before sending if needed.";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OverflowException)
        {
            MessageBox.Show(ex.Message, "Make TC curve", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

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
                _status.Text = "This is a plain Mini Logger, not a TC logger (tc status returned Commands:).";
                return;
            }
            _sessionStatus = status;
            // Put the logger's curves on this tab so they can be adjusted and sent back (Stew, 20 Nov 2026).
            string curveNote;
            if (hard is null)
                curveNote = "This logger's firmware can't report its curve. Update the logger to read it here.";
            else
            {
                List<TcCurvePoint> hardList = hard.ToList(), softList = (soft ?? Array.Empty<TcCurvePoint>()).ToList();
                // This is what the logger holds, so it is also the "last sent" fallback for the Logs chart.
                SaveSentCurves(hardList, softList);
                _otherCurve = _editingSoft ? hardList : softList;
                SetCurvePoints(_editingSoft ? softList : hardList, fitView: true);
                curveNote = $"Loaded the logger's curves: hard {hardList.Count} points, soft {softList.Count} points.";
            }
            _status.Text = curveNote + Environment.NewLine + Environment.NewLine + FormatStatus(status);
        }
        catch (Exception ex)
        {
            _status.Text = "Read failed: " + ex.Message;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task SendCurveAsync()
    {
        if (!TryReadCurve(out var editing, out string error, allowEmpty: _editingSoft))
        {
            MessageBox.Show(error, "TC curve", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        List<TcCurvePoint> hard = _editingSoft ? _otherCurve : editing;
        List<TcCurvePoint> soft = _editingSoft ? editing : _otherCurve;
        if (hard.Count == 0)
        {
            MessageBox.Show("Make the hard curve first. The soft curve is sent with it.", "TC curve",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
            if (result.Status?.IsTcLogger == true) _sessionStatus = result.Status;
            _status.Text = result.Message + (result.Status?.IsTcLogger == true
                ? Environment.NewLine + Environment.NewLine + FormatStatus(result.Status)
                : "");
            if (result.Success)
                SaveSentCurves(hard, soft);
            else
                MessageBox.Show(result.Message, "Send TC curve", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch (Exception ex)
        {
            _status.Text = "Send failed: " + ex.Message;
            MessageBox.Show(ex.Message, "Send TC curve", MessageBoxButtons.OK, MessageBoxIcon.Error);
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
        if (MessageBox.Show("Clear the saved TC curves (hard and soft) from the logger?", "Clear logger curve",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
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
            _status.Text = result.Message;
            if (result.Success)
                SaveSentCurves(new List<TcCurvePoint>(), new List<TcCurvePoint>());
            else
                MessageBox.Show(result.Message, "Clear logger curve", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch (Exception ex)
        {
            _status.Text = "Clear failed: " + ex.Message;
            MessageBox.Show(ex.Message, "Clear logger curve", MessageBoxButtons.OK, MessageBoxIcon.Error);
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

    private bool ConfirmUsbSafety() =>
        MessageBox.Show(
            "Switch the car off and unplug the logger's receiver lead.\n\n" +
            "The car's BEC can back-feed the USB cable if both are connected.",
            "Mini Logger USB safety",
            MessageBoxButtons.OKCancel,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2) == DialogResult.OK;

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
        _points.Dock = DockStyle.Fill;
        _points.BackgroundColor = Window;
        _points.GridColor = Border;
        _points.BorderStyle = BorderStyle.None;
        _points.ForeColor = TextPrimary;
        _points.DefaultCellStyle.BackColor = Input;
        _points.DefaultCellStyle.ForeColor = TextPrimary;
        _points.DefaultCellStyle.SelectionBackColor = Accent;
        _points.ColumnHeadersDefaultCellStyle.BackColor = Card;
        _points.ColumnHeadersDefaultCellStyle.ForeColor = TextPrimary;
        _points.EnableHeadersVisualStyles = false;
        _points.RowHeadersVisible = false;
        _points.AllowUserToAddRows = false;
        _points.AllowUserToDeleteRows = false;
        _points.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _points.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _points.MultiSelect = true;
        _points.Columns.Add("TimeMs", "Time (ms)");
        _points.Columns.Add("Rpm", "RPM");
        _points.CellEndEdit += (_, _) => GridEdited();
        _points.SelectionChanged += (_, _) =>
        {
            if (!_busy) _deletePoint.Enabled = _points.SelectedRows.Count > 0;
        };
    }

    private void ConfigureChart()
    {
        _chart.Dock = DockStyle.Fill;
        _chart.Plot.FigureBackground.Color = new ScottPlot.Color(0x13, 0x17, 0x1E);
        _chart.Plot.DataBackground.Color = new ScottPlot.Color(0x0E, 0x12, 0x18);
        _chart.Plot.Axes.Bottom.Label.Text = "Time from curve start (s)";
        _chart.Plot.Axes.Left.Label.Text = "Motor RPM";
        ApplyAxisStyle(_chart.Plot.Axes.Bottom);
        ApplyAxisStyle(_chart.Plot.Axes.Left);
        _chart.Plot.Grid.MajorLineColor = new ScottPlot.Color(0xFF, 0xFF, 0xFF, 18);
        // Left-drag pans time, like the Logs chart (the RPM scale stays locked). Double-click adds a
        // dot, so ScottPlot's own double-click (its benchmark overlay) is taken off.
        _chart.UserInputProcessor.LeftClickDragPan(enable: true, horizontal: true, vertical: false);
        _chart.UserInputProcessor.UserActionResponses.RemoveAll(response =>
            response is ScottPlot.Interactivity.UserActionResponses.DoubleClickBenchmark);
        _chart.MouseDoubleClick += ChartDoubleClick;
        _chart.Menu?.Clear();
        _chart.MouseDown += ChartMouseDown;
        _chart.MouseMove += ChartMouseMove;
        _chart.MouseUp += ChartMouseUp;
        _chart.MouseLeave += (_, _) =>
        {
            if (_dragPointIndex < 0) _chart.Cursor = Cursors.Default;
            HideCursorLine();
        };
        _chart.Controls.Add(_readout);
        FitAndLockRpm();
    }

    private static void ApplyAxisStyle(ScottPlot.IAxis axis)
    {
        var color = new ScottPlot.Color(0x9A, 0xA3, 0xB2);
        axis.Label.ForeColor = color;
        axis.TickLabelStyle.ForeColor = color;
        axis.MajorTickStyle.Color = color;
        axis.MinorTickStyle.Color = color;
        axis.FrameLineStyle.Color = color;
    }

    private void SetCurvePoints(IEnumerable<TcCurvePoint> points, bool fitView = false)
    {
        _updatingGrid = true;
        _points.Rows.Clear();
        foreach (TcCurvePoint point in points)
            _points.Rows.Add(
                point.TimeMs.ToString(CultureInfo.InvariantCulture),
                point.Rpm.ToString(CultureInfo.InvariantCulture));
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
        _points.EndEdit();
        curve = new List<TcCurvePoint>();
        for (int index = 0; index < _points.Rows.Count; index++)
        {
            DataGridViewRow row = _points.Rows[index];
            string timeText = Convert.ToString(row.Cells[0].Value, CultureInfo.InvariantCulture) ?? "";
            string rpmText = Convert.ToString(row.Cells[1].Value, CultureInfo.InvariantCulture) ?? "";
            if (!int.TryParse(timeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int timeMs) ||
                !int.TryParse(rpmText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int rpm))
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
            raw.Color = new ScottPlot.Color(0xF2, 0x9E, 0x86);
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
        // The same dashed red cursor line as the Logs chart. It follows the mouse.
        _cursorLine = _chart.Plot.Add.VerticalLine(0);
        _cursorLine.LinePattern = ScottPlot.LinePattern.Dashed;
        _cursorLine.Color = ScottPlot.Colors.Red;
        _cursorLine.IsVisible = false;
        _chart.Plot.Legend.IsVisible = _rpmTrace.Count > 0;
        if (fitView) FitAndLockRpm();
        _chart.Refresh();
    }

    /// <summary>
    /// Moves the cursor line to the mouse and shows the box beside it, like the Logs chart:
    /// the time, the run's RPM and the TC curve's RPM there.
    /// </summary>
    private void UpdateCursorLine(Point mouse)
    {
        if (_cursorLine is null || _rpmTrace.Count == 0)
        {
            HideCursorLine();
            return;
        }
        double time = _chart.Plot.GetCoordinates(new ScottPlot.Pixel(mouse.X, mouse.Y)).X;
        _cursorLine.X = time;
        _cursorLine.IsVisible = true;

        var lines = new List<LegacyCursorReadout.Line>();
        if (RpmAt(_rpmTrace, time) is double runRpm)
            lines.Add(new LegacyCursorReadout.Line("Run RPM", Color.FromArgb(0xF2, 0x9E, 0x86),
                new[] { runRpm.ToString("N0", CultureInfo.InvariantCulture) }));
        TryReadCurve(out var editing, out _, allowEmpty: true);
        List<TcCurvePoint> hard = _editingSoft ? _otherCurve : editing;
        List<TcCurvePoint> soft = _editingSoft ? editing : _otherCurve;
        if (hard.Count > 0 && CurveRpmAt(hard, time) is double hardRpm)
            lines.Add(new LegacyCursorReadout.Line("Hard curve", Color.FromArgb(HardColor.R, HardColor.G, HardColor.B),
                new[] { hardRpm.ToString("N0", CultureInfo.InvariantCulture) }));
        if (soft.Count > 0 && CurveRpmAt(soft, time) is double softRpm)
            lines.Add(new LegacyCursorReadout.Line("Soft curve", Color.FromArgb(SoftColor.R, SoftColor.G, SoftColor.B),
                new[] { softRpm.ToString("N0", CultureInfo.InvariantCulture) }));
        _readout.ShowAt(mouse.X, mouse.Y, time, lines);
        _chart.Refresh();
    }

    private void HideCursorLine()
    {
        _readout.Visible = false;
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

    private void ChartMouseDown(object? sender, MouseEventArgs e)
    {
        if (_busy || !TryReadCurve(out var curve, out _, allowEmpty: true)) return;
        int hit = HitTestCurve(curve, e.Location);

        if (e.Button == MouseButtons.Right && hit >= 0)
        {
            TcCurveEditor.Delete(curve, hit);
            SetCurvePoints(curve);
            _status.Text = "Point deleted.";
            return;
        }
        if (e.Button == MouseButtons.Right)
        {
            ShowTrimMenu(e.Location);
            return;
        }

        // Left button: grabbing a dot moves it; anywhere else ScottPlot pans the chart.
        if (e.Button != MouseButtons.Left || hit < 0) return;
        _dragPointIndex = hit;
        _chart.Capture = true;
        _chart.Cursor = Cursors.SizeAll;
        _chart.UserInputProcessor.Disable(); // no panning while a dot is dragged
    }

    /// <summary>Double-click adds a dot to the curve being edited.</summary>
    private void ChartDoubleClick(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || _busy || !TryReadCurve(out var curve, out _, allowEmpty: true)) return;
        if (HitTestCurve(curve, e.Location) >= 0) return;

        ScottPlot.Coordinates coordinates = _chart.Plot.GetCoordinates(new ScottPlot.Pixel(e.X, e.Y));
        if (coordinates.X < 0)
        {
            _status.Text = "A point cannot be added before 0 ms.";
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
            _status.Text = "That chart position is outside the curve range.";
            return;
        }

        if (!TcCurveEditor.TryInsert(curve, timeMs, rpm, out string error))
        {
            _status.Text = error;
            return;
        }
        SetCurvePoints(curve);
        _status.Text = string.Create(CultureInfo.InvariantCulture,
            $"Point added at {timeMs} ms, {Math.Max(1, rpm)} RPM.");
    }

    private void ChartMouseMove(object? sender, MouseEventArgs e)
    {
        UpdateCursorLine(e.Location);
        if (_dragPointIndex >= 0)
        {
            if (!TryReadCurve(out var curve, out _) || _dragPointIndex >= curve.Count) return;
            ScottPlot.Coordinates coordinates = _chart.Plot.GetCoordinates(new ScottPlot.Pixel(e.X, e.Y));
            int timeMs = ToEditorInt(coordinates.X * 1000.0);
            int rpm = ToEditorInt(coordinates.Y);
            TcCurvePoint moved = TcCurveEditor.Move(curve, _dragPointIndex, timeMs, rpm);
            SetCurvePoints(curve);
            _status.Text = string.Create(CultureInfo.InvariantCulture,
                $"Point moved to {moved.TimeMs} ms, {moved.Rpm} RPM.");
            return;
        }

        if (_busy || !TryReadCurve(out var current, out _, allowEmpty: true))
        {
            _chart.Cursor = Cursors.Default;
            return;
        }
        _chart.Cursor = HitTestCurve(current, e.Location) >= 0 ? Cursors.Hand : Cursors.Default;
    }

    private void ChartMouseUp(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || _dragPointIndex < 0) return;
        _dragPointIndex = -1;
        _chart.Capture = false;
        _chart.Cursor = Cursors.Default;
        _chart.UserInputProcessor.Enable();
    }

    private int HitTestCurve(IReadOnlyList<TcCurvePoint> curve, Point mouse)
    {
        var pixels = new TcEditorPixel[curve.Count];
        for (int i = 0; i < curve.Count; i++)
        {
            ScottPlot.Pixel pixel = _chart.Plot.GetPixel(
                new ScottPlot.Coordinates(curve[i].TimeMs / 1000.0, curve[i].Rpm));
            pixels[i] = new TcEditorPixel(pixel.X, pixel.Y);
        }
        return TcCurveEditor.HitTest(pixels, new TcEditorPixel(mouse.X, mouse.Y), PointHitRadiusPixels);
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
        if (_points.Rows.Count >= TcCurveBuilder.MaximumPoints) return;
        int time = 0;
        int rpm = 1;
        if (_points.Rows.Count > 0)
        {
            int.TryParse(Convert.ToString(_points.Rows[^1].Cells[0].Value, CultureInfo.InvariantCulture),
                NumberStyles.Integer, CultureInfo.InvariantCulture, out time);
            int.TryParse(Convert.ToString(_points.Rows[^1].Cells[1].Value, CultureInfo.InvariantCulture),
                NumberStyles.Integer, CultureInfo.InvariantCulture, out rpm);
            time += 10;
            rpm = Math.Max(1, rpm);
        }
        _points.Rows.Add(time.ToString(CultureInfo.InvariantCulture), rpm.ToString(CultureInfo.InvariantCulture));
        GridEdited();
    }

    private void DeletePoints()
    {
        foreach (DataGridViewRow row in _points.SelectedRows.Cast<DataGridViewRow>()
                     .OrderByDescending(row => row.Index))
            _points.Rows.RemoveAt(row.Index);
        GridEdited();
    }

    private void SetBusy(bool busy, string? message = null)
    {
        _busy = busy;
        if (message is not null) _status.Text = message;
        UpdateEnabledState();
    }

    private void UpdateEnabledState()
    {
        bool inputsValid = _source.SelectedItem is TcSourceRun &&
                           TryPositiveOrZero(_margin.Text, out _) &&
                           TryPositive(_curveEnd.Text, out _);
        _makeCurve.Enabled = !_busy && inputsValid;
        _readLogger.Enabled = !_busy;
        _sendLogger.Enabled = !_busy && (_editingSoft
            ? _otherCurve.Count > 0 && TryReadCurve(out _, out _, allowEmpty: true)
            : TryReadCurve(out _, out _));
        _curveKind.Enabled = !_busy;
        _clearLogger.Enabled = !_busy;
        _fitChart.Enabled = !_busy;
        _addPoint.Enabled = !_busy && _points.Rows.Count < TcCurveBuilder.MaximumPoints;
        _deletePoint.Enabled = !_busy && _points.SelectedRows.Count > 0;
        _source.Enabled = !_busy;
        _loadLog.Enabled = !_busy;
        _margin.Enabled = !_busy;
        _marginUnit.Enabled = !_busy;
        _curveEnd.Enabled = !_busy;
        _points.ReadOnly = _busy;
    }

    private static bool TryPositive(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
        double.IsFinite(value) && value > 0;

    private static bool TryPositiveOrZero(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
        double.IsFinite(value) && value >= 0;

    private static Control Field(string label, Control input, int width)
    {
        var panel = new Panel { Width = width, Height = 54, Margin = new Padding(4, 0, 6, 0) };
        var caption = new Label
        {
            Text = label,
            Dock = DockStyle.Top,
            Height = 19,
            ForeColor = TextSecond
        };
        input.Dock = DockStyle.Bottom;
        input.Height = 28;
        input.BackColor = Input;
        input.ForeColor = TextPrimary;
        panel.Controls.Add(input);
        panel.Controls.Add(caption);
        return panel;
    }

    private static Button MakeButton(string text, bool accent, int width)
    {
        var button = new Button
        {
            Text = text,
            Width = width,
            Height = 30,
            FlatStyle = FlatStyle.Flat,
            BackColor = accent ? Accent : Input,
            ForeColor = TextPrimary,
            Margin = new Padding(4),
            UseVisualStyleBackColor = false
        };
        button.FlatAppearance.BorderColor = accent ? Accent : Border;
        return button;
    }
}
