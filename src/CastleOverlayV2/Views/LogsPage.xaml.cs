using System.Windows;
using System.Windows.Controls;

namespace CastleOverlayV2.Views
{
    /// <summary>The Logs page: run strip, alignment bar, channel list, the chart and the status strip.</summary>
    public partial class LogsPage : UserControl
    {
        public LogsPage()
        {
            InitializeComponent();
        }

        internal RunStrip RunStrip => RunStripView;
        internal AlignmentBar AlignmentBar => AlignmentBarView;

        /// <summary>Places the channel list and the native chart.</summary>
        internal void Attach(ChannelList channelList, FrameworkElement chartHost)
        {
            ListHost.Content = channelList;
            ChartCard.Child = chartHost;
        }

        /// <summary>The loaded-runs line in the status strip.</summary>
        internal void SetStatus(string text) =>
            StatusLeft.Text = string.IsNullOrWhiteSpace(text) ? "No logs loaded" : text;
    }
}
