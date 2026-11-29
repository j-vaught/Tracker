using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;

namespace Tracker.Desktop;

internal sealed partial class MainWindow : Window
{
    sealed class ResultRow(Record record, string issue, bool isChecked)
    {
        public Record Record { get; } = record;
        public bool Checked { get; set; } = isChecked;
        public string Title => Record.Title;
        public string Author => Record.Author;
        public string Year => Record.Year;
        public string Venue => Record.Venue;
        public string Date => Record.Date;
        public string Review => Record.Status;
        public string Score => Record.Score;
        public string Issue { get; } = issue;
    }

    static readonly string[] CategoryLabels = ["Documents", "Chronicles", "Cabinets"];
    readonly TextBlock location = new() { Text = "Choose a library to get started.", FontWeight = FontWeight.SemiBold, FontSize = 16, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock status = new() { Text = "No library open", TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock activeScope = new() { IsVisible = false, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock resultCount = new() { Text = "0 records", VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock detailTitle = new() { FontSize = 19, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    readonly SelectableTextBlock detail = new() { TextWrapping = TextWrapping.Wrap };
    readonly TextBox filter = new() { PlaceholderText = "Search title, author, venue, or details", MinWidth = 160 };
    readonly ComboBox categories = new() { ItemsSource = CategoryLabels, SelectedIndex = 0, MinWidth = 135, VerticalAlignment = VerticalAlignment.Center };
    readonly DataGrid results = new()
    {
        AutoGenerateColumns = false,
        IsReadOnly = false,
        GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
        SelectionMode = DataGridSelectionMode.Single,
        RowHeight = 33
    };
    readonly ActiveFoldersPane folders = new();
    readonly Button editRecord;
    readonly Button openAttachment;
    readonly Button exportChecked;
    readonly Button deleteChecked;
    readonly Button newDocument;
    readonly Button newCabinet;
    readonly Button addNote;
    readonly Button newChronicle;
    readonly Button recordAudio;
    readonly Button showRoot;
    readonly Button refresh;
    readonly Button issuesButton;
    readonly DispatcherTimer searchTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    readonly DispatcherTimer reconcileTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly HashSet<string> checkedRecords = new(SafeFiles.PathComparer);
    readonly Dictionary<string, string> selectedRows = [];
    IReadOnlyList<ResultRow> presented = [];
    DesktopWorkspace? workspace;
    FileSystemWatcher? watcher;
    RefreshSchedule schedule = new(Environment.TickCount64);
    LibraryViewState viewState = new();
    IReadOnlyList<string> libraryIssues = [];
    CancellationTokenSource? searchCancellation;
    string category = "documents";
    string? loadedMapHash;
    bool viewWritable;
    bool changingView;
    bool refreshing;
    bool operationInProgress;
    bool acceptingClose;
    bool checkingClose;
    bool savingFoldersForClose;
    DateTimeOffset lastStatusUpdate;

    internal MainWindow()
    {
        Title = "Tracker";
        Width = 1290;
        Height = 810;
        MinWidth = 730;
        MinHeight = 525;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        using var icon = AssetLoader.Open(new Uri("avares://Tracker.Desktop/Assets/Tracker.png"));
        Icon = new WindowIcon(icon);

        var openLibrary = Action("Open library", "OpenLibrary", PickLibraryAsync);
        var createLibrary = Action("New library", "NewLibrary", NewLibraryAsync);
        showRoot = Action("Show library folder", "ShowLibraryFolder", ShowLibraryFolderAsync);
        var settings = Action("Settings", "Settings", SettingsAsync);
        var help = Action("Help", "Help", () => new HelpWindow().ShowDialog(this));
        newDocument = Action("New document", "NewDocument", () => ImportAsync("documents"));
        newCabinet = Action("New cabinet", "NewCabinet", () => ImportAsync("cabinets"));
        addNote = Action("New note", "NewNote", () => AddNoteAsync("documents"));
        newChronicle = Action("New chronicle", "NewChronicle", () => AddNoteAsync("chronicles"));
        recordAudio = Action("New recording", "NewRecording", RecordAsync);
        refresh = Action("Refresh", "Refresh", async () => await RefreshAsync());
        issuesButton = Action("Issues", "Issues", IssuesAsync);
        openAttachment = Action("Open attachment", "OpenAttachment", OpenAttachmentAsync);
        editRecord = Action("Edit details", "EditRecord", EditAsync);
        exportChecked = Action("Export checked", "ExportChecked", ExportAsync);
        deleteChecked = Action("Delete checked", "DeleteChecked", DeleteAsync);
        AddResultColumns();

        DesktopDialogs.Label(location, "Open library name", "LibraryName");
        DesktopDialogs.Label(categories, "Category", "Category");
        DesktopDialogs.Label(filter, "Filter records", "RecordFilter");
        DesktopDialogs.Label(results, "Library records", "LibraryRecords");
        DesktopDialogs.Label(detail, "Selected record metadata", "RecordMetadata");
        DesktopDialogs.Label(status, "Library status", "LibraryStatus");
        DesktopDialogs.Label(resultCount, "Result count", "ResultCount");
        DesktopDialogs.Label(activeScope, "Active Folder scope", "ActiveFolderScope");
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(resultCount, AutomationLiveSetting.Polite);
        ToolTip.SetTip(filter, KeywordRules.SearchHint);
        ToolTip.SetTip(location, "The open Tracker library");
        results.ItemsSource = presented;
        results.SelectionChanged += (_, _) => SelectionChanged();
        results.DoubleTapped += async (_, _) => await GuardAsync(OpenAttachmentAsync);
        results.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            await GuardAsync(OpenAttachmentAsync);
        };
        filter.TextChanged += (_, _) =>
        {
            if (changingView) return;
            viewState.Searches[category] = filter.Text ?? "";
            ScheduleSearch();
        };
        filter.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            searchTimer.Stop();
            await GuardAsync(SearchAsync);
        };
        categories.SelectionChanged += (_, _) => ChangeCategory();
        folders.Error += async message =>
        {
            if (!savingFoldersForClose) await DesktopDialogs.NoticeAsync(this, "Active Folders", message);
        };
        folders.SelectionChanged += (_, _) =>
        {
            if (changingView) return;
            folders.RememberSelection(viewState);
            if (folders.SelectedRules is not null && categories.SelectedIndex != 0)
                categories.SelectedIndex = 0;
            ScheduleSearch();
        };
        searchTimer.Tick += async (_, _) =>
        {
            searchTimer.Stop();
            await GuardAsync(SearchAsync);
        };
        reconcileTimer.Tick += async (_, _) =>
        {
            if (workspace is not null && schedule.Due(Environment.TickCount64))
                await GuardAsync(async () => await RefreshAsync(quiet: true));
        };
        reconcileTimer.Start();

        var libraryBar = ButtonBar(openLibrary, createLibrary, showRoot, settings, help);
        var documentBar = ButtonBar(newDocument, newCabinet, addNote, newChronicle, recordAudio, refresh, issuesButton);
        var toolbar = new StackPanel
        {
            Spacing = 9,
            Children = { location, libraryBar, documentBar }
        };

        var searchBar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 9 };
        searchBar.Children.Add(categories);
        searchBar.Children.Add(filter);
        Grid.SetColumn(filter, 1);
        searchBar.Children.Add(resultCount);
        Grid.SetColumn(resultCount, 2);

        var metadata = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 8 };
        metadata.Children.Add(detailTitle);
        var scrollDetails = new ScrollViewer { Content = detail };
        metadata.Children.Add(scrollDetails);
        Grid.SetRow(scrollDetails, 1);
        var rowActions = ButtonBar(openAttachment, editRecord, exportChecked, deleteChecked);
        metadata.Children.Add(rowActions);
        Grid.SetRow(rowActions, 2);

        var resultsArea = new Grid { RowDefinitions = new RowDefinitions("Auto,*,6,200"), RowSpacing = 8 };
        resultsArea.Children.Add(new StackPanel { Spacing = 5, Children = { searchBar, activeScope } });
        resultsArea.Children.Add(results);
        Grid.SetRow(results, 1);
        var rowSplitter = new GridSplitter { ResizeDirection = GridResizeDirection.Rows, HorizontalAlignment = HorizontalAlignment.Stretch };
        resultsArea.Children.Add(rowSplitter);
        Grid.SetRow(rowSplitter, 2);
        resultsArea.Children.Add(metadata);
        Grid.SetRow(metadata, 3);

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("285,6,*"), ColumnSpacing = 8 };
        body.ColumnDefinitions[0].MinWidth = 200;
        body.Children.Add(folders);
        var columnSplitter = new GridSplitter { ResizeDirection = GridResizeDirection.Columns, VerticalAlignment = VerticalAlignment.Stretch };
        body.Children.Add(columnSplitter);
        Grid.SetColumn(columnSplitter, 1);
        body.Children.Add(resultsArea);
        Grid.SetColumn(resultsArea, 2);

        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 12, Margin = new Thickness(16, 14) };
        layout.Children.Add(toolbar);
        layout.Children.Add(body);
        Grid.SetRow(body, 1);
        layout.Children.Add(status);
        Grid.SetRow(status, 2);
        Content = layout;
        AttachDropTarget(results);
        AttachDropTarget(body);
        AddShortcuts(openLibrary, createLibrary, newDocument, editRecord, refresh, settings, help);
        Closing += async (_, args) =>
        {
            if (acceptingClose) return;
            args.Cancel = true;
            if (checkingClose) return;
            checkingClose = true;
            try
            {
                if (!await SaveFoldersBeforeLeavingAsync()) return;
                await CloseWorkspaceAsync();
                acceptingClose = true;
                Close();
            }
            finally { checkingClose = false; }
        };
        SelectionChanged();
    }

    ResultRow? Selected => results.SelectedItem as ResultRow;
    static string RowKey(Record record) => RecordIssue.Key(record);

    Button Action(string label, string id, Func<Task> action)
    {
        var button = new Button { Content = label, MinHeight = 32, CornerRadius = new CornerRadius(0), Margin = new Thickness(0, 0, 6, 3) };
        DesktopDialogs.Label(button, label, id);
        button.Click += async (_, _) => await GuardAsync(action);
        return button;
    }

    static WrapPanel ButtonBar(params Button[] buttons)
    {
        var panel = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var button in buttons) panel.Children.Add(button);
        return panel;
    }

    void AddResultColumns()
    {
        results.Columns.Add(new DataGridTemplateColumn
        {
            Header = "Check",
            Width = new DataGridLength(76),
            IsReadOnly = true,
            CellTemplate = new FuncDataTemplate<ResultRow>((row, _) =>
            {
                var check = new CheckBox { IsChecked = row?.Checked, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                if (row is null) return check;
                DesktopDialogs.Label(check, "Check " + row.Title);
                check.IsCheckedChanged += (_, _) =>
                {
                    row.Checked = check.IsChecked == true;
                    if (row.Checked) checkedRecords.Add(RowKey(row.Record));
                    else checkedRecords.Remove(RowKey(row.Record));
                    UpdateActions();
                };
                return check;
            })
        });
        Column("Title", nameof(ResultRow.Title), new DataGridLength(2.8, DataGridLengthUnitType.Star), 239);
        Column("Author", nameof(ResultRow.Author), new DataGridLength(1.45, DataGridLengthUnitType.Star), 100);
        Column("Year", nameof(ResultRow.Year), new DataGridLength(68), 68);
        Column("Venue", nameof(ResultRow.Venue), new DataGridLength(1.15, DataGridLengthUnitType.Star), 89);
        Column("Added", nameof(ResultRow.Date), new DataGridLength(94), 80);
        Column("Review", nameof(ResultRow.Review), new DataGridLength(100), 80);
        Column("Score", nameof(ResultRow.Score), new DataGridLength(74), 74);
        Column("Issue", nameof(ResultRow.Issue), new DataGridLength(121), 75);
    }

    void Column(string title, string property, DataGridLength width, double minimum)
    {
        results.Columns.Add(new DataGridTextColumn
        {
            Header = title, Binding = new Binding(property), Width = width, MinWidth = minimum, IsReadOnly = true
        });
    }

    void AddShortcuts(Button openLibrary, Button createLibrary, Button newItem, Button edit, Button refreshButton, Button settings, Button help)
    {
        KeyModifiers primary = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        KeyDown += (_, e) =>
        {
            Button? command = null;
            if (e.KeyModifiers == primary)
            {
                command = e.Key switch { Key.O => openLibrary, Key.N => newItem, Key.OemComma => settings, _ => null };
                if (e.Key == Key.F)
                {
                    filter.Focus();
                    filter.SelectAll();
                    e.Handled = true;
                    return;
                }
            }
            else if (e.KeyModifiers == (primary | KeyModifiers.Shift) && e.Key == Key.L)
                command = createLibrary;
            else if (e.KeyModifiers == KeyModifiers.None)
                command = e.Key switch { Key.F2 => edit, Key.F5 => refreshButton, Key.F1 => help, _ => null };
            if (command?.IsEnabled == true)
            {
                command.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                e.Handled = true;
            }
        };
    }

    void ScheduleSearch()
    {
        searchCancellation?.Cancel();
        searchTimer.Stop();
        searchTimer.Start();
    }

    void ChangeCategory()
    {
        if (changingView || categories.SelectedIndex < 0) return;
        category = Library.Categories[categories.SelectedIndex];
        viewState.Category = category;
        changingView = true;
        filter.Text = viewState.Searches.GetValueOrDefault(category, "");
        changingView = false;
        ScheduleSearch();
        UpdateActions();
    }

    void SelectionChanged()
    {
        var item = Selected;
        detailTitle.Text = item?.Title ?? "Select a record";
        detail.Text = item is null ? "" : Describe(item.Record);
        if (item is not null)
            selectedRows[category] = RowKey(item.Record);
        UpdateActions();
    }

    static string Describe(Record record)
    {
        var fields = new[]
        {
            ("Author", record.Author), ("Venue", record.Venue), ("Year", record.Year),
            ("Source", record.Source), ("Added", record.Date), ("Review", record.Status),
            ("Score", record.Score), ("Import", record.AddedVia), ("Attachment", record.Attachment)
        };
        string metadata = string.Join("   ·   ", fields.Where(field => !string.IsNullOrWhiteSpace(field.Item2))
            .Select(field => field.Item1 + "  " + field.Item2));
        return metadata + (string.IsNullOrWhiteSpace(record.Details) ? "" : Environment.NewLine + Environment.NewLine + record.Details);
    }

    void UpdateActions()
    {
        bool ready = workspace is not null && !operationInProgress;
        bool rowAvailable = ready && Selected is not null;
        newDocument.IsEnabled = newCabinet.IsEnabled = newChronicle.IsEnabled = addNote.IsEnabled =
            recordAudio.IsEnabled = showRoot.IsEnabled = refresh.IsEnabled = issuesButton.IsEnabled = ready;
        filter.IsEnabled = categories.IsEnabled = ready;
        editRecord.IsEnabled = openAttachment.IsEnabled = rowAvailable;
        bool anyChecked = ready && presented.Any(row => row.Checked);
        exportChecked.IsEnabled = deleteChecked.IsEnabled = anyChecked;
    }

    async Task GuardAsync(Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception error) { await DesktopDialogs.NoticeAsync(this, "Tracker", error.Message); }
    }
}
