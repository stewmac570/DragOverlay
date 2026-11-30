using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace StewMac.Theme;

// The header band every window opens with: the badge, a 1 px divider, the
// window title over one identity line, the pinstripe under the band, and a
// slot at the right for the Saved card.
public class BrandHeader : StackPanel
{
    readonly TextBlock _title;
    readonly TextBlock _identity;

    public BrandHeader()
    {
        Orientation = Orientation.Vertical;

        var band = Part.Styled<Border>("BrandBand");
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var logo = new Image
        {
            Source = new BitmapImage(new Uri("pack://application:,,,/Assets/stewmac-badge-128.png")),
            Height = 48,
            Margin = new Thickness(0, -6, 16, -6),
            VerticalAlignment = VerticalAlignment.Center,
        };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        Grid.SetColumn(logo, 0);
        row.Children.Add(logo);

        var divider = Part.Styled<Border>("BrandBandDivider");
        Grid.SetColumn(divider, 1);
        row.Children.Add(divider);

        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _title = Part.Text("BandTitleText", "");
        _identity = Part.Text("BandIdentityText", "");
        titles.Children.Add(_title);
        titles.Children.Add(_identity);
        Grid.SetColumn(titles, 2);
        row.Children.Add(titles);

        RightSlot = new ContentControl { VerticalAlignment = VerticalAlignment.Center, Focusable = false };
        Grid.SetColumn(RightSlot, 3);
        row.Children.Add(RightSlot);

        band.Child = row;
        Children.Add(band);
        Children.Add(Part.Styled<Border>("LeadRule"));
    }

    public string Title
    {
        get => _title.Text;
        set => _title.Text = value ?? "";
    }

    public string Identity
    {
        get => _identity.Text;
        set => _identity.Text = value ?? "";
    }

    // The right end of the band, where the Saved card goes.
    public ContentControl RightSlot { get; }

    // Joins identity parts with a middle dot and leaves empty parts out, so
    // a missing value never shows as a dash.
    public static string JoinIdentity(params string[] parts) =>
        string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
}
