using CastleOverlayV2.Controls;
using CastleOverlayV2.Models;
using CastleOverlayV2.Plot;
using CastleOverlayV2.Services;
using CastleOverlayV2.Views;
using Microsoft.Win32;
using ScottPlot.WPF;
using StewMac.Theme;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;

namespace CastleOverlayV2
{
    /// <summary>
    /// The main window and the view the presenter drives (<see cref="IMainView"/>). It owns the shell:
    /// header band, toolbar and the three pages. The pages themselves live in Views and are rebuilt
    /// one phase at a time; the presenter keeps the logic.
    /// </summary>
    public partial class MainWindow : Window, IMainView
    {
        private readonly ConfigService _configService;
        private readonly PlotManager _plotManager;
        private readonly ChannelList _channelDrawer;
        private readonly RunStrip _runStrip;
        private readonly AlignmentBar _alignmentBar;
        private readonly TunePanel _tunePanel;
        private readonly TcPanel _tcPanel;
        private readonly LogsPage _logsPage = new();
        private readonly TunePage _tunePage = new();
        private readonly TcPage _tcPage = new();
        private readonly MainFormPresenter _presenter;
        private readonly HashSet<int> _loadedSlots = new();
        private LookingWindow? _miniLoggerLooking;
        private LookingWindow? _castleLinkBusy;
        private bool _autoTrimOn;

        public MainWindow(ConfigService configService) : this(configService, Array.Empty<string>()) { }

        /// <summary>
        /// <paramref name="startupFiles"/> are files named on the command line: a <c>.dragoverlay</c>
        /// project, or up to three Castle <c>.csv</c> logs. They open once the window is showing.
        /// </summary>
        public MainWindow(ConfigService configService, string[] startupFiles)
        {
            _configService = configService ?? new ConfigService();
            InitializeComponent();

            Title = $"DragOverlay · Build {_configService.GetBuildNumber()}";
            ThemeService.Register(this);
            ThemeService.Changed += OnThemeChanged;
            Closed += (_, _) =>
            {
                ThemeService.Changed -= OnThemeChanged;
                ComponentDispatcher.ThreadPreprocessMessage -= OnThreadMessage;
            };

            Logger.Log("MainWindow initialized");
            Logger.Log($"New session started {DateTime.Now}");

            _plotManager = new PlotManager(new WpfPlot());
            _plotManager.SetupAllAxes();
            _plotManager.SetVoltageSmoothing(
                _configService.Config.VoltageSmoothingEnabled,
                _configService.Config.VoltageSmoothingWindow);
            _plotManager.SetMiniLoggerTyreDiameter(_configService.Config.FrontTyreDiameterMm);

            // Build canonical channel list + normalize saved visibility keys.
            var channelNames = new List<string>
            {
                "RPM", "Throttle %", "Voltage", "Current", "Ripple",
                "PowerOut", "MotorTemp", "ESC Temp", "MotorTiming", "Acceleration"
            };
            var rawStates = _configService.Config.ChannelVisibility ?? new Dictionary<string, bool>();
            var initialStates = new Dictionary<string, bool>(rawStates, StringComparer.OrdinalIgnoreCase);
            _configService.Config.ChannelVisibility = initialStates;
            _plotManager.SetInitialChannelVisibility(initialStates);

            _channelDrawer = new ChannelList(channelNames, initialStates);
            _tunePanel = new TunePanel(_configService);
            _tcPanel = new TcPanel(_configService);

            // Inject any extra known channels found in config but missing from the default list.
            var allowed = new HashSet<string>(channelNames, StringComparer.OrdinalIgnoreCase);
            foreach (var kv in initialStates)
            {
                if (!allowed.Contains(kv.Key)) continue;
                if (!_channelDrawer.GetChannelStates().ContainsKey(kv.Key))
                    _channelDrawer.AddChannel(kv.Key, kv.Value);
            }

            _plotManager.ResetEmptyPlot();

            _runStrip = _logsPage.RunStrip;
            _runStrip.LoadRequested += slot =>
            {
                if (RunSlots.IsCastle(slot)) _ = _presenter!.LoadCastleRunAsync(slot);
                else if (RunSlots.IsGps(slot)) _ = _presenter!.LoadRaceBoxRunAsync(slot - 3);
                else _ = _presenter!.LoadDataLogRunAsync(slot - 6);
            };
            _runStrip.ToggleRequested += slot => _presenter!.ToggleRun(slot);
            _runStrip.DeleteRequested += slot => _presenter!.DeleteRun(slot);
            _runStrip.ArmRequested += slot => _presenter!.ToggleAlignmentArm(slot);

            _alignmentBar = _logsPage.AlignmentBar;
            _alignmentBar.AutoRequested += () => _presenter!.AutoAlignArmedRun();
            _alignmentBar.FineNudgeRequested += direction => _presenter!.NudgeArmedRun(direction, coarse: false);
            _alignmentBar.CoarseNudgeRequested += direction => _presenter!.NudgeArmedRun(direction, coarse: true);
            _alignmentBar.ResetRequested += () => _presenter!.ResetArmedRun();
            _alignmentBar.CloseRequested += () => _presenter!.DisarmAlignment();

            _logsPage.Attach(_channelDrawer, _plotManager.ChartHost);
            _tunePage.Attach(_tunePanel);
            _tcPage.Attach(_tcPanel);
            LogsHost.Content = _logsPage;
            TuneHost.Content = _tunePage;
            TcHost.Content = _tcPage;

            // Presenter owns all run state + business logic. It subscribes to plot/toggle events.
            _presenter = new MainFormPresenter(this, _configService, _plotManager, _channelDrawer, _tunePanel);

            // Keys the alignment nudge needs reach us even while a hosted WinForms control has focus.
            ComponentDispatcher.ThreadPreprocessMessage += OnThreadMessage;

            if (startupFiles is { Length: > 0 })
                Loaded += async (_, _) => await _presenter.OpenStartupFilesAsync(startupFiles);

            UpdateIdentity();
            ApplyTabState(AppPage.Logs);
        }

