using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Tracker.Desktop;

internal sealed class SettingsWindow : Window
{
    readonly string appSettingsRoot;
    readonly TextBox userName = new();
    readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    readonly ListBox locations = new();
    readonly TextBox locationPath = new() { IsReadOnly = true };
    readonly TextBlock locationPurpose = new() { TextWrapping = TextWrapping.Wrap };
    readonly string? libraryRoot;
    internal string LibraryAction { get; private set; } = "";

    internal SettingsWindow(string appSettingsRoot, string? libraryRoot)
    {
        this.appSettingsRoot = Path.GetFullPath(appSettingsRoot);
        this.libraryRoot = libraryRoot;
        Title = "Settings";
        Width = 820;
        Height = 650;
        MinWidth = 620;
        MinHeight = 470;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var tabs = new TabControl();
        tabs.Items.Add(new TabItem { Header = "General", Content = GeneralPage() });
        tabs.Items.Add(new TabItem { Header = "Library", Content = LibraryPage() });
        tabs.Items.Add(new TabItem { Header = "Files and folders", Content = LocationsPage() });
        tabs.Items.Add(new TabItem { Header = "About", Content = AboutPage() });

        var save = new Button { Content = "Save", MinWidth = 100 };
        save.Click += (_, _) => Save();
        var cancel = new Button { Content = "Cancel", MinWidth = 100 };
        cancel.Click += (_, _) => Close();
        var footer = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        footer.Children.Add(save);
        footer.Children.Add(cancel);
        var root = new DockPanel { Margin = new Thickness(14), LastChildFill = true };
        DockPanel.SetDock(status, Dock.Bottom);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(status);
        root.Children.Add(footer);
        root.Children.Add(tabs);
        Content = root;
    }

