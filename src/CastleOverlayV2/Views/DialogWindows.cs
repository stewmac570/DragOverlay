using CastleOverlayV2.Services;
using StewMac.Theme;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace CastleOverlayV2.Views
{
    /// <summary>Small builders shared by the settings and dialog windows. Everything comes from the theme by key.</summary>
    internal static class Ui
    {
        public static T Styled<T>(string key) where T : FrameworkElement, new()
        {
            var element = new T();
            element.SetResourceReference(FrameworkElement.StyleProperty, key);
            return element;
        }

        public static TextBlock Text(string style, string text, bool wrap = false)
        {
            var block = Styled<TextBlock>(style);
            block.Text = text;
            if (wrap) block.TextWrapping = TextWrapping.Wrap;
            return block;
        }

        public static Button Button(string style, string text, string? name = null)
        {
            var button = Styled<Button>(style);
            button.Content = text;
            AutomationProperties.SetName(button, name ?? text);
            return button;
        }

        /// <summary>Names a field for a screen reader by pointing it at its visible label.</summary>
        public static void LabelFor(Control field, TextBlock label) => AutomationProperties.SetLabeledBy(field, label);

        /// <summary>A window that is on the theme: title bar follows the mode, sits on its owner, not in the taskbar.</summary>
        public static void Prepare(Window window, Window? owner)
        {
            window.ShowInTaskbar = false;
            window.ResizeMode = ResizeMode.NoResize;
            if (owner != null)
            {
                window.Owner = owner;
                window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else
            {
                window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
            ThemeService.Register(window);
        }

        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
        private const int GwlStyle = -16;
        private const int WsSysMenu = 0x80000;

        /// <summary>Removes the close box, for a window that closes itself when its job is done.</summary>
        public static void HideCloseBox(Window window)
        {
            window.SourceInitialized += (_, _) =>
            {
                IntPtr handle = new WindowInteropHelper(window).Handle;
                SetWindowLong(handle, GwlStyle, GetWindowLong(handle, GwlStyle) & ~WsSysMenu);
            };
        }

        /// <summary>The body of a window with no header band: the page colour, with padding inside it.</summary>
        public static Border Page(UIElement child, Thickness padding)
        {
            var page = new Border { Padding = padding, Child = child };
            page.SetResourceReference(Border.BackgroundProperty, "PageBackgroundBrush");
            return page;
        }

        /// <summary>Lets the window paint before the caller carries on with work on the UI thread.</summary>
        public static void PaintNow(Window window)
        {
            window.UpdateLayout();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
        }
    }

    /// <summary>
    /// The small transient window with no buttons: "Looking for the logger…", "Connecting to the Castle Link…".
    /// Pattern H: a title, one line saying what is happening, no header band.
    /// </summary>
    internal sealed class LookingWindow : Window
    {
        private bool _allowClose;

        public LookingWindow(string heading, string message, Window? owner)
        {
            Title = "DragOverlay";
            SizeToContent = SizeToContent.Height;
            Width = 400;
            WindowStyle = WindowStyle.ToolWindow;
            this.SetResourceReference(BackgroundProperty, "PageBackgroundBrush");
            Ui.Prepare(this, owner);
            Ui.HideCloseBox(this);

            var body = new StackPanel();
            var title = Ui.Text("SectionHeadingText", heading);
            title.HorizontalAlignment = HorizontalAlignment.Center;
            title.Margin = new Thickness(0, 0, 0, 10);
            var line = Ui.Text("TableCellText", message, wrap: true);
            line.HorizontalAlignment = HorizontalAlignment.Center;
            line.TextAlignment = TextAlignment.Center;
            body.Children.Add(title);
            body.Children.Add(line);
            Content = Ui.Page(body, new Thickness(24, 20, 24, 24));
            AutomationProperties.SetName(this, heading);
            Closing += (_, e) => { if (!_allowClose) e.Cancel = true; };
        }

        /// <summary>Closes it. The window has no close box, so only the app closes it.</summary>
        public void Finish()
        {
            _allowClose = true;
            Close();
        }
    }

    /// <summary>
    /// A list of things to tick, Cancel and one gold button: the Mini Logger and Big logger runs, and the
    /// Castle ESC sessions. Items are described by their own text; ticked ones come back as indexes.
    /// </summary>
    internal sealed class PickListWindow : BrandWindow
    {
        private readonly List<CheckBox> _boxes = new();

        public PickListWindow(string title, string identity, IReadOnlyList<string> items, Func<int, bool> startsTicked,
            string acceptLabel, Window? owner)
        {
            Title = "DragOverlay";
            SizeToContent = SizeToContent.WidthAndHeight;
            MaxHeight = 560;
            Ui.Prepare(this, owner);
            Header.Title = title;
            Header.Identity = identity;

            var list = new StackPanel();
            for (int i = 0; i < items.Count; i++)
            {
                var box = Ui.Styled<CheckBox>("BrandCheck");
                box.Content = items[i];
                box.IsChecked = startsTicked(i);
                box.Margin = new Thickness(0, 5, 0, 5);
                AutomationProperties.SetName(box, items[i]);
                _boxes.Add(box);
                list.Children.Add(box);
            }
            var scroller = new ScrollViewer
            {
                Content = list,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                MaxHeight = 320,
            };
            var card = Ui.Styled<Border>("CardCompact");
            card.Child = scroller;
            card.Margin = new Thickness(20, 14, 20, 14);
            card.MinWidth = 350;
            Body = card;

            var cancel = Ui.Button("PlainButton", "Cancel");
            cancel.IsCancel = true;
            cancel.Click += (_, _) => DialogResult = false;
            var accept = Ui.Button("PrimaryButton", acceptLabel);
            accept.IsDefault = true;
            accept.Click += (_, _) => DialogResult = true;
            Footer.AddButton(cancel);
            Footer.AddButton(accept);
        }

        public IReadOnlyList<int> TickedIndexes =>
            _boxes.Select((box, index) => (box, index)).Where(p => p.box.IsChecked == true).Select(p => p.index).ToList();
    }

    /// <summary>The "Download from the logger" progress window: what it is doing, a drawn bar and Cancel.</summary>
    internal sealed class DownloadWindow : Window, IMiniLoggerDownloadSession
    {
        private readonly TextBlock _runLabel;
        private readonly TextBlock _amountLabel;
        private readonly ColumnDefinition _fill = new() { Width = new GridLength(0, GridUnitType.Star) };
        private readonly ColumnDefinition _rest = new() { Width = new GridLength(1, GridUnitType.Star) };
        private readonly Button _cancel;
        private readonly CancellationTokenSource _cancellation = new();
        private bool _allowClose;

        public DownloadWindow(int runCount, string loggerName, Window? owner)
        {
            Title = "DragOverlay";
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStyle = WindowStyle.ToolWindow;
            this.SetResourceReference(BackgroundProperty, "PageBackgroundBrush");
            Ui.Prepare(this, owner);
            Ui.HideCloseBox(this);

            var body = new StackPanel { MinWidth = 390 };
            body.Children.Add(Ui.Text("SectionHeadingText", $"Download from {loggerName}"));
            ((TextBlock)body.Children[0]).Margin = new Thickness(0, 0, 0, 12);

            _runLabel = Ui.Text("TableCellText", $"Preparing {runCount} run{(runCount == 1 ? "" : "s")}…");
            _amountLabel = Ui.Text("FieldLabel", " ");
            _amountLabel.Margin = new Thickness(0, 2, 0, 10);
            body.Children.Add(_runLabel);
            body.Children.Add(_amountLabel);

            var track = Ui.Styled<Border>("ProgressTrack");
            track.Height = 8;
            track.CornerRadius = new CornerRadius(4);
            var bar = new Grid();
            bar.ColumnDefinitions.Add(_fill);
            bar.ColumnDefinitions.Add(_rest);
            var fill = Ui.Styled<Border>("ProgressFill");
            fill.CornerRadius = new CornerRadius(4);
            bar.Children.Add(fill);
            track.Child = bar;
            body.Children.Add(track);

            _cancel = Ui.Button("PlainButton", "Cancel");
            _cancel.HorizontalAlignment = HorizontalAlignment.Right;
            _cancel.Margin = new Thickness(0, 14, 0, 0);
            _cancel.Click += (_, _) =>
            {
                _cancel.IsEnabled = false;
                _cancel.Content = "Cancelling…";
                _cancellation.Cancel();
            };
            body.Children.Add(_cancel);
            Content = Ui.Page(body, new Thickness(20, 18, 20, 16));
            AutomationProperties.SetName(this, $"Download from {loggerName}");
            Closing += (_, e) => { if (!_allowClose) e.Cancel = true; };
        }

        public CancellationToken CancellationToken => _cancellation.Token;

        /// <summary>Safe from any thread.</summary>
        public void Report(MiniLoggerDownloadProgress value)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(() => Report(value)));
                return;
            }
            _runLabel.Text = $"Downloading Run {value.RunNumber} · {value.RunIndex} of {value.RunCount}";
            double fraction;
            if (value.ExpectedRows > 0)
            {
                // Big logger: its summary gives the run's seconds, so count rows against seconds x 1000.
                _amountLabel.Text = $"{value.RowsReceived:N0} of about {value.ExpectedRows:N0} rows";
                fraction = Math.Clamp((double)value.RowsReceived / value.ExpectedRows, 0, 1);
            }
            else
            {
                double receivedKb = value.BytesReceived / 1024.0;
                double expectedKb = value.ExpectedBytes / 1024.0;
                _amountLabel.Text = $"{receivedKb:N0} KB of about {expectedKb:N0} KB";
                fraction = value.ExpectedBytes <= 0 ? 0 : Math.Clamp((double)value.BytesReceived / value.ExpectedBytes, 0, 1);
            }
            SetFraction(fraction);
        }

        internal void SetFraction(double fraction)
        {
            _fill.Width = new GridLength(fraction, GridUnitType.Star);
            _rest.Width = new GridLength(1 - fraction, GridUnitType.Star);
        }

        /// <summary>Preview only: shows the Cancelling state.</summary>
        internal void ShowCancelling() => _cancel.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

        public void Complete()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(Complete));
                return;
            }
            _allowClose = true;
            Close();
        }

        public void Dispose()
        {
            _allowClose = true;
            // Disposing ends the download whether or not it finished, so the window goes too.
            Dispatcher.Invoke(() =>
            {
                try { Close(); } catch (InvalidOperationException) { }
            });
            _cancellation.Dispose();
        }
    }
}
