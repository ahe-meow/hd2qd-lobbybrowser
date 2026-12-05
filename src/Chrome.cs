using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Hd2Qd.LobbyBrowser
{
    /// <summary>The parts the window uses more than once: popups, small actions, hairlines,
    /// titles and muted notes. They are the code-built equivalent of the styles in Ui.xaml —
    /// one place to change the shared shape, so a filter popup and a preset row stay in the
    /// same visual language.</summary>
    internal static class Chrome
    {
        internal static Popup Popup(FrameworkElement anchor, PlacementMode placement, double offset = 6) => new Popup
        {
            PlacementTarget = anchor, Placement = placement, VerticalOffset = offset,
            StaysOpen = false, AllowsTransparency = true, PopupAnimation = PopupAnimation.None,
        };

        internal static Popup Below(FrameworkElement anchor) => Popup(anchor, PlacementMode.Bottom);

        internal static Popup Above(FrameworkElement anchor) => Popup(anchor, PlacementMode.Top);

        internal static void Name(FrameworkElement element, string name, string id)
        {
            AutomationProperties.SetName(element, name);
            AutomationProperties.SetAutomationId(element, id);
        }

        internal static Button Action(string label, Action click, double minWidth = 0)
        {
            var button = new Button
            {
                Content = label, Style = Theme.S("Ghost"), MinHeight = 26, MinWidth = minWidth,
                Padding = new Thickness(8, 0, 8, 0), FontSize = 12,
                Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            };
            Name(button, label, label);
            button.Click += (s, e) => click?.Invoke();
            return button;
        }

        internal static Border Rule(double width = 1, double height = 18, double before = 8, double after = 12) => new Border
        {
            Width = width, Height = height, Background = Theme.B("Grid"),
            Margin = new Thickness(before, 0, after, 0), VerticalAlignment = VerticalAlignment.Center,
        };

        internal static TextBlock Title(string text) => Theme.Words(text, 14, Theme.B("Ink"), true);

        internal static TextBlock Note(string text, double size = 12, bool wrap = false) => new TextBlock
        {
            Text = text, FontSize = size, Foreground = Theme.B("Muted"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        };
    }
}
