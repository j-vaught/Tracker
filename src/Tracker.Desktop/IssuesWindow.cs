using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Tracker.Desktop;

internal sealed class IssuesWindow : Window
{
    readonly string? libraryRoot;
    readonly TextBox messages;
    readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };

    internal event Action? LibraryChanged;

    internal IssuesWindow(string? libraryRoot, IReadOnlyList<string> issues)
    {
        this.libraryRoot = libraryRoot;
        Title = "Library issues";
        Width = 920;
        Height = 560;
        MinWidth = 650;
        MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        messages = new TextBox
        {
            Name = "IssueMessages",
            Text = issues.Count == 0 ? "No issues in the last index update." : string.Join("\n\n", issues),
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap
        };

        var recovery = new TextBlock
        {
            Text = "Repair missing attachments or unreadable metadata, then use Refresh (F5). Missing attachments can be restored from backup or allowed to finish syncing. Unreadable metadata can be repaired from a backup; Tracker retains the last indexed details until the next refresh.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Avalonia.Thickness(0, 10)
        };
        var restore = new Button
        {
            Content = "Restore previously hidden records",
            IsEnabled = libraryRoot is not null,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        restore.Click += async (_, _) => await RestoreHiddenRecords();
        var close = new Button { Content = "Close", MinWidth = 100, HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => Close();

        var main = new DockPanel { Margin = new Avalonia.Thickness(14), LastChildFill = true };
        var footer = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        footer.Children.Add(close);
        DockPanel.SetDock(footer, Dock.Bottom);
        DockPanel.SetDock(status, Dock.Bottom);
        DockPanel.SetDock(recovery, Dock.Bottom);
        DockPanel.SetDock(restore, Dock.Bottom);
        main.Children.Add(footer);
        main.Children.Add(status);
        main.Children.Add(recovery);
        main.Children.Add(restore);
        main.Children.Add(messages);
        Content = main;
    }

    async Task RestoreHiddenRecords()
    {
        if (libraryRoot is null || !Directory.Exists(libraryRoot))
        {
            status.Text = "The selected library is unavailable.";
            return;
        }
        var confirm = new Window
        {
            Title = "Restore records",
            Width = 440,
            SizeToContent = SizeToContent.Height,
            MinWidth = 380,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false
        };
        var text = new TextBlock
        {
            Text = "Restore records hidden by older Tracker versions? This changes their metadata and keeps their attachments in place.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Avalonia.Thickness(16)
        };
        var yes = new Button { Content = "Restore", MinWidth = 90 };
        var no = new Button { Content = "Cancel", MinWidth = 90 };
        yes.Click += (_, _) => confirm.Close(true);
        no.Click += (_, _) => confirm.Close(false);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Avalonia.Thickness(12) };
        buttons.Children.Add(yes);
        buttons.Children.Add(no);
        var dialogContent = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        dialogContent.Children.Add(buttons);
        dialogContent.Children.Add(text);
        confirm.Content = dialogContent;
        if (await confirm.ShowDialog<bool>(this) != true) return;

        int restored = 0;
        int skipped = 0;
        foreach (string category in Library.Categories)
        {
            string folder = Path.Combine(libraryRoot, category);
            if (!Directory.Exists(folder)) continue;
            IEnumerable<string> paths;
            try { paths = Directory.EnumerateFiles(folder, "*.tracker.json", SearchOption.AllDirectories).ToArray(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                skipped++;
                continue;
            }
            foreach (string path in paths)
            {
                try
                {
                    // Read the complete legacy metadata payload: Library.ReadMetadata intentionally
                    // applies the current one-record policy and is not suitable for recovery.
                    string originalHash = JsonIO.Hash(path);
                    var metadata = JsonIO.Read<Metadata>(path);
                    var hidden = metadata.Records.Where(record => record.Deleted && !record.PermanentlyDeleted).ToArray();
                    if (hidden.Length == 0) continue;
                    if (!StringComparer.Ordinal.Equals(JsonIO.Hash(path), originalHash))
                    {
                        skipped++;
                        continue;
                    }
                    foreach (var record in hidden) record.Deleted = false;
                    JsonIO.Write(path, metadata);
                    restored += hidden.Length;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
                {
                    skipped++;
                }
            }
        }
        LibraryChanged?.Invoke();
        status.Text = $"Restored {restored:N0} previously hidden record(s)." + (skipped > 0 ? $" {skipped:N0} metadata file(s) could not be read or updated; they were left unchanged." : "");
        if (restored == 0 && skipped == 0) status.Text = "No previously hidden records were found.";
    }
}
