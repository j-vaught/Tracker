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
    readonly Button undoButton = Named(new Button { Content = "Undo latest addition", IsEnabled = false }, "Undo latest addition");
    readonly Button cancelButton = Named(new Button { Content = "Close" }, "Close import window or stop the current operation");
    readonly Dictionary<string, TextBox> editors = new(StringComparer.Ordinal);
    readonly HashSet<string> dirty = new(StringComparer.Ordinal);
    CancellationTokenSource? operation;
    ImportDraft? activeDraft;
    string lastFolder;
    bool busy;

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
        tabs.SelectionChanged += (_, _) => { FlushEditor(); UpdateUndo(); };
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
        Closed += (_, _) => operation?.Cancel();
    }

    Control BuildLayout()
    {
        tabs.Items.Add(BuildSinglePage());
        tabs.Items.Add(BuildBulkPage());
        tabs.Items.Add(BuildDropPage());
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), Margin = new Thickness(10, 4, 10, 10), ColumnSpacing = 8, RowSpacing = 4 };
        footer.Children.Add(status);
        footer.Children.Add(progress);
        Grid.SetRow(progress, 1);
        footer.Children.Add(undoButton);
        Grid.SetColumn(undoButton, 1);
        Grid.SetRowSpan(undoButton, 2);
        undoButton.Margin = new Thickness(8, 0);
        footer.Children.Add(cancelButton);
        Grid.SetColumn(cancelButton, 2);
        Grid.SetRowSpan(cancelButton, 2);
        var rootGrid = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        rootGrid.Children.Add(tabs);
        var footerBorder = new Border { Child = footer, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(4, 8, 4, 0) };
        rootGrid.Children.Add(footerBorder);
        Grid.SetRow(footerBorder, 1);
        return rootGrid;
    }

    Control BuildSinglePage()
    {
        var page = new TabItem { Header = "Single" };
        var layout = TwoPane(singleList, singleEditor);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(10) };
        var browse = Named(new Button { Content = "Choose source file…" }, "Choose source file");
        var autofill = Named(new Button { Content = "Autofill from PDF" }, "Autofill metadata and text from the selected source file");
        var add = Named(new Button { Content = "Add to library" }, "Add selected file to library");
        browse.Click += async (_, _) => await BrowseFilesAsync(single, singleList, false);
        autofill.Click += async (_, _) => await AutofillSingleAsync();
        add.Click += async (_, _) => await AddSingleAsync();
        actions.Children.Add(browse);
        actions.Children.Add(autofill);
        actions.Children.Add(add);
        page.Content = PageWithFooter(layout, actions);
        singleList.SelectionChanged += (_, _) => ShowSelected(single, singleList, singleEditor);
        return page;
    }

    Control BuildBulkPage()
    {
        var page = new TabItem { Header = "Bulk" };
        var layout = TwoPane(bulkList, bulkEditor);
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
        foreach (var button in new[] { chooseFolder, chooseFiles, check, uncheck, autofill, apply, create }) actions.Children.Add(button);
        page.Content = PageWithFooter(layout, actions);
        bulkList.SelectionChanged += (_, _) => ShowSelected(bulk, bulkList, bulkEditor);
        return page;
    }

    Control BuildDropPage()
    {
        var page = new TabItem { Header = "Drop" };
        var intro = new TextBlock { Text = "Drop files anywhere in this window, or choose files from multiple folders.", Margin = new Thickness(10), TextWrapping = TextWrapping.Wrap };
        dropList.SelectionChanged += (_, _) => ShowSelected(dropped, dropList, dropEditor);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(10) };
        var add = Named(new Button { Content = "Choose files…" }, "Choose files for drop queue");
        var autofill = Named(new Button { Content = "Autofill checked" }, "Autofill checked drop files");
        var create = Named(new Button { Content = "Create checked" }, "Create checked drop records");
        add.Click += async (_, _) => await BrowseFilesAsync(dropped, dropList, true);
        autofill.Click += async (_, _) => await RunQueueAsync(dropped, false);
        create.Click += async (_, _) => await RunQueueAsync(dropped, true);
        actions.Children.Add(add); actions.Children.Add(autofill); actions.Children.Add(create);
        var dropLayout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        dropLayout.Children.Add(new Border { Child = intro });
        var split = TwoPane(dropList, dropEditor);
        dropLayout.Children.Add(split);
        Grid.SetRow(split, 1);
        var bottom = new Border { Child = actions };
        dropLayout.Children.Add(bottom);
        Grid.SetRow(bottom, 2);
        page.Content = dropLayout;
        return page;
    }

    static Control PageWithFooter(Control content, Control actions)
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        grid.Children.Add(content);
        var footer = new Border { Child = actions, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(4, 6) };
        grid.Children.Add(footer);
        Grid.SetRow(footer, 1);
        return grid;
    }

    static Control TwoPane(Control left, Control right)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("300,*"), Margin = new Thickness(10), ColumnSpacing = 10 };
        grid.Children.Add(left);
        var scroller = new ScrollViewer { Content = right, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        grid.Children.Add(scroller);
        Grid.SetColumn(scroller, 1);
        return grid;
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
        if (ReferenceEquals(session, single)) { SetDraftItems(list, session.Entries); list.SelectedIndex = Math.Max(0, list.ItemCount - 1); }
        else RefreshLists();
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
        SetDraftItems(bulkList, bulk.Entries);
        SetDraftItems(dropList, dropped.Entries);
        UpdateStatus();
    }

    static void SetItems(ListBox list, IEnumerable<string> rows)
    {
        int selected = list.SelectedIndex;
        list.ItemsSource = rows.ToArray();
        if (selected >= 0 && selected < list.ItemCount) list.SelectedIndex = selected;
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
        host.Children.Clear(); editors.Clear(); dirty.Clear();
        if (activeDraft is null) { UpdateStatus(); return; }
        var fileName = new TextBlock { Text = Path.GetFileName(activeDraft.SourceFile), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(2, 2, 2, 8) };
        ToolTip.SetTip(fileName, activeDraft.SourceFile);
        host.Children.Add(fileName);
        string[] fields = ["Title", "Author", "Year", "Venue", "Source", "Date", "Score (0–100)", "Review", "Category"];
        var fieldGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), RowSpacing = 6, ColumnSpacing = 12 };
        int fieldRow = 0;
        foreach (string field in fields)
        {
            if (category == "cabinets" && field == "Category") continue;
            int row = fieldRow / 2, column = fieldRow % 2;
            while (fieldGrid.RowDefinitions.Count <= row) fieldGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var cell = new StackPanel { Spacing = 2 };
            var input = Named(new TextBox { Text = DocumentImportSession.Read(activeDraft.Value, field), MinHeight = 32, IsEnabled = !activeDraft.Imported }, field);
            var label = new TextBlock { Text = field, Margin = new Thickness(2, 2, 2, 0) };
            cell.Children.Add(label); cell.Children.Add(input);
            fieldGrid.Children.Add(cell);
            Grid.SetRow(cell, row); Grid.SetColumn(cell, column);
            TrackEdit(activeDraft, field, input);
            fieldRow++;
        }
        host.Children.Add(fieldGrid);
        var detailsLabel = new TextBlock { Text = "Details / keywords", Margin = new Thickness(2, 4, 2, 0) };
        var details = Named(new TextBox { Text = activeDraft.Value.Details, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 150, Height = 170, VerticalContentAlignment = VerticalAlignment.Top, IsEnabled = !activeDraft.Imported }, "Details / keywords");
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

    void FlushEditor()
    {
        if (activeDraft is null) return;
        foreach (var (field, input) in editors)
        {
            if (!dirty.Contains(field)) continue;
            if (field == "Date") activeDraft.Value.Date = input.Text ?? "";
            else DocumentImportSession.Write(activeDraft.Value, field, input.Text ?? "");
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
        if (ReferenceEquals(activeDraft, selectedDraft))
            ShowSelected(single, singleList, singleEditor);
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
    void UpdateStatus() { if (!busy) status.Text = $"{bulk.Entries.Count(d => d.Checked && !d.Imported)} checked in bulk · {dropped.Entries.Count(d => d.Checked && !d.Imported)} checked in drop queue"; UpdateUndo(); }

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
        SetDraftItems(singleList, single.Entries);
        if (singleList.ItemCount > 0) singleList.SelectedIndex = 0;
        tabs.SelectedIndex = 0;
    }

    static T Named<T>(T control, string name) where T : Avalonia.StyledElement
    {
        AutomationProperties.SetName(control, name);
        return control;
    }
}
