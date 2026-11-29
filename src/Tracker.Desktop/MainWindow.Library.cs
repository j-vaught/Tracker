using Avalonia.Controls;
using Avalonia.Threading;

namespace Tracker.Desktop;

internal sealed partial class MainWindow
{
    internal async Task StartAsync(string? requestedLibrary)
    {
        await GuardAsync(async () =>
        {
            string? path = requestedLibrary ?? LibraryLocation.Find(Program.SettingsRoot) ?? LibraryLocation.Find(AppContext.BaseDirectory);
            if (path is not null) await OpenLibraryAsync(path);
        });
    }

    async Task OpenLibraryAsync(string path)
    {
        if (operationInProgress) return;
        path = Path.GetFullPath(path);
        operationInProgress = true;
        UpdateActions();
        try
        {
            await Task.Run(() => LibraryLocation.RequireExisting(path));
            if (!await SaveFoldersBeforeLeavingAsync()) return;
            await CloseWorkspaceAsync();
            workspace = await Task.Run(() => new DesktopWorkspace(new Library(path)));
            reconcileTimer.Start();
            schedule = new RefreshSchedule(Environment.TickCount64);
            checkedRecords.Clear();
            selectedRows.Clear();
            changingView = true;
            try
            {
                viewWritable = true;
                libraryIssues = [];
                try { viewState = LibraryViewState.Load(path); }
                catch (Exception error)
                {
                    viewWritable = false;
                    viewState = new();
                    libraryIssues = ["Saved view settings could not be read. " + error.Message];
                }
                category = Library.Categories.Contains(viewState.Category) ? viewState.Category : "documents";
                categories.SelectedIndex = Array.IndexOf(Library.Categories, category);
                filter.Text = viewState.Searches.GetValueOrDefault(category, "");
                folders.SetLibrary(path, viewState);
                loadedMapHash = MapHash(path);
                location.Text = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
                if (string.IsNullOrEmpty(location.Text)) location.Text = path;
                ToolTip.SetTip(location, path);
                Title = "Tracker · " + location.Text;
                ConfigureWatcher(path);
                try { LibraryLocation.Remember(Program.SettingsRoot, path); }
                catch (IOException error) { libraryIssues = [..libraryIssues, error.Message]; }
            }
            finally { changingView = false; }
        }
        finally
        {
            operationInProgress = false;
            UpdateActions();
        }

        await RefreshAsync();
    }

    static string? MapHash(string root)
    {
        string file = FolderMap.FilePath(root);
        try { return File.Exists(file) ? JsonIO.Hash(file) : null; }
        catch (IOException) { return null; }
    }

    void ConfigureWatcher(string root)
    {
        watcher = new FileSystemWatcher(root)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
            InternalBufferSize = 16 * 1024
        };

        void Changed(string path, WatcherChangeTypes kind)
        {
            string relative = SafeFiles.RelativePath(root, path);
            if (relative == "active-folders.tracker-map.json" ||
                (Library.Categories.Any(entry => relative == entry || relative.StartsWith(entry + "/", SafeFiles.PathComparison)) &&
                 (relative.EndsWith(".tracker.json", StringComparison.OrdinalIgnoreCase) || kind != WatcherChangeTypes.Changed)))
                schedule.Notify(Environment.TickCount64);
        }

