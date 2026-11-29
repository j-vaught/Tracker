using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Tracker;

namespace Tracker.Desktop;

internal sealed class ImportWindow : Window
{
    readonly string root, cache, category;
    readonly DocumentImportSession single;
    readonly DocumentImportSession bulk;
    readonly DocumentImportSession dropped;
    readonly AdditionUndoHistory additions;
    readonly TabControl tabs = new();
    readonly ListBox singleList = new(), bulkList = new(), dropList = new();
    readonly StackPanel singleEditor = new(), bulkEditor = new();
    readonly StackPanel dropEditor = new();
    readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    readonly TextBlock progress = new() { TextWrapping = TextWrapping.Wrap };
    readonly Button addSingleButton = Named(new Button { Content = "Add to library", IsEnabled = false, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(10) }, "Add selected file to library");
    readonly Button undoButton = Named(new Button { Content = "Undo latest addition", IsEnabled = false }, "Undo latest addition");
    readonly Button cancelButton = Named(new Button { Content = "Close" }, "Close import window or stop the current operation");
    readonly Dictionary<string, TextBox> editors = new(StringComparer.Ordinal);
    readonly Dictionary<string, ComboBox> choiceEditors = new(StringComparer.Ordinal);
    readonly HashSet<string> dirty = new(StringComparer.Ordinal);
    CancellationTokenSource? operation;
    ImportDraft? activeDraft;
    string lastFolder;
    bool busy;
    bool updatingLists;

    public event EventHandler? LibraryChanged;

