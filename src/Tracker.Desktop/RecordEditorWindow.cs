using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Input.Platform;
using Tracker;

namespace Tracker.Desktop;

/// <summary>Metadata editor and text-record creation dialog for the desktop client.</summary>
internal sealed class RecordEditorWindow : Window
{
    readonly string libraryRoot;
    readonly string cachePath;
    readonly Record? original;
    readonly string category;
    readonly string? initialAuthor;
    readonly Task<(Record Record, string Hash)>? sourceTask;
    readonly Dictionary<string, Control> fields = new(StringComparer.Ordinal);
    readonly TextBlock status = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    readonly Button saveButton = new() { Content = "Save" };
    readonly Button cancelButton = new() { Content = "Cancel" };
    bool saving;
    bool sourceLoaded;
    bool completingSave;

    internal Record? SavedRecord { get; private set; }

    internal RecordEditorWindow(string libraryRoot, string cachePath, Record? record = null,
        string category = "chronicles", string? initialAuthor = null)
    {
        this.libraryRoot = Path.GetFullPath(libraryRoot);
        this.cachePath = Path.GetFullPath(cachePath);
        original = record;
        this.category = category;
        this.initialAuthor = initialAuthor;

        Title = record is null ? (category == "chronicles" ? "New chronicle" : "New note") : "Edit record";
        Width = 720;
        Height = 760;
        MinWidth = 560;
        MinHeight = 580;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        if (record is not null)
        {
            string path = record.MetadataPath;
            string id = record.Id;
            sourceTask = Task.Run(() => LoadSource(path, id));
        }

        Content = BuildForm();
        Closing += (_, args) => { if (saving && !completingSave) args.Cancel = true; };
        if (record is not null)
        {
            saveButton.IsEnabled = false;
            Opened += async (_, _) => await LoadExistingAsync();
        }
    }

    Control BuildForm()
    {
        var root = new Grid { RowDefinitions = new RowDefinitions("*,Auto,Auto"), Margin = new Thickness(18) };
        var form = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("150,*"),
            RowSpacing = 10,
            ColumnSpacing = 12,
        };
        form.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

        void AddField(string label, Control input)
        {
            int row = form.RowDefinitions.Count - 1;
            form.RowDefinitions[row].Height = GridLength.Auto;
            var caption = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
            DesktopDialogs.Label(input, label);
            Grid.SetRow(caption, row);
            Grid.SetColumn(caption, 0);
            Grid.SetRow(input, row);
            Grid.SetColumn(input, 1);
            form.Children.Add(caption);
            form.Children.Add(input);
            fields[label] = input;
            form.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        }

        Record seed = original?.Copy() ?? new Record
        {
            Category = category,
            Title = category == "chronicles" ? "Chronicle" : "Note",
            Author = initialAuthor ?? "",
            Source = "Internet",
            Year = DateTime.Today.Year.ToString(),
            Date = DateTime.Today.ToString("yyyyMMdd"),
            AddedVia = "Single",
        };

        AddField("Title", new TextBox { Text = seed.Title });
        AddField("Author", new TextBox { Text = seed.Author });
        AddField("Year", new TextBox { Text = seed.Year });
        AddField("Venue", new TextBox { Text = seed.Venue });
        AddField("Source", new TextBox { Text = seed.Source });
        AddField("Score (0–100)", new TextBox { Text = seed.Score });

        var review = new ComboBox { ItemsSource = new[] { "Unreviewed", "Abstract", "Skim", "Read" }, SelectedIndex = ReviewIndex(seed.Review) };
        AddField("Review", review);

        var categories = new ComboBox { ItemsSource = Library.Categories, SelectedItem = seed.Category };
        if (original is null && Library.Categories.Contains(category)) categories.SelectedItem = category;
        AddField("Category", categories);

        if (original is null)
        {
            var content = new TextBox
            {
                AcceptsReturn = true,
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                VerticalContentAlignment = VerticalAlignment.Top,
                MinHeight = 200,
                Text = seed.Details,
            };
            AddField("Text / details", content);
        }
        else
        {
            var details = new TextBox
            {
                AcceptsReturn = true,
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                VerticalContentAlignment = VerticalAlignment.Top,
                MinHeight = 200,
                Text = seed.Details,
            };
            AddField("Details / keywords", details);

            string attachmentPath = original.AttachmentPath;
            var attachment = new TextBox { Text = attachmentPath, IsReadOnly = true, HorizontalAlignment = HorizontalAlignment.Stretch };
            DesktopDialogs.Label(attachment, "Attachment path");
            var attachmentRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            attachmentRow.Children.Add(attachment);
            var open = new Button { Content = "Open" };
            var copy = new Button { Content = "Copy path" };
            open.Click += (_, _) => OpenAttachment(attachmentPath);
            copy.Click += async (_, _) => await CopyPath(attachmentPath);
            attachmentRow.Children.Add(open);
            attachmentRow.Children.Add(copy);
            AddField("Attachment", attachmentRow);
        }

        // The final added row is only a layout sentinel.
        form.RowDefinitions.RemoveAt(form.RowDefinitions.Count - 1);
        var scroll = new ScrollViewer { Content = form, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        Grid.SetRow(scroll, 0);
        root.Children.Add(scroll);

        status.Margin = new Thickness(0, 12, 0, 8);
        Grid.SetRow(status, 1);
        root.Children.Add(status);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        cancelButton.Click += (_, _) => Close(false);
        saveButton.Content = original is null ? "Create" : "Save";
        saveButton.Click += async (_, _) => await SaveAsync();
        actions.Children.Add(cancelButton);
        actions.Children.Add(saveButton);
        Grid.SetRow(actions, 2);
        root.Children.Add(actions);
        return root;
    }

