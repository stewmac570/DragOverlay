using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace CastleOverlayV2.Controls
{
    /// <summary>Small helpers for building WPF controls in code on the Stew Mac theme. Every colour and style is looked up by key.</summary>
    internal static class UiKit
    {
        public static T Styled<T>(string styleKey) where T : FrameworkElement, new()
        {
            var element = new T();
            element.SetResourceReference(FrameworkElement.StyleProperty, styleKey);
            return element;
        }

        public static TextBlock Text(string text, string styleKey = "TableCellText", bool wrap = true)
        {
            var block = Styled<TextBlock>(styleKey);
            block.Text = text;
            if (wrap) block.TextWrapping = TextWrapping.Wrap;
            return block;
        }

        public static Button Button(string content, string styleKey = "PlainButton", string? name = null)
        {
            var button = Styled<Button>(styleKey);
            button.Content = content;
            if (name != null) AutomationProperties.SetName(button, name);
            return button;
        }

        public static void Foreground(TextBlock block, string brushKey) =>
            block.SetResourceReference(TextBlock.ForegroundProperty, brushKey);

        public static void Background(Border border, string brushKey) =>
            border.SetResourceReference(Border.BackgroundProperty, brushKey);

        public static void Name(DependencyObject element, string name) =>
            AutomationProperties.SetName(element, name);

        /// <summary>The window that holds an element, for dialogs.</summary>
        public static Window? OwnerOf(DependencyObject element) => Window.GetWindow(element);
    }
}
