using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace CastleOverlayV2.Views
{
    /// <summary>
    /// The strip of one chip per slot above the Logs page. An empty slot shows a Load button; a loaded
    /// slot shows a chip: eye toggle, source tag, the file name and a delete mark. Click the name to
    /// arm the run for alignment.
    /// Slot map: 1..3 Castle (ESC), 4..6 GPS (RaceBox), 7..9 data logs (Mini Logger).
    /// </summary>
    public partial class RunStrip : UserControl
    {
        public event Action<int>? LoadRequested;   // slot 1..9
        public event Action<int>? ToggleRequested; // slot 1..9
        public event Action<int>? DeleteRequested; // slot 1..9
        public event Action<int>? ArmRequested;    // slot 1..9 (click on the chip name)

        private readonly SlotChip[] _chips = new SlotChip[10]; // index 1..9

        public RunStrip()
        {
            InitializeComponent();
            for (int slot = 1; slot <= 9; slot++)
            {
                int captured = slot;
                bool isCastle = slot <= 3;
                string emptyLabel = isCastle ? $"Load Castle {slot}"
                    : slot <= 6 ? $"Load GPS {slot - 3}"
                    : $"Load Data Log {slot - 6}";
                var chip = new SlotChip(emptyLabel, isCastle ? "ESC" : "GPS");
                chip.LoadClicked += () => LoadRequested?.Invoke(captured);
                chip.ToggleClicked += () => ToggleRequested?.Invoke(captured);
                chip.DeleteClicked += () => DeleteRequested?.Invoke(captured);
                chip.BodyClicked += () => ArmRequested?.Invoke(captured);
                _chips[slot] = chip;
                Chips.Children.Add(chip);
            }
        }

        public void SetSlotEmpty(int slot) => _chips[slot].SetEmpty();

        public void SetSlotLoaded(int slot, string fullPath, bool isVisible, string? sourceTag = null) =>
            _chips[slot].SetLoaded(fullPath, isVisible, sourceTag);

        public void SetSlotToggleState(int slot, bool isVisible) => _chips[slot].SetToggleState(isVisible);

        public void SetSlotArmed(int slot, bool armed) => _chips[slot].SetArmed(armed);

        /// <summary>One slot: the Load button when empty, the chip when loaded.</summary>
        private sealed class SlotChip : Grid
        {
            public event Action? LoadClicked;
            public event Action? ToggleClicked;
            public event Action? DeleteClicked;
            public event Action? BodyClicked;

            private readonly Button _load;
            private readonly Border _chip;
            private readonly Button _eye;
            private readonly TextBlock _tag;
            private readonly TextBlock _name;
            private readonly Button _body;
            private readonly Button _delete;
            private readonly string _defaultTag;
            private string _fileName = "";
            private bool _visible = true;
            private bool _armed;

            public SlotChip(string emptyLabel, string sourceTag)
            {
                _defaultTag = sourceTag;
                Margin = new Thickness(3, 2, 3, 2);

                _load = new Button { Content = emptyLabel };
                _load.SetResourceReference(StyleProperty, "DoLoadChip");
                AutomationProperties.SetName(_load, emptyLabel);
                _load.Click += (_, _) => LoadClicked?.Invoke();
                Children.Add(_load);

                _eye = new Button { Content = "●" };
                _eye.SetResourceReference(StyleProperty, "DoChipButton");
                _eye.Click += (_, _) => ToggleClicked?.Invoke();

                _tag = new TextBlock { Text = sourceTag, FontWeight = FontWeights.Bold, FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
                _tag.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
                // A long name wraps onto a second line instead of being cut off.
                _name = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = 11.5, MaxWidth = 300 };

                var bodyContent = new StackPanel { Orientation = Orientation.Horizontal };
                bodyContent.Children.Add(_tag);
                bodyContent.Children.Add(_name);
                _body = new Button { Content = bodyContent };
                _body.SetResourceReference(StyleProperty, "DoChipButton");
                _body.Click += (_, _) => BodyClicked?.Invoke();

                _delete = new Button { Content = "×", FontSize = 14 };
                _delete.SetResourceReference(StyleProperty, "DoChipButton");
                _delete.SetResourceReference(Control.ForegroundProperty, "TextTertiaryBrush");
                _delete.Click += (_, _) => DeleteClicked?.Invoke();

                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(_eye);
                row.Children.Add(_body);
                row.Children.Add(_delete);

                _chip = new Border
                {
                    CornerRadius = new CornerRadius(4),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(2, 0, 2, 0),
                    Child = row,
                    Visibility = Visibility.Collapsed
                };
                Children.Add(_chip);
                UpdateAppearance();
            }

            public void SetEmpty()
            {
                _fileName = "";
                _visible = true;
                _armed = false;
                _chip.Visibility = Visibility.Collapsed;
                _load.Visibility = Visibility.Visible;
                _tag.Text = _defaultTag;
                UpdateAppearance();
            }

            public void SetLoaded(string fullPath, bool isVisible, string? sourceTag)
            {
                _fileName = Path.GetFileName(fullPath) ?? "";
                _visible = isVisible;
                _tag.Text = sourceTag ?? _defaultTag;
                _name.Text = _fileName;
                _body.ToolTip = fullPath;
                _chip.Visibility = Visibility.Visible;
                _load.Visibility = Visibility.Collapsed;
                UpdateAppearance();
            }

            public void SetToggleState(bool isVisible)
            {
                _visible = isVisible;
                UpdateAppearance();
            }

            public void SetArmed(bool armed)
            {
                _armed = armed;
                UpdateAppearance();
            }

            private void UpdateAppearance()
            {
                _eye.Content = _visible ? "●" : "○";
                _eye.SetResourceReference(Control.ForegroundProperty, _visible ? "MainBrush" : "TextDisabledBrush");
                _name.SetResourceReference(TextBlock.ForegroundProperty, _visible ? "TextPrimaryBrush" : "TextDisabledBrush");
                _chip.SetResourceReference(Border.BackgroundProperty, _armed ? "MainTintBrush" : "PanelMutedBrush");
                _chip.SetResourceReference(Border.BorderBrushProperty, _armed ? "AccentBrush" : "FieldBorderBrush");
                string who = $"{_tag.Text} {_fileName}";
                AutomationProperties.SetName(_eye, _visible ? $"Hide {who} on the chart" : $"Show {who} on the chart");
                AutomationProperties.SetName(_body, _armed ? $"{who}, armed for alignment. Click to leave alignment" : $"{who}. Click to align this run");
                AutomationProperties.SetName(_delete, $"Remove {who}");
                _eye.ToolTip = _visible ? "Hide this run on the chart" : "Show this run on the chart";
                _delete.ToolTip = "Remove this run";
            }
        }
    }
}
