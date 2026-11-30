using CastleOverlayV2.Controls;
using System.Windows.Controls;

namespace CastleOverlayV2.Views
{
    /// <summary>The Tune page: side by side tune comparison.</summary>
    public partial class TunePage : UserControl
    {
        public TunePage()
        {
            InitializeComponent();
        }

        internal void Attach(TunePanel tunePanel) => Body.Children.Add(tunePanel);
    }
}