        // Preview and tests reach the parts through these.
        internal PlotManager PlotManager => _plotManager;
        internal ChannelList ChannelList => _channelDrawer;
        internal MainFormPresenter Presenter => _presenter;
        internal RunStrip RunStrip => _runStrip;
        internal TunePanel TunePanel => _tunePanel;
        internal TcPanel TcPanel => _tcPanel;

        // =====================================================================
        // Tabs
        // =====================================================================

        private void Tab_Checked(object sender, RoutedEventArgs e)
        {
            if (_presenter == null) return; // fired by InitializeComponent
            ShowPage(sender == TuneTab ? AppPage.Tune : sender == TcTab ? AppPage.Tc : AppPage.Logs);
        }

        /// <summary>Picks a page from code (the preview uses it).</summary>
        internal void SelectPage(AppPage page)
        {
            (page == AppPage.Tune ? TuneTab : page == AppPage.Tc ? TcTab : LogsTab).IsChecked = true;
        }

        private void ShowPage(AppPage page)
        {
            // Alignment nudges use the arrow keys, which the Tune page needs for its fields.
            if (page != AppPage.Logs && _presenter.IsAlignmentArmed)
                _presenter.DisarmAlignment();
            ApplyTabState(page);
        }

        private void ApplyTabState(AppPage page)
        {
            LogsHost.Visibility = page == AppPage.Logs ? Visibility.Visible : Visibility.Collapsed;
            TuneHost.Visibility = page == AppPage.Tune ? Visibility.Visible : Visibility.Collapsed;
            TcHost.Visibility = page == AppPage.Tc ? Visibility.Visible : Visibility.Collapsed;
            // View holds the pane choice (Logs only) and the RPM pole setting (Logs and TC).
            ViewButton.Visibility = page == AppPage.Tune ? Visibility.Collapsed : Visibility.Visible;
            // The TC page's Send to logger is its one gold button, so Save is plain there.
            SaveButton.SetResourceReference(StyleProperty, page == AppPage.Tc ? "ToolButton" : "ToolPrimaryButton");
        }

        private AppPage CurrentPage => TuneTab.IsChecked == true ? AppPage.Tune : TcTab.IsChecked == true ? AppPage.Tc : AppPage.Logs;

        // =====================================================================
        // Toolbar
        // =====================================================================

        private ContextMenu NewMenu()
        {
            var menu = new ContextMenu();
            menu.SetResourceReference(StyleProperty, "BrandContextMenu");
            return menu;
        }

        private static MenuItem Item(string header, Action click, bool isChecked = false)
        {
            var item = new MenuItem { Header = header, IsChecked = isChecked };
            item.Click += (_, _) => click();
            return item;
        }

