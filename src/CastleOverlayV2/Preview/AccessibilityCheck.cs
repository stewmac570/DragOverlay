using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;

namespace CastleOverlayV2.Preview;

// Finds controls a screen reader cannot name. A control a user can tab to
// (focusable, a tab stop, enabled, visible, and not a part inside another
// control's template) must have an automation name. Text content counts as a
// name: a button labelled "Run" is fine. An empty TextBox needs
// AutomationProperties.Name or a label set with AutomationProperties.LabeledBy.
public static class AccessibilityCheck
{
    public static List<string> FindUnnamed(FrameworkElement root)
    {
        var problems = new List<string>();
        Walk(root, root, problems);
        return problems;
    }

    static void Walk(DependencyObject node, FrameworkElement root, List<string> problems)
    {
        int count = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is Control c && c.TemplatedParent == null && c.Focusable && c.IsTabStop
                && c.IsEnabled && c.IsVisible && !HasName(c))
            {
                problems.Add($"{c.GetType().Name} at {X(c, root):0},{Y(c, root):0}: has no name a screen reader can read");
            }
            Walk(child, root, problems);
        }
    }

    // A control is named when its own automation name is set, or when a label
    // is attached to it with AutomationProperties.LabeledBy and that label has
    // text. Text content (a button labelled "Run") becomes the name itself.
    static bool HasName(Control c)
    {
        var peer = UIElementAutomationPeer.CreatePeerForElement(c);
        if (peer != null && !string.IsNullOrWhiteSpace(peer.GetName())) return true;
        var label = AutomationProperties.GetLabeledBy(c);
        if (label != null)
        {
            var labelPeer = UIElementAutomationPeer.CreatePeerForElement(label);
            if (labelPeer != null && !string.IsNullOrWhiteSpace(labelPeer.GetName())) return true;
        }
        return false;
    }

    static double X(FrameworkElement c, FrameworkElement root)
    {
        try { return c.TranslatePoint(new Point(0, 0), root).X; }
        catch (InvalidOperationException) { return 0; }
    }

    static double Y(FrameworkElement c, FrameworkElement root)
    {
        try { return c.TranslatePoint(new Point(0, 0), root).Y; }
        catch (InvalidOperationException) { return 0; }
    }
}
