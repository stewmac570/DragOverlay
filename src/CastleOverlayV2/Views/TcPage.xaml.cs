using CastleOverlayV2.Controls;
using System.Windows.Controls;

namespace CastleOverlayV2.Views
{
    /// <summary>The TC page: curve builder, editor and logger controls.</summary>
    public partial class TcPage : UserControl
    {
        public TcPage()
        {
            InitializeComponent();
        }

        internal void Attach(TcPanel tcPanel) => Body.Children.Add(tcPanel);
    }
}