        private static void OpenMenuUnder(ContextMenu menu, FrameworkElement button)
        {
            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        private void ViewButton_Click(object sender, RoutedEventArgs e)
        {
            int paneCount = _channelDrawer.PaneCount;
            bool fourPole = _channelDrawer.IsFourPole;
            var menu = NewMenu();
            // Panes only mean something on the Logs chart; TC only needs the pole setting.
            if (CurrentPage == AppPage.Logs)
            {
                for (int count = 1; count <= 3; count++)
                {
                    int selected = count;
                    menu.Items.Add(Item(count == 1 ? "1 pane" : $"{count} panes",
                        () => _channelDrawer.RequestPaneCount(selected), count == paneCount));
                }
                menu.Items.Add(Item("Panes by source (ESC, GPS, data log)", () => _channelDrawer.RequestBySourcePanes()));
                menu.Items.Add(new Separator());
            }
            menu.Items.Add(Item("RPM: 2 pole", () => _channelDrawer.RequestRpmMode(false), !fourPole));
            menu.Items.Add(Item("RPM: 4 pole (halves the value)", () => _channelDrawer.RequestRpmMode(true), fourPole));
            OpenMenuUnder(menu, ViewButton);
        }

        private void DownloadButton_Click(object sender, RoutedEventArgs e)
        {
            var menu = NewMenu();
            menu.Items.Add(Item("Auto load: newest log, tune and RaceBox", () => _ = _presenter.AutoLoadAsync()));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Castle ESC, through the Castle Link", () => _ = _presenter.DownloadFromCastleLinkAsync()));
            menu.Items.Add(Item("RaceBox", () => _ = _presenter.LoadRaceBoxRunAsync(_presenter.FirstFreeRaceBoxUiSlot())));
            menu.Items.Add(Item("Logger: Mini, Big or TC, over USB or WiFi", () => _ = _presenter.DownloadFromMiniLoggerAsync()));
            OpenMenuUnder(menu, DownloadButton);
        }

        private void OpenButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Open a DragOverlay project or a log",
                Filter = "Projects and logs (*.dragoverlay;*.csv)|*.dragoverlay;*.csv|DragOverlay project (*.dragoverlay)|*.dragoverlay|CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                Multiselect = true,
                InitialDirectory = ExistingDirOrEmpty(_configService.Config.CastleLogDirectory)
            };
            if (dialog.ShowDialog(this) == true)
                _ = _presenter.OpenStartupFilesAsync(dialog.FileNames);
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e) => _presenter.SaveProject();

        private void SettingsButton_Click(object sender, RoutedEventArgs e) => ShowSettingsDialog();

        // Alignment keys: Esc leaves, Ctrl+Z undoes a trim, Left and Right nudge the armed run.
        private void OnThreadMessage(ref MSG msg, ref bool handled)
        {
            const int WM_KEYDOWN = 0x0100;
            if (handled || msg.message != WM_KEYDOWN || !IsActive || _presenter?.IsAlignmentArmed != true) return;

            int key = (int)msg.wParam;
            ModifierKeys modifiers = Keyboard.Modifiers;
            if (key == 0x1B) // Escape
            {
                _presenter.DisarmAlignment();
                handled = true;
            }
            else if (key == 0x5A && modifiers == ModifierKeys.Control) // Ctrl+Z
            {
                _presenter.UndoArmedRunTrim();
                handled = true;
            }
            else if (key == 0x25 || key == 0x27) // Left, Right
            {
                _presenter.NudgeArmedRun(key == 0x25 ? -1 : 1, coarse: (modifiers & ModifierKeys.Shift) != 0);
                handled = true;
            }
        }

        private void OnThemeChanged(bool dark) => _plotManager.ApplyTheme();

        // =====================================================================
        // Identity line in the header band: what is loaded.
        // =====================================================================

        private void UpdateIdentity()
        {
            int castle = _loadedSlots.Count(RunSlots.IsCastle);
            int gps = _loadedSlots.Count(RunSlots.IsGps);
            int data = _loadedSlots.Count(RunSlots.IsDataLog);
            string summary = BrandHeader.JoinIdentity(
                castle > 0 ? $"{castle} Castle {(castle == 1 ? "run" : "runs")}" : "",
                gps > 0 ? $"{gps} GPS {(gps == 1 ? "run" : "runs")}" : "",
                data > 0 ? $"{data} data {(data == 1 ? "log" : "logs")}" : "");
            Header.Identity = summary;
            _logsPage.SetStatus(summary);
        }

        // =====================================================================
        // IMainView: file pickers
        // =====================================================================

