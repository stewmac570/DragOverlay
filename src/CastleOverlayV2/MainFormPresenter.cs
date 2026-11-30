// File: src/CastleOverlayV2/MainFormPresenter.cs
using CastleOverlayV2.Controls;
using CastleOverlayV2.Models;
using CastleOverlayV2.Plot;
using CastleOverlayV2.Services;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CastleOverlayV2
{
    /// <summary>
    /// Owns run-slot state, file loading, plotting orchestration, and RunType mode.
    /// MainForm is the view: it forwards events here and exposes the UI setters this class calls.
    /// </summary>
    public class MainFormPresenter
    {
        private readonly IMainView _view;
        private readonly ConfigService _config;
        private readonly PlotManager _plot;
        private readonly ChannelDrawer _drawer;
        private readonly TunePanel _tunePanel;
        private readonly Func<IMiniLoggerUsbClient> _miniLoggerUsbFactory;
        private readonly Func<ICastleLinkClient> _castleLinkFactory;

        // Active runs by slot. Castle = 1..3, GPS = 4..6, data logs = 7..9 (see RunSlots).
        private readonly Dictionary<int, RunData> _runs = new();

        // RaceBox header metadata per UI slot (1..3).
        private RaceBoxData? _raceBox1, _raceBox2, _raceBox3;

        private bool _isFourPoleMode;
        private bool _isSpeedRunMode;
        // Auto trim off: every loader keeps the whole log (still zeroed at the launch).
        private bool _keepFullLogs;
        private int? _armedSlot;
        // A tune opened with no Castle run loaded, shown on the Tune page as a preview.
        private TuneSettings? _previewTune;

        // Cleanup tracker for the temp-extracted project (issue #87).
        private string? _activeProjectTempDir;

        // Modifier-key shift step sizes (ms).
        private const double SHIFT_FINE_MS = 1;     // Ctrl
        private const double SHIFT_COARSE_MS = 1000; // Shift
        private const double ALIGN_FINE_MS = 10;
        private const double ALIGN_COARSE_MS = 100;

        public bool IsSpeedRunMode => _isSpeedRunMode;
        public bool IsAutoTrimOn => !_keepFullLogs;
        public bool IsAnyRunLoaded => _runs.Count > 0;

        /// <summary>The tune attached to the run in <paramref name="slot"/>, if any.</summary>
        public TuneSettings? RunTune(int slot) => _runs.TryGetValue(slot, out var run) ? run.Tune : null;
        public bool IsAlignmentArmed => _armedSlot.HasValue;

        public MainFormPresenter(
            IMainView view,
            ConfigService config,
            PlotManager plot,
            ChannelDrawer drawer,
            TunePanel tunePanel,
            Func<IMiniLoggerUsbClient>? miniLoggerUsbFactory = null,
            Func<ICastleLinkClient>? castleLinkFactory = null)
        {
            _view = view;
            _config = config;
            _plot = plot;
            _drawer = drawer;
            _tunePanel = tunePanel;
            _miniLoggerUsbFactory = miniLoggerUsbFactory ?? (() => new MiniLoggerUsb());
            _castleLinkFactory = castleLinkFactory ?? (() => new CastleLinkUsb());

            // The curves last sent to the logger, drawn over TC logger runs on the Logs chart. Only when
            // the TC tab (built first) has no curve of its own: the TC tab's curve comes first.
            if (TcCurveStore.Hard.Count == 0 && TcCurveStore.Soft.Count == 0)
                TcCurveStore.Set(
                (IReadOnlyList<TcCurvePoint>?)_config.Config.TcSentHardCurve ?? Array.Empty<TcCurvePoint>(),
                (IReadOnlyList<TcCurvePoint>?)_config.Config.TcSentSoftCurve ?? Array.Empty<TcCurvePoint>());
            // Redraw the TC curve channels when the curve changes.
            TcCurveStore.Changed += () =>
            {
                if (!_runs.Values.Any(run => run.MiniLoggerSamples.Any(sample => sample.TcState.HasValue))) return;
                EnsureMiniLoggerChannelsInToggleBar();
                PlotAllRuns();
            };

            _isFourPoleMode = _config.Config.IsFourPoleMode;
            _keepFullLogs = !_config.Config.AutoTrim;
            _view.SetAutoTrimUI(!_keepFullLogs);
            _plot.SetFourPoleMode(_isFourPoleMode);
            _plot.SetSpeedMode(_isSpeedRunMode);
            _plot.SetMiniLoggerTyreDiameter(_config.Config.FrontTyreDiameterMm);

            _drawer.ChannelVisibilityChanged += OnChannelVisibilityChanged;
            _drawer.RpmModeChanged += OnRpmModeChanged;
            _drawer.ChannelFocused += OnChannelFocused;
            _drawer.ChannelColorChanged += OnChannelColorChanged;
            _drawer.ChannelBoldChanged += OnChannelBoldChanged;
            _drawer.ChannelBandChanged += OnChannelBandChanged;
            _drawer.SetRpmMode(_isFourPoleMode);
            _drawer.SetPanelWidth(_config.Config.ChannelListWidth);
            _plot.PaneFocusedChannelsChanged += OnPaneFocusedChannelsChanged;
            ApplySavedPaneState();
            _drawer.PaneCountChanged += OnPaneCountChanged;
            _drawer.BySourcePanesRequested += OnBySourcePanesRequested;
            _drawer.ChannelPaneChanged += OnChannelPaneChanged;
            _plot.PaneHeightsChanged += OnPaneHeightsChanged;
            var cursorChannels = _config.Config.CursorChannels ?? new List<string>();
            _drawer.SetCursorChannels(cursorChannels);
            _plot.SetReadoutChannels(cursorChannels);
            _drawer.CursorChannelsChanged += picked =>
            {
                _plot.SetReadoutChannels(picked);
                _config.Config.CursorChannels = picked.ToList();
                _config.Save();
            };
            _drawer.PanelWidthChanged += width =>
            {
                _config.Config.ChannelListWidth = width;
                _config.Save();
            };
            ApplySavedChannelDisplay();
            _plot.CursorMoved += OnCursorMoved;
            _plot.AlignmentDragged += OnAlignmentDragged;
            _plot.TrimBeforeRequested += plotX => TrimArmedRun(plotX, before: true);
            _plot.TrimAfterRequested += plotX => TrimArmedRun(plotX, before: false);
            _plot.TrimResetRequested += ResetArmedRunTrim;
            _plot.TrimUndoRequested += UndoArmedRunTrim;
            _plot.AutoTrimRequested += () => _ = SetAutoTrimAsync(!IsAutoTrimOn);
            _plot.IsAutoTrimOn = () => IsAutoTrimOn;
            _plot.CanUndoTrim = () =>
                _armedSlot.HasValue && _runs.TryGetValue(_armedSlot.Value, out var armed) && armed.TrimHistory.Count > 0;
            _tunePanel.AttachTuneRequested += AttachTuneToRun;
            _tunePanel.RadioSettingsChanged += UpdateRadioSettings;

            RefreshTunePanelRuns();
        }

        /// <summary>Top bar "Open project": pick a package and restore it.</summary>
        public void OpenProject()
        {
            string? path = _view.PickProjectFileToOpen();
            if (path == null) return;
            var result = OpenProjectFrom(path);
            if (!result.Ok) ShowResultMessage(result);
            RefreshProjectButtonsState();
        }

        /// <summary>Top bar "Save project": pick a destination and save the session.</summary>
        public void SaveProject()
        {
            string? path = _view.PickProjectFileToSave();
            if (path == null) return;
            var result = SaveProjectTo(path);
            if (!result.Ok) ShowResultMessage(result);
        }

        /// <summary>
        /// Open files named on the command line. A <c>.dragoverlay</c> project opens as a
        /// project. Castle <c>.csv</c> logs load as Castle 1 to 3, <c>.dat</c> tunes attach to
        /// them in the same order, and Big logger <c>.csv</c> runs load as Data Log 1 to 3. A file
        /// that does not exist is reported and skipped.
        /// </summary>
        public async Task OpenStartupFilesAsync(IReadOnlyList<string> args)
        {
            var paths = args.Where(a => !string.IsNullOrWhiteSpace(a)).ToList();
            if (paths.Count == 0) return;
            var missing = paths.Where(p => !File.Exists(p)).ToList();
            var files = paths.Where(File.Exists).Select(Path.GetFullPath).ToList();
            if (missing.Count > 0)
                _view.ShowError("Open File", "These files were not found:\n\n" + string.Join("\n", missing));

            string? project = files.FirstOrDefault(f =>
                string.Equals(Path.GetExtension(f), ".dragoverlay", StringComparison.OrdinalIgnoreCase));
            if (project != null)
            {
                var result = OpenProjectFrom(project);
                if (!result.Ok) ShowResultMessage(result);
                RefreshProjectButtonsState();
                return;
            }

            bool IsExt(string f, string ext) =>
                string.Equals(Path.GetExtension(f), ext, StringComparison.OrdinalIgnoreCase);
            var csvs = files.Where(f => IsExt(f, ".csv")).ToList();
            var loggerCsvs = csvs.Where(MiniLoggerLoader.IsMiniLoggerCsv).ToList();
            var castleCsvs = csvs.Except(loggerCsvs).ToList();
            var tunes = files.Where(f => IsExt(f, ".dat")).ToList();

            // Castle logs first, so logger runs can align to them.
            for (int i = 0; i < castleCsvs.Count && i < 3; i++)
            {
                Logger.Log($"Command line: loading {Path.GetFileName(castleCsvs[i])} into Castle {i + 1}");
                await LoadCastleRunFromPathAsync(i + 1, castleCsvs[i]);
            }
            // Tunes attach to the Castle runs in the same order.
            for (int i = 0; i < tunes.Count && i < 3; i++)
                if (_runs.ContainsKey(i + 1)) AttachTuneFromPath(i + 1, tunes[i]);
            for (int i = 0; i < loggerCsvs.Count && i < 3; i++)
            {
                Logger.Log($"Command line: loading {Path.GetFileName(loggerCsvs[i])} into Data Log {i + 1}");
                await LoadMiniLoggerRunFromPathAsync(i + 1, loggerCsvs[i]);
            }
        }

        // ============================================================
        // Castle load
        // ============================================================
        public async Task LoadCastleRunAsync(int slot)
        {
            Logger.Log($"LoadCastleRunAsync({slot}) started");

            string? path = _view.PickCastleCsvFile();
            if (path == null) return;

            await LoadCastleRunFromPathAsync(slot, path);
        }

        /// <summary>
        /// Load a Castle CSV at an explicit path into <paramref name="slot"/>, bypassing the
        /// file dialog. Shared by the manual load button and Auto Load.
        /// </summary>
        private async Task LoadCastleRunFromPathAsync(int slot, string path, bool showWarnings = true)
        {
            try
            {
                var loader = new CsvLoader(_config);
                var result = await Task.Run(() => loader.Load(path, trimForDrag: !_isSpeedRunMode, keepFullLog: _keepFullLogs));

                if (!result.Ok)
                {
                    _runs.Remove(slot);
                    Logger.Log($"Run {slot} load failed: {result.Message}");
                    ShowResultMessage(result);
                    return;
                }

                var loaded = result.Value!;
                if (loaded.DataPoints.Count == 0)
                {
                    _runs.Remove(slot);
                    Logger.Log($"Run {slot} load returned empty data.");
                    _view.ShowError("Import Failed",
                        "This file could not be loaded.\n\nIt may not be a valid Castle log or it contains no data.");
                    return;
                }

                loaded.SourcePath = path;
                _runs[slot] = loaded;
                Logger.Log($"Loaded Run {slot} - {Path.GetFileName(path)} - {loaded.DataPoints.Count} rows");

                _plot.SetRun(slot, loaded);
                _plot.SetRunVisibility(slot, true);

                PlotAllRuns();
                _plot.SetSpeedMode(_isSpeedRunMode);
                _plot.SetupAllAxes();
                _plot.RefreshPlot();

                _view.SetSlotLoadedUI(slot, path, _plot.GetRunVisibility(slot));

                // Surface any non-fatal warning (e.g. "no drag pass detected").
                if (showWarnings && result.HasMessage) ShowResultMessage(result);
            }
            catch (Exception ex)
            {
                Logger.Log($"ERROR in Run{slot}: {ex.Message}");
                _view.ShowError("Error", "An error occurred while loading the file.\n\n" + ex.Message);
            }

            _view.UpdateRunTypeLockState();
            RefreshTunePanelRuns();
        }

        // ============================================================
        // RaceBox load
        // ============================================================
        /// <summary>The first GPS button (1..3) with no run in it, or 1 when all three are full. The Download menu's RaceBox item loads into it.</summary>
        public int FirstFreeRaceBoxUiSlot()
        {
            for (int ui = 1; ui <= 3; ui++)
                if (!_runs.ContainsKey(RunSlots.Gps(ui))) return ui;
            return 1;
        }

        public async Task LoadRaceBoxRunAsync(int uiSlot)
        {
            string? path = _view.PickRaceBoxCsvFile();
            if (path == null) return;

            await LoadRaceBoxRunFromPathAsync(uiSlot, path);
        }

        /// <summary>
        /// Load a RaceBox CSV at an explicit path into RaceBox <paramref name="uiSlot"/> (plot
        /// slot = uiSlot + 3), bypassing the file dialog. Shared by the manual load button and
        /// Auto Load.
        /// </summary>
        private async Task LoadRaceBoxRunFromPathAsync(int uiSlot, string path)
        {
            // A Mini Logger file picked from a GPS button goes to the matching data log slot.
            if (MiniLoggerLoader.IsMiniLoggerCsv(path))
            {
                await LoadMiniLoggerRunFromPathAsync(uiSlot, path);
                return;
            }

            int plotSlot = uiSlot + 3;
            Logger.Log($"LoadRaceBoxRunAsync(UI {uiSlot} → plot slot {plotSlot}) started");

            try
            {
                RaceBoxData rbData;
                List<Models.RaceBoxPoint> points;
                if (RtProLoader.IsRtProCsv(path))
                {
                    // RT Pro GPS logs load like a RaceBox run (same channels, splits worked out).
                    var rtResult = await Task.Run(() => RtProLoader.Load(path, _keepFullLogs));
                    if (!rtResult.Ok)
                    {
                        Logger.Log($"[Presenter] RT Pro load failed for slot {uiSlot}: {rtResult.Message}");
                        ShowResultMessage(rtResult);
                        return;
                    }
                    (rbData, points) = rtResult.Value;
                }
                else
                {
                    var headerResult = RaceBoxLoader.LoadHeaderOnly(path);
                    if (!headerResult.Ok)
                    {
                        Logger.Log($"[Presenter] RaceBox header load failed for slot {uiSlot}: {headerResult.Message}");
                        ShowResultMessage(headerResult);
                        return;
                    }

                    rbData = headerResult.Value!;

                    if (rbData.FirstCompleteRunIndex == null)
                    {
                        _view.ShowInfo("Incomplete Run", "No complete run found in this RaceBox file.");
                        return;
                    }

                    var loader = new RaceBoxLoader();
                    var telemetryResult = await Task.Run(() => loader.LoadTelemetry(path, rbData.FirstCompleteRunIndex.Value, _keepFullLogs));

                    if (!telemetryResult.Ok)
                    {
                        Logger.Log($"[Presenter] RaceBox telemetry load failed for slot {uiSlot}: {telemetryResult.Message}");
                        ShowResultMessage(telemetryResult);
                        return;
                    }

                    points = telemetryResult.Value!;
                }
                if (points.Count == 0)
                {
                    Logger.Log($"[Presenter] RaceBox telemetry empty for slot {uiSlot}.");
                    _view.ShowError("Telemetry Error",
                        "RaceBox telemetry is empty or could not be parsed.");
                    return;
                }

                switch (uiSlot)
                {
                    case 1: _raceBox1 = rbData; break;
                    case 2: _raceBox2 = rbData; break;
                    case 3: _raceBox3 = rbData; break;
                }

                var run = new RunData
                {
                    IsRaceBox = true,
                    SplitTimes = rbData.SplitTimes,
                    SplitLabels = rbData.SplitLabels,
                    FileName = Path.GetFileName(path),
                    SourcePath = path
                };
                run.Data["RaceBox Speed"] = points
                    .Select(p => new DataPoint { Time = p.Time.TotalSeconds, Y = p.SpeedMph })
                    .ToList();
                run.Data["RaceBox G-Force X"] = points
                    .Select(p => new DataPoint { Time = p.Time.TotalSeconds, Y = p.GForceX })
                    .ToList();
                run.Data["RaceBox Distance"] = IntegrateDistanceFeet(points);
                // PlotManager skips runs with empty DataPoints — populate with time-only dummies.
                run.DataPoints = points
                    .Select(p => new DataPoint { Time = p.Time.TotalSeconds })
                    .ToList();

                _runs[plotSlot] = run;
                _plot.SetRun(plotSlot, run);
                _plot.SetRunVisibility(plotSlot, true);

                EnsureRaceBoxChannelsInToggleBar();
                PlotAllRuns();

                _view.SetSlotLoadedUI(plotSlot, path, true);
            }
            catch (Exception ex)
            {
                Logger.Log($"ERROR in RaceBox{uiSlot}: {ex.Message}");
                _view.ShowError("Error", "An error occurred while loading the file.\n\n" + ex.Message);
            }

            _view.UpdateRunTypeLockState();
            RefreshTunePanelRuns();
        }

        /// <summary>
        /// Top bar "Auto trim" button. Saves the choice, then reloads every open log from its
        /// file so it is cut (on) or kept whole (off). Tunes, time shifts, manual trims and
        /// show/hide state carry over. A log that fails to reload keeps its previous data.
        /// </summary>
        public async Task SetAutoTrimAsync(bool on)
        {
            if (on == !_keepFullLogs) return;
            _keepFullLogs = !on;
            _config.Config.AutoTrim = on;
            _config.Save();
            _view.SetAutoTrimUI(on);

            if (_armedSlot.HasValue)
                DisarmAlignment();

            var open = _runs.OrderBy(kv => kv.Key)
                .Select(kv => (Slot: kv.Key, Run: kv.Value, Visible: _plot.GetRunVisibility(kv.Key)))
                .ToList();

            foreach (var (slot, old, visible) in open)
            {
                if (string.IsNullOrEmpty(old.SourcePath) || !File.Exists(old.SourcePath))
                    continue;

                _runs.Remove(slot);
                int button = RunSlots.ButtonNumber(slot);
                if (RunSlots.IsCastle(slot)) await LoadCastleRunFromPathAsync(slot, old.SourcePath);
                else if (RunSlots.IsGps(slot)) await LoadRaceBoxRunFromPathAsync(button, old.SourcePath);
                else await LoadMiniLoggerRunFromPathAsync(button, old.SourcePath);

                if (!_runs.TryGetValue(slot, out var reloaded))
                {
                    _runs[slot] = old;
                    _plot.SetRun(slot, old);
                    _view.SetSlotLoadedUI(slot, old.SourcePath, visible, old.IsMiniLogger ? MiniLoggerTag : null);
                    continue;
                }

                reloaded.Tune = old.Tune;
                reloaded.TimeShiftMs = old.TimeShiftMs;
                if (!string.IsNullOrEmpty(old.FileName)) reloaded.FileName = old.FileName;
                if (reloaded.CanManualTrim && (old.TrimStartTime.HasValue || old.TrimEndTime.HasValue))
                {
                    reloaded.CaptureTrimBaseline();
                    reloaded.TrimStartTime = old.TrimStartTime;
                    reloaded.TrimEndTime = old.TrimEndTime;
                    reloaded.ApplyManualTrim();
                    TcCurveChannels.Apply(reloaded);
                }
                reloaded.TrimHistory = old.TrimHistory;
                _plot.SetRunVisibility(slot, visible);
                _view.SetSlotToggleText(slot, visible);
            }

            PlotAllRuns();
            _plot.SetupAllAxes();
            _plot.RefreshPlot();
            RefreshTunePanelRuns();
        }

        /// <summary>"Load Data Log N": pick a Mini Logger file for data log slot N.</summary>
        public async Task LoadDataLogRunAsync(int uiSlot)
        {
            string? path = _view.PickDataLogCsvFile();
            if (path == null) return;

            // A GPS file picked from a data log button goes to the matching GPS slot.
            if (!MiniLoggerLoader.IsMiniLoggerCsv(path))
            {
                await LoadRaceBoxRunFromPathAsync(uiSlot, path);
                return;
            }
            await LoadMiniLoggerRunFromPathAsync(uiSlot, path);
        }

        /// <summary>
        /// Load a Mini Logger CSV into data log <paramref name="uiSlot"/> (plot slot = uiSlot + 6)
        /// and shift it so its throttle step lines up with the first loaded Castle run's.
        /// </summary>
        private async Task LoadMiniLoggerRunFromPathAsync(int uiSlot, string path)
        {
            int plotSlot = RunSlots.DataLog(uiSlot);
            Logger.Log($"LoadMiniLoggerRunAsync(UI {uiSlot} → plot slot {plotSlot}) started");

            try
            {
                var result = await Task.Run(() => LoadMiniLoggerFromConfig(path));
                if (!result.Ok)
                {
                    Logger.Log($"[Presenter] Mini Logger load failed for slot {uiSlot}: {result.Message}");
                    ShowResultMessage(result);
                    return;
                }

                var run = result.Value!;
                RunData? castleForAlignment = ReferenceCastleRunForAlignment();
                double? offsetMs = await Task.Run(() => AlignmentHelper.GetMiniLoggerOffsetMs(run, castleForAlignment));
                run.TimeShiftMs = offsetMs ?? 0;
                Logger.Log($"Mini Logger slot {uiSlot}: align offset={run.TimeShiftMs:F1}ms");

                _runs[plotSlot] = run;
                _plot.SetRun(plotSlot, run);
                _plot.SetRunVisibility(plotSlot, true);

                EnsureMiniLoggerChannelsInToggleBar();
                PlotAllRuns();

                _view.SetSlotLoadedUI(plotSlot, path, true, MiniLoggerTag);
            }
            catch (Exception ex)
            {
                Logger.Log($"ERROR in Mini Logger {uiSlot}: {ex.Message}");
                _view.ShowError("Error", "An error occurred while loading the file.\n\n" + ex.Message);
            }

            _view.UpdateRunTypeLockState();
            RefreshTunePanelRuns();
        }

        private const string MiniLoggerTag = "LOG";

        private LoadResult<RunData> LoadMiniLoggerFromConfig(string path)
        {
            Config car = _config.Config;
            return MiniLoggerLoader.Load(path, _keepFullLogs,
                car.FrontTyreDiameterMm,
                car.RearWheelDiameterMm,
                car.PinionTeeth,
                car.SpurTeeth,
                car.TransmissionRatio);
        }

        /// <summary>
        /// Rebuilds only the loaded Mini Logger runs after a car setting changes. Manual
        /// alignment and run visibility are restored after each source file is parsed again.
        /// </summary>
        public async Task ReloadMiniLoggerRunsAsync()
        {
            var open = _runs
                .Where(pair => pair.Value.IsMiniLogger)
                .OrderBy(pair => pair.Key)
                .Select(pair => (Slot: pair.Key, Run: pair.Value,
                    Visible: _plot.GetRunVisibility(pair.Key)))
                .ToList();

            foreach (var (slot, old, visible) in open)
            {
                if (string.IsNullOrEmpty(old.SourcePath) || !File.Exists(old.SourcePath))
                    continue;

                LoadResult<RunData> result;
                try
                {
                    result = await Task.Run(() => LoadMiniLoggerFromConfig(old.SourcePath));
                }
                catch (Exception ex)
                {
                    Logger.Log($"Mini Logger settings reload failed for slot {slot}: {ex.Message}");
                    _view.ShowError("Mini Logger",
                        "The log could not be reloaded after the car settings changed. " +
                        "Its previous data was kept.\n\n" + ex.Message);
                    continue;
                }
                if (!result.Ok)
                {
                    ShowResultMessage(result);
                    continue;
                }

                RunData reloaded = result.Value!;
                reloaded.TimeShiftMs = old.TimeShiftMs;
                if (!string.IsNullOrEmpty(old.FileName))
                    reloaded.FileName = old.FileName;

                _runs[slot] = reloaded;
                _plot.SetRun(slot, reloaded);
                _plot.SetRunVisibility(slot, visible);
                _view.SetSlotLoadedUI(slot, reloaded.SourcePath ?? old.SourcePath, visible, MiniLoggerTag);
            }

            EnsureMiniLoggerChannelsInToggleBar();
            PlotAllRuns();
            _plot.SetupAllAxes();
            _plot.RefreshPlot();
            RefreshTunePanelRuns();
        }

        /// <summary>The Castle run Mini Logger runs line up with: the lowest loaded Castle slot.</summary>
        private RunData? ReferenceCastleRun() =>
            _runs.Where(kv => kv.Key <= 3 && !kv.Value.HasChannelData)
                 .OrderBy(kv => kv.Key)
                 .Select(kv => kv.Value)
                 .FirstOrDefault();

        /// <summary>
        /// The reference Castle run with every sample, for the RPM match. Auto trim cuts the drawn
        /// log to 3 s, which is too little RPM to match reliably (it picked the wrong blip on the
        /// 3 Nov 2026 bench test), so the file is read again in full. The launch stays at t = 0.
        /// </summary>
        private RunData? ReferenceCastleRunForAlignment()
        {
            RunData? castle = ReferenceCastleRun();
            if (castle is null || _keepFullLogs || string.IsNullOrEmpty(castle.SourcePath) || !File.Exists(castle.SourcePath))
                return castle;

            var full = new CsvLoader(_config).Load(castle.SourcePath, trimForDrag: !_isSpeedRunMode, keepFullLog: true);
            if (!full.Ok || full.Value is null || full.Value.DataPoints.Count == 0)
                return castle;
            full.Value.TimeShiftMs = castle.TimeShiftMs;
            return full.Value;
        }

        private void EnsureMiniLoggerChannelsInToggleBar()
        {
            foreach (RunData run in _runs.Values) TcCurveChannels.Apply(run);
            var states = _drawer.GetChannelStates();
            var saved = _config.Config.ChannelVisibility;
            bool added = false;
            var loadedChannels = MiniLoggerLoader.Channels.Where(channel =>
                _runs.Values.Any(run => run.IsMiniLogger && run.Data.ContainsKey(channel)));
            foreach (var ch in loadedChannels)
            {
                if (states.ContainsKey(ch)) continue;
                // rev/s is the same trace as Wheel Speed (mph), so it starts hidden.
                bool visible = saved != null && saved.TryGetValue(ch, out var v)
                    ? v
                    : ch != MiniLoggerLoader.WheelRevsChannel &&
                      (BigLoggerChannels.Find(ch)?.VisibleByDefault ?? true);
                _drawer.AddChannel(ch, visible);
                added = true;
            }
            if (added)
            {
                _drawer.PerformLayout();
                _drawer.Refresh();
            }
        }

        private void EnsureRaceBoxChannelsInToggleBar()
        {
            bool added = false;
            var states = _drawer.GetChannelStates();
            if (!states.ContainsKey("RaceBox Speed"))
            {
                _drawer.AddChannel("RaceBox Speed", true);
                added = true;
            }
            if (!states.ContainsKey("RaceBox Distance"))
            {
                _drawer.AddChannel("RaceBox Distance", true);
                added = true;
            }
            if (!states.ContainsKey("RaceBox G-Force X"))
            {
                _drawer.AddChannel("RaceBox G-Force X", true);
                added = true;
            }
            if (added)
            {
                _drawer.PerformLayout();
                _drawer.Refresh();
            }
        }

        /// <summary>
        /// Cumulative distance (feet) along the run, integrated from RaceBox speed at each sample.
        /// Rectangular integration is good enough for ~25 Hz data.
        /// </summary>
        private static List<DataPoint> IntegrateDistanceFeet(List<Models.RaceBoxPoint> points)
        {
            const double FeetPerMile = 5280.0;
            const double SecondsPerHour = 3600.0;
            const double MphToFeetPerSec = FeetPerMile / SecondsPerHour; // = 1.46667

            var result = new List<DataPoint>(points.Count);
            double distFt = 0;
            double prevSec = points.Count > 0 ? points[0].Time.TotalSeconds : 0;
            for (int i = 0; i < points.Count; i++)
            {
                double sec = points[i].Time.TotalSeconds;
                if (i > 0)
                {
                    double dt = sec - prevSec;
                    if (dt > 0)
                        distFt += Math.Max(0, points[i].SpeedMph) * MphToFeetPerSec * dt;
                }
                result.Add(new DataPoint { Time = sec, Y = distFt });
                prevSec = sec;
            }
            return result;
        }

        // ============================================================
        // Per-slot operations
        // ============================================================
        public void ToggleRun(int slot)
        {
            bool nowVisible = _plot.ToggleRunVisibility(slot);
            _view.SetSlotToggleText(slot, nowVisible);
        }

        public void DeleteRun(int slot)
        {
            if (_armedSlot == slot)
                DisarmAlignment();

            _runs.Remove(slot);
            _view.ResetSlotUI(slot);

            if (_plot.GetRunVisibility(slot))
                _plot.ToggleRunVisibility(slot);

            _plot.PlotRuns(new Dictionary<int, RunData>(_runs));
            PushAllStatsToDrawer();
            _view.UpdateRunTypeLockState();
            RefreshTunePanelRuns();
        }

        public void ToggleAlignmentArm(int slot)
        {
            if (!_runs.TryGetValue(slot, out var run))
                return;

            if (_armedSlot == slot)
            {
                DisarmAlignment();
                return;
            }

            if (_armedSlot.HasValue)
                _view.SetSlotArmedUI(_armedSlot.Value, false);

            _armedSlot = slot;
            _view.SetSlotArmedUI(slot, true);
            _view.ShowAlignmentUI(run.FileName, run.TimeShiftMs);
            _plot.SetAlignmentMode(true);
            // Castle and Mini Logger runs can be trimmed by hand; RaceBox runs can't.
            _plot.SetManualTrimAvailable(run.CanManualTrim);
        }

        public void DisarmAlignment()
        {
            if (_armedSlot.HasValue)
                _view.SetSlotArmedUI(_armedSlot.Value, false);

            _armedSlot = null;
            _view.HideAlignmentUI();
            _plot.SetAlignmentMode(false);
            _plot.SetManualTrimAvailable(false);
        }

        public void NudgeArmedRun(int direction, bool coarse)
        {
            if (!_armedSlot.HasValue) return;
            ApplyAlignmentDelta(
                _armedSlot.Value,
                direction * (coarse ? ALIGN_COARSE_MS : ALIGN_FINE_MS));
        }

        public void ResetArmedRun()
        {
            if (!_armedSlot.HasValue) return;
            ResetShift(_armedSlot.Value);
            UpdateAlignmentOffset();
        }

        public void AutoAlignArmedRun()
        {
            if (!_armedSlot.HasValue || !_runs.TryGetValue(_armedSlot.Value, out var run))
                return;

            double? offsetMs = run.IsMiniLogger
                ? AlignmentHelper.GetMiniLoggerOffsetMs(run, ReferenceCastleRunForAlignment())
                : AlignmentHelper.GetAutoOffsetMs(run);
            if (!offsetMs.HasValue)
            {
                _view.ShowInfo(
                    "Auto-align",
                    "No clear launch point was found. The existing offset was left unchanged.");
                return;
            }

            run.TimeShiftMs = offsetMs.Value;
            Logger.Log(
                $"Auto-align slot {_armedSlot.Value}: offset={run.TimeShiftMs:F1}ms");
            PlotAllRuns();
            UpdateAlignmentOffset();
        }

        /// <summary>
        /// Manually trim the armed Castle run, removing samples before (or after) the
        /// right-clicked time. Reversible — operates over the run's baseline; undo one cut
        /// with <see cref="UndoArmedRunTrim"/> or all of them with <see cref="ResetArmedRunTrim"/>.
        /// </summary>
        private void TrimArmedRun(double plotX, bool before)
        {
            if (!_armedSlot.HasValue || !_runs.TryGetValue(_armedSlot.Value, out var run))
                return;
            if (!run.CanManualTrim)
            {
                _view.ShowInfo("Trim", "Manual trim is only available for Castle and Mini Logger runs.");
                return;
            }

            run.CaptureTrimBaseline();

            // Plot X is in display seconds; convert to the run's own (re-zeroed) time.
            // The global Castle time shift is currently always 0, so only the per-run
            // alignment offset needs removing.
            double runTime = plotX - run.TimeShiftMs / 1000.0;

            bool applied = before
                ? run.SetTrimWindow(runTime, run.TrimEndTime)
                : run.SetTrimWindow(run.TrimStartTime, runTime);
            if (!applied) return; // would have removed every sample
            TcCurveChannels.Apply(run);
            Logger.Log($"✂️ Manual trim slot {_armedSlot.Value}: {(before ? "before" : "after")} t={runTime:F3}s → {run.DataPoints.Count} pts");
            PlotAllRuns();
        }

        /// <summary>Clear any manual trim on the armed run and restore its full baseline.</summary>
        public void ResetArmedRunTrim()
        {
            if (!_armedSlot.HasValue || !_runs.TryGetValue(_armedSlot.Value, out var run))
                return;
            if (!run.CanManualTrim || !run.HasTrimBaseline)
                return;

            if (run.TrimStartTime == null && run.TrimEndTime == null)
                return;

            run.TrimHistory.Push((run.TrimStartTime, run.TrimEndTime));
            run.TrimStartTime = null;
            run.TrimEndTime = null;
            run.ApplyManualTrim();
            TcCurveChannels.Apply(run);
            Logger.Log($"✂️ Manual trim reset slot {_armedSlot.Value} → {run.DataPoints.Count} pts");
            PlotAllRuns();
        }

        /// <summary>Undo the last trim or reset on the armed run (chart menu or Ctrl+Z).</summary>
        public void UndoArmedRunTrim()
        {
            if (!_armedSlot.HasValue || !_runs.TryGetValue(_armedSlot.Value, out var run))
                return;
            if (!run.CanManualTrim || !run.UndoTrim())
                return;
            TcCurveChannels.Apply(run);

            Logger.Log($"✂️ Manual trim undo slot {_armedSlot.Value} → {run.DataPoints.Count} pts");
            PlotAllRuns();
        }

        public void AttachTuneToRun(int? slot)
        {
            RunData? run = null;
            if (slot.HasValue &&
                (!_runs.TryGetValue(slot.Value, out run) || run.HasChannelData))
            {
                _view.ShowInfo("Attach Tune", "Tune files can only be attached to Castle log runs.");
                RefreshTunePanelRuns();
                return;
            }

            string? path = _view.PickTuneFile();
            if (path == null)
                return;

            var result = new CastleTuneLoader().Load(path);
            if (!result.Ok)
            {
                ShowResultMessage(result);
                return;
            }

            // Track the original .dat path so the project saver can embed the bytes.
            result.Value!.SourcePath = path;

            if (slot.HasValue && run != null)
            {
                var previousRadio = run.Tune?.Radio.Clone();
                run.Tune = result.Value!;
                if (previousRadio != null)
                    run.Tune.Radio = previousRadio;

                Logger.Log($"Attached tune to Run {slot.Value}: {Path.GetFileName(path)}");
                RefreshTunePanelRuns();
            }
            else
            {
                Logger.Log($"Previewed tune without a loaded run: {Path.GetFileName(path)}");
                _previewTune = result.Value;
                RefreshTunePanelRuns();
            }
        }

        /// <summary>
        /// Attach a Castle tune at an explicit path to the run in <paramref name="slot"/>,
        /// bypassing the file dialog. Used by Auto Load. A parse failure is logged and skipped
        /// (the run still loads without a tune) rather than aborting.
        /// </summary>
        private void AttachTuneFromPath(int slot, string path)
        {
            if (!_runs.TryGetValue(slot, out var run) || run.HasChannelData)
                return;

            var result = new CastleTuneLoader().Load(path);
            if (!result.Ok)
            {
                Logger.Log($"Auto Load: tune parse failed for {Path.GetFileName(path)}: {result.Message}");
                return;
            }

            result.Value!.SourcePath = path;
            var previousRadio = run.Tune?.Radio.Clone();
            run.Tune = result.Value!;
            if (previousRadio != null)
                run.Tune.Radio = previousRadio;

            Logger.Log($"Auto Load: attached tune to Run {slot}: {Path.GetFileName(path)}");
            RefreshTunePanelRuns();
        }

        /// <summary>Find a Mini Logger or Big logger over USB, download selected runs, then load the first three.</summary>
        public async Task DownloadFromMiniLoggerAsync()
        {
            if (!_view.ConfirmMiniLoggerUsbSafety())
                return;

            using IMiniLoggerUsbClient logger = _miniLoggerUsbFactory();
            MiniLoggerConnectResult connection;
            _view.SetMiniLoggerSearchState(true);
            try
            {
                connection = await Task.Run(() => logger.Connect());
            }
            catch (Exception ex)
            {
                Logger.Log($"Logger search failed: {ex.Message}");
                _view.ShowError("Logger", "Could not search for the logger.\n\n" + ex.Message);
                return;
            }
            finally
            {
                _view.SetMiniLoggerSearchState(false);
            }

            if (connection.Status == MiniLoggerConnectStatus.PortBusy)
            {
                _view.ShowError("Logger",
                    "The logger's USB port could not be opened.\n\n" +
                    "Close Arduino's Serial Monitor or any other program using the logger and try again.");
                return;
            }
            if (connection.Status != MiniLoggerConnectStatus.Connected)
            {
                _view.ShowInfo("Logger",
                    "No Mini Logger or Big logger was found.\n\nPlug the logger in with the USB cable and try again.");
                return;
            }

            string name = logger.IsBigLogger ? "Big logger" : "Mini Logger";
            IReadOnlyList<MiniLoggerRunInfo> availableRuns;
            try
            {
                availableRuns = await Task.Run(() => logger.ListRuns());
            }
            catch (MiniLoggerStoppedRespondingException)
            {
                _view.ShowError(name, $"The {name} stopped answering. Please reconnect it and try again.");
                return;
            }

            if (availableRuns.Count == 0)
            {
                _view.ShowInfo(name, $"No runs are saved on the {name}.");
                return;
            }

            // The Big logger's summary lists oldest first; the run just driven is the one wanted.
            if (logger.IsBigLogger)
                availableRuns = availableRuns.OrderByDescending(run => run.Number).ToList();

            IReadOnlyList<MiniLoggerRunInfo>? selectedRuns = _view.SelectMiniLoggerRuns(availableRuns, name);
            if (selectedRuns is null || selectedRuns.Count == 0)
                return;

            string root = _config.Config.DataLogDirectory;
            if (string.IsNullOrWhiteSpace(root))
            {
                root = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "Mini Logger Runs");
                _config.Config.DataLogDirectory = root;
                _config.Save();
            }

            string sessionFolder;
            try
            {
                sessionFolder = CreateDownloadSessionFolder(root, DateTime.Now);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _view.ShowError(name, "Could not create the download folder.\n\n" + ex.Message);
                return;
            }

            var downloaded = new List<string>();
            bool cancelled = false;
            using IMiniLoggerDownloadSession downloadUi = _view.BeginMiniLoggerDownload(selectedRuns.Count, name);
            var progress = new Progress<MiniLoggerDownloadProgress>(downloadUi.Report);
            try
            {
                for (int index = 0; index < selectedRuns.Count; index++)
                {
                    MiniLoggerRunInfo run = selectedRuns[index];
                    string destination = Path.Combine(sessionFolder, run.FileName);
                    downloadUi.Report(new MiniLoggerDownloadProgress(
                        run.Number, index + 1, selectedRuns.Count, 0, run.ExpectedCsvBytes, 0, run.ExpectedRows));
                    MiniLoggerDumpResult result = await Task.Run(() => logger.DumpRun(
                        run, destination, progress, index + 1, selectedRuns.Count,
                        downloadUi.CancellationToken));
                    if (result.Found && result.FilePath is not null)
                    {
                        downloaded.Add(result.FilePath);
                    }
                    else
                    {
                        _view.ShowError(name, $"Run {run.Number} was not found on the logger.");
                    }
                }
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }
            catch (MiniLoggerStoppedRespondingException)
            {
                _view.ShowError(name, $"The {name} stopped answering. The partial file was deleted.");
            }
            catch (Exception ex)
            {
                Logger.Log($"{name} download failed: {ex.Message}");
                _view.ShowError(name, "The download failed. The partial file was deleted.\n\n" + ex.Message);
            }
            finally
            {
                downloadUi.Complete();
            }

            for (int slot = 1; slot <= Math.Min(3, downloaded.Count); slot++)
            {
                DeleteRun(RunSlots.DataLog(slot));
                await LoadMiniLoggerRunFromPathAsync(slot, downloaded[slot - 1]);
            }

            if (cancelled)
            {
                _view.ShowInfo(name,
                    $"Download cancelled. {downloaded.Count} complete run{(downloaded.Count == 1 ? " was" : "s were")} kept in:\n{sessionFolder}");
            }
            else if (downloaded.Count > 3)
            {
                _view.ShowInfo(name,
                    $"The first three runs were loaded. The other {downloaded.Count - 3} run(s) were saved in:\n{sessionFolder}");
            }
        }

        /// <summary>Find the Castle Link, download the picked sessions, save them as CSVs and load them.</summary>
        public async Task DownloadFromCastleLinkAsync()
        {
            const string title = "Castle Link";
            using ICastleLinkClient link = _castleLinkFactory();
            List<string> saved;
            try
            {
                _view.SetCastleLinkBusy("Connecting to the Castle Link…");
                CastleLinkConnectResult connection = await Task.Run(() => link.Connect());
                if (connection.Status == CastleLinkConnectStatus.PortBusy)
                {
                    _view.ShowError(title,
                        "The Castle Link's USB port could not be opened.\n\nClose Castle Link 2 and try again.");
                    return;
                }
                if (connection.Status == CastleLinkConnectStatus.NotFound)
                {
                    _view.ShowInfo(title, "No Castle Link was found.\n\nPlug it into the PC and try again.");
                    return;
                }
                if (connection.Status == CastleLinkConnectStatus.NoEsc)
                {
                    _view.ShowInfo(title,
                        "The Castle Link is connected, but the ESC did not answer.\n\n" +
                        "Plug the ESC into the Castle Link and try again.");
                    return;
                }

                IReadOnlyList<CastleSessionInfo> sessions = await Task.Run(() => link.ListSessions());
                if (sessions.Count == 0)
                {
                    _view.ShowInfo(title, "No logs are saved on the ESC.");
                    return;
                }

                _view.SetCastleLinkBusy(null);
                IReadOnlyList<CastleSessionInfo>? selected = await SelectCastleSessionsAsync(link, sessions);
                if (selected is null || selected.Count == 0)
                    return;

                saved = await DownloadCastleSessionsAsync(link, selected);
            }
            catch (CastleLinkStoppedRespondingException)
            {
                _view.ShowError(title, "The Castle Link stopped answering. Check both cables and try again.");
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Management.ManagementException)
            {
                Logger.Log($"Castle Link download failed: {ex.Message}");
                _view.ShowError(title, "The download failed.\n\n" + ex.Message);
                return;
            }
            finally
            {
                _view.SetCastleLinkBusy(null);
            }

            await LoadCastleDownloadsAsync(saved);
        }

        /// <summary>The picker blocks the UI thread, so the idle messages run alongside it.</summary>
        private async Task<IReadOnlyList<CastleSessionInfo>?> SelectCastleSessionsAsync(
            ICastleLinkClient link, IReadOnlyList<CastleSessionInfo> sessions)
        {
            using var stopKeepAlive = new CancellationTokenSource();
            CancellationToken token = stopKeepAlive.Token;
            Task keepAlive = Task.Run(async () =>
            {
                while (!token.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), token);
                    link.KeepAlive();
                }
            }, token);

            IReadOnlyList<CastleSessionInfo>? selected = _view.SelectCastleSessions(sessions);
            stopKeepAlive.Cancel();
            try
            {
                await keepAlive;
            }
            catch (OperationCanceledException)
            {
            }
            return selected;
        }

        private async Task<List<string>> DownloadCastleSessionsAsync(
            ICastleLinkClient link, IReadOnlyList<CastleSessionInfo> selected)
        {
            string folder = _config.Config.CastleLogDirectory;
            if (string.IsNullOrWhiteSpace(folder))
            {
                folder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Castle Logs");
                _config.Config.CastleLogDirectory = folder;
                _config.Save();
            }
            Directory.CreateDirectory(folder);

            string stamp = DateTime.Now.ToString("yyyy-MM-dd HHmm", System.Globalization.CultureInfo.InvariantCulture);
            var saved = new List<string>();
            foreach (CastleSessionInfo session in selected)
            {
                _view.SetCastleLinkBusy($"Downloading session {session.Number}…");
                string csv = await Task.Run(() => CastleLogDecoder.ToCsv(
                    CastleLogDecoder.Decode(link.DownloadSession(session)), session.Number, link.EscFirmware));
                string path = Path.Combine(folder, $"Castle session {session.Number} {stamp}.csv");
                await File.WriteAllTextAsync(path, csv);
                saved.Add(path);

                // The tune on the ESC now, saved beside each log so the log records what it ran.
                if (link.TuneBytes is { } tune)
                {
                    string dat = CastleTuneDat.Build(tune, link.EscFirmware, DateTime.Now);
                    await File.WriteAllTextAsync(Path.ChangeExtension(path, ".dat"), dat);
                }
            }
            return saved;
        }

        /// <summary>Fills empty Castle slots first, then replaces from Run 1. Extra files stay saved.</summary>
        private async Task LoadCastleDownloadsAsync(IReadOnlyList<string> paths)
        {
            var emptyFirst = Enumerable.Range(1, 3).OrderBy(slot => _runs.ContainsKey(slot) ? 1 : 0).ToList();
            for (int index = 0; index < Math.Min(3, paths.Count); index++)
            {
                DeleteRun(emptyFirst[index]);
                // A download is just the log: no "no drag pass" popup if it has no launch in it.
                await LoadCastleRunFromPathAsync(emptyFirst[index], paths[index], showWarnings: false);
                string tunePath = Path.ChangeExtension(paths[index], ".dat");
                if (File.Exists(tunePath))
                    AttachTuneFromPath(emptyFirst[index], tunePath);
            }
            if (paths.Count > 3)
            {
                _view.ShowInfo("Castle Link",
                    $"The first three logs were loaded. The others were saved in:\n{Path.GetDirectoryName(paths[0])}");
            }
        }

        internal static string CreateDownloadSessionFolder(string root, DateTime started)
        {
            Directory.CreateDirectory(root);
            string baseName = started.ToString("yyyy-MM-dd_HHmm", System.Globalization.CultureInfo.InvariantCulture);
            for (int suffix = 1; ; suffix++)
            {
                string name = suffix == 1 ? baseName : $"{baseName}_{suffix}";
                string candidate = Path.Combine(root, name);
                if (Directory.Exists(candidate))
                    continue;
                Directory.CreateDirectory(candidate);
                return candidate;
            }
        }

        /// <summary>
        /// Load the most recent session in one click: the newest Castle log (Run 1), plus the
        /// tune and RaceBox log whose save-times are nearest that log (attached / RaceBox 1).
        /// Folders come from config; a blank/missing one prompts a folder picker that is then
        /// remembered. Replaces whatever is currently loaded.
        /// </summary>
        public async Task AutoLoadAsync()
        {
            try
            {
                var cfg = _config.Config;
                bool cfgChanged = false;

                string? castleDir = EnsureFolder(cfg.CastleLogDirectory,
                    "Select the Castle log folder", d => { cfg.CastleLogDirectory = d; cfgChanged = true; });
                string? tuneDir = EnsureFolder(cfg.TuneDirectory,
                    "Select the Castle tune folder", d => { cfg.TuneDirectory = d; cfgChanged = true; });
                string? raceBoxDir = EnsureFolder(cfg.RaceBoxLogDirectory,
                    "Select the RaceBox log folder", d => { cfg.RaceBoxLogDirectory = d; cfgChanged = true; });

                if (cfgChanged)
                    _config.Save();

                var castle = AutoLoadResolver.Newest(castleDir, "*.csv");
                DateTime? anchor = castle?.LastWriteTimeUtc
                    ?? AutoLoadResolver.Newest(raceBoxDir, "*.csv")?.LastWriteTimeUtc;

                if (anchor == null)
                {
                    _view.ShowInfo("Auto Load",
                        "No Castle or RaceBox log files were found in the configured folders.");
                    return;
                }

                // Only pair a tune / RaceBox log that was saved within 5 minutes of the Castle
                // log — i.e. part of the same session, not a stray from another run.
                var sessionWindow = TimeSpan.FromMinutes(5);
                var tune = castle == null ? null : AutoLoadResolver.Nearest(tuneDir, "*.dat", anchor.Value, sessionWindow);
                var raceBox = AutoLoadResolver.Nearest(raceBoxDir, "*.csv", anchor.Value, sessionWindow);

                // Replace everything so the button reliably shows the latest pass.
                for (int s = 1; s <= RunSlots.Count; s++)
                    DeleteRun(s);

                if (castle != null)
                {
                    await LoadCastleRunFromPathAsync(1, castle.FullName);
                    if (tune != null && _runs.ContainsKey(1))
                        AttachTuneFromPath(1, tune.FullName);
                }

                if (raceBox != null)
                    await LoadRaceBoxRunFromPathAsync(1, raceBox.FullName);

                Logger.Log($"Auto Load: castle={castle?.Name ?? "—"} tune={tune?.Name ?? "—"} " +
                           $"racebox={raceBox?.Name ?? "—"} anchor={anchor:u}");
            }
            catch (Exception ex)
            {
                Logger.Log($"ERROR in AutoLoad: {ex.Message}");
                _view.ShowError("Auto Load", "An error occurred during Auto Load.\n\n" + ex.Message);
            }
        }

        /// <summary>
        /// Return an existing folder, or prompt the user to pick one (remembered via
        /// <paramref name="onPicked"/>). Null if there's no usable folder.
        /// </summary>
        private string? EnsureFolder(string? current, string title, Action<string> onPicked)
        {
            if (!string.IsNullOrWhiteSpace(current) && Directory.Exists(current))
                return current;

            string? picked = _view.PickFolder(title, current);
            if (string.IsNullOrWhiteSpace(picked) || !Directory.Exists(picked))
                return null;

            onPicked(picked);
            return picked;
        }

        public void UpdateRadioSettings(int slot, RadioTuneSettings settings)
        {
            if (!_runs.TryGetValue(slot, out var run) || run.HasChannelData)
                return;

            run.Tune ??= new TuneSettings();
            run.Tune.Radio = settings;
        }

        private void RefreshProjectButtonsState() =>
            _view.SetSaveProjectEnabled(IsAnyRunLoaded);

        private void RefreshTunePanelRuns()
        {
            var columns = _runs
                .Where(kvp => kvp.Key <= 3 && !kvp.Value.IsRaceBox)
                .OrderBy(kvp => kvp.Key)
                .Select(kvp => new TuneRunColumn(kvp.Key, Path.GetFileName(kvp.Value.SourcePath ?? ""), kvp.Value.Tune))
                .ToList();

            if (columns.Count > 0)
                _previewTune = null; // a real run replaces the preview
            else if (_previewTune != null)
                columns.Add(new TuneRunColumn(0, "", _previewTune));

            _tunePanel.SetRuns(columns);
            RefreshProjectButtonsState();
        }

        public void ApplyShiftDirection(int slot, int direction, Keys modifiers)
        {
            double delta = GetClickDeltaMs(slot, modifiers) * direction;
            if (!_runs.TryGetValue(slot, out var run)) return;
            run.TimeShiftMs += delta;
            Logger.Log($"⏱️ Run {slot} shift {(delta >= 0 ? "+" : "")}{delta} ms → total {run.TimeShiftMs} ms");
            PlotAllRuns();
        }

        public void ResetShift(int slot)
        {
            if (!_runs.TryGetValue(slot, out var run)) return;
            run.TimeShiftMs = 0;
            Logger.Log($"⏱️ Run {slot} shift reset → 0 ms");
            PlotAllRuns();
        }

        private void OnAlignmentDragged(double deltaMs)
        {
            if (_armedSlot.HasValue)
                ApplyAlignmentDelta(_armedSlot.Value, deltaMs);
        }

        private void ApplyAlignmentDelta(int slot, double deltaMs)
        {
            if (!_runs.TryGetValue(slot, out var run)) return;
            run.TimeShiftMs += deltaMs;
            PlotAllRuns();
            UpdateAlignmentOffset();
        }

        private void UpdateAlignmentOffset()
        {
            if (_armedSlot.HasValue && _runs.TryGetValue(_armedSlot.Value, out var run))
                _view.SetAlignmentOffsetUI(run.TimeShiftMs);
        }

        private double GetClickDeltaMs(int slot, Keys modifiers)
        {
            if ((modifiers & Keys.Control) == Keys.Control) return SHIFT_FINE_MS;
            if ((modifiers & Keys.Shift) == Keys.Shift) return SHIFT_COARSE_MS;

            double stepSec = _plot.GetSampleStepSeconds(slot);
            if (stepSec <= 0) stepSec = 0.01;
            return stepSec * 1000.0;
        }

        // ============================================================
        // Mode toggle
        // ============================================================
        public void ToggleSpeedRunMode()
        {
            _isSpeedRunMode = !_isSpeedRunMode;
            _view.ApplyRunTypeUI(_isSpeedRunMode);
            _view.UpdateRunTypeLockState();

            PlotAllRuns();
            _plot.SetSpeedMode(_isSpeedRunMode);
            _plot.SetupAllAxes();
            _plot.RefreshPlot();
        }

        // ============================================================
        // Event handlers (subscribed in ctor)
        // ============================================================
        private void OnChannelVisibilityChanged(string channelName, bool isVisible)
        {
            Logger.Log($"📎 Channel toggle: {channelName} → {(isVisible ? "Show" : "Hide")}");

            // SetChannelVisibility updates per-scatter IsVisible and refreshes; no full replot needed.
            _plot.SetChannelVisibility(channelName, isVisible);
            _config.SetChannelVisibility(channelName, isVisible);
        }

        private void ApplySavedPaneState()
        {
            Config cfg = _config.Config;
            _plot.ApplyPaneState(
                cfg.PaneCount,
                cfg.ChannelPanes,
                cfg.PaneHeights,
                cfg.PaneFocusedChannels);
            _drawer.SetPaneCount(_plot.PaneCount);
            _drawer.ApplyChannelPanes(_plot.ChannelPanes);
            _drawer.SetFocusedChannels(_plot.PaneFocusedChannels);
        }

        private void OnPaneCountChanged(int paneCount)
        {
            _plot.SetPaneCount(paneCount);
            _drawer.SetPaneCount(_plot.PaneCount);
            _drawer.ApplyChannelPanes(_plot.ChannelPanes);
            _drawer.SetFocusedChannels(_plot.PaneFocusedChannels);
            SavePaneState();
        }

        private void OnBySourcePanesRequested()
        {
            _plot.ApplyBySourcePanes();
            _drawer.SetPaneCount(_plot.PaneCount);
            _drawer.ApplyChannelPanes(_plot.ChannelPanes);
            _drawer.SetFocusedChannels(_plot.PaneFocusedChannels);
            SavePaneState();
        }

        private void OnChannelPaneChanged(string channelName, int paneNumber)
        {
            _plot.SetChannelPane(channelName, paneNumber);
            _drawer.SetFocusedChannels(_plot.PaneFocusedChannels);
            SavePaneState();
        }

        private void OnPaneFocusedChannelsChanged(IReadOnlyDictionary<int, string> focusedChannels)
        {
            _drawer.SetFocusedChannels(focusedChannels);
            SavePaneState();
        }

        private System.Windows.Threading.DispatcherTimer? _paneHeightSaveTimer;

        private void OnPaneHeightsChanged(IReadOnlyList<double> heights)
        {
            _paneHeightSaveTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _paneHeightSaveTimer.Tick -= SavePaneHeightsAfterDrag;
            _paneHeightSaveTimer.Tick += SavePaneHeightsAfterDrag;
            _paneHeightSaveTimer.Stop();
            _paneHeightSaveTimer.Start();
        }

        private void SavePaneHeightsAfterDrag(object? sender, EventArgs e)
        {
            _paneHeightSaveTimer?.Stop();
            SavePaneState();
        }

        private void SavePaneState() => _config.SetPaneState(
            _plot.PaneCount,
            _plot.ChannelPanes,
            _plot.PaneHeights,
            _plot.SavedPaneFocusedChannels);

        /// <summary>Restore saved colour / bold / line size choices to the channel list and plot.</summary>
        private void ApplySavedChannelDisplay()
        {
            var cfg = _config.Config;
            var colors = new Dictionary<string, Color>();
            foreach (var (name, hex) in cfg.ChannelColors ?? new())
            {
                try { colors[name] = ColorTranslator.FromHtml(hex); }
                catch (Exception) { /* unreadable colour in config: keep the default */ }
            }
            var bold = cfg.BoldChannels ?? new();
            var bands = (cfg.ChannelBands ?? new())
                .Where(kv => kv.Value != null)
                .ToDictionary(kv => kv.Key, kv => (kv.Value.Height, kv.Value.Position));

            _drawer.ApplyDisplaySettings(colors, bold, bands);
            foreach (var (name, color) in colors) _plot.SetChannelColor(name, color);
            foreach (var name in bold) _plot.SetChannelBold(name, true);
            foreach (var (name, band) in bands) _plot.SetChannelBand(name, band.Height, band.Position);
        }

        private void OnChannelColorChanged(string channelName, Color? color)
        {
            _plot.SetChannelColor(channelName, color);
            _config.SetChannelColor(channelName, color is { } c ? ColorTranslator.ToHtml(Color.FromArgb(c.R, c.G, c.B)) : null);
        }

        private void OnChannelBoldChanged(string channelName, bool bold)
        {
            _plot.SetChannelBold(channelName, bold);
            _config.SetChannelBold(channelName, bold);
        }

        // Slider drags fire many changes; the plot follows each one, the config file is
        // written once the slider settles.
        private System.Windows.Threading.DispatcherTimer? _bandSaveTimer;
        private readonly Dictionary<string, (double Height, double Position)> _pendingBandSaves = new();

        private void OnChannelBandChanged(string channelName, double height, double position)
        {
            _plot.SetChannelBand(channelName, height, position);
            _pendingBandSaves[channelName] = (height, position);

            if (_bandSaveTimer == null)
            {
                _bandSaveTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                _bandSaveTimer.Tick += (_, _) =>
                {
                    _bandSaveTimer!.Stop();
                    foreach (var (name, band) in _pendingBandSaves)
                        _config.SetChannelBand(name, band.Height, band.Position);
                    _pendingBandSaves.Clear();
                };
            }
            _bandSaveTimer.Stop();
            _bandSaveTimer.Start();
        }

        private void OnRpmModeChanged(bool isFourPole)
        {
            _isFourPoleMode = isFourPole;
            _plot.SetFourPoleMode(_isFourPoleMode);

            // Replot all 6 slots — both Castle and RaceBox.
            PlotAllRuns();

            _config.SetRpmMode(isFourPole);
        }

        private void OnChannelFocused(string channelName)
        {
            // PlotManager resolves the channel's pane and publishes the complete focus set.
            _plot.SetFocusedChannel(channelName);
        }

        private void OnCursorMoved(Dictionary<string, double?[]> valuesAtCursor)
        {
            _drawer.UpdateCursorValues(valuesAtCursor);
        }

        // ============================================================
        // Plotting
        // ============================================================
        private void PlotAllRuns()
        {
            foreach (RunData run in _runs.Values) TcCurveChannels.Apply(run);
            if (Logger.IsEnabled)
            {
                Logger.Log("PlotAllRuns called with runs:");
                foreach (var (slot, run) in _runs)
                    Logger.Log($"  Run {slot}: {run.DataPoints.Count} points, shift={run.TimeShiftMs} ms");
            }

            var visibilityMap = _drawer.GetChannelStates();

            if (Logger.IsEnabled)
            {
                Logger.Log("PlotAllRuns — Channel visibility map before applying:");
                foreach (var kvp in visibilityMap)
                    Logger.Log($"  Channel: {kvp.Key}, Visible: {kvp.Value}");
            }

            _plot.SetInitialChannelVisibility(visibilityMap);
            _plot.PlotRuns(new Dictionary<int, RunData>(_runs));

            AutoScaleVoltage();
            PushAllStatsToDrawer();
        }

        /// <summary>
        /// Recompute the Voltage Y-axis range from the currently loaded Castle runs
        /// so the trace fits whatever pack the user is running (2S → 8S+). Skips
        /// non-positive readings (zero = no sample). No-op if no Castle data is loaded.
        /// </summary>
        private void AutoScaleVoltage()
        {
            double min = double.PositiveInfinity;
            double max = double.NegativeInfinity;
            foreach (var (_, run) in _runs)
            {
                if (run.HasChannelData || run.DataPoints == null) continue;
                foreach (var dp in run.DataPoints)
                {
                    if (dp.Voltage <= 0) continue;
                    if (dp.Voltage < min) min = dp.Voltage;
                    if (dp.Voltage > max) max = dp.Voltage;
                }
            }
            if (!double.IsFinite(min) || !double.IsFinite(max) || max <= min) return;

            // Pad: at least 0.2V or 5% of range, whichever is larger. Clamp lower bound at 0.
            double range = max - min;
            double pad = Math.Max(0.2, range * 0.05);
            double lo = Math.Max(0, min - pad);
            double hi = max + pad;

            // Apply to both profiles so switching Drag ↔ Speed-Run preserves the fit.
            _plot.SetChannelScale("Voltage", lo, hi, forSpeedRun: false);
            _plot.SetChannelScale("Voltage", lo, hi, forSpeedRun: true);
        }

        private static readonly string[] _knownChannels = new[]
        {
            "RPM", "Throttle %", "Voltage", "Current", "Ripple", "PowerOut",
            "ESC Temp", "MotorTemp", "MotorTiming", "Acceleration",
            "RaceBox Speed", "RaceBox Distance", "RaceBox G-Force X",
        }.Concat(MiniLoggerLoader.Channels).ToArray();

        private void PushAllStatsToDrawer()
        {
            foreach (var ch in _knownChannels)
                _drawer.UpdateChannelStats(ch, GetChannelStats(ch));
        }

        // ============================================================
        // Channel stats (for the drawer's stat cards)
        // ============================================================
        public IReadOnlyList<ChannelRunStats> GetChannelStats(string channelLabel)
        {
            var list = new List<ChannelRunStats>();
            foreach (var (slot, run) in _runs)
            {
                string label = RunSlots.IsCastle(slot) ? $"Run {slot}"
                    : RunSlots.IsDataLog(slot) ? $"Log {RunSlots.ButtonNumber(slot)}"
                    : $"GPS {RunSlots.ButtonNumber(slot)}";
                if (!TryExtractChannelValues(run, channelLabel, out var values) || values.Count == 0)
                    continue;

                double max = values[0];
                double sum = 0;
                foreach (var v in values)
                {
                    if (v > max) max = v;
                    sum += v;
                }
                double avg = sum / values.Count;
                list.Add(new ChannelRunStats(slot, label, max, avg));
            }
            // Order by slot for a stable display.
            list.Sort((a, b) => a.Slot.CompareTo(b.Slot));
            return list;
        }

        private bool TryExtractChannelValues(RunData run, string channelLabel, out List<double> values)
        {
            values = new List<double>();
            if (run.HasChannelData)
            {
                if (run.Data.TryGetValue(channelLabel, out var pts))
                {
                    foreach (var p in pts) values.Add(p.Y);
                    return true;
                }
                return false;
            }

            // Castle channel → DataPoint field
            if (run.DataPoints == null || run.DataPoints.Count == 0) return false;
            switch (channelLabel)
            {
                case "RPM":
                    foreach (var p in run.DataPoints)
                        values.Add(_isFourPoleMode ? p.Speed * 0.5 : p.Speed);
                    return true;
                case "Throttle %":
                    foreach (var p in run.DataPoints) values.Add(p.ThrottlePercent);
                    return true;
                case "Voltage":
                    foreach (var p in run.DataPoints) values.Add(p.Voltage);
                    return true;
                case "Current":
                    foreach (var p in run.DataPoints) values.Add(p.Current);
                    return true;
                case "Ripple":
                    foreach (var p in run.DataPoints) values.Add(p.Ripple);
                    return true;
                case "PowerOut":
                    foreach (var p in run.DataPoints) values.Add(p.PowerOut);
                    return true;
                case "ESC Temp":
                    foreach (var p in run.DataPoints) values.Add(p.Temperature);
                    return true;
                case "MotorTemp":
                    foreach (var p in run.DataPoints) values.Add(p.MotorTemp);
                    return true;
                case "MotorTiming":
                    foreach (var p in run.DataPoints) values.Add(p.MotorTiming);
                    return true;
                case "Acceleration":
                    foreach (var p in run.DataPoints) values.Add(p.Acceleration);
                    return true;
                default:
                    return false;
            }
        }

        // ============================================================
        // Project save (issue #86)
        // ============================================================

        /// <summary>
        /// Snapshot the current analysis session into a <see cref="ProjectSnapshot"/>
        /// suitable for handing to <see cref="ProjectSaver"/>.
        /// Returns an error result if any loaded run is missing its on-disk source path
        /// (which would prevent embedding the original bytes — required by issue #86).
        /// </summary>
        public LoadResult<ProjectSnapshot> BuildProjectSnapshot()
        {
            if (_runs.Count == 0)
                return LoadResult<ProjectSnapshot>.Error("Save Project",
                    "Load at least one Castle or RaceBox log before saving a project.");

            var manifest = new ProjectManifest
            {
                AppBuild = _config.GetBuildNumber(),
                CreatedUtc = DateTimeOffset.UtcNow,
                RunMode = _isSpeedRunMode ? ProjectRunMode.Speed : ProjectRunMode.Drag,
                FullLogs = _keepFullLogs,
                ChannelVisibility = new Dictionary<string, bool>(
                    _drawer.GetChannelStates(),
                    StringComparer.OrdinalIgnoreCase),
                PaneCount = _plot.PaneCount,
                ChannelPanes = new Dictionary<string, int>(
                    _plot.ChannelPanes,
                    StringComparer.OrdinalIgnoreCase),
                PaneHeights = _plot.PaneHeights.ToList(),
                PaneFocusedChannels = new Dictionary<int, string>(_plot.SavedPaneFocusedChannels)
            };

            var files = new List<ProjectSnapshotFile>();

            foreach (var (plotSlot, run) in _runs.OrderBy(kv => kv.Key))
            {
                bool isRaceBox = !RunSlots.IsCastle(plotSlot);
                int uiSlot = RunSlots.ButtonNumber(plotSlot);
                var sourceType = run.IsMiniLogger ? ProjectSourceType.MiniLogger
                    : isRaceBox ? ProjectSourceType.RaceBox
                    : ProjectSourceType.Castle;
                string sourceLabel = sourceType switch
                {
                    ProjectSourceType.MiniLogger => "minilogger",
                    ProjectSourceType.RaceBox => "racebox",
                    _ => "castle"
                };

                if (string.IsNullOrWhiteSpace(run.SourcePath))
                {
                    return LoadResult<ProjectSnapshot>.Error("Save Project",
                        $"Run {uiSlot} ({sourceType}) has no on-disk source path. " +
                        "Re-load the file before saving the project.");
                }

                string sourceArchivePath = $"logs/{sourceLabel}-{uiSlot}{Path.GetExtension(run.SourcePath)?.ToLowerInvariant()}";
                if (string.IsNullOrEmpty(Path.GetExtension(run.SourcePath)))
                    sourceArchivePath = $"logs/{sourceLabel}-{uiSlot}.csv";

                string? tuneArchivePath = null;
                if (!isRaceBox && run.Tune?.SourcePath is { } tunePath && File.Exists(tunePath))
                    tuneArchivePath = $"tunes/{sourceLabel}-{uiSlot}.dat";

                manifest.Runs.Add(new ProjectRunEntry
                {
                    SourceType = sourceType,
                    UiSlot = uiSlot,
                    PlotSlot = plotSlot,
                    DisplayFileName = run.FileName ?? string.Empty,
                    SourcePath = sourceArchivePath,
                    IsVisible = _plot.GetRunVisibility(plotSlot),
                    TimeShiftMs = run.TimeShiftMs,
                    TrimStartTime = run.TrimStartTime,
                    TrimEndTime = run.TrimEndTime,
                    TunePath = tuneArchivePath,
                    RadioSettings = run.Tune?.Radio
                });

                files.Add(new ProjectSnapshotFile(run.SourcePath, sourceArchivePath));
                if (tuneArchivePath != null)
                    files.Add(new ProjectSnapshotFile(run.Tune!.SourcePath!, tuneArchivePath));
            }

            return LoadResult<ProjectSnapshot>.Success(new ProjectSnapshot
            {
                Manifest = manifest,
                Files = files
            });
        }

        /// <summary>
        /// Convenience: build the snapshot from current state and save to disk.
        /// The caller is responsible for picking <paramref name="destinationPath"/> (e.g. via
        /// <c>SaveFileDialog</c>) and showing any error returned here on the UI thread.
        /// </summary>
        public LoadResult<string> SaveProjectTo(string destinationPath)
        {
            var snapshot = BuildProjectSnapshot();
            if (!snapshot.Ok)
                return LoadResult<string>.Error(snapshot.Title ?? "Save Project",
                    snapshot.Message ?? "Could not build the project snapshot.");

            return new ProjectSaver().Save(destinationPath, snapshot.Value!);
        }

        // ============================================================
        // Project open (issue #87)
        // ============================================================

        /// <summary>
        /// Open a <c>.dragoverlay</c> package and atomically swap the current session for
        /// the restored one. Validation happens before any mutation — on failure the current
        /// session is untouched.
        /// </summary>
        public LoadResult<string> OpenProjectFrom(string packagePath)
        {
            var loadResult = new ProjectLoader(_config).Load(packagePath);
            if (!loadResult.Ok)
                return LoadResult<string>.Error(loadResult.Title ?? "Open Project",
                    loadResult.Message ?? "Could not open the project.");

            var restored = loadResult.Value!;

            // Disarm any in-progress alignment so we don't trip drag events during swap.
            if (_armedSlot.HasValue)
                DisarmAlignment();

            // Tear down the current session — clear plot scatters and chip state, but
            // do NOT call DeleteRun (which writes to config + nudges Castle delete UI flows).
            for (int slot = 1; slot <= RunSlots.Count; slot++)
            {
                if (_runs.ContainsKey(slot))
                {
                    _runs.Remove(slot);
                    _plot.SetRun(slot, null!);
                    _view.ResetSlotUI(slot);
                }
            }

            // Apply manifest-level state.
            _isSpeedRunMode = restored.Manifest.RunMode == ProjectRunMode.Speed;
            _keepFullLogs = restored.Manifest.FullLogs;
            _config.Config.AutoTrim = !_keepFullLogs;
            _config.Save();
            _view.SetAutoTrimUI(!_keepFullLogs);
            _plot.SetSpeedMode(_isSpeedRunMode);
            _view.ApplyRunTypeUI(_isSpeedRunMode);

            if (restored.Manifest.ChannelVisibility is { Count: > 0 } chanVis)
                _drawer.ApplyChannelVisibility(chanVis);

            _plot.ApplyPaneState(
                restored.Manifest.PaneCount,
                restored.Manifest.ChannelPanes,
                restored.Manifest.PaneHeights,
                restored.Manifest.PaneFocusedChannels);
            _drawer.SetPaneCount(_plot.PaneCount);
            _drawer.ApplyChannelPanes(_plot.ChannelPanes);
            _drawer.SetFocusedChannels(_plot.PaneFocusedChannels);
            SavePaneState();

            // Insert each restored run into its slot.
            foreach (var (plotSlot, run) in restored.RunsBySlot.OrderBy(kv => kv.Key))
            {
                _runs[plotSlot] = run;
                _plot.SetRun(plotSlot, run);

                bool isVisible = restored.Manifest.Runs
                    .FirstOrDefault(r => r.PlotSlot == plotSlot)?.IsVisible ?? true;
                _plot.SetRunVisibility(plotSlot, isVisible);

                _view.SetSlotLoadedUI(plotSlot, run.SourcePath ?? run.FileName ?? "", isVisible,
                    run.IsMiniLogger ? MiniLoggerTag : null);
            }

            EnsureRaceBoxChannelsInToggleBar();
            if (restored.RunsBySlot.Values.Any(r => r.IsMiniLogger))
                EnsureMiniLoggerChannelsInToggleBar();
            PlotAllRuns();
            _plot.SetupAllAxes();
            _plot.RefreshPlot();

            // Pick the first Castle slot for the tune panel (or first run if no Castle).
            RefreshTunePanelRuns();
            _view.UpdateRunTypeLockState();

            // Replace the previous extracted temp dir with the new one.
            ProjectLoader.TryDeleteTempDir(_activeProjectTempDir ?? "");
            _activeProjectTempDir = restored.TempDir;

            if (restored.Warnings.Count > 0)
            {
                _view.ShowInfo("Open Project",
                    "Project opened with warnings:\n\n" + string.Join("\n", restored.Warnings));
            }

            return LoadResult<string>.Success(packagePath);
        }

        // ============================================================
        // Helpers
        // ============================================================
        private void ShowResultMessage<T>(LoadResult<T> result)
        {
            if (!result.HasMessage) return;
            if (result.Severity == ResultSeverity.Info)
                _view.ShowInfo(result.Title!, result.Message!);
            else
                _view.ShowError(result.Title!, result.Message!);
        }

    }
}
