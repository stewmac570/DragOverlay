using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace StewMac.Theme;

// The gold card that appears at the right of the header after a file is
// written: a tick, the word Saved and the file name, Open file and Open
// folder, and a small close mark. The tooltip is the full path.
public class SavedCard : Border
{
    readonly TextBlock _fileName;
    string _path = "";

    public SavedCard()
    {
        SetResourceReference(StyleProperty, "SavedCard");
        Visibility = Visibility.Collapsed;

        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        var tick = Part.Styled<Border>("SavedTick");
        var tickPath = new Path
        {
            Data = Geometry.Parse("M 6 11.5 L 9.5 15 L 16 7.5"),
            StrokeThickness = 2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
        };
        tickPath.SetResourceReference(Shape.StrokeProperty, "OnMainBrush");
        tick.Child = new Canvas { Width = 22, Height = 22, Children = { tickPath } };
        row.Children.Add(tick);

        var text = new StackPanel { Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Part.Text("SavedLabel", "Saved"));
        _fileName = Part.Text("TableCellText", "");
        text.Children.Add(_fileName);
        row.Children.Add(text);

        var openFile = Part.Button("LinkButton", "Open file");
        openFile.Click += (_, _) => OpenFile();
        row.Children.Add(openFile);

        var openFolder = Part.Button("LinkButton", "Open folder");
        openFolder.Margin = new Thickness(4, 0, 0, 0);
        openFolder.Click += (_, _) => OpenFolder();
        row.Children.Add(openFolder);

        var close = Part.Styled<Button>("PlainButton");
        close.MinWidth = 0;
        close.Width = 24;
        close.Height = 24;
        close.Padding = new Thickness(0);
        close.Margin = new Thickness(8, 0, 0, 0);
        close.ToolTip = "Close";
        System.Windows.Automation.AutomationProperties.SetName(close, "Close the saved notice");
        close.Content = Part.Icon("M 2 2 L 10 10 M 10 2 L 2 10");
        close.Click += (_, _) => Hide();
        row.Children.Add(close);

        Child = row;
    }

    public void ShowSaved(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("A file path is required.", nameof(filePath));
        _path = filePath;
        _fileName.Text = System.IO.Path.GetFileName(filePath);
        ToolTip = filePath;
        Visibility = Visibility.Visible;
    }

    public void Hide() => Visibility = Visibility.Collapsed;

    void OpenFile() => Start(_path);

    void OpenFolder() => Start("explorer.exe", $"/select,\"{_path}\"");

    static void Start(string file, string arguments = "")
    {
        try
        {
            Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = true });
        }
        catch
        {
            // Opening a file or folder is best effort. Never crash the tool.
        }
    }
}
