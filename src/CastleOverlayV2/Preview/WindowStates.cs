// The Settings window in each Logger WiFi state of the approved mock-up, and every dialog (looking, run and
// session pickers, download progress, notices, warnings, errors and the USB safety question), for --shots.
// Stand-in data, light and dark. Each window gets the same four checks as the main window.
using CastleOverlayV2.Models;
using CastleOverlayV2.Services;
using CastleOverlayV2.Views;
using StewMac.Theme;
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace CastleOverlayV2.Preview
{
    internal static class WindowStates
    {
        private static readonly WifiSettingsRead ThreeNetworks = new(true, new[]
        {
            new WifiNetwork("Home WiFi", "gumtree42"),
            new WifiNetwork("Track WiFi", "pitlane2026"),
            new WifiNetwork("Phone hotspot", "stewphone1"),
        }, "otapass9");

        private static readonly WifiSettingsRead OlderFirmware = new(false, new[]
        {
            new WifiNetwork("Home WiFi", null),
            new WifiNetwork("Track WiFi", null),
        }, null);

        private const string Via = "over WiFi at 192.168.0.50";

        public static List<string> Run(string settingsFolder, string mode, string folder)
        {
            var states = new List<(string Name, Func<Window> Make)>
            {
                ("settings-connected", () => Settings(settingsFolder, "connected", w => w.Wifi.ShowNetworks(ThreeNetworks, Via, null))),
                ("settings-shown", () => Settings(settingsFolder, "shown", w =>
                {
                    w.Wifi.ShowNetworks(ThreeNetworks, Via, null);
                    w.Wifi.ShowAllPasswords("Track WiFi 2");
                })),
                ("settings-looking", () => Settings(settingsFolder, "looking", w => w.Wifi.ShowView(WifiView.Looking))),
                ("settings-nologger", () => Settings(settingsFolder, "nologger", w => w.Wifi.ShowView(WifiView.NoLogger))),
                ("settings-lost", () => Settings(settingsFolder, "lost", w =>
                    w.Wifi.ShowView(WifiView.Lost, "The logger closed the WiFi connection."))),
                ("settings-older", () => Settings(settingsFolder, "older", w => w.Wifi.ShowNetworks(OlderFirmware, "over USB", "otapass9"))),
                ("settings-smoothing-on", () => Settings(settingsFolder, "smoothing", w =>
                {
                    w.Wifi.ShowNetworks(ThreeNetworks, Via, null);
                }, smoothing: true)),

                ("dialog-looking-logger", () => new LookingWindow("Logger", "Looking for the logger…", null)),
                ("dialog-looking-castle", () => new LookingWindow("Castle Link", "Connecting to the Castle Link…", null)),
                ("dialog-looking-session", () => new LookingWindow("Castle Link", "Downloading session 12…", null)),
                ("dialog-runs-mini", () => new PickListWindow("Runs on Mini Logger", "Mini Logger · 6 runs", new[]
                {
                    "Run 12  (48 KB)", "Run 11  (51 KB)", "Run 10  (47 KB)", "Run 9  (49 KB)", "Run 8  (52 KB)", "Run 7  (50 KB)",
                }, _ => false, "Download", null)),
                ("dialog-runs-big", () => new PickListWindow("Runs on Big logger", "Big logger · 5 runs", new[]
                {
                    "Run 18  (6.0 s, pack 7.65 V)", "Run 17  (12.0 s, pack 7.40 V)", "Run 16  (3.2 s, pack 7.52 V)",
                    "Run 15  (9.8 s, pack 7.48 V)", "Run 14  (4.1 s, pack 7.61 V)",
                }, _ => false, "Download", null)),
                ("dialog-sessions-castle", () => new PickListWindow("Logs on the ESC", "Castle Link · 5 sessions", new[]
                {
                    "Session 12  (8.5 KB)", "Session 11  (9.0 KB)", "Session 10  (8.2 KB)", "Session 9  (8.8 KB)", "Session 8  (7.9 KB)",
                }, index => index == 0, "Download", null)),
                ("dialog-download-preparing", () => new DownloadWindow(3, "Big logger", null)),
                ("dialog-download-rows", () => Download(w => w.Report(new MiniLoggerDownloadProgress(5, 2, 3, 0, 0, 1234, 3000)))),
                ("dialog-download-kb", () => Download(w => w.Report(new MiniLoggerDownloadProgress(12, 1, 3, 24 * 1024, 48 * 1024)), "Mini Logger")),
                ("dialog-download-cancelling", () => Download(w =>
                {
                    w.Report(new MiniLoggerDownloadProgress(5, 2, 3, 0, 0, 1234, 3000));
                    w.ShowCancelling();
                })),

                ("dialog-error", () => Message("Import Failed",
                    "This file is missing a required column: 'Power-Out'. It may not be a valid Castle ESC log.", MessageKind.Error, "Close")),
                ("dialog-error-long", () => Message("Open Project",
                    "An error occurred while restoring the project: the file C:\\Users\\Stewart\\Documents\\Stew Mac\\DragOverlay\\Projects\\Saturday practice 2026-11-28 with a very long name.dragoverlay could not be read because it was cut short.",
                    MessageKind.Error, "Close")),
                ("dialog-warning", () => Message("DragOverlay",
                    "No drag pass detected in this log. Auto-trim was skipped. Arm the run and right-click the plot to trim it manually.",
                    MessageKind.Warning, "Close")),
                ("dialog-question", () => Message("Logger USB safety",
                    "Before connecting the USB cable:\n\nSWITCH THE CAR OFF, then UNPLUG THE LOGGER'S RECEIVER LEAD or pull its red pin.\n\nThe car's BEC can feed back into the PC through the USB cable.",
                    MessageKind.Warning, "Cancel", "Connect")),
                ("dialog-info", () => Message("Castle Link", "No logs are saved on the ESC.", MessageKind.Info, "Close")),
                ("dialog-wifi-name", () => Message("Type the network name",
                    "Type the WiFi network name in the Name box, then press Add.", MessageKind.Warning, "Close")),
                ("dialog-wifi-add", () => Message("Could not add the network",
                    "A network name can't contain a | or a line break. Check the Name box and try again.", MessageKind.Warning, "Close")),
            };

            var report = new List<string>();
            foreach (var (name, make) in states)
            {
                string label = $"{name}-{mode}";
                var window = make();
                try
                {
                    window.ShowActivated = false;
                    window.WindowStartupLocation = WindowStartupLocation.Manual;
                    window.Left = -10000;
                    window.Show();
                    Settle(window);

                    var root = (FrameworkElement)window.Content;
                    foreach (var problem in LayoutCheck.FindClipped(root)) report.Add($"{label}: {problem}");
                    if (LayoutCheck.TooBigForLaptop(window) is string big) report.Add($"{label}: {big}");
                    foreach (var problem in LayoutCheck.CheckAtSizes(window)) report.Add($"{label}: {problem}");
                    foreach (var problem in AccessibilityCheck.FindUnnamed(root)) report.Add($"{label}: {problem}");
                    Settle(window);
                    Shot(root, Path.Combine(folder, label + ".png"));

                    if (Environment.GetEnvironmentVariable("STEWMAC_SKIP_FOCUS") != "1")
                    {
                        string focusFolder = Path.Combine(Path.GetTempPath(), "stewmac-focus");
                        Directory.CreateDirectory(focusFolder);
                        foreach (var problem in FocusCheck.Run(window, focusFolder, label + "-")) report.Add(problem);
                    }
                }
                finally
                {
                    if (window is LookingWindow looking) looking.Finish();
                    else if (window is DownloadWindow download) download.Dispose();
                    else window.Close();
                }
            }
            return report;
        }

        private static Window Settings(string settingsFolder, string name, Action<SettingsWindow> setup, bool smoothing = false)
        {
            var config = new ConfigService(Path.Combine(settingsFolder, "settings-" + name));
            var c = config.Config;
            c.CastleLogDirectory = @"Documents\Stew Mac\DragOverlay\Castle logs";
            c.RaceBoxLogDirectory = @"Documents\Stew Mac\DragOverlay\RaceBox logs";
            c.TuneDirectory = @"Documents\Stew Mac\DragOverlay\Tunes";
            c.DataLogDirectory = @"Documents\Stew Mac\DragOverlay\Data logs";
            c.FrontTyreDiameterMm = 70;
            c.RearWheelDiameterMm = 102.5;
            c.PinionTeeth = 21;
            c.SpurTeeth = 93;
            c.TransmissionRatio = 2.6;
            c.VoltageSmoothingEnabled = smoothing;
            c.VoltageSmoothingWindow = smoothing ? 7 : 5;
            var window = new SettingsWindow(config, null, findLogger: false);
            setup(window);
            return window;
        }

        private static Window Download(Action<DownloadWindow> setup, string logger = "Big logger")
        {
            var window = new DownloadWindow(3, logger, null);
            setup(window);
            return window;
        }

        private static Window Message(string title, string text, MessageKind kind, params string[] buttons)
        {
            var window = new Window
            {
                Title = title,
                SizeToContent = SizeToContent.WidthAndHeight,
                ResizeMode = ResizeMode.CanMinimize,
                MaxHeight = 560,
                Content = StewMacMessage.BuildContent(title, text, kind, buttons, null),
            };
            Views.Ui.Prepare(window, null);
            window.ResizeMode = ResizeMode.CanMinimize;
            return window;
        }

        private static void Settle(Window window)
        {
            window.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
        }

        private static void Shot(FrameworkElement root, string path)
        {
            int width = (int)Math.Ceiling(root.ActualWidth), height = (int)Math.Ceiling(root.ActualHeight);
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(path);
            encoder.Save(file);
        }
    }
}