        public string? PickCsvFile() => PickCastleCsvFile();

        public string? PickCastleCsvFile() => PickOpen("Select Castle CSV file",
            "CSV files (*.csv)|*.csv|All files (*.*)|*.*", ExistingDirOrEmpty(_configService.Config.CastleLogDirectory));

        public string? PickRaceBoxCsvFile() => PickOpen("Select RaceBox, RT Pro or Mini Logger CSV file",
            "CSV files (*.csv)|*.csv|All files (*.*)|*.*", ExistingDirOrEmpty(_configService.Config.RaceBoxLogDirectory));

        public string? PickDataLogCsvFile() => PickOpen("Select Mini Logger data log",
            "CSV files (*.csv)|*.csv|All files (*.*)|*.*", NewestSubfolderOrSelf(_configService.Config.DataLogDirectory));

        public string? PickTuneFile() => PickOpen("Select Castle Link tune file",
            "Castle tune files (*.dat)|*.dat|All files (*.*)|*.*", ExistingDirOrEmpty(_configService.Config.TuneDirectory));

        public string? PickProjectFileToOpen() => PickOpen("Open DragOverlay project",
            "DragOverlay project (*.dragoverlay)|*.dragoverlay|All files (*.*)|*.*", "");

        public string? PickProjectFileToSave()
        {
            var dialog = new SaveFileDialog
            {
                Title = "Save DragOverlay project",
                Filter = "DragOverlay project (*.dragoverlay)|*.dragoverlay",
                DefaultExt = "dragoverlay",
                AddExtension = true,
                OverwritePrompt = true
            };
            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        }

        public string? PickFolder(string title, string? initialDir)
        {
            var dialog = new OpenFolderDialog { Title = title };
            string seed = ExistingDirOrEmpty(initialDir);
            if (seed.Length > 0) dialog.InitialDirectory = seed;
            return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
        }

        private string? PickOpen(string title, string filter, string initialDirectory)
        {
            var dialog = new OpenFileDialog { Title = title, Filter = filter };
            if (initialDirectory.Length > 0) dialog.InitialDirectory = initialDirectory;
            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        }

        private static string ExistingDirOrEmpty(string? path) =>
            !string.IsNullOrWhiteSpace(path) && Directory.Exists(path) ? path : "";

        // The logger saves each session in its own dated folder; start in the newest one.
        private static string NewestSubfolderOrSelf(string? folder)
        {
            string root = ExistingDirOrEmpty(folder);
            if (root.Length == 0) return root;
            try
            {
                var newest = new DirectoryInfo(root).GetDirectories()
                    .OrderByDescending(d => d.LastWriteTimeUtc)
                    .FirstOrDefault();
                return newest?.FullName ?? root;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return root;
            }
        }

        // =====================================================================
        // IMainView: dialogs
        // =====================================================================

        public void ShowError(string title, string message) =>
            StewMacMessage.Show(this, title, message, MessageKind.Error, "Close");

        public void ShowInfo(string title, string message) =>
            StewMacMessage.Show(this, title, message, MessageKind.Info, "Close");

        public bool ConfirmMiniLoggerUsbSafety() =>
            StewMacMessage.Show(this, "Logger USB safety",
                "Before connecting the USB cable:\n\n" +
                "SWITCH THE CAR OFF, then UNPLUG THE LOGGER'S RECEIVER LEAD or pull its red pin.\n\n" +
                "The car's BEC can feed back into the PC through the USB cable.",
                MessageKind.Warning, "Cancel", "Connect") == "Connect";

        public async void ShowSettingsDialog()
        {
            var before = (
                _configService.Config.FrontTyreDiameterMm,
                _configService.Config.RearWheelDiameterMm,
                _configService.Config.PinionTeeth,
                _configService.Config.SpurTeeth,
                _configService.Config.TransmissionRatio);
            var dlg = new SettingsWindow(_configService, this);
            if (dlg.ShowDialog() == true)
            {
                _plotManager.SetVoltageSmoothing(
                    _configService.Config.VoltageSmoothingEnabled,
                    _configService.Config.VoltageSmoothingWindow);
                _plotManager.SetMiniLoggerTyreDiameter(_configService.Config.FrontTyreDiameterMm);

                var after = (
                    _configService.Config.FrontTyreDiameterMm,
                    _configService.Config.RearWheelDiameterMm,
                    _configService.Config.PinionTeeth,
                    _configService.Config.SpurTeeth,
                    _configService.Config.TransmissionRatio);
                if (before != after)
                    await _presenter.ReloadMiniLoggerRunsAsync();
            }
        }