        watcher.Changed += (_, e) => Changed(e.FullPath, e.ChangeType);
        watcher.Created += (_, e) => Changed(e.FullPath, e.ChangeType);
        watcher.Deleted += (_, e) => Changed(e.FullPath, e.ChangeType);
        watcher.Renamed += (_, e) => { Changed(e.OldFullPath, e.ChangeType); Changed(e.FullPath, e.ChangeType); };
        watcher.Error += (_, _) => schedule.Notify(Environment.TickCount64);
        watcher.EnableRaisingEvents = true;
    }

    async Task RefreshAsync(bool quiet = false)
    {
        var source = workspace;
        if (source is null || refreshing || operationInProgress) return;
        refreshing = true;
        var pending = schedule;
        int revision = pending.Begin();
        try
        {
            if (!quiet) status.Text = "Refreshing library…";
            string[] issues = await source.RunAsync(library =>
            {
                library.Refresh(quiet ? null : message =>
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (workspace == source && refreshing) status.Text = message;
                    }, DispatcherPriority.Background);
                });
                return library.Issues.ToArray();
            });
            if (workspace != source) return;
            libraryIssues = viewWritable ? issues : ["Saved view settings could not be read.", ..issues];
            string? mapHash = MapHash(source.Root);
            if (mapHash != loadedMapHash && !folders.HasUnsavedChanges)
            {
                changingView = true;
                try
                {
                    folders.RememberSelection(viewState);
                    folders.SetLibrary(source.Root, viewState);
                    loadedMapHash = mapHash;
                }
                finally { changingView = false; }
            }
            await SearchAsync();
        }
        finally
        {
            pending.Complete(revision, Environment.TickCount64);
            refreshing = false;
        }
    }

    async Task SearchAsync()
    {
        var source = workspace;
        if (source is null) return;
        searchTimer.Stop();
        searchCancellation?.Cancel();
        using var request = new CancellationTokenSource();
        searchCancellation = request;
        string currentCategory = category;
        string text = filter.Text ?? "";
        string[]? folderRules = currentCategory == "documents" ? folders.SelectedRules?.ToArray() : null;
        string? folderPath = folderRules is null ? null : folders.SelectedPath();
        string[] searchRules = KeywordRules.SearchRows(text);
        lastStatusUpdate = default;
        try
        {
            var matches = await source.RunAsync(library =>
            {
                IReadOnlyList<string>? rules = folderRules ?? (searchRules.Length == 0 ? null : searchRules);
                string[]? extra = folderRules is not null && searchRules.Length > 0 ? searchRules : null;
                var rows = library.Search(currentCategory, rules: rules, extraRules: extra, progress: progress =>
                {
                    request.Token.ThrowIfCancellationRequested();
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (searchCancellation != request || workspace != source) return;
                        if (DateTimeOffset.UtcNow - lastStatusUpdate < TimeSpan.FromMilliseconds(160)) return;
                        lastStatusUpdate = DateTimeOffset.UtcNow;
                        status.Text = progress.Total > 0 ? $"{progress.Stage} · {progress.Percent}%" : progress.Stage;
                    }, DispatcherPriority.Background);
                }).Select(record => (record, issue: library.IssueFor(record)?.Summary ?? "")).ToArray();
                return (Rows: rows, Total: library.Counts().GetValueOrDefault(currentCategory));
            }, request.Token);

            if (searchCancellation != request || workspace != source || request.IsCancellationRequested) return;
            selectedRows.TryGetValue(currentCategory, out var previouslySelected);
            var items = matches.Rows.Select(entry => new ResultRow(entry.record, entry.issue, checkedRecords.Contains(RowKey(entry.record)))).ToArray();
            presented = items;
            results.ItemsSource = items;
            var returnTo = items.FirstOrDefault(item => RowKey(item.Record) == previouslySelected);
            if (returnTo is not null)
            {
                results.SelectedItem = returnTo;
                results.ScrollIntoView(returnTo, null);
            }
            string grammar = KeywordRules.Describe(folderRules ?? []);
            activeScope.Text = folderPath is null ? "" :
                folderPath + "  ·  " + (grammar.Length == 0 ? "No keyword rules" : grammar);
            activeScope.IsVisible = folderPath is not null;
            resultCount.Text = items.Length == matches.Total
                ? (items.Length == 1 ? "1 record" : $"{items.Length:N0} records")
                : $"{items.Length:N0} of {matches.Total:N0} records";
            status.Text = libraryIssues.Count == 0 ? "Library ready" : $"{libraryIssues.Count:N0} library issues";
            UpdateActions();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        finally
        {
            if (searchCancellation == request) searchCancellation = null;
        }
    }

    async Task<bool> SaveFoldersBeforeLeavingAsync()
    {
        if (!folders.HasUnsavedChanges) return true;
        savingFoldersForClose = true;
        try
        {
            if (folders.SavePendingChanges()) return true;
        }
        finally { savingFoldersForClose = false; }
        return await DesktopDialogs.ConfirmAsync(this, "Unsaved Active Folder edits",
            "The folder map could not be saved. Keep the library open to review your changes, or discard the unsaved edits.",
            "Discard unsaved edits");
    }

    internal async Task CloseWorkspaceAsync()
    {
        searchCancellation?.Cancel();
        searchTimer.Stop();
        reconcileTimer.Stop();
        watcher?.Dispose();
        watcher = null;
        var closing = workspace;
        workspace = null;
        if (closing is null) return;
        try
        {
            if (viewWritable)
            {
                folders.RememberSelection(viewState);
                if (Directory.Exists(closing.Root)) JsonIO.Write(LibraryViewState.FilePath(closing.Root), viewState);
            }
        }
        catch (IOException error) { Console.Error.WriteLine(error.Message); }
        catch (UnauthorizedAccessException error) { Console.Error.WriteLine(error.Message); }
        finally
        {
            await closing.CloseAsync();
        }
    }
}
