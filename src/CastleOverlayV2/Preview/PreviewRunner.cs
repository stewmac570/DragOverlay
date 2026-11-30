// Preview mode:  CastleOverlayV2.exe --shots <folder>
//   Opens the real main window on each tab with stand-in data, in light and dark, saves a PNG of each,
//   runs the layout, focus and screen reader checks and writes layout-check.txt.
//   Exit code 0 = clean, 1 = something is cut off, unfocusable or unnamed.
//   STEWMAC_SKIP_FOCUS=1 skips the focus check (it briefly takes keyboard focus).
using CastleOverlayV2.Models;
using CastleOverlayV2.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Forms.Integration;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace CastleOverlayV2.Preview
{
    internal static class PreviewRunner
    {
        public static int Run(Application app, string folder)
        {
            Directory.CreateDirectory(folder);
            // A crash inside a window must leave a note, not just a silent exit.
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                File.WriteAllText(Path.Combine(folder, "layout-check.txt"), "preview crashed: " + e.ExceptionObject);
            string settingsFolder = Path.Combine(Path.GetTempPath(), "dragoverlay-preview-" + Guid.NewGuid().ToString("N"));
            var report = new List<string>();
            var pages = new[] { (AppPage.Logs, "logs"), (AppPage.Tune, "tune"), (AppPage.Tc, "tc") };

            try
            {
                foreach (bool dark in new[] { false, true })
                {
                    ThemeService.ApplyDark(dark);
                    string mode = dark ? "dark" : "light";
                    foreach (var (page, name) in pages)
                    {
                        string label = $"{name}-{mode}";
                        var window = new MainWindow(new ConfigService(settingsFolder));
                        try
                        {
                            StandInData.Load(window);
                            window.SelectPage(page);
                            // The one way a window goes up, for the pictures and the checks alike.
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
                    report.AddRange(LogsStates.Run(settingsFolder, mode, folder));
                    // The Tune and TC pages, through every state drawn in their mock-ups.
                    TuneTcScenes.Run(folder, dark, settingsFolder, report);
                    report.AddRange(WindowStates.Run(settingsFolder, mode, folder));
                }
            }
            catch (Exception ex)
            {
                report.Add("preview failed: " + ex);
            }
            finally
            {
                try { Directory.Delete(settingsFolder, recursive: true); } catch { }
            }

            File.WriteAllLines(Path.Combine(folder, "layout-check.txt"),
                report.Count == 0
                    ? new[] { "No control or text is cut off at full size, laptop size or smallest size, every window fits the 14 inch laptop screen, every control shows a focus border, and every control has a name for screen readers, in light and dark. Covered: the main window on the Logs, Tune and TC tabs, and the Logs page empty, with three runs, with the channel list collapsed, with three panes, with a run armed for alignment, and with Castle, GPS and data log runs together, the Settings window with the logger connected, with passwords shown and a name changed, looking for the logger, with no logger found, after losing the logger, on older firmware and with smoothing on, and every dialog: looking, run and session pickers, download progress, errors, warnings, notices and the USB safety question." }
                    : report.ToArray());
            app.Shutdown();
            return report.Count == 0 ? 0 : 1;
        }

        // Lets layout, chart drawing and the hosted controls finish before anything is measured or drawn.
        internal static void Settle(Window window)
        {
            window.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
        }

        internal static void Shot(FrameworkElement root, string path)
        {
            int width = (int)root.ActualWidth, height = (int)root.ActualHeight;
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(root);

            // A hosted WinForms control is its own window and does not draw into the bitmap: paste it in.
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                // The window's own background is not part of its content: lay it down first, so dark mode is not white.
                if (Application.Current?.TryFindResource("PageBackgroundBrush") is Brush ground)
                    context.DrawRectangle(ground, null, new Rect(0, 0, width, height));
                context.DrawImage(bitmap, new Rect(0, 0, width, height));
                foreach (var host in Hosts(root))
                {
                    var picture = Capture(host);
                    if (picture == null) continue;
                    var origin = host.TransformToAncestor(root).Transform(new Point(0, 0));
                    context.DrawImage(picture, new Rect(origin.X, origin.Y, host.ActualWidth, host.ActualHeight));
                }
            }
            var final = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            final.Render(visual);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(final));
            using var file = File.Create(path);
            encoder.Save(file);
        }

        private static IEnumerable<WindowsFormsHost> Hosts(DependencyObject node)
        {
            int count = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                if (child is WindowsFormsHost host)
                {
                    if (host.IsVisible && host.ActualWidth > 0 && host.ActualHeight > 0) yield return host;
                    continue;
                }
                foreach (var inner in Hosts(child)) yield return inner;
            }
        }

        private static BitmapSource? Capture(WindowsFormsHost host)
        {
            try
            {
                var control = host.Child;
                if (control == null || control.Width <= 0 || control.Height <= 0) return null;
                using var picture = new System.Drawing.Bitmap(control.Width, control.Height);
                control.DrawToBitmap(picture, new System.Drawing.Rectangle(0, 0, control.Width, control.Height));
                using var stream = new MemoryStream();
                picture.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
                stream.Position = 0;
                var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                return decoder.Frames[0];
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>Stand-in runs so the Logs chart has something to draw. Not real logs.</summary>
    internal static class StandInData
    {
        public static void Load(MainWindow window)
        {
            var plot = window.PlotManager;
            foreach (string channel in new[] { "RPM", "Throttle %", "Voltage", "Current", "PowerOut" })
                plot.SetChannelVisibility(channel, true);
            plot.SetReadoutChannels(new[] { "RPM", "Throttle %", "Voltage", "Current" });

            var runs = new Dictionary<int, RunData>();
            for (int slot = 1; slot <= 2; slot++)
            {
                runs[slot] = MakeRun(slot);
                plot.SetRun(slot, runs[slot]);
                window.SetSlotLoadedUI(slot, $@"C:\Logs\Run {slot}.csv", true);
            }
            plot.PlotRuns(runs);
        }

        internal static RunData MakeRun(int slot)
        {
            var run = new RunData { FileName = $"Run {slot}.csv" };
            double lag = slot == 1 ? 0 : 0.04;
            for (double t = -0.5; t <= 2.5; t += 0.01)
            {
                double x = Math.Max(0, t - lag);
                double ramp = Math.Min(1, x / 0.6);
                run.DataPoints.Add(new DataPoint
                {
                    Time = t,
                    Throttle = 1.5 + 0.5 * ramp,
                    ThrottlePercent = 100 * ramp,
                    PowerOut = 90 * ramp,
                    Voltage = 8.2 - 0.9 * ramp + 0.2 * Math.Min(1, Math.Max(0, x - 0.6)),
                    Current = 700 * ramp,
                    Speed = 24000 * (1 - Math.Exp(-3 * x)),
                    Ripple = 1.5 * ramp,
                    Temperature = 40 + 8 * Math.Min(1, x),
                    MotorTemp = 45 + 5 * Math.Min(1, x),
                    MotorTiming = 20,
                    Acceleration = 5 * Math.Exp(-2 * x),
                });
            }
            return run;
        }
    }
}
