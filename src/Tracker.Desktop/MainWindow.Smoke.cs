using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Tracker.Desktop;

internal sealed partial class MainWindow
{
    internal async Task<int> RunSmokeTestAsync(string root, string? captureDirectory)
    {
        try
        {
            await OpenLibraryAsync(root);
            await WaitForAsync(() => workspace is not null && presented.Count == 8, "Opened the existing V3 library with its eight documents");
            Verify(AutomationProperties.GetName(filter) == "Filter records" &&
                AutomationProperties.GetName(results) == "Library records",
                "The primary search and results have semantic accessibility names");
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            results.SelectedItem = presented.First(row => row.Title == "Practical MIMO Receivers");
            await WaitForAsync(() => detailTitle.Text == "Practical MIMO Receivers" && openAttachment.IsEnabled && editRecord.IsEnabled,
                "Selecting a row populates metadata and enables its commands");
            if (captureDirectory is not null) await CaptureAsync(this, captureDirectory, "After - Library workspace.png");

            filter.Text = "Reliable Wireless Networks";
            await WaitForAsync(() => presented.Count == 1 && presented[0].Title == "Reliable Wireless Networks", "Filter narrowed the live desktop results");

            categories.SelectedIndex = 1;
            await WaitForAsync(() => presented.Count == 2 && string.IsNullOrEmpty(filter.Text), "Chronicles have their own results and filter");
            categories.SelectedIndex = 0;
            await WaitForAsync(() => presented.Count == 1 && filter.Text == "Reliable Wireless Networks", "Returning to Documents restores its filter");

            filter.Text = "";
            await WaitForAsync(() => presented.Count == 8, "Clearing the filter restores all documents");
            Verify(folders.SelectFolderForSmokeTest("Wireless systems"), "Found the saved Wireless systems Active Folder");
            await WaitForAsync(() => presented.Count == 2 &&
                presented.Any(row => row.Title == "Practical MIMO Receivers") &&
                presented.Any(row => row.Title == "Reliable Wireless Networks"),
                "Selecting an Active Folder applies its two expected V3 results");
            Verify(activeScope.IsVisible && activeScope.Text!.Contains("Wireless systems", StringComparison.Ordinal) &&
                resultCount.Text == "2 of 8 records", "The scope and count explain which Active Folder rules limited the results");
            if (captureDirectory is not null) await CaptureAsync(this, captureDirectory, "After - Active Folder.png");
            var selected = presented.First(row => row.Title == "Practical MIMO Receivers");
            using (var library = new Library(root))
            {
                var record = library.Search("documents", selected.Title).Single();
                Verify(record.Id == selected.Record.Id && File.Exists(record.AttachmentPath),
                    "A V3 attachment and stable record ID resolve from the selected result");
            }

            var editor = new RecordEditorWindow(root, Path.Combine(root, Library.IndexFilename), selected.Record);
            var editorTask = editor.ShowDialog<bool>(this);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            var editorTitle = editor.GetVisualDescendants().OfType<TextBox>()
                .Single(box => AutomationProperties.GetName(box) == "Title");
            var save = editor.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Save"));
            await WaitForAsync(() => save.IsEnabled, "Opened the native editor and loaded the current sidecar");
            string originalTitle = selected.Title;
            editorTitle.Text = originalTitle + " edited";
            save.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Verify(await editorTask.WaitAsync(TimeSpan.FromSeconds(8)), "Saved the edited record through the desktop dialog");
            var edited = Library.ReadMetadata(selected.Record.MetadataPath).Records.Single();
            Verify(edited.Title == originalTitle + " edited" && edited.Id == selected.Record.Id, "The native editor saves V3 JSON with the original record ID");

            var import = new ImportWindow(root, Path.Combine(root, Library.IndexFilename), "documents");
            import.SeedSingleReview(Path.Combine(root, "import-sources", "wireless-demo.pdf"));
            var importTask = import.ShowDialog(this);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Verify(import.IsVisible, "Opened the native import window");
            await import.AutofillSingleAsync();
            Verify(import.GetVisualDescendants().OfType<TextBox>()
                .Any(box => AutomationProperties.GetName(box) == "Details / keywords" && !string.IsNullOrWhiteSpace(box.Text)),
                "The PDF autofill action populates the editable V3 details field");
            if (captureDirectory is not null) await CaptureAsync(import, captureDirectory, "After - PDF import.png");
            import.Close();
            await importTask;

            var settings = new SettingsWindow(Program.SettingsRoot, root);
            var settingsTask = settings.ShowDialog(this);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Verify(settings.IsVisible, "Opened native library settings");
            settings.Close();
            await settingsTask;

            var recorder = new RecordingWindow(root, Path.Combine(root, Library.IndexFilename));
            var recorderTask = recorder.ShowDialog(this);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Verify(recorder.IsVisible, "Opened the recording window without accessing the microphone");
            recorder.Close();
            await recorderTask;

            string recordingFixtures = Path.Combine(Path.GetDirectoryName(root)!, "recording-fixtures");
            Directory.CreateDirectory(recordingFixtures);
            RecordingSmokeTests.Run(recordingFixtures, Verify);
            Console.WriteLine("PASS: Native Tracker desktop smoke test.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL: " + error);
            return 1;
        }
        finally { acceptingClose = true; }
    }

    static async Task WaitForAsync(Func<bool> expected, string description)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        while (!expected() && !timeout.IsCancellationRequested)
            await Task.Delay(40);
        Verify(expected(), description);
    }

    static void Verify(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
        Console.WriteLine("PASS: " + description);
    }

    static async Task CaptureAsync(Window window, string output, string file)
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Directory.CreateDirectory(output);
        if (window.Content is not Control content) throw new InvalidOperationException("The window has no visual content.");
        var size = PixelSize.FromSize(content.Bounds.Size, 1);
        using var bitmap = new RenderTargetBitmap(size, new Vector(96, 96));
        bitmap.Render(content);
        const int inset = 16;
        var canvas = new PixelSize(size.Width + inset * 2, size.Height + inset * 2);
        using var opaque = new RenderTargetBitmap(canvas, new Vector(96, 96));
        using (var drawing = opaque.CreateDrawingContext())
        {
            drawing.DrawRectangle(window.Background ?? Brushes.White, null, new Rect(0, 0, canvas.Width, canvas.Height));
            drawing.DrawImage(bitmap, new Rect(inset, inset, size.Width, size.Height));
        }
        opaque.Save(Path.Combine(output, file), PngBitmapEncoderOptions.Default);
    }
}