        public void SetMiniLoggerSearchState(bool searching)
        {
            if (searching)
            {
                _miniLoggerLooking?.Finish();
                _miniLoggerLooking = new LookingWindow("Logger", "Looking for the logger…", this);
                _miniLoggerLooking.Show();
                Ui.PaintNow(_miniLoggerLooking);
            }
            else
            {
                _miniLoggerLooking?.Finish();
                _miniLoggerLooking = null;
            }
        }

        public IReadOnlyList<MiniLoggerRunInfo>? SelectMiniLoggerRuns(IReadOnlyList<MiniLoggerRunInfo> runs, string loggerName)
        {
            var dialog = new PickListWindow($"Runs on {loggerName}",
                $"{loggerName} · {runs.Count} run{(runs.Count == 1 ? "" : "s")}",
                runs.Select(run => run.ToString()).ToList(),
                _ => false,   // nothing is ticked to start with: the user picks the runs they want
                "Download", this);
            return dialog.ShowDialog() == true ? dialog.TickedIndexes.Select(index => runs[index]).ToList() : null;
        }

        public IMiniLoggerDownloadSession BeginMiniLoggerDownload(int runCount, string loggerName)
        {
            var dialog = new DownloadWindow(runCount, loggerName, this);
            dialog.Show();
            Ui.PaintNow(dialog);
            return dialog;
        }

        public void SetCastleLinkBusy(string? message)
        {
            _castleLinkBusy?.Finish();
            _castleLinkBusy = null;
            if (message is null)
                return;
            _castleLinkBusy = new LookingWindow("Castle Link", message, this);
            _castleLinkBusy.Show();
            Ui.PaintNow(_castleLinkBusy);
        }

        public IReadOnlyList<CastleSessionInfo>? SelectCastleSessions(IReadOnlyList<CastleSessionInfo> sessions)
        {
            var dialog = new PickListWindow("Logs on the ESC",
                $"Castle Link · {sessions.Count} session{(sessions.Count == 1 ? "" : "s")}",
                sessions.Select(session => session.ToString()).ToList(),
                index => index == 0,   // newest first, with only the newest ticked
                "Download", this);
            return dialog.ShowDialog() == true ? dialog.TickedIndexes.Select(index => sessions[index]).ToList() : null;
        }

        // =====================================================================
        // IMainView: run strip, alignment, project, trim
        // =====================================================================

        /// <summary>A run was successfully loaded into <paramref name="slot"/>. Updates the run-strip chip.</summary>
        public void SetSlotLoadedUI(int slot, string fullPath, bool isVisible, string? sourceTag = null)
        {
            _runStrip.SetSlotLoaded(slot, fullPath, isVisible, sourceTag);
            _loadedSlots.Add(slot);
            UpdateIdentity();
        }

        /// <summary>Reset a slot's chip back to the empty (Load ...) state.</summary>
        public void ResetSlotUI(int slot)
        {
            _runStrip.SetSlotEmpty(slot);
            _loadedSlots.Remove(slot);
            UpdateIdentity();
        }

        /// <summary>Update a slot's master eye toggle after a visibility flip.</summary>
        public void SetSlotToggleText(int slot, bool isVisible) => _runStrip.SetSlotToggleState(slot, isVisible);

        public void SetSlotArmedUI(int slot, bool armed) => _runStrip.SetSlotArmed(slot, armed);

        public void ShowAlignmentUI(string fileName, double offsetMs)
        {
            _alignmentBar.ShowFor(fileName, offsetMs);
        }

        public void SetAlignmentOffsetUI(double offsetMs) => _alignmentBar.SetOffset(offsetMs);

        public void HideAlignmentUI()
        {
            _alignmentBar.HideBar();
        }

        // The Drag/Speed toggle is gone from the screen: the presenter stays in drag mode.
        public void ApplyRunTypeUI(bool isSpeedRun) { }

        public void UpdateRunTypeLockState() { }

        public void SetSaveProjectEnabled(bool enabled) => SaveButton.IsEnabled = enabled;

        // Auto trim now lives in the chart's right-click trim menu, which asks the presenter when it opens.
        public void SetAutoTrimUI(bool on) => _autoTrimOn = on;
    }

    /// <summary>The three pages of the main window.</summary>
    public enum AppPage
    {
        Logs,
        Tune,
        Tc
    }
}