    public ImportWindow(string libraryRoot, string cachePath, string category, IReadOnlyList<string>? droppedFiles = null)
    {
        root = Path.GetFullPath(libraryRoot);
        cache = cachePath;
        this.category = Library.Categories.Contains(category) ? category : "documents";
        single = new(this.category, "Single");
        bulk = new(this.category, "Bulk");
        dropped = new(this.category, "Drop");
        additions = new(root);
        additions.RequireRoot(root);
        lastFolder = ImportLocations.Find(root, this.category);

        Title = this.category == "cabinets" ? "Add cabinet" : "Add document";
        Width = 1120;
        Height = 760;
        MinWidth = 820;
        MinHeight = 580;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Content = BuildLayout();
        tabs.SelectionChanged += (_, e) =>
        {
            if (ReferenceEquals(e.Source, tabs)) ShowCurrentSelection();
        };
        undoButton.Click += async (_, _) => await UndoAsync();
        cancelButton.Click += (_, _) => { if (busy) operation?.Cancel(); else Close(); };
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnDragOver, RoutingStrategies.Tunnel);
        AddHandler(DragDrop.DropEvent, OnDrop, RoutingStrategies.Tunnel);
        if (droppedFiles is { Count: > 0 })
        {
            Queue(dropped, droppedFiles);
            tabs.SelectedIndex = 2;
        }
        ShowCurrentSelection();
        Closed += (_, _) => operation?.Cancel();
    }

    Control BuildLayout()
    {
        tabs.Items.Add(BuildSinglePage());
        tabs.Items.Add(BuildBulkPage());
        tabs.Items.Add(BuildDropPage());
        tabs.Margin = new Thickness(18, 0, 18, 0);
        tabs.Background = DesktopPalette.Canvas;
        var heading = new StackPanel { Spacing = 4, Margin = new Thickness(24, 18, 24, 6) };
        string headingTitle = this.category switch { "cabinets" => "Add a cabinet", "chronicles" => "Add a chronicle", _ => "Add a document" };
        heading.Children.Add(new TextBlock { Text = headingTitle, FontSize = 24, FontWeight = FontWeight.Bold, Foreground = DesktopPalette.Ink });
        heading.Children.Add(new TextBlock { Text = "Choose a source, review its metadata, then add it to your library.", Foreground = DesktopPalette.Muted });
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), Margin = new Thickness(20, 8, 20, 14), ColumnSpacing = 8, RowSpacing = 4 };
        footer.Children.Add(status);
        footer.Children.Add(progress);
        Grid.SetRow(progress, 1);
        footer.Children.Add(undoButton);
        Grid.SetColumn(undoButton, 1);
        Grid.SetRowSpan(undoButton, 2);
        DesktopPalette.Secondary(undoButton);
        DesktopPalette.Secondary(cancelButton);
        undoButton.Margin = new Thickness(8, 0);
        footer.Children.Add(cancelButton);
        Grid.SetColumn(cancelButton, 2);
        Grid.SetRowSpan(cancelButton, 2);
        var rootGrid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Background = DesktopPalette.Canvas };
        rootGrid.Children.Add(heading);
        Grid.SetRow(tabs, 1);
        rootGrid.Children.Add(tabs);
        var footerBorder = new Border { Child = footer, BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = DesktopPalette.Border, Background = DesktopPalette.Surface, Padding = new Thickness(4, 8, 4, 0) };
        rootGrid.Children.Add(footerBorder);
        Grid.SetRow(footerBorder, 2);
        return rootGrid;
    }

    Control BuildSinglePage()
    {
        var page = new TabItem { Header = "Single file" };
        var browse = Named(new Button { Content = "Choose file…", HorizontalAlignment = HorizontalAlignment.Stretch }, "Choose source file");
        browse.Click += async (_, _) => await BrowseFilesAsync(single, singleList, false);
        addSingleButton.Click += async (_, _) => await AddSingleAsync();
        DesktopPalette.Secondary(browse);
        StylePrimary(addSingleButton);
        var layout = TwoPane(singleList, singleEditor, "Source file", "Review metadata", browse);
        page.Content = PageWithFooter(layout, addSingleButton);
        singleList.SelectionChanged += (_, _) => QueueSelectionChanged(0);
        return page;
    }

    Control BuildBulkPage()
    {
        var page = new TabItem { Header = "Folder batch" };
        var layout = TwoPane(bulkList, bulkEditor, "Source queue", "Review metadata");
        var actions = new WrapPanel { Orientation = Orientation.Horizontal, ItemWidth = double.NaN, Margin = new Thickness(10) };
        var chooseFolder = Named(new Button { Content = "Choose source folder…", Margin = new Thickness(3) }, "Choose source folder");
        var chooseFiles = Named(new Button { Content = "Add files…", Margin = new Thickness(3) }, "Add files to bulk queue");
        var check = Named(new Button { Content = "Check all", Margin = new Thickness(3) }, "Check all bulk files");
        var uncheck = Named(new Button { Content = "Uncheck all", Margin = new Thickness(3) }, "Uncheck all bulk files");
        var autofill = Named(new Button { Content = "Autofill checked", Margin = new Thickness(3) }, "Autofill checked bulk files");
        var apply = Named(new Button { Content = "Apply shared fields…", Margin = new Thickness(3) }, "Apply shared fields to checked bulk files");
        var create = Named(new Button { Content = "Create checked", Margin = new Thickness(3) }, "Create checked bulk records");
        chooseFolder.Click += async (_, _) => await BrowseFolderAsync();
        chooseFiles.Click += async (_, _) => await BrowseFilesAsync(bulk, bulkList, true);
        check.Click += (_, _) => { foreach (var d in bulk.Entries) if (!d.Imported) d.Checked = true; RefreshLists(); };
        uncheck.Click += (_, _) => { foreach (var d in bulk.Entries) d.Checked = false; RefreshLists(); };
        autofill.Click += async (_, _) => await RunBulkAsync(false);
        apply.Click += (_, _) => ApplySharedFields();
        create.Click += async (_, _) => await RunBulkAsync(true);
        foreach (var button in new[] { chooseFolder, chooseFiles, check, uncheck, autofill, apply, create })
        {
            DesktopPalette.Secondary(button);
            actions.Children.Add(button);
        }
        StylePrimary(create);
        page.Content = PageWithFooter(layout, actions);
        bulkList.SelectionChanged += (_, _) => QueueSelectionChanged(1);
        return page;
    }

    Control BuildDropPage()
    {
        var page = new TabItem { Header = "Drop files" };
        var intro = new TextBlock { Text = "Drop files anywhere in this window, or choose files from multiple folders.", Margin = new Thickness(12), TextWrapping = TextWrapping.Wrap, Foreground = DesktopPalette.Muted };
        dropList.SelectionChanged += (_, _) => QueueSelectionChanged(2);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(10) };
        var add = Named(new Button { Content = "Choose files…" }, "Choose files for drop queue");
        var autofill = Named(new Button { Content = "Autofill checked" }, "Autofill checked drop files");
        var create = Named(new Button { Content = "Create checked" }, "Create checked drop records");
        add.Click += async (_, _) => await BrowseFilesAsync(dropped, dropList, true);
        autofill.Click += async (_, _) => await RunQueueAsync(dropped, false);
        create.Click += async (_, _) => await RunQueueAsync(dropped, true);
        DesktopPalette.Secondary(add);
        DesktopPalette.Secondary(autofill);
        StylePrimary(create);
        actions.Children.Add(add); actions.Children.Add(autofill); actions.Children.Add(create);
        var dropLayout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        dropLayout.Children.Add(new Border { Child = intro });
        var split = TwoPane(dropList, dropEditor, "Drop queue", "Review metadata");
        dropLayout.Children.Add(split);
        Grid.SetRow(split, 1);
        var bottom = new Border { Child = actions, Background = DesktopPalette.Surface, BorderBrush = DesktopPalette.Border, BorderThickness = new Thickness(0, 1, 0, 0) };
        dropLayout.Children.Add(bottom);
        Grid.SetRow(bottom, 2);
        page.Content = dropLayout;
        return page;
    }

    static Control PageWithFooter(Control content, Control actions)
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        grid.Children.Add(content);
        var footer = new Border { Child = actions, BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = DesktopPalette.Border, Background = DesktopPalette.Surface, Padding = new Thickness(4, 6) };
        grid.Children.Add(footer);
        Grid.SetRow(footer, 1);
        return grid;
    }

    static Control TwoPane(Control left, Control right, string leftTitle, string rightTitle, Button? browse = null)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("274,*"), Margin = new Thickness(0, 0, 0, 14), ColumnSpacing = 14 };
        grid.Children.Add(Pane(left, leftTitle, true, browse));
        grid.Children.Add(Pane(right, rightTitle, false));
        Grid.SetColumn(grid.Children[1], 1);
        return grid;
    }

    static Border Pane(Control content, string title, bool queue, Button? browse = null)
    {
        var panel = new DockPanel();
        var label = new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeight.Bold, Foreground = DesktopPalette.Ink, Margin = new Thickness(14, 12, 14, 10) };
        DockPanel.SetDock(label, Dock.Top);
        panel.Children.Add(label);
        if (browse is not null)
        {
            browse.Margin = new Thickness(14, 0, 14, 8);
            DockPanel.SetDock(browse, Dock.Top);
            panel.Children.Add(browse);
        }
        content.Margin = queue ? new Thickness(8, 0, 8, 8) : new Thickness(14, 0, 14, 14);
        if (content is ListBox list)
        {
            list.Background = DesktopPalette.Surface;
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        }
        Control body = queue ? content : new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        panel.Children.Add(body);
        return new Border { Child = panel, Background = queue ? DesktopPalette.Sidebar : DesktopPalette.Surface, BorderBrush = DesktopPalette.Border, BorderThickness = new Thickness(1), Padding = new Thickness(0) };
    }

    static void StylePrimary(Button button)
    {
        button.Background = DesktopPalette.Accent;
        button.Foreground = DesktopPalette.Surface;
        button.FontWeight = FontWeight.SemiBold;
        button.Padding = new Thickness(18, 9);
        button.CornerRadius = new CornerRadius(0);
    }

    async Task BrowseFolderAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose a folder to scan",
            SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(lastFolder)
        });
        var folder = folders.FirstOrDefault();
        if (folder?.Path is not { } uri) return;
        lastFolder = uri.LocalPath;
        try { ImportLocations.Remember(root, category, lastFolder); } catch (Exception ex) { status.Text = "Could not save the source folder preference: " + ex.Message; }
        try
        {
            foreach (var file in Directory.EnumerateFiles(lastFolder).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                if (category == "cabinets" || new[] { ".pdf", ".txt", ".md" }.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)) bulk.Get(file);
            RefreshLists();
            status.Text = $"Loaded files from {lastFolder}. Check the entries to queue them.";
        }
        catch (Exception ex) { status.Text = "Could not list that folder: " + ex.Message; }
    }

    async Task BrowseFilesAsync(DocumentImportSession session, ListBox list, bool multiple)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = multiple ? "Choose source files" : "Choose a source file",
            AllowMultiple = multiple,
            SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(lastFolder)
        });
        var paths = files.Select(file => file.TryGetLocalPath()).OfType<string>().ToArray();
        if (paths.Length == 0) return;
        lastFolder = Path.GetDirectoryName(paths[^1]) ?? lastFolder;
        Queue(session, paths);
        try { ImportLocations.Remember(root, category, lastFolder); }
        catch (Exception ex) { status.Text = "Could not save the source folder preference: " + ex.Message; }
        if (ReferenceEquals(session, single)) list.SelectedIndex = list.ItemCount - 1;
    }

    void Queue(DocumentImportSession session, IEnumerable<string> paths)
    {
        foreach (string file in paths.Where(File.Exists))
        {
            var draft = session.Get(file);
            if (!draft.Imported) draft.Checked = true;
        }
        RefreshLists();
    }

    void RefreshLists()
    {
        FlushEditor();
        updatingLists = true;
        try
        {
            SetDraftItems(singleList, single.Entries);
            SetDraftItems(bulkList, bulk.Entries);
            SetDraftItems(dropList, dropped.Entries);
        }
        finally { updatingLists = false; }
        ShowCurrentSelection();
    }

    void QueueSelectionChanged(int page)
    {
        if (!updatingLists && tabs.SelectedIndex == page) ShowCurrentSelection();
    }

    void ShowCurrentSelection()
    {
        switch (tabs.SelectedIndex)
        {
            case 0: ShowSelected(single, singleList, singleEditor); break;
            case 1: ShowSelected(bulk, bulkList, bulkEditor); break;
            case 2: ShowSelected(dropped, dropList, dropEditor); break;
        }
        addSingleButton.IsEnabled = single.Entries.ElementAtOrDefault(singleList.SelectedIndex) is { Imported: false };
    }

    static void SetDraftItems(ListBox list, IEnumerable<ImportDraft> drafts)
    {
        int selected = list.SelectedIndex;
        list.ItemsSource = null;
        list.Items.Clear();
        foreach (var draft in drafts)
        {
            var check = Named(new CheckBox { Tag = draft, Content = $"{Path.GetFileName(draft.SourceFile)}  ·  {draft.Status}", IsChecked = draft.Checked, IsEnabled = !draft.Imported, Margin = new Thickness(3) }, $"Include {Path.GetFileName(draft.SourceFile)} in the queue");
            check.IsCheckedChanged += (_, _) => { draft.Checked = check.IsChecked == true && !draft.Imported; UpdateListLabel(check); };
            list.Items.Add(check);
        }
        if (selected >= 0 && selected < list.ItemCount) list.SelectedIndex = selected;
    }

    static void UpdateListLabel(CheckBox check)
    {
        if (check.Tag is ImportDraft draft) check.Content = $"{Path.GetFileName(draft.SourceFile)}  ·  {draft.Status}";
    }


    void ShowSelected(DocumentImportSession session, ListBox list, StackPanel host)
    {
        FlushEditor();
        int index = list.SelectedIndex;
        activeDraft = session.Entries.ElementAtOrDefault(index);
        host.Children.Clear(); editors.Clear(); choiceEditors.Clear(); dirty.Clear();
        if (activeDraft is null)
        {
            host.Children.Add(new TextBlock { Text = "Choose a file from the left to review its metadata.", Foreground = DesktopPalette.Muted, TextWrapping = TextWrapping.Wrap });
            UpdateStatus();
            return;
        }
        var fileName = new TextBlock
        {
            Text = Path.GetFileName(activeDraft.SourceFile), TextTrimming = TextTrimming.CharacterEllipsis,
            FontSize = 18, FontWeight = FontWeight.SemiBold, Foreground = DesktopPalette.Ink,
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTip.SetTip(fileName, activeDraft.SourceFile);
        var source = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10, Margin = new Thickness(0, 3, 0, 10) };
        source.Children.Add(fileName);
        if (ReferenceEquals(session, single) && Path.GetExtension(activeDraft.SourceFile).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            var autofill = Named(new Button { Content = "Autofill from PDF" }, "Autofill metadata and text from the selected source file");
            DesktopPalette.Secondary(autofill);
            autofill.Click += async (_, _) => await AutofillSingleAsync();
            source.Children.Add(autofill);
            Grid.SetColumn(autofill, 1);
        }
        host.Children.Add(source);
        string[] fields = ["Title", "Author", "Year", "Venue", "Source", "Date", "Score (0–100)", "Review", "Category"];
        var fieldGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), RowSpacing = 8, ColumnSpacing = 12 };
        int fieldRow = 0;
        foreach (string field in fields)
        {
            if (category == "cabinets" && field == "Category") continue;
            int row = fieldRow / 3, column = fieldRow % 3;
            while (fieldGrid.RowDefinitions.Count <= row) fieldGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var cell = new StackPanel { Spacing = 2 };
            var label = new TextBlock { Text = field, Margin = new Thickness(2, 2, 2, 1), FontSize = 12, Foreground = DesktopPalette.Muted };
            cell.Children.Add(label);
            if (field == "Review" || field == "Category")
            {
                var input = Named(new ComboBox { MinHeight = 34, CornerRadius = new CornerRadius(0), HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = !activeDraft.Imported, HorizontalContentAlignment = HorizontalAlignment.Stretch }, field);
                var options = field == "Review"
                    ? new[] { ("1", "Unreviewed"), ("2", "Abstract"), ("3", "Skim"), ("4", "Read") }
                    : new[] { ("documents", "Documents"), ("chronicles", "Chronicles"), ("cabinets", "Cabinets") };
                foreach (var option in options) input.Items.Add(new ComboBoxItem { Content = option.Item2, Tag = option.Item1 });
                string current = DocumentImportSession.Read(activeDraft.Value, field);
                int selected = Array.FindIndex(options, option => option.Item1 == current);
                if (selected < 0 && current.Length > 0)
                {
                    selected = input.ItemCount;
                    input.Items.Add(new ComboBoxItem { Content = current, Tag = current });
                }
                input.SelectedIndex = selected;
                TrackChoice(activeDraft, field, input);
                cell.Children.Add(input);
            }
            else
            {
                var input = Named(new TextBox { Text = DocumentImportSession.Read(activeDraft.Value, field), MinHeight = 34, CornerRadius = new CornerRadius(0), BorderBrush = DesktopPalette.Border, IsEnabled = !activeDraft.Imported }, field);
                TrackEdit(activeDraft, field, input);
                cell.Children.Add(input);
            }
            fieldGrid.Children.Add(cell);
            Grid.SetRow(cell, row); Grid.SetColumn(cell, column);
            fieldRow++;
        }
        host.Children.Add(fieldGrid);
        var detailsLabel = new TextBlock { Text = "Details and keywords", FontSize = 13, FontWeight = FontWeight.Bold, Foreground = DesktopPalette.Muted, Margin = new Thickness(2, 16, 2, 6) };
        var details = Named(new TextBox { Text = activeDraft.Value.Details, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 120, Height = 142, CornerRadius = new CornerRadius(0), BorderBrush = DesktopPalette.Border, VerticalContentAlignment = VerticalAlignment.Top, IsEnabled = !activeDraft.Imported }, "Details / keywords");
        host.Children.Add(detailsLabel);
        host.Children.Add(details);
        TrackEdit(activeDraft, "Details / keywords", details);
        UpdateStatus();
    }

    void TrackEdit(ImportDraft draft, string field, TextBox input)
    {
        editors[field] = input;
        string initialText = input.Text ?? "";
        input.TextChanged += (_, _) =>
        {
            if (!ReferenceEquals(activeDraft, draft) || !editors.TryGetValue(field, out var current) ||
                !ReferenceEquals(current, input) || string.Equals(input.Text ?? "", initialText, StringComparison.Ordinal))
                return;
            dirty.Add(field);
            draft.EditedFields.Add(field);
        };
    }

    void TrackChoice(ImportDraft draft, string field, ComboBox input)
    {
        choiceEditors[field] = input;
        int initialIndex = input.SelectedIndex;
        input.SelectionChanged += (_, _) =>
        {
            if (!ReferenceEquals(activeDraft, draft) || !choiceEditors.TryGetValue(field, out var current) ||
                !ReferenceEquals(current, input) || input.SelectedIndex == initialIndex) return;
            dirty.Add(field);
            draft.EditedFields.Add(field);
        };
    }

    void FlushEditor()
    {
        if (activeDraft is null) return;
        foreach (var (field, input) in editors)
        {
            if (!dirty.Contains(field)) continue;
            if (field == "Date") activeDraft.Value.Date = input.Text ?? "";
            else DocumentImportSession.Write(activeDraft.Value, field, input.Text ?? "");
        }
        foreach (var (field, input) in choiceEditors)
        {
            if (!dirty.Contains(field) || input.SelectedItem is not ComboBoxItem selected) continue;
            DocumentImportSession.Write(activeDraft.Value, field, selected.Tag?.ToString() ?? "");
        }
    }

    async Task AddSingleAsync()
    {
        FlushEditor();
        if (activeDraft is null) { status.Text = "Choose a source file first."; return; }
        if (DocumentImportSession.Validate(activeDraft) is { } problem) { status.Text = problem; return; }
        if (!await ConfirmAsync([activeDraft.Value])) return;
        await AddDraftsAsync([activeDraft], "Single");
    }

    async Task RunBulkAsync(bool create) => await RunQueueAsync(bulk, create);

    async Task RunQueueAsync(DocumentImportSession session, bool create)
    {
        FlushEditor();
        var selected = session.Entries.Where(d => d.Checked && !d.Imported).ToArray();
        if (selected.Length == 0) { status.Text = "Check one or more files first."; return; }
        if (!create)
        {
            IProgress<string> report = new Progress<string>(message => progress.Text = message);
            await ProcessAsync(() => DocumentImportSession.Autofill(selected, operation!.Token, report));
            dirty.Clear();
            RefreshLists();
            return;
        }
        foreach (var draft in selected) if (DocumentImportSession.Validate(draft) is { } error) { draft.Status = "Not added: " + error; }
        var valid = selected.Where(d => DocumentImportSession.Validate(d) is null).ToArray();
        if (valid.Length == 0) { RefreshLists(); status.Text = "No checked files passed validation. Correct their entries and retry."; return; }
        if (!await ConfirmAsync(valid.Select(d => d.Value).ToArray())) return;
        await AddDraftsAsync(valid, "Bulk");
    }

    internal async Task AutofillSingleAsync()
    {
        var selectedDraft = single.Entries.ElementAtOrDefault(singleList.SelectedIndex);
        if (selectedDraft is null) { status.Text = "Choose a source file first."; return; }
        if (ReferenceEquals(activeDraft, selectedDraft)) FlushEditor();
        selectedDraft.Checked = true;
        ImportDraft[] selected = [selectedDraft];
        IProgress<string> report = new Progress<string>(message => progress.Text = message);
        await ProcessAsync(() => DocumentImportSession.Autofill(selected, operation!.Token, report));
        dirty.Clear();
        RefreshLists();
        progress.Text = selectedDraft.Status;
    }

    async Task AddDraftsAsync(IReadOnlyList<ImportDraft> drafts, string via)
    {
        int added = 0;
        IProgress<string> report = new Progress<string>(message => progress.Text = message);
        await ProcessAsync(() =>
        {
            using var library = new Library(root, cache, additions);
            using var batch = drafts.Count > 1 ? additions.BeginBatch() : null;
            int n = 0;
            foreach (var draft in drafts)
            {
                operation!.Token.ThrowIfCancellationRequested();
                report.Report($"Adding {++n}/{drafts.Count}: {Path.GetFileName(draft.SourceFile)}");
                draft.Value.Date = DateTime.Today.ToString("yyyyMMdd");
                try
                {
                    library.Add(draft.Value.Copy(), draft.SourceFile, refresh: false, addedVia: via);
                    draft.Imported = true; draft.Checked = false; draft.Status = "Added to library"; added++;
                }
                catch (Exception ex) { draft.Status = "Not added: " + ex.Message; }
            }
            if (added > 0) library.Refresh(report.Report, operation!.Token);
        });
        RefreshLists();
        if (added > 0) { LibraryChanged?.Invoke(this, EventArgs.Empty); status.Text = $"Added {added} file(s) to the library."; }
    }

    async Task ProcessAsync(Action work)
    {
        if (busy) return;
        busy = true; operation = new(); cancelButton.Content = "Stop"; cancelButton.IsEnabled = true; undoButton.IsEnabled = false;
        tabs.IsEnabled = false;
        var cts = operation;
        try { await Task.Run(work); }
        catch (OperationCanceledException) { status.Text = "Stopped. Completed additions remain available; queued files are preserved."; }
        catch (Exception ex) { status.Text = "Operation stopped: " + ex.Message; }
        finally { cts.Dispose(); if (ReferenceEquals(operation, cts)) operation = null; busy = false; tabs.IsEnabled = true; cancelButton.Content = "Close"; UpdateUndo(); }
    }

    async Task<bool> ConfirmAsync(IReadOnlyList<Record> records)
    {
        var prompt = new Window { Title = "Confirm addition", Width = 520, Height = 330, MinWidth = 420, MinHeight = 260, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var summary = new TextBlock { Text = $"Add {records.Count} file(s) to {root}? Tracker will copy the source files into the library and create V3 records. The original files will remain where they are.\n\n" + string.Join("\n", records.Take(8).Select(r => "• " + r.Title)) + (records.Count > 8 ? $"\n… and {records.Count - 8} more" : ""), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14) };
        var yes = Named(new Button { Content = "Add", IsDefault = true, MinWidth = 90 }, "Confirm addition");
        var no = Named(new Button { Content = "Cancel", IsCancel = true, MinWidth = 90 }, "Cancel addition");
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(12) };
        actions.Children.Add(no); actions.Children.Add(yes);
        var panel = new DockPanel(); DockPanel.SetDock(actions, Dock.Bottom); panel.Children.Add(actions); panel.Children.Add(new ScrollViewer { Content = summary }); prompt.Content = panel;
        bool accepted = false; yes.Click += (_, _) => { accepted = true; prompt.Close(); };
        await prompt.ShowDialog(this);
        return accepted;
    }

    void ApplySharedFields()
    {
        FlushEditor();
        if (activeDraft is null) { status.Text = "Select a source entry to use as the shared field source."; return; }
        var dialog = new Window { Title = "Apply shared fields", Width = 430, Height = 460, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var checks = new StackPanel { Margin = new Thickness(12), Spacing = 7 };
        var boxes = new List<(string, CheckBox)>();
        foreach (string field in DocumentImportSession.SharedFields.Where(f => category != "cabinets" || f != "Category"))
        { var box = new CheckBox { Content = field }; boxes.Add((field, box)); checks.Children.Add(box); }
        var apply = Named(new Button { Content = "Apply", IsDefault = true, MinWidth = 90 }, "Apply selected shared fields");
        apply.Click += (_, _) => { var fields = boxes.Where(x => x.Item2.IsChecked == true).Select(x => x.Item1).ToArray(); DocumentImportSession.ApplyShared(bulk.Entries.Where(d => d.Checked), activeDraft.Value, fields); dialog.Close(); RefreshLists(); };
        checks.Children.Add(apply); dialog.Content = new ScrollViewer { Content = checks }; dialog.ShowDialog(this);
    }

    async Task UndoAsync()
    {
        var batch = additions.Latest;
        if (busy || batch is null) return;
        var prompt = new Window { Title = "Undo addition", Width = 440, Height = 210, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var yes = Named(new Button { Content = "Undo", IsDefault = true }, "Confirm undo");
        var no = Named(new Button { Content = "Cancel", IsCancel = true }, "Cancel undo");
        bool accepted = false; yes.Click += (_, _) => { accepted = true; prompt.Close(); };
        var panel = new StackPanel { Margin = new Thickness(14), Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = $"Undo {batch.Description}? The addition will be removed only if its metadata and attachment still match the files created by this operation.", TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { no, yes } }); prompt.Content = panel;
        await prompt.ShowDialog(this);
        if (!accepted) return;
        bool undone = false;
        IReadOnlyList<Record>? records = null;
        await ProcessAsync(() => { using var library = new Library(root, cache, additions); records = additions.Undo(library, batch); library.Refresh(); undone = true; });
        if (!undone) return;
        if (records is not null)
        {
            var ids = records.Select(record => record.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var draft in single.Entries.Concat(bulk.Entries).Concat(dropped.Entries).Where(d => ids.Contains(d.Value.Id)))
            { draft.Imported = false; draft.Checked = true; draft.Status = "Undone — review details before adding again"; }
        }
        LibraryChanged?.Invoke(this, EventArgs.Empty); status.Text = "Addition undone. Your source entries remain queued."; UpdateUndo(); RefreshLists();
    }

    void UpdateUndo() { undoButton.IsEnabled = !busy && additions.Latest is not null; }
    void UpdateStatus()
    {
        if (!busy)
        {
            status.Text = tabs.SelectedIndex switch
            {
                0 => single.Entries.Count() == 0 ? "Choose a source file to review its metadata." : activeDraft is null ? "Select the queued file to review its metadata." : "Review the fields and PDF text, then add the file.",
                1 => $"{bulk.Entries.Count(d => d.Checked && !d.Imported)} checked · {bulk.Entries.Count()} in folder queue",
                2 => $"{dropped.Entries.Count(d => d.Checked && !d.Imported)} checked · {dropped.Entries.Count()} in drop queue",
                _ => "Choose a source mode to begin."
            };
        }
        UpdateUndo();
    }

    void OnDragOver(object? sender, DragEventArgs e) => e.DragEffects = !busy && e.DataTransfer.TryGetFiles()?.Any() == true ? DragDropEffects.Copy : DragDropEffects.None;
    void OnDrop(object? sender, DragEventArgs e)
    {
        if (busy) return;
        var paths = e.DataTransfer.TryGetFiles()?.Select(f => f.Path.LocalPath).Where(File.Exists).ToArray() ?? [];
        if (paths.Length == 0) return;
        Queue(dropped, paths);
        tabs.SelectedIndex = 2;
        status.Text = $"Queued {paths.Length} dropped file(s). Review the entries before creating them.";
    }

    internal void SeedSingleReview(string sourceFile)
    {
        Queue(single, [sourceFile]);
        if (singleList.ItemCount > 0) singleList.SelectedIndex = 0;
        tabs.SelectedIndex = 0;
    }

    static T Named<T>(T control, string name) where T : Avalonia.StyledElement
    {
        AutomationProperties.SetName(control, name);
        return control;
    }
}
