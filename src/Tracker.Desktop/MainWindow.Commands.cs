using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;

namespace Tracker.Desktop;

internal sealed partial class MainWindow
{
    async Task<string?> ChooseFolderAsync(string title, string? startingAt = null)
    {
        var options = new FolderPickerOpenOptions { Title = title, AllowMultiple = false };
        if (startingAt is not null && Directory.Exists(startingAt))
            options.SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(startingAt);
        var choices = await StorageProvider.OpenFolderPickerAsync(options);
        return choices.FirstOrDefault()?.TryGetLocalPath();
    }

    async Task PickLibraryAsync()
    {
        var root = await ChooseFolderAsync("Open a Tracker V3 library", workspace?.Root);
        if (root is not null) await OpenLibraryAsync(root);
    }

    async Task NewLibraryAsync()
    {
        string? parent = await ChooseFolderAsync("Choose a location for the new library");
        if (parent is null) return;
        string? name = await DesktopDialogs.AskNameAsync(this);
        if (string.IsNullOrWhiteSpace(name)) return;
        string root = await Task.Run(() => LibraryLocation.CreateNew(parent, name));
        await OpenLibraryAsync(root);
    }

    async Task ShowLibraryFolderAsync()
    {
        if (workspace is null) return;
        var folder = await StorageProvider.TryGetFolderFromPathAsync(workspace.Root);
        if (folder is null || !await Launcher.LaunchFileAsync(folder))
            throw new IOException("The library folder could not be opened.");
    }

    async Task OpenAttachmentAsync()
    {
        if (Selected is not { } selected) return;
        string path = selected.Record.AttachmentPath;
        if (!File.Exists(path)) throw new FileNotFoundException("The attachment is unavailable. Check the library or sync status.");
        var file = await StorageProvider.TryGetFileFromPathAsync(path);
        if (file is null || !await Launcher.LaunchFileAsync(file))
            throw new IOException("No application opened the attachment.");
    }

    async Task EditAsync()
    {
        var source = workspace;
        if (source is null || Selected is not { } item) return;
        await new RecordEditorWindow(source.Root, source.CachePath, item.Record).ShowDialog(this);
        await RefreshAsync();
    }

    async Task AddNoteAsync(string target)
    {
        var source = workspace;
        if (source is null) return;
        await new RecordEditorWindow(source.Root, source.CachePath, category: target, initialAuthor: LibraryLocation.UserName(Program.SettingsRoot)).ShowDialog(this);
        await RefreshAsync();
    }

    async Task ImportAsync(string target, IReadOnlyList<string>? files = null)
    {
        var source = workspace;
        if (source is null) return;
        var dialog = new ImportWindow(source.Root, source.CachePath, target, files);
        await dialog.ShowDialog(this);
        await RefreshAsync();
    }

    async Task RecordAsync()
    {
        var source = workspace;
        if (source is null) return;
        await new RecordingWindow(source.Root, source.CachePath).ShowDialog(this);
        await RefreshAsync();
    }

    Task SettingsAsync() => new SettingsWindow(Program.SettingsRoot, workspace?.Root).ShowDialog(this);

    async Task IssuesAsync()
    {
        await new IssuesWindow(workspace?.Root, libraryIssues).ShowDialog(this);
        await RefreshAsync(quiet: true);
    }

    async Task ExportAsync()
    {
        var source = workspace;
        var selection = presented.Where(row => row.Checked).Select(row => row.Record).ToArray();
        if (source is null || selection.Length == 0) return;
        string? folder = await ChooseFolderAsync("Export checked attachments");
        if (folder is null) return;
        await source.RunAsync(library => { library.Export(selection, folder); return true; });
        status.Text = selection.Length == 1 ? "Exported one attachment" : $"Exported {selection.Length:N0} attachments";
    }

    async Task DeleteAsync()
    {
        var source = workspace;
        var selection = presented.Where(row => row.Checked).Select(row => row.Record).ToArray();
        if (source is null || selection.Length == 0) return;
        if (!await DesktopDialogs.ConfirmAsync(this, "Permanently delete records",
                $"Delete {selection.Length:N0} checked record(s), their metadata and the owned attachments? This cannot be undone.",
                "Delete records"))
            return;
        await source.RunAsync(library => { library.DeleteRecords(selection); return true; });
        foreach (var record in selection)
            checkedRecords.Remove(RowKey(record));
        await RefreshAsync();
    }

    void AttachDropTarget(Control target)
    {
        DragDrop.SetAllowDrop(target, true);
        target.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            if (e.Handled) return;
            e.DragEffects = workspace is not null && category != "chronicles" && e.DataTransfer.Contains(DataFormat.File)
                ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        });
        target.AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            if (e.Handled || workspace is null || category == "chronicles") return;
            e.Handled = true;
            string[] files = e.DataTransfer.TryGetFiles()?.OfType<IStorageFile>()
                .Select(file => file.TryGetLocalPath()).OfType<string>()
                .Where(path => !DocumentFiles.IsMetadataPath(path)).ToArray() ?? [];
            if (files.Length > 0) await GuardAsync(() => ImportAsync(category, files));
        });
    }
}
