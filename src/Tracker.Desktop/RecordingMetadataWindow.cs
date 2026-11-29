using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Tracker.Desktop;

internal sealed class RecordingMetadataWindow : Window
{
    private readonly string libraryRoot;
    private readonly string cachePath;
    private readonly RecordingClip clip;
    private readonly AdditionUndoHistory additions;
    private readonly TextBox title = new() { Text = "Recording" };
    private readonly TextBox author = new() { Text = LibraryLocation.UserName(Program.SettingsRoot) };
    private readonly TextBox year = new() { Text = DateTime.Today.Year.ToString() };
    private readonly TextBox venue = new();
    private readonly TextBox source = new() { Text = "Internet" };
    private readonly TextBox score = new();
    private readonly ComboBox review = new() { ItemsSource = new[] { "Unreviewed", "Abstract", "Skim", "Read" }, SelectedIndex = 0 };
    private readonly ComboBox category = new() { ItemsSource = Library.Categories, SelectedItem = "documents" };
    private readonly TextBox details = new() { AcceptsReturn = true, MinHeight = 90, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button save = new() { Content = "Create" };
    private readonly Button undo = new() { Content = "Undo addition", IsEnabled = false };
    private readonly Button close = new() { Content = "Cancel", IsCancel = true };
    private readonly Grid fields = new() { ColumnDefinitions = new ColumnDefinitions("148,*") };
    private bool busy;

    internal bool LibraryChanged { get; private set; }
    internal bool IsSaved { get; private set; }

    internal RecordingMetadataWindow(string libraryRoot, string cachePath, RecordingClip clip)
    {
        this.libraryRoot = libraryRoot;
        this.cachePath = cachePath;
        this.clip = clip;
        additions = new AdditionUndoHistory(libraryRoot);

        Title = "Recording details";
        Width = 570;
        Height = 645;
        MinWidth = 440;
        MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Content = BuildContent();

        KeyModifiers primary = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        save.HotKey = new KeyGesture(Key.S, primary);
        undo.HotKey = new KeyGesture(Key.Z, primary | KeyModifiers.Alt);
        save.Click += async (_, _) => await SaveAsync();
        undo.Click += async (_, _) => await UndoAsync();
        close.Click += (_, _) => Close(IsSaved);
        Closing += (_, e) => e.Cancel = busy;
        Opened += (_, _) => { title.Focus(); title.SelectAll(); };
    }

    private Control BuildContent()
    {
        AddField("Title", title);
        AddField("Author", author);
        AddField("Year", year);
        AddField("Venue", venue);
        AddField("Source", source);
        AddField("Score (0–100)", score);
        AddField("Review", review);
        AddField("Category", category);
        AddField("Details / keywords", details);

        var format = clip.Format;
        var summary = new TextBlock
        {
            Text = $"WAV · {RecordingWindow.DisplayTime(clip.Duration)} · {format.SampleRate:N0} Hz · " +
                $"{format.Bits}-bit · {(format.Channels == 1 ? "Mono" : "Stereo")}",
            Margin = new Thickness(0, 0, 0, 12),
            TextWrapping = TextWrapping.Wrap
        };
        var editor = new ScrollViewer { Content = new StackPanel { Children = { summary, fields } } };
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { undo, close, save }
        };

        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var footer = new StackPanel { Spacing = 8, Margin = new Thickness(0, 8, 0, 0), Children = { status, actions } };
        var layout = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Margin = new Thickness(22), Children = { editor, footer } };
        Grid.SetRow(footer, 1);
        return layout;
    }

    private void AddField(string name, Control input)
    {
        int row = fields.RowDefinitions.Count;
        fields.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var label = new TextBlock { Text = name, Margin = new Thickness(0, 8, 6, 0) };
        Grid.SetRow(label, row);
        Grid.SetRow(input, row);
        Grid.SetColumn(input, 1);
        input.HorizontalAlignment = HorizontalAlignment.Stretch;
        input.Margin = new Thickness(0, 0, 0, 5);
        DesktopDialogs.Label(input, name, $"Recording{name.Split(' ')[0]}");
        fields.Children.Add(label);
        fields.Children.Add(input);
    }

    private async Task SaveAsync()
    {
        if (busy || IsSaved)
            return;

        if (string.IsNullOrWhiteSpace(title.Text))
        {
            status.Text = "Enter a title.";
            title.Focus();
            return;
        }

        string scoreText = score.Text?.Trim() ?? "";
        if (scoreText.Length > 0 && scoreText != "-" &&
            (!int.TryParse(scoreText, out int numericScore) || numericScore is < 0 or > 100))
        {
            status.Text = "Score must be blank, '-' or an integer from 0 to 100.";
            score.Focus();
            return;
        }

        var draft = new Record
        {
            Title = SingleLine(title),
            Author = SingleLine(author),
            Year = SingleLine(year),
            Venue = SingleLine(venue),
            Source = SingleLine(source),
            Score = scoreText,
            Review = (review.SelectedIndex + 1).ToString(),
            Category = (string?)category.SelectedItem ?? "documents",
            Details = details.Text ?? ""
        };

        try
        {
            SetBusy(true);
            if (!await DesktopDialogs.ConfirmAsync(this, "Create recording", $"Add “{draft.Title}” to this library?\n\n{libraryRoot}", "Add"))
                return;

            status.Text = "Saving recording…";
            await Task.Run(() =>
            {
                using var library = new Library(libraryRoot, cachePath, additions);
                library.Add(draft, clip.Path, refresh: false);
            });
            LibraryChanged = IsSaved = true;
            status.Text = "Recording saved. Undo to change the details, or close this window.";
        }
        catch (Exception ex)
        {
            status.Text = $"Could not save the recording. {ex.Message}";
        }
        finally { SetBusy(false); }
    }

    private async Task UndoAsync()
    {
        if (busy || additions.Latest is not { } batch)
            return;

        try
        {
            SetBusy(true);
            if (!await DesktopDialogs.ConfirmAsync(this, "Undo recording addition",
                $"Remove “{batch.Description}” and its WAV from the library? You can edit the details and create it again.", "Undo"))
                return;

            status.Text = "Undoing addition…";
            await Task.Run(() =>
            {
                using var library = new Library(libraryRoot, cachePath, additions);
                additions.Undo(library, batch);
            });

            LibraryChanged = true;
            IsSaved = false;
            status.Text = "Addition undone. Edit the details and create the recording again.";
        }
        catch (Exception ex)
        {
            status.Text = $"Could not undo the addition. {ex.Message}";
        }
        finally { SetBusy(false); }
    }

    private void SetBusy(bool value)
    {
        busy = value;
        fields.IsEnabled = save.IsEnabled = !busy && !IsSaved;
        undo.IsEnabled = !busy && additions.Latest != null;
        close.IsEnabled = !busy;
        close.Content = IsSaved ? "Close" : "Cancel";
    }

    private static string SingleLine(TextBox box) => (box.Text ?? "")
        .Replace("\r\n", " ", StringComparison.Ordinal).Replace('\r', ' ').Replace('\n', ' ');
}
