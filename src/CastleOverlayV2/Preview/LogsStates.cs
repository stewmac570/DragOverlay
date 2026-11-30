// The Logs page in each state of the approved mock-up, for --shots: empty, three runs, list collapsed,
// three panes, a run armed for alignment, and a mixed Castle + GPS load. Stand-in data, light and dark.
using CastleOverlayV2.Models;
using CastleOverlayV2.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace CastleOverlayV2.Preview
{
    internal static class LogsStates
    {
        private static readonly (string Name, Action<MainWindow> Setup)[] States =
        {
            ("logs-empty", _ => { }),
            ("logs-runs", w => LoadRuns(w, 3)),
            ("logs-collapsed", w => { LoadRuns(w, 3); w.ChannelList.SetCollapsed(true); }),
            ("logs-panes", w => { LoadRuns(w, 3); w.ChannelList.RequestPaneCount(3); }),
            ("logs-armed", w =>
            {
                LoadRuns(w, 3);
                w.SetSlotArmedUI(2, true);
                w.ShowAlignmentUI("Castle 2026-11-28 run 2.csv", 20);
            }),
            ("logs-mixed", w =>
            {
                LoadRuns(w, 2);
                foreach (string channel in new[] { "RaceBox Speed", "RaceBox Distance", "RaceBox G-Force X" })
                    w.ChannelList.AddChannel(channel, true);
                w.SetSlotLoadedUI(4, @"C:\Logs\RaceBox 2026-11-28 run 1.csv", true);
                w.SetSlotLoadedUI(7, @"C:\Logs\Logger 2026-11-28 data log 1 with a long name to wrap.csv", false, "LOG");
            }),
        };

        public static List<string> Run(string settingsFolder, string mode, string folder)
        {
            var report = new List<string>();
            foreach (var (name, setup) in States)
            {
                string label = $"{name}-{mode}";
                var window = new MainWindow(new ConfigService(Path.Combine(settingsFolder, label)));
                try
                {
                    window.SelectPage(AppPage.Logs);
                    setup(window);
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
                    window.Close();
                }
            }
            return report;
        }

        // Castle runs in slots 1..count, named like real logs, with values in the list at the cursor.
        private static void LoadRuns(MainWindow window, int count)
        {
            var plot = window.PlotManager;
            foreach (string channel in new[] { "RPM", "Throttle %", "Voltage", "Current" })
                plot.SetChannelVisibility(channel, true);
            plot.SetReadoutChannels(new[] { "RPM", "Throttle %", "Voltage", "Current" });
            var off = new Dictionary<string, bool>();
            foreach (string channel in new[] { "Ripple", "PowerOut", "MotorTemp", "ESC Temp", "MotorTiming", "Acceleration" })
            {
                plot.SetChannelVisibility(channel, false);
                off[channel] = false;
            }
            window.ChannelList.ApplyChannelVisibility(off);

            var runs = new Dictionary<int, RunData>();
            for (int slot = 1; slot <= count; slot++)
            {
                runs[slot] = StandInData.MakeRun(slot);
                plot.SetRun(slot, runs[slot]);
                window.SetSlotLoadedUI(slot, $@"C:\Logs\Castle 2026-11-28 run {slot}.csv", true);
            }
            plot.PlotRuns(runs);

            window.ChannelList.UpdateCursorValues(new Dictionary<string, double?[]>
            {
                ["RPM"] = new double?[] { 58250, 54440, 56310 },
                ["Throttle %"] = new double?[] { 100, 100, 100 },
                ["Voltage"] = new double?[] { 8.31, 8.44, 8.40 },
                ["Current"] = new double?[] { 512.4, 588.9, 446.2 },
                ["PowerOut"] = new double?[] { 3980, 4410, 3600 },
            });
        }

        private static void Settle(Window window)
        {
            window.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
        }

        private static void Shot(FrameworkElement root, string path)
        {
            int width = (int)root.ActualWidth, height = (int)root.ActualHeight;
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(path);
            encoder.Save(file);
        }
    }
}
