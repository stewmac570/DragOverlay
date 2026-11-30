using CastleOverlayV2.Controls;
using System;
using System.Windows;
using System.Windows.Controls;

namespace CastleOverlayV2.Views
{
    /// <summary>The Logs page: run strip, channel list, alignment bar and the chart.</summary>
    public partial class LogsPage : UserControl
    {
        private ChannelDrawer? _drawer;

        public LogsPage()
        {
            InitializeComponent();
        }

        /// <summary>Places the hosted WinForms controls and the native chart.</summary>
        internal void Attach(RunStrip runStrip, ChannelDrawer drawer, AlignmentBar alignmentBar, FrameworkElement chartHost)
        {
            _drawer = drawer;

            RunStripHost.Child = runStrip;
            RunStripHost.Height = HostedControl.ToDips(this, runStrip.Height);

            // The channel list resizes itself (collapse, drag grip): the host follows its width.
            var holder = new System.Windows.Forms.Panel { Dock = System.Windows.Forms.DockStyle.Fill };
            holder.Controls.Add(drawer);
            DrawerHost.Child = holder;
            DrawerHost.Width = HostedControl.ToDips(this, drawer.Width);
            drawer.SizeChanged += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
                DrawerHost.Width = HostedControl.ToDips(this, drawer.Width)));
            // The grip limits the list to what is left of the page; tell it the page's width.
            drawer.AvailableWidthPixels = () => (int)(ActualWidth * VisualTreeHelperDpi());

            AlignmentHost.Child = alignmentBar;
            AlignmentHost.Height = HostedControl.ToDips(this, alignmentBar.Height);

            ChartCard.Child = chartHost;
        }

        /// <summary>Shows or hides the alignment bar above the chart.</summary>
        internal void SetAlignmentBarVisible(bool visible) =>
            AlignmentHost.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

        private double VisualTreeHelperDpi() => System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX;
    }
}
