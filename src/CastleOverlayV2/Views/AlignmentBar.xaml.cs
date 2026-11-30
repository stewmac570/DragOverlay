using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace CastleOverlayV2.Views
{
    /// <summary>Transient bar shown while a run is armed for time alignment.</summary>
    public partial class AlignmentBar : UserControl
    {
        public event Action? AutoRequested;
        public event Action<int>? FineNudgeRequested;
        public event Action<int>? CoarseNudgeRequested;
        public event Action? ResetRequested;
        public event Action? CloseRequested;

        public AlignmentBar()
        {
            InitializeComponent();
            AutomationProperties.SetName(AutoButton, "Auto-align launch to zero");
            AutomationProperties.SetName(CoarseLeft, "Coarse nudge left");
            AutomationProperties.SetName(FineLeft, "Fine nudge left");
            AutomationProperties.SetName(FineRight, "Fine nudge right");
            AutomationProperties.SetName(CoarseRight, "Coarse nudge right");
            AutomationProperties.SetName(ResetButton, "Reset offset to zero");
            AutomationProperties.SetName(CloseButton, "Disarm alignment");
            SetOffset(0);
        }

        public void ShowFor(string fileName, double offsetMs)
        {
            TitleText.Text = $"aligning: {fileName}";
            SetOffset(offsetMs);
            Visibility = Visibility.Visible;
        }

        public void SetOffset(double offsetMs)
        {
            double seconds = offsetMs / 1000.0;
            OffsetText.Text = $"offset {seconds:+0.000;-0.000;0.000}s";
        }

        public void HideBar() => Visibility = Visibility.Collapsed;

        private void Auto_Click(object sender, RoutedEventArgs e) => AutoRequested?.Invoke();
        private void CoarseLeft_Click(object sender, RoutedEventArgs e) => CoarseNudgeRequested?.Invoke(-1);
        private void FineLeft_Click(object sender, RoutedEventArgs e) => FineNudgeRequested?.Invoke(-1);
        private void FineRight_Click(object sender, RoutedEventArgs e) => FineNudgeRequested?.Invoke(+1);
        private void CoarseRight_Click(object sender, RoutedEventArgs e) => CoarseNudgeRequested?.Invoke(+1);
        private void Reset_Click(object sender, RoutedEventArgs e) => ResetRequested?.Invoke();
        private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();
    }
}