    Control GeneralPage()
    {
        userName.Text = LibraryLocation.UserName(appSettingsRoot);
        var panel = new StackPanel { Margin = new Thickness(10), Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = "Default user name", FontWeight = FontWeight.SemiBold });
        panel.Children.Add(userName);
        panel.Children.Add(new TextBlock
        {
            Text = "Used for new notes, chronicles and recordings. Initially uses your operating system user name. External documents and cabinets start with an empty author; PDF autofill may suggest the publication author.",
            TextWrapping = TextWrapping.Wrap
        });
        return new ScrollViewer { Content = panel };
    }

    Control LibraryPage()
    {
        var panel = new StackPanel { Margin = new Thickness(10), Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = "Current library", FontWeight = FontWeight.SemiBold });
        panel.Children.Add(new TextBox { Text = libraryRoot ?? "No library selected", IsReadOnly = true });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var show = new Button { Content = "Show library folder", IsEnabled = libraryRoot is not null };
        show.Click += (_, _) => OpenFolder(libraryRoot);
        actions.Children.Add(show);
        panel.Children.Add(actions);
        panel.Children.Add(new TextBlock { Text = "Library health", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
        panel.Children.Add(new TextBox
        {
            Name = "LibraryHealth",
            Text = LibraryDiagnostics.Describe(libraryRoot),
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 300
        });
        return new ScrollViewer { Content = panel };
    }

    Control LocationsPage()
    {
        var panel = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto"), Margin = new Thickness(10) };
        panel.Children.Add(new TextBlock
        {
            Text = "Select a location to see its path and purpose. Locate opens the containing folder. Close Tracker before editing JSON.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        });
        Grid.SetRow(locations, 1);
        locations.ItemsSource = BuildLocations(appSettingsRoot, libraryRoot);
        locations.SelectedIndex = 0;
        locations.SelectionChanged += (_, _) => UpdateLocation();
        panel.Children.Add(locations);
        locationPath.Margin = new Thickness(0, 8, 0, 4);
        locationPurpose.Margin = new Thickness(0, 4, 0, 0);
        var locate = new Button { Content = "Locate", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
        locate.Click += (_, _) =>
        {
            if (locations.SelectedItem is LocationEntry entry) OpenFolder(entry.Folder);
        };
        var detail = new StackPanel();
        detail.Children.Add(locationPath);
        detail.Children.Add(locate);
        detail.Children.Add(locationPurpose);
        Grid.SetRow(detail, 2);
        Grid.SetRowSpan(detail, 2);
        panel.Children.Remove(locationPath);
        panel.Children.Remove(locationPurpose);
        panel.Children.Add(detail);
        return panel;
    }

    Control AboutPage()
    {
        var panel = new StackPanel { Margin = new Thickness(10), Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = "Tracker V3", FontSize = 22, FontWeight = FontWeight.Bold });
        panel.Children.Add(new TextBlock { Text = "Created by J.C. Vaught." });
        panel.Children.Add(new TextBlock { Text = CompiledText() });
        panel.Children.Add(new TextBlock { Text = "Full-file SHA-256", FontWeight = FontWeight.SemiBold });
        var hash = new TextBox { Text = "Calculating…", IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MinHeight = 52 };
        panel.Children.Add(hash);
        panel.Children.Add(new TextBlock
        {
            Text = "This checksum covers every byte in the running executable. Compare it with a checksum supplied through a trusted release channel.",
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(new TextBlock { Text = "Portable document, project and knowledge tracker.\n\nPDF text extraction uses PdfPig (Apache 2.0). License files are included with Tracker.\n\nTemporary work files are cleaned when possible. Locked files are retried later; library deletion journals remain beside their data until cleanup completes.", TextWrapping = TextWrapping.Wrap });
        Opened += async (_, _) =>
        {
            try
            {
                string value = await Task.Run(CalculateHash);
                hash.Text = value;
            }
            catch (Exception ex) { hash.Text = "Unavailable: " + ex.Message; }
        };
        return new ScrollViewer { Content = panel };
    }

    internal bool Save(string libraryAction = "")
    {
        try
        {
            LibraryLocation.SaveUserName(appSettingsRoot, userName.Text ?? "");
            LibraryAction = libraryAction;
            Close(true);
            return true;
        }
        catch (Exception ex)
        {
            status.Text = "Settings were not saved: " + ex.Message;
            return false;
        }
    }

    void UpdateLocation()
    {
        if (locations.SelectedItem is LocationEntry entry)
        {
            locationPath.Text = entry.Path;
            locationPurpose.Text = entry.Purpose;
        }
        else
        {
            locationPath.Text = "";
            locationPurpose.Text = "Select a location above.";
        }
    }

    static void OpenFolder(string? path)
    {
        if (path is null) return;
        try
        {
            string folder = Directory.Exists(path) ? path : Path.GetDirectoryName(path) ?? path;
            if (Directory.Exists(folder)) Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch { }
    }

    static string CalculateHash()
    {
        string? processPath = Environment.ProcessPath;
        string path = processPath is not null && !Path.GetFileNameWithoutExtension(processPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            ? processPath
            : Path.Combine(AppContext.BaseDirectory, "Tracker.Desktop.dll");
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    static string CompiledText()
    {
        var build = typeof(SettingsWindow).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(x => x.Key == "BuildUtc")?.Value;
        return DateTimeOffset.TryParse(build, out var time) ? "Compiled " + time.ToLocalTime().ToString("yyyy-MM-dd HH:mm zzz") : "Compilation date unavailable";
    }

    static IReadOnlyList<LocationEntry> BuildLocations(string app, string? root)
    {
        var entries = new List<LocationEntry>
        {
            new("Application", app, app, "Application files and bundled license information."),
            new("Tracker settings JSON", LibraryLocation.SettingsPath(app), app, "Default user name and remembered library location."),
            new("Temporary work files", TrackerTemp.Root, TrackerTemp.Root, "Temporary staging, disposable sessions and pending cleanup files.")
        };
        if (root is null)
        {
            entries.Add(new("Library files", "No library selected", null, "Open or create a library to inspect its paths."));
            return entries;
        }
        entries.Add(new("Library", root, root, "The complete portable library. Copy this folder to transfer the library."));
        entries.Add(new("Active Folders tree JSON", FolderMap.FilePath(root), root, "Folder hierarchy, keyword rules and saved open-folder state."));
        entries.Add(new("View settings JSON", LibraryViewState.FilePath(root), root, "Selected category, Active Folder, filters and Include keywords preference."));
        entries.Add(new("Import settings JSON", Path.Combine(root, ImportLocations.Filename), root, "Last source folder used for document and cabinet additions."));
        foreach (string category in Library.Categories)
            entries.Add(new(char.ToUpperInvariant(category[0]) + category[1..] + " metadata", Path.Combine(root, category), Path.Combine(root, category), "Date folders contain attachments and their *.tracker.json metadata."));
        entries.Add(new("Search index", Path.Combine(root, Library.IndexFilename), root, "Rebuildable SQLite metadata-search cache with library-relative paths."));
        entries.Add(new("Deletion recovery JSON", Path.Combine(root, Library.DeletePending), Path.Combine(root, Library.DeletePending), "Pending operation journals used to recover interrupted deletions. Do not edit these files."));
        entries.Add(new("JSON backups", root, root, "Previous JSON content may be stored beside the original as *.json.bak."));
        return entries;
    }

    sealed record LocationEntry(string Name, string Path, string? Folder, string Purpose)
    {
        public override string ToString() => $"{Name}    {Availability()}    {Path}";
        string Availability() => Folder is null ? "Unavailable" : Directory.Exists(Folder) || File.Exists(Path) ? "Available" : "Not present";
    }
}