    static (Record Record, string Hash) LoadSource(string metadataPath, string id)
    {
        if (string.IsNullOrWhiteSpace(metadataPath) || !File.Exists(metadataPath))
            throw new FileNotFoundException("Record metadata is unavailable.", metadataPath);
        string hash = JsonIO.Hash(metadataPath);
        Metadata metadata = Library.ReadMetadata(metadataPath);
        Record source = metadata.Records.FirstOrDefault(item => item.Id == id)
            ?? throw new IOException("Record no longer exists. Refresh before editing again.");
        Record copy = source.Copy();
        copy.MetadataPath = source.MetadataPath;
        return (copy, hash);
    }

    async Task LoadExistingAsync()
    {
        try
        {
            var source = await sourceTask!;
            Record record = source.Record;
            Input("Title").Text = record.Title;
            Input("Author").Text = record.Author;
            Input("Year").Text = record.Year;
            Input("Venue").Text = record.Venue;
            Input("Source").Text = record.Source;
            Input("Score (0–100)").Text = record.Score;
            (fields["Review"] as ComboBox)!.SelectedIndex = ReviewIndex(record.Review);
            (fields["Category"] as ComboBox)!.SelectedItem = record.Category;
            Input("Details / keywords").Text = record.Details;
            if (fields["Attachment"] is StackPanel row && row.Children.FirstOrDefault() is TextBox attachment)
                attachment.Text = record.AttachmentPath;
            sourceLoaded = true;
            saveButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            ShowError("Could not load this record. Refresh and try again. " + ex.Message);
        }
    }

    async Task SaveAsync()
    {
        if (saving || (original is not null && !sourceLoaded)) return;
        Record draft = original?.Copy() ?? new Record
        {
            Id = Guid.NewGuid().ToString("N"),
            Date = DateTime.Today.ToString("yyyyMMdd"),
            AddedVia = "Single",
            Category = category,
            Author = initialAuthor ?? "",
            Source = "Internet",
            Year = DateTime.Today.Year.ToString(),
        };

        string title = Input("Title").Text ?? "";
        string score = Input("Score (0–100)").Text?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(title)) { ShowError("Enter a title."); return; }
        if (score.Length > 0 && score != "-" && (!int.TryParse(score, out int numericScore) || numericScore < 0 || numericScore > 100))
        { ShowError("Score must be blank, '-' or an integer from 0 to 100."); return; }
        if (ReadCombo("Category") is not { } selectedCategory || !Library.Categories.Contains(selectedCategory))
        { ShowError("Choose a valid category."); return; }

        draft.Title = title;
        draft.Author = Input("Author").Text ?? "";
        draft.Year = Input("Year").Text ?? "";
        draft.Venue = Input("Venue").Text ?? "";
        draft.Source = Input("Source").Text ?? "";
        draft.Score = score;
        draft.Review = (ReviewIndex(ReadCombo("Review") ?? "Unreviewed") + 1).ToString();
        draft.Category = selectedCategory;
        string detailsKey = original is null ? "Text / details" : "Details / keywords";
        draft.Details = Input(detailsKey).Text ?? "";

        saving = true;
        saveButton.IsEnabled = cancelButton.IsEnabled = false;
        status.Foreground = Brushes.Black;
        status.Text = original is null ? "Creating record…" : "Saving changes…";
        try
        {
            Record saved;
            if (original is null)
            {
                if (!DateTime.TryParseExact(draft.Date, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out _)) throw new InvalidDataException("Added date must use YYYYMMDD.");
                saved = await Task.Run(() =>
                {
                    using var library = new Library(libraryRoot, cachePath);
                    return library.Add(draft, null, draft.Details);
                });
            }
            else
            {
                var source = await sourceTask!;
                draft.Id = source.Record.Id;
                draft.MetadataPath = source.Record.MetadataPath;
                saved = draft;
                string expectedHash = source.Hash;
                await Task.Run(() =>
                {
                    using var library = new Library(libraryRoot, cachePath);
                    library.Save(saved, expectedHash);
                });
            }

            SavedRecord = saved;
            completingSave = true;
            Close(true);
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
            saving = false;
            saveButton.IsEnabled = cancelButton.IsEnabled = true;
        }
    }

    TextBox Input(string label) => (TextBox)fields[label];
    string? ReadCombo(string label) => (fields[label] as ComboBox)?.SelectedItem?.ToString();
    static int ReviewIndex(string? value) => value switch { "2" or "Abstract" => 1, "3" or "Skim" => 2, "4" or "Read" => 3, _ => 0 };

    void ShowError(string message)
    {
        status.Foreground = Brushes.DarkRed;
        status.Text = message;
    }

    void OpenAttachment(string path)
    {
        try
        {
            if (!File.Exists(path)) throw new FileNotFoundException("Attachment is unavailable.", path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    async Task CopyPath(string path)
    {
        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is null) throw new InvalidOperationException("Clipboard is unavailable.");
            await clipboard.SetTextAsync(path);
            status.Text = "Attachment path copied.";
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }
}
