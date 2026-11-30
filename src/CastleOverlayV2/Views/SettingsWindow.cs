using CastleOverlayV2.Services;
using StewMac.Theme;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace CastleOverlayV2.Views
{
    /// <summary>
    /// Settings: default open folders, the car, voltage smoothing, light or dark, and the Big logger's WiFi.
    /// Nothing is kept until OK. Cancel (or the close box) throws the edits away, and puts the light or dark
    /// mode back, because the mode is shown live while the window is open.
    /// </summary>
    public sealed class SettingsWindow : BrandWindow
    {
        private readonly ConfigService _configService;
        private readonly TextBox _castleDir = FolderBox("Castle log folder");
        private readonly TextBox _raceboxDir = FolderBox("GPS log folder");
        private readonly TextBox _tuneDir = FolderBox("Tune folder");
        private readonly TextBox _dataLogDir = FolderBox("Data log folder");
        private readonly TextBox _frontDiameter = NumberBox();
        private readonly TextBox _rearDiameter = NumberBox();
        private readonly TextBox _pinion = NumberBox();
        private readonly TextBox _spur = NumberBox();
        private readonly TextBox _ratio = NumberBox();
        private readonly TextBox _fdr = NumberBox();
        private readonly CheckBox _smoothing = Ui.Styled<CheckBox>("BrandCheck");
        private readonly TextBox _smoothingWindow = NumberBox();
        private readonly RadioButton _follow = Ui.Styled<RadioButton>("BrandRadio");
        private readonly RadioButton _light = Ui.Styled<RadioButton>("BrandRadio");
        private readonly RadioButton _dark = Ui.Styled<RadioButton>("BrandRadio");
        private readonly ThemeMode _modeOnOpen;
        private readonly Button _ok;
        private readonly Button _cancel;
        private bool _loading = true;
        private bool _saved;
        private bool _applying;

        internal LoggerWifiCard Wifi { get; } = new();

        /// <param name="findLogger">False in the preview, where no logger is looked for.</param>
        public SettingsWindow(ConfigService configService, Window? owner, bool findLogger = true)
        {
            _configService = configService;
            _modeOnOpen = ThemeService.Mode;
            Title = "Settings";
            Width = 1200;
            SizeToContent = SizeToContent.Height;
            MaxHeight = LaptopHeight;
            Ui.Prepare(this, owner);
            Header.Title = "Settings";
            Header.Identity = "DragOverlay";

            Body = BuildBody();
            Footer.Status = @"Saved for you only, in %AppData%\Roaming\DragOverlay";
            _cancel = Ui.Button("PlainButton", "Cancel");
            _cancel.IsCancel = true;
            _cancel.Click += (_, _) => DialogResult = false;
            _ok = Ui.Button("PrimaryButton", "OK");
            _ok.IsDefault = true;
            _ok.Click += async (_, _) => await OkAsync();
            Footer.AddButton(_cancel);
            Footer.AddButton(_ok);

            LoadFromConfig();
            _loading = false;

            Closed += (_, _) =>
            {
                Wifi.Dispose();
                if (!_saved) ThemeService.SetMode(_modeOnOpen);
            };
            if (findLogger)
                ContentRendered += async (_, _) => await Wifi.ConnectAsync();
        }

        private const double LaptopHeight = 672;

        // ------------------------------------------------------------------ layout

        private FrameworkElement BuildBody()
        {
            var grid = new Grid { Margin = new Thickness(24, 12, 24, 12) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var left = new StackPanel();
            left.Children.Add(Card("Default open folders", BuildFolders()));
            left.Children.Add(Card("Car", BuildCar()));
            left.Children.Add(Card("Voltage smoothing", BuildSmoothing()));
            var right = new StackPanel();
            Wifi.Margin = new Thickness(0, 0, 0, 12);
            right.Children.Add(Wifi);
            right.Children.Add(Card("Appearance", BuildAppearance()));
            Grid.SetColumn(right, 2);
            grid.Children.Add(left);
            grid.Children.Add(right);
            return grid;
        }

        private static Border Card(string heading, UIElement content)
        {
            var card = Ui.Styled<Border>("CardCompact");
            card.Margin = new Thickness(0, 0, 0, 12);
            var stack = new StackPanel();
            var title = Ui.Text("SectionHeadingText", heading);
            title.Margin = new Thickness(0, 0, 0, 6);
            stack.Children.Add(title);
            stack.Children.Add(content);
            card.Child = stack;
            return card;
        }

        private UIElement BuildFolders()
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var rows = new (string Label, TextBox Box)[]
            {
                ("Castle log folder", _castleDir), ("GPS log folder", _raceboxDir),
                ("Tune folder", _tuneDir), ("Data log folder", _dataLogDir),
            };
            for (int i = 0; i < rows.Length; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var label = Ui.Text("FieldLabel", rows[i].Label);
                label.VerticalAlignment = VerticalAlignment.Center;
                label.Margin = new Thickness(0, 0, 12, 5);
                Ui.LabelFor(rows[i].Box, label);
                var box = rows[i].Box;
                box.Margin = new Thickness(0, 0, 8, 5);
                var browse = Ui.Button("ToolButton", "Browse…", "Browse for " + rows[i].Label);
                browse.Margin = new Thickness(0, 0, 0, 5);
                browse.Click += (_, _) => Browse(box);
                Grid.SetRow(label, i);
                Grid.SetRow(box, i);
                Grid.SetColumn(box, 1);
                Grid.SetRow(browse, i);
                Grid.SetColumn(browse, 2);
                grid.Children.Add(label);
                grid.Children.Add(box);
                grid.Children.Add(browse);
            }
            return grid;
        }

        private void Browse(TextBox box)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Choose a folder" };
            if (!string.IsNullOrWhiteSpace(box.Text) && Directory.Exists(box.Text))
                dialog.InitialDirectory = box.Text;
            if (dialog.ShowDialog(this) == true)
                box.Text = dialog.FolderName;
        }

        private UIElement BuildCar()
        {
            // Two pairs per row: label, field, label, field.
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _fdr.IsReadOnly = true;
            // FDR = (spur / pinion) x transmission ratio, worked out as the user types.
            foreach (var box in new[] { _pinion, _spur, _ratio })
                box.TextChanged += (_, _) => UpdateFinalDriveRatio();
            var rows = new[]
            {
                (("Front wheel diameter (mm)", _frontDiameter), ("Rear wheel diameter (mm)", _rearDiameter)),
                (("Pinion (teeth)", _pinion), ("Spur (teeth)", _spur)),
                (("Transmission ratio", _ratio), ("FDR", _fdr)),
            };
            for (int i = 0; i < rows.Length; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                AddPair(grid, i, 0, rows[i].Item1.Item1, rows[i].Item1.Item2, rightMargin: 16);
                AddPair(grid, i, 2, rows[i].Item2.Item1, rows[i].Item2.Item2, rightMargin: 0);
            }
            return grid;
        }

        private static void AddPair(Grid grid, int row, int column, string text, TextBox box, double rightMargin)
        {
            var label = Ui.Text("FieldLabel", text);
            label.VerticalAlignment = VerticalAlignment.Center;
            label.Margin = new Thickness(0, 0, 10, 5);
            Ui.LabelFor(box, label);
            box.Margin = new Thickness(0, 0, rightMargin, 5);
            Grid.SetRow(label, row);
            Grid.SetColumn(label, column);
            Grid.SetRow(box, row);
            Grid.SetColumn(box, column + 1);
            grid.Children.Add(label);
            grid.Children.Add(box);
        }

        private UIElement BuildSmoothing()
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _smoothing.Content = "Smooth voltage trace";
            _smoothing.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(_smoothing, "Smooth voltage trace");
            var label = Ui.Text("FieldLabel", "Window:");
            label.VerticalAlignment = VerticalAlignment.Center;
            label.Margin = new Thickness(16, 0, 8, 0);
            Ui.LabelFor(_smoothingWindow, label);
            _smoothingWindow.MinWidth = 56;
            var hint = Ui.Text("HintText", "An odd number from 3 to 15.");
            hint.VerticalAlignment = VerticalAlignment.Center;
            hint.Margin = new Thickness(12, 0, 0, 0);
            Grid.SetColumn(label, 1);
            Grid.SetColumn(_smoothingWindow, 2);
            Grid.SetColumn(hint, 3);
            row.Children.Add(_smoothing);
            row.Children.Add(label);
            row.Children.Add(_smoothingWindow);
            row.Children.Add(hint);
            return row;
        }

        private UIElement BuildAppearance()
        {
            var stack = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var (button, text) in new[] { (_follow, "Follow Windows"), (_light, "Light"), (_dark, "Dark") })
            {
                button.Content = text;
                button.GroupName = "AppearanceMode";
                button.Margin = new Thickness(0, 0, 20, 0);
                AutomationProperties.SetName(button, text);
                button.Checked += (_, _) => ModeChosen();
                stack.Children.Add(button);
            }
            return stack;
        }

        private static TextBox FolderBox(string name)
        {
            var box = Ui.Styled<TextBox>("FieldBox");
            box.IsReadOnly = true;
            box.Tag = "No folder chosen";
            AutomationProperties.SetName(box, name);
            return box;
        }

        private static TextBox NumberBox()
        {
            var box = Ui.Styled<TextBox>("FieldBox");
            box.HorizontalContentAlignment = HorizontalAlignment.Right;
            return box;
        }

        // ------------------------------------------------------------------ light and dark

        private void ModeChosen()
        {
            if (_loading) return;
            ThemeService.SetMode(ChosenMode());
        }

        private ThemeMode ChosenMode() =>
            _light.IsChecked == true ? ThemeMode.Light : _dark.IsChecked == true ? ThemeMode.Dark : ThemeMode.FollowWindows;

        // ------------------------------------------------------------------ config in and out

        private void LoadFromConfig()
        {
            var c = _configService.Config;
            _castleDir.Text = c.CastleLogDirectory ?? "";
            _raceboxDir.Text = c.RaceBoxLogDirectory ?? "";
            _tuneDir.Text = c.TuneDirectory ?? "";
            _dataLogDir.Text = c.DataLogDirectory ?? "";
            double tyreDiameter = double.IsFinite(c.FrontTyreDiameterMm) && c.FrontTyreDiameterMm > 0
                ? c.FrontTyreDiameterMm
                : MiniLoggerLoader.DefaultTyreDiameterMm;
            _frontDiameter.Text = FormatNullable(tyreDiameter);
            _rearDiameter.Text = FormatNullable(c.RearWheelDiameterMm);
            _pinion.Text = c.PinionTeeth?.ToString(CultureInfo.InvariantCulture) ?? "";
            _spur.Text = c.SpurTeeth?.ToString(CultureInfo.InvariantCulture) ?? "";
            _ratio.Text = FormatNullable(c.TransmissionRatio);
            UpdateFinalDriveRatio();
            _smoothing.IsChecked = c.VoltageSmoothingEnabled;
            _smoothingWindow.Text = Math.Max(3, Math.Min(15, c.VoltageSmoothingWindow | 1)).ToString(CultureInfo.InvariantCulture);
            switch (ThemeService.Parse(c.ThemeMode))
            {
                case ThemeMode.Light: _light.IsChecked = true; break;
                case ThemeMode.Dark: _dark.IsChecked = true; break;
                default: _follow.IsChecked = true; break;
            }
        }

        private void UpdateFinalDriveRatio()
        {
            double? fdr = FinalDriveRatio(_pinion.Text, _spur.Text, _ratio.Text);
            _fdr.Text = fdr?.ToString("0.00", CultureInfo.InvariantCulture) ?? "";
        }

        /// <summary>(spur / pinion) x transmission ratio; a blank ratio counts as 1.0. Null until pinion and spur are set.</summary>
        public static double? FinalDriveRatio(string pinionText, string spurText, string ratioText)
        {
            if (!int.TryParse(pinionText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int pinion) || pinion <= 0 ||
                !int.TryParse(spurText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int spur) || spur <= 0)
                return null;
            double ratio = 1.0;
            if (!string.IsNullOrWhiteSpace(ratioText) &&
                (!double.TryParse(ratioText.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out ratio) ||
                 !double.IsFinite(ratio) || ratio <= 0))
                return null;
            return (double)spur / pinion * ratio;
        }

        private async System.Threading.Tasks.Task OkAsync()
        {
            if (_applying) return;
            _applying = true;
            _ok.IsEnabled = false;
            _cancel.IsEnabled = false;
            try
            {
                if (!TryReadValues(out var values)) return;

                // The logger first: if it refuses, the window stays open and nothing is saved.
                var failure = await Wifi.ApplyAsync();
                if (failure is { } f)
                {
                    StewMacMessage.Show(this, f.Title, f.Message, MessageKind.Warning, "Close");
                    return;
                }

                Save(values);
                _saved = true;
                DialogResult = true;
            }
            finally
            {
                _applying = false;
                _ok.IsEnabled = true;
                _cancel.IsEnabled = true;
            }
        }

        private sealed record Values(double FrontDiameter, double? RearDiameter, int? Pinion, int? Spur, double? Ratio);

        private bool TryReadValues(out Values values)
        {
            values = null!;
            if (!TryParsePositiveDouble(_frontDiameter.Text, "Front wheel diameter", out double? front) ||
                !TryParsePositiveDouble(_rearDiameter.Text, "Rear wheel diameter", out double? rear) ||
                !TryParsePositiveInt(_pinion.Text, "Pinion teeth", out int? pinion) ||
                !TryParsePositiveInt(_spur.Text, "Spur teeth", out int? spur) ||
                !TryParsePositiveDouble(_ratio.Text, "Transmission ratio", out double? ratio))
                return false;
            if (front is null)
            {
                ShowValidationError("Front wheel diameter must be a positive number.");
                return false;
            }
            values = new Values(front.Value, rear, pinion, spur, ratio);
            return true;
        }

        private void Save(Values v)
        {
            var c = _configService.Config;
            c.CastleLogDirectory = _castleDir.Text.Trim();
            c.RaceBoxLogDirectory = _raceboxDir.Text.Trim();
            c.TuneDirectory = _tuneDir.Text.Trim();
            c.DataLogDirectory = _dataLogDir.Text.Trim();
            c.FrontTyreDiameterMm = v.FrontDiameter;
            c.RearWheelDiameterMm = v.RearDiameter;
            c.PinionTeeth = v.Pinion;
            c.SpurTeeth = v.Spur;
            c.TransmissionRatio = v.Ratio;
            c.VoltageSmoothingEnabled = _smoothing.IsChecked == true;
            int window = int.TryParse(_smoothingWindow.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int w) ? w : 5;
            if (window % 2 == 0) window += 1; // force odd
            c.VoltageSmoothingWindow = Math.Max(3, Math.Min(15, window));
            c.ThemeMode = ThemeService.ToText(ChosenMode());
            _configService.Save();
        }

        private bool TryParsePositiveDouble(string text, string label, out double? value)
        {
            value = null;
            if (string.IsNullOrWhiteSpace(text)) return true;
            if (double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) &&
                double.IsFinite(parsed) && parsed > 0)
            {
                value = parsed;
                return true;
            }
            ShowValidationError($"{label} must be a positive number.");
            return false;
        }

        private bool TryParsePositiveInt(string text, string label, out int? value)
        {
            value = null;
            if (string.IsNullOrWhiteSpace(text)) return true;
            if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) && parsed > 0)
            {
                value = parsed;
                return true;
            }
            ShowValidationError($"{label} must be a positive whole number.");
            return false;
        }

        private void ShowValidationError(string message) =>
            StewMacMessage.Show(this, "Settings", message, MessageKind.Warning, "Close");

        private static string FormatNullable(double? value) =>
            value?.ToString("0.###", CultureInfo.InvariantCulture) ?? "";
    }
}
