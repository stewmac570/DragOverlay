// Preview scenes for the Tune and TC pages: one picture per state drawn in the approved mock-ups, with the
// same layout, focus and screen reader checks as the main window pictures. Stand-in data only, never real logs.
using CastleOverlayV2.Controls;
using CastleOverlayV2.Models;
using CastleOverlayV2.Services;
using StewMac.Theme;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace CastleOverlayV2.Preview
{
    internal static class TuneTcScenes
    {
        /// <summary>Draws every Tune and TC state for the current colour mode. Problems found are added to <paramref name="report"/>.</summary>
        public static void Run(string folder, bool dark, string settingsFolder, List<string> report)
        {
            string mode = dark ? "dark" : "light";
            RunPage(AppPage.Tune, folder, mode, settingsFolder, report, TuneScenes());
            RunPage(AppPage.Tc, folder, mode, settingsFolder, report, TcScenes());
            RunWindows(folder, mode, report);
        }

        private sealed record Scene(string Name, Action<MainWindow> Setup, Action<MainWindow>? Decorate = null);

        // ------------------------------------------------------------
        // The main window on one page, through its states
        // ------------------------------------------------------------

        private static void RunPage(AppPage page, string folder, string mode, string settingsFolder,
            List<string> report, IEnumerable<Scene> scenes)
        {
            var window = new MainWindow(new ConfigService(Path.Combine(settingsFolder, page.ToString())));
            try
            {
                window.SelectPage(page);
                window.ShowActivated = false;
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Left = -10000;
                window.Show();
                PreviewRunner.Settle(window);

                foreach (var scene in scenes)
                {
                    string label = $"{scene.Name}-{mode}";
                    scene.Setup(window);
                    PreviewRunner.Settle(window);
                    CheckAndShoot(window, label, folder, report, scene.Decorate);
                }
            }
            finally
            {
                window.Close();
            }
        }

        private static void CheckAndShoot(MainWindow window, string label, string folder, List<string> report, Action<MainWindow>? decorate)
        {
            var root = (FrameworkElement)window.Content;
                        foreach (var problem in LayoutCheck.FindClipped(root)) report.Add($"{label}: {problem}");
            if (LayoutCheck.TooBigForLaptop(window) is string big) report.Add($"{label}: {big}");
            foreach (var problem in LayoutCheck.CheckAtSizes(window)) report.Add($"{label}: {problem}");
            foreach (var problem in AccessibilityCheck.FindUnnamed(root)) report.Add($"{label}: {problem}");
            PreviewRunner.Settle(window);

            if (Environment.GetEnvironmentVariable("STEWMAC_SKIP_FOCUS") != "1")
            {
                string focusFolder = Path.Combine(Path.GetTempPath(), "stewmac-focus");
                Directory.CreateDirectory(focusFolder);
                foreach (var problem in FocusCheck.Run(window, focusFolder, label + "-")) report.Add(problem);
            }

            // The focus check scrolls the table to reach each control: put it back at the top for the picture.
            window.TunePanel.PreviewScrollTop();
            PreviewRunner.Settle(window);

            // Anything that only shows while the mouse is on the chart goes on after the checks.
            if (decorate != null)
            {
                decorate(window);
                PreviewRunner.Settle(window);
            }
            PreviewRunner.Shot(root, Path.Combine(folder, label + ".png"));
            if (decorate != null) window.TcPanel.PreviewHideCursor();
        }

        // ------------------------------------------------------------
        // Tune states
        // ------------------------------------------------------------

        private static IEnumerable<Scene> TuneScenes()
        {
            yield return new Scene("tune-empty", w => w.TunePanel.SetRuns(Array.Empty<TuneRunColumn>()));
            yield return new Scene("tune-three-runs", w => w.TunePanel.SetRuns(ThreeRuns(missingTune: false)));
            yield return new Scene("tune-differences", w =>
            {
                w.TunePanel.PreviewGroupOpen("Brake", true);
                w.TunePanel.PreviewOnlyDifferences(true);
            });
            yield return new Scene("tune-missing-tune", w =>
            {
                w.TunePanel.PreviewOnlyDifferences(false);
                w.TunePanel.PreviewGroupOpen("Brake", false);
                w.TunePanel.SetRuns(ThreeRuns(missingTune: true));
            });
        }

        private static IReadOnlyList<TuneRunColumn> ThreeRuns(bool missingTune) => new[]
        {
            new TuneRunColumn(1, "Castle 2026-11-28 run 1.csv",
                MakeTune("yeti tune.dat", boostOn: false, reverse: "Without Reverse", boostMode: "RPM Based Boost", radioMode: 3, lowSpeed: 60)),
            new TuneRunColumn(2, "Castle 2026-11-28 run 2.csv",
                missingTune ? null : MakeTune("throttle percentage.dat", boostOn: true, reverse: "With Reverse", boostMode: "Throttle Percentage Based Boost", radioMode: 1, lowSpeed: 0)),
            new TuneRunColumn(3, "Castle 2026-11-28 run 3.csv",
                MakeTune("boost by rpm.dat", boostOn: true, reverse: "Without Reverse", boostMode: "RPM Based Boost", radioMode: 3, lowSpeed: 50)),
        };

        private static TuneSettings MakeTune(string file, bool boostOn, string reverse, string boostMode, int radioMode, double lowSpeed)
        {
            var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Boost Mode Enable"] = boostOn ? "YES" : "NO",
                ["Boost Timing Mode"] = boostMode,
                ["Boost Timing Amount"] = "5 deg",
                ["Boost RPM Activation Range - Start RPM"] = "20000 RPM",
                ["Boost RPM Activation Range - End RPM"] = "25000 RPM",
                ["Boost Throttle Activation Range - Start RPM"] = "100%",
                ["Boost Throttle Activation Range - End RPM"] = "100%",
                ["Turbo Enable"] = "NO",
                ["Max Power"] = "100%",
                ["Punch Control"] = "10",
                ["Drag Brake"] = "0%",
                ["Reverse Type"] = reverse,
                ["Device Name"] = "Edge Lite",
                ["Current Firmware"] = "1.58",
                ["Motor Direction"] = "Normal",
                ["Cutoff Voltage"] = "Off",
            };
            var tune = new TuneSettings
            {
                SourceFileName = file,
                BoostEnabled = boostOn,
                BoostModeEnableText = boostOn ? "YES" : "NO",
                Fields = fields,
            };
            tune.Radio.Mode = radioMode;
            tune.Radio.ThrottleSpeedMode = $"Mode {radioMode}";
            if (radioMode == 1) tune.Radio.AllTurnPercent = lowSpeed; else tune.Radio.LowTurnPercent = lowSpeed;
            for (int i = 0; i <= 10; i++)
            {
                double x = i * 10;
                tune.ThrottleCurve.Add(new TuneCurvePoint(x, x));
                tune.BoostByThrottleCurve.Add(new TuneCurvePoint(x, Math.Min(100, Math.Max(0, (x - 40) * 1.6))));
            }
            return tune;
        }

        // ------------------------------------------------------------
        // TC states
        // ------------------------------------------------------------

        private static IEnumerable<Scene> TcScenes()
        {
            yield return new Scene("tc-empty", _ => { });
            yield return new Scene("tc-loaded", w => w.TcPanel.PreviewLoad(StandInRun()));
            yield return new Scene("tc-curve-made", w =>
            {
                w.TcPanel.PreviewInputs("2000", "2.5");
                w.TcPanel.PreviewMakeCurve();
            }, w => w.TcPanel.PreviewCursor(0.35));
            yield return new Scene("tc-reading", w => w.TcPanel.PreviewBusy(true, "Looking for the Mini Logger…"));
            yield return new Scene("tc-sending", w => w.TcPanel.PreviewBusy(true, "Sending curves to logger…"));
            yield return new Scene("tc-logger-read", w =>
            {
                w.TcPanel.PreviewBusy(false, null);
                var status = new TcLoggerStatus { IsTcLogger = true, StateText = "DISARMED", CurvePointCount = 24, SoftCurvePointCount = 18 };
                w.TcPanel.PreviewLoggerRead(status, Curve(24, 52000), Curve(18, 46000));
            }, w => w.TcPanel.PreviewCursor(0.5));
        }

        private static IReadOnlyList<TcCurvePoint> Curve(int count, int top) =>
            Enumerable.Range(0, count).Select(i => new TcCurvePoint(i * 100, 8000 + (int)((top - 8000) * Math.Sqrt(i / (double)(count - 1))))).ToList();

        private static RunData StandInRun()
        {
            var run = new RunData { FileName = "Castle 2026-11-28 run 3.csv" };
            for (double t = -1.0; t <= 6.0; t += 0.02)
            {
                double x = Math.Max(0, t);
                double ramp = Math.Min(1, x / 0.6);
                run.DataPoints.Add(new DataPoint
                {
                    Time = t,
                    Throttle = 1.5 + 0.5 * ramp,
                    ThrottlePercent = 100 * ramp,
                    PowerOut = 90 * ramp,
                    Voltage = 8.0,
                    Current = 700 * ramp,
                    Speed = 52000 * (1 - Math.Exp(-1.6 * x)),
                    Ripple = 1.5 * ramp,
                    Temperature = 40,
                    MotorTemp = 45,
                    MotorTiming = 20,
                    Acceleration = 5 * Math.Exp(-2 * x),
                });
            }
            return run;
        }

        // ------------------------------------------------------------
        // Windows that are not the main window: the enlarged curve, the trim menu and the TC notices
        // ------------------------------------------------------------

        private static void RunWindows(string folder, string mode, List<string> report)
        {
            // Enlarged throttle curve, and the TC notices and trim menu, each in its own window.
            var host = new MainWindow(new ConfigService(Path.Combine(Path.GetTempPath(), "dragoverlay-preview-windows-" + Guid.NewGuid().ToString("N"))));
            try
            {
                host.ShowActivated = false;
                host.WindowStartupLocation = WindowStartupLocation.Manual;
                host.Left = -10000;
                host.Show();
                host.TunePanel.SetRuns(ThreeRuns(missingTune: false));
                host.SelectPage(AppPage.Tune);
                PreviewRunner.Settle(host);

                var popout = host.TunePanel.PreviewThrottlePopout();
                ShowAndCheck(popout, $"tune-enlarged-{mode}", folder, report);

                host.TcPanel.PreviewLoad(StandInRun());
                host.TcPanel.PreviewInputs("2000", "2.5");
                host.TcPanel.PreviewMakeCurve();
                host.SelectPage(AppPage.Tc);
                PreviewRunner.Settle(host);
                var menu = host.TcPanel.PreviewTrimMenu();
                // A menu cannot sit inside a window, so its rows are drawn in a card instead.
                var rows = new StackPanel { MinWidth = 200 };
                foreach (var item in menu.Items.Cast<object>().ToList())
                {
                    menu.Items.Remove(item);
                    rows.Children.Add((UIElement)item);
                }
                var card = new Border { Padding = new Thickness(6), Child = rows };
                card.SetResourceReference(Border.BackgroundProperty, "CardBackgroundBrush");
                var frame = new Border { Padding = new Thickness(16), Child = card };
                var menuWindow = new Window { Title = "Chart trim menu", SizeToContent = SizeToContent.WidthAndHeight, Content = frame };
                menuWindow.SetResourceReference(Window.BackgroundProperty, "PageBackgroundBrush");
                ShowAndCheck(menuWindow, $"tc-trim-menu-{mode}", folder, report);
            }
            finally
            {
                host.Close();
            }

            var dialogs = new (string Name, TcDialog Dialog)[]
            {
                ("tc-dialog-load-failed", TcDialogs.LoadFailed("This file is missing a required column: 'Power-Out'. It may not be a valid Castle ESC log.")),
                ("tc-dialog-make-failed", TcDialogs.MakeFailed("The curve end is beyond the selected run.")),
                ("tc-dialog-fix-points", TcDialogs.FixPoints("Row 3 must contain a whole time in ms and a whole RPM.")),
                ("tc-dialog-hard-first", TcDialogs.NeedHardCurve),
                ("tc-dialog-send-active", TcDialogs.SendFailed("The TC logger is ACTIVE. Curve changes are refused while a pass is running.")),
                ("tc-dialog-send-not-found", TcDialogs.SendFailed("No Mini Logger was found. Plug it in by USB and try again.")),
                ("tc-dialog-clear-confirm", TcDialogs.ClearConfirm),
                ("tc-dialog-clear-not-confirmed", TcDialogs.ClearFailed("The logger did not confirm an empty curve after clearing.")),
                ("tc-dialog-clear-not-found", TcDialogs.ClearFailed("No Mini Logger was found. Plug it in by USB and try again.")),
                ("tc-dialog-usb-safety", TcDialogs.UsbSafety),
            };
            foreach (var (name, dialog) in dialogs)
            {
                var content = StewMacMessage.BuildContent(dialog.Title, dialog.Message, dialog.Kind, dialog.Buttons, null);
                var window = new Window { Title = dialog.Title, SizeToContent = SizeToContent.WidthAndHeight, Content = content, ResizeMode = ResizeMode.CanMinimize };
                ShowAndCheck(window, $"{name}-{mode}", folder, report);
            }
        }

        private static void ShowAndCheck(Window window, string label, string folder, List<string> report)
        {
            try
            {
                ThemeService.Register(window);
                window.ShowActivated = false;
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Left = -10000;
                window.Show();
                PreviewRunner.Settle(window);
                var root = (FrameworkElement)window.Content;
                foreach (var problem in LayoutCheck.FindClipped(root)) report.Add($"{label}: {problem}");
                if (LayoutCheck.TooBigForLaptop(window) is string big) report.Add($"{label}: {big}");
                foreach (var problem in LayoutCheck.CheckAtSizes(window)) report.Add($"{label}: {problem}");
                PreviewRunner.Shot(root, Path.Combine(folder, label + ".png"));
            }
            finally
            {
                window.Close();
            }
        }
    }
}
