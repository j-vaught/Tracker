using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Tracker.Desktop;

internal static class DesktopPalette
{
    internal static readonly IBrush Canvas = Brush.Parse("#F3F4F2");
    internal static readonly IBrush Sidebar = Brush.Parse("#E8EBE9");
    internal static readonly IBrush Surface = Brushes.White;
    internal static readonly IBrush Border = Brush.Parse("#CAD0CC");
    internal static readonly IBrush Ink = Brush.Parse("#1B2723");
    internal static readonly IBrush Muted = Brush.Parse("#4A5953");
    internal static readonly IBrush Accent = Brush.Parse("#73000A");
    internal static readonly IBrush AccentTint = Brush.Parse("#F8EBEB");

    internal static void Primary(Button button)
    {
        button.Classes.Add("accent");
        button.CornerRadius = new CornerRadius(0);
        button.FontWeight = FontWeight.SemiBold;
    }

    internal static void Secondary(Button button)
    {
        button.Background = Surface;
        button.BorderBrush = Border;
        button.BorderThickness = new Thickness(1);
        button.CornerRadius = new CornerRadius(0);
    }
}
