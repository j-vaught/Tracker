using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Layout;

namespace Tracker.Desktop;

internal sealed class HelpWindow : Window
{
    internal HelpWindow()
    {
        Title = "Tracker help";
        Width = 760;
        Height = 540;
        MinWidth = 580;
        MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var guide = new TextBlock
        {
            Text = "Tracker V3 keeps its records, attachments, folder map and search index in a portable library. Create a library or open an existing library from the Library menu. Close Tracker and let your sync service finish before moving the library to another computer.\n\n" +
                "Add documents, chronicles and cabinets from the matching category. Attachments are stored in date folders with Tracker metadata beside them. Exports contain attachments without Tracker metadata.\n\n" +
                "Active Folders organize documents. Folder keyword entries use commas for AND; separate entries use OR. The Filter narrows the selected folder using AND. Each category remembers its filter.\n\n" +
                "Results can be opened with Enter, checked with Space, and checked in bulk with Ctrl+A. Ctrl+F focuses the filter, Ctrl+Enter applies it, and F5 refreshes the library.\n\n" +
                "The Issue column identifies unreadable metadata and unavailable attachments. Hover over an issue for its detail and recovery steps. After repairing files, refresh the library.\n\n" +
                "Issues can restore records hidden by older Tracker versions. New deletions permanently remove record metadata and attachments; those files cannot be restored by Tracker.",
            TextWrapping = Avalonia.Media.TextWrapping.Wrap
        };
        var openManual = new Button { Content = "Open full user manual", HorizontalAlignment = HorizontalAlignment.Left };
        openManual.Click += (_, _) => OpenManual();
        var close = new Button { Content = "Close", MinWidth = 100, HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => Close();
        var footer = new DockPanel { Margin = new Avalonia.Thickness(12, 8) };
        DockPanel.SetDock(close, Dock.Right);
        footer.Children.Add(close);
        footer.Children.Add(openManual);
        var root = new DockPanel { Margin = new Avalonia.Thickness(14) };
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(new ScrollViewer { Content = guide });
        Content = root;
    }

    static void OpenManual()
    {
        string manual = Path.Combine(AppContext.BaseDirectory, "Tracker-V3-User-Manual.pdf");
        try
        {
            if (File.Exists(manual)) Process.Start(new ProcessStartInfo(manual) { UseShellExecute = true });
        }
        catch { }
    }
}
