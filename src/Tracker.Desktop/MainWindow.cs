using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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
    readonly TextBlock location = new() { Text = "Library", FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 150 };
    readonly TextBlock status = new() { Text = "No library open", TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock activeScope = new() { IsVisible = false, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock resultCount = new() { Text = "0 records", VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock detailTitle = new() { FontSize = 23, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    readonly StackPanel recordFields = new() { Spacing = 12 };
    readonly TextBlock recordStatus = new() { FontWeight = FontWeight.SemiBold };
    readonly TextBlock detailCaption = new() { Text = "Details and keywords", FontWeight = FontWeight.SemiBold };
    readonly TextBlock selectionCount = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly Border selectionBar = new();
    readonly Border noLibrary = new();
    readonly Grid workbench = new();
    readonly SelectableTextBlock detail = new() { TextWrapping = TextWrapping.Wrap };
    readonly TextBox filter = new() { PlaceholderText = "Search title, author, venue, or details", MinWidth = 160 };
    readonly TabStrip categories = new() { ItemsSource = CategoryLabels, SelectedIndex = 0 };
    readonly DataGrid results = new()
    {
        AutoGenerateColumns = false,
        IsReadOnly = false,
        GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
        SelectionMode = DataGridSelectionMode.Single,
        RowHeight = 40,
        ColumnHeaderHeight = 39,
        HorizontalGridLinesBrush = DesktopPalette.Border,
        Background = DesktopPalette.Surface,
        RowBackground = DesktopPalette.Surface
    };
    readonly ActiveFoldersPane folders = new();
    readonly Button editRecord;
    readonly Button openAttachment;
    readonly Button exportChecked;
    readonly Button deleteChecked;
    readonly Button newDocument;
    readonly MenuItem newCabinet;
    readonly MenuItem addNote;
    readonly MenuItem newChronicle;
    readonly MenuItem recordAudio;
    readonly MenuItem showRoot;
    readonly Button refresh;
    readonly MenuItem issuesButton;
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
        Width = 1350;
        Height = 850;
        MinWidth = 780;
        Background = DesktopPalette.Canvas;
        Foreground = DesktopPalette.Ink;
        MinHeight = 525;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        using var icon = AssetLoader.Open(new Uri("avares://Tracker.Desktop/Assets/Tracker.png"));
        Icon = new WindowIcon(icon);

        var openLibrary = MenuAction("Open library…", "OpenLibrary", PickLibraryAsync);
        var createLibrary = MenuAction("New library…", "NewLibrary", NewLibraryAsync);
        showRoot = MenuAction("Show library folder", "ShowLibraryFolder", ShowLibraryFolderAsync);
        var settings = MenuAction("Settings", "Settings", SettingsAsync);
        var help = MenuAction("Help", "Help", HelpAsync);
        newDocument = Action("Add document", "NewDocument", () => ImportAsync("documents"));
        newCabinet = MenuAction("Cabinet file", "NewCabinet", () => ImportAsync("cabinets"));
        addNote = MenuAction("Note", "NewNote", () => AddNoteAsync("documents"));
        newChronicle = MenuAction("Chronicle", "NewChronicle", () => AddNoteAsync("chronicles"));
        recordAudio = MenuAction("Audio recording", "NewRecording", RecordAsync);
        refresh = Action("Refresh", "Refresh", () => RefreshAsync());
        issuesButton = MenuAction("Library issues", "Issues", IssuesAsync);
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

        Content = BuildWorkspace(openLibrary, createLibrary, settings, help);
        AttachDropTarget(results);
        AttachDropTarget(workbench);
        AddShortcuts();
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
        var button = new Button { Content = label, MinHeight = 36, Padding = new Thickness(13, 7), CornerRadius = new CornerRadius(0) };
        DesktopDialogs.Label(button, label, id);
        button.Click += async (_, _) => await GuardAsync(action);
        return button;
    }

    void AddResultColumns()
    {
        results.Columns.Add(new DataGridTemplateColumn
        {
            Header = "",
            Width = new DataGridLength(48),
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
        Column("Title", nameof(ResultRow.Title), new DataGridLength(2.2, DataGridLengthUnitType.Star), 200, emphasize: true);
        Column("Author", nameof(ResultRow.Author), new DataGridLength(1.25, DataGridLengthUnitType.Star), 131);
        Column("Year", nameof(ResultRow.Year), new DataGridLength(72), 70);
        Column("Review", nameof(ResultRow.Review), new DataGridLength(105), 96);
        Column("Venue", nameof(ResultRow.Venue), new DataGridLength(165), 120, visible: false);
        Column("Added", nameof(ResultRow.Date), new DataGridLength(101), 86, visible: false);
        Column("Score", nameof(ResultRow.Score), new DataGridLength(74), 74, visible: false);
        Column("Issue", nameof(ResultRow.Issue), new DataGridLength(145), 120, visible: false);
    }

    void Column(string title, string property, DataGridLength width, double minimum, bool visible = true, bool emphasize = false)
    {
        results.Columns.Add(new DataGridTextColumn
        {
            Header = title, Binding = new Binding(property), Width = width, MinWidth = minimum, IsReadOnly = true, IsVisible = visible,
            FontWeight = emphasize ? FontWeight.SemiBold : FontWeight.Normal
        });
    }

    void AddShortcuts()
    {
        KeyModifiers primary = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        KeyDown += async (_, e) =>
        {
            Func<Task>? command = null;
            if (e.KeyModifiers == primary)
            {
                if (e.Key == Key.F && filter.IsEnabled)
                {
                    filter.Focus();
                    filter.SelectAll();
                    e.Handled = true;
                    return;
                }

                command = e.Key switch
                {
                    Key.O => PickLibraryAsync,
                    Key.N when newDocument.IsEnabled => () => ImportAsync("documents"),
                    Key.OemComma => SettingsAsync,
                    _ => null
                };
            }
            else if (e.KeyModifiers == (primary | KeyModifiers.Shift) && e.Key == Key.L)
                command = NewLibraryAsync;
            else if (e.KeyModifiers == KeyModifiers.None)
            {
                command = e.Key switch
                {
                    Key.F2 when editRecord.IsEnabled => EditAsync,
                    Key.F5 when refresh.IsEnabled => () => RefreshAsync(),
                    Key.F1 => HelpAsync,
                    _ => null
                };
            }

            if (command is null) return;
            e.Handled = true;
            await GuardAsync(command);
        };
    }

    Task HelpAsync() => new HelpWindow().ShowDialog(this);

    void ScheduleSearch()
    {
        searchCancellation?.Cancel();
        searchTimer.Stop();
        searchTimer.Start();
    }

    void ChangeCategory()
    {
        if (changingView || categories.SelectedIndex < 0) return;
        string selectedCategory = Library.Categories[categories.SelectedIndex];
        if (selectedCategory == category) return;
        category = selectedCategory;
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
        ShowRecord(item);
        if (item is not null)
            selectedRows[category] = RowKey(item.Record);
        UpdateActions();
    }

    void UpdateActions()
    {
        bool ready = workspace is not null && !operationInProgress;
        bool rowAvailable = ready && Selected is not null;
        workbench.IsVisible = workspace is not null;
        noLibrary.IsVisible = workspace is null;
        newDocument.IsEnabled = newCabinet.IsEnabled = newChronicle.IsEnabled = addNote.IsEnabled =
            recordAudio.IsEnabled = showRoot.IsEnabled = refresh.IsEnabled = issuesButton.IsEnabled = ready;
        filter.IsEnabled = categories.IsEnabled = ready;
        editRecord.IsEnabled = openAttachment.IsEnabled = rowAvailable;
        int count = ready ? presented.Count(row => row.Checked) : 0;
        selectionCount.Text = count == 1 ? "1 record checked" : $"{count:N0} records checked";
        selectionBar.IsVisible = exportChecked.IsEnabled = deleteChecked.IsEnabled = count > 0;
    }

    async Task GuardAsync(Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception error) { await DesktopDialogs.NoticeAsync(this, "Tracker", error.Message); }
    }
}
