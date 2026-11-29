namespace Tracker;

internal static class Program
{
    static int Main(string[] args)
    {
        string samples = Path.GetFullPath(args.FirstOrDefault() ?? Path.Combine(Environment.CurrentDirectory, "example-library"));
        if (!Directory.Exists(samples))
        {
            Console.Error.WriteLine($"Example library does not exist: {samples}");
            return 2;
        }

        string scratch = Path.Combine(Path.GetTempPath(), "Tracker.Core.Tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        string tempOverride = Path.Combine(scratch, "system-temp");
        Directory.CreateDirectory(tempOverride);
        string? oldTemp = Environment.GetEnvironmentVariable("TMPDIR");
        string? oldTmp = Environment.GetEnvironmentVariable("TMP");
        string? oldTempUpper = Environment.GetEnvironmentVariable("TEMP");
        if (OperatingSystem.IsWindows())
        {
            Environment.SetEnvironmentVariable("TMP", tempOverride);
            Environment.SetEnvironmentVariable("TEMP", tempOverride);
        }
        else Environment.SetEnvironmentVariable("TMPDIR", tempOverride);
        int checks = 0;
        void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("FAIL: " + message);
            checks++;
            Console.WriteLine("PASS: " + message);
        }

        try
        {
            Check(Path.GetFullPath(TrackerTemp.Root).StartsWith(Path.GetFullPath(tempOverride) + Path.DirectorySeparatorChar, StringComparison.Ordinal),
                "Core temporary files are isolated under the test scratch folder");
            ExampleLibraryRoundTrip(samples, scratch, Check);
            Check(SQLitePCL.raw.GetNativeLibraryName() == "e_sqlite3", "The core is using the bundled SQLite provider");
            JsonOnlyTests.Run(scratch, Check);
            IndexReuseTests.Run(scratch, Check);
            ImportAndUndo(samples, scratch, Check);
            FilesystemInterchange(scratch, Check);
            Console.WriteLine($"SUCCESS: {checks} Tracker.Core checks passed.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
        finally
        {
            try { TrackerTemp.Cleanup(includeCommitted: false); }
            catch (Exception error) { Console.Error.WriteLine("Could not clean this test session's temporary files: " + error.Message); }
            Environment.SetEnvironmentVariable("TMPDIR", oldTemp);
            Environment.SetEnvironmentVariable("TMP", oldTmp);
            Environment.SetEnvironmentVariable("TEMP", oldTempUpper);
            try { Directory.Delete(scratch, recursive: true); }
            catch (Exception error) { Console.Error.WriteLine("Could not remove test scratch folder: " + error.Message); }
        }
    }

    static Dictionary<string, string> Snapshot(string root) => Directory
        .EnumerateFiles(root, "*", SearchOption.AllDirectories)
        .Where(path => !Library.IsIndexFile(path))
        .ToDictionary(path => Path.GetRelativePath(root, path).Replace('\\', '/'), JsonIO.Hash, StringComparer.Ordinal);

    static void ExampleLibraryRoundTrip(string samples, string scratch, Action<bool, string> check)
    {
        string source = Path.Combine(scratch, "example-before");
        CopyTree(samples, source);
        var before = Snapshot(source);
        string cache = Path.Combine(source, Library.IndexFilename);
        check(!File.Exists(cache), "The supplied V3 example begins without a generated search cache");

        string[] ids;
        using (var library = new Library(source))
        {
            check(library.Refresh(), "Opening the supplied V3 example builds its index without a migration step");
            var counts = library.Counts();
            check(counts.GetValueOrDefault("documents") == 8 && counts.GetValueOrDefault("chronicles") == 2 && counts.GetValueOrDefault("cabinets") == 2,
                "V3 example query counts match its 8 documents, 2 chronicles, and 2 cabinets");
            var all = Library.Categories.SelectMany(category => library.Search(category)).ToArray();
            check(all.Length == 12 && all.All(record => record.Id.Length > 0), "All twelve V3 example records load with stable record IDs");
            ids = all.Select(record => record.Id).Order(StringComparer.Ordinal).ToArray();
            var active = library.Search("documents", rules: ["wireless; MIMO"]);
            check(active.Count > 0 && active.All(record => (record.Details + " " + record.Title).Contains("wireless", StringComparison.OrdinalIgnoreCase) || (record.Details + " " + record.Title).Contains("MIMO", StringComparison.OrdinalIgnoreCase)),
                "Active Folder keyword expressions constrain document queries");
            check(library.Search("documents", rules: []).Count == 0, "An empty Active Folder rule set returns no documents");
            var map = FolderMap.Load(source);
            var wirelessBranch = map.Roots.SelectMany(node => node.Children).Single(node => node.Title == "Wireless systems");
            string[] branchTitles = library.Search("documents", rules: wirelessBranch.Keywords).Select(record => record.Title).Order(StringComparer.Ordinal).ToArray();
            check(branchTitles.SequenceEqual(new[] { "Practical MIMO Receivers", "Reliable Wireless Networks" }.Order(StringComparer.Ordinal)),
                "Saved Wireless systems Active Folder applies its wireless AND network OR MIMO rows to the exact two V3 records");
            check(library.Search("cabinets").Count == library.Counts().GetValueOrDefault("cabinets"),
                "Cabinet counts and queries stay independent of document Active Folder filters");
        }

        check(File.Exists(cache) && !Directory.EnumerateFiles(source, "*migration*", SearchOption.AllDirectories).Any(),
            "Opening the example creates only its current cache and no migration artifacts");
        if (OperatingSystem.IsWindows()) WindowsSqliteInteropTests.Verify(cache, 12, 8, check);
        check(before.All(entry => JsonIO.Hash(Path.Combine(source, entry.Key.Replace('/', Path.DirectorySeparatorChar))) == entry.Value),
            "Indexing leaves every supplied JSON, map, attachment, and import source byte-for-byte unchanged");

        string moved = Path.Combine(scratch, "moved-例-library");
        Directory.Move(source, moved);
        var movedBefore = Snapshot(moved);
        string editedPath, missingPath;
        using (var library = new Library(moved))
        {
            var all = Library.Categories.SelectMany(category => library.Search(category)).ToArray();
            check(all.Length == 12 && all.Select(record => record.Id).Order(StringComparer.Ordinal).SequenceEqual(ids),
                "The moved V3 cache returns the same record IDs from relative JSON paths");
            check(all.All(record => record.MetadataPath.StartsWith(moved, StringComparison.Ordinal)),
                "Moved cache results resolve metadata paths under the new library root");
            check(!library.Refresh() && library.LastRefresh.Updated == 0, "An unchanged moved cache is reused without rewriting records");
            var first = library.Search("documents").First();
            editedPath = SafeFiles.RelativePath(moved, first.MetadataPath);
            string expectedHash = JsonIO.Hash(first.MetadataPath);
            first.Title += " edited";
            library.Save(first, expectedHash);
            check(library.Search("documents", first.Title).Single().Id == first.Id, "A JSON metadata edit persists and retains its stable record ID");
            bool staleRejected = false;
            try { library.Save(first, expectedHash); }
            catch (IOException) { staleRejected = true; }
            check(staleRejected, "A stale JSON edit is rejected after the underlying metadata changes");
            string missingMetadata = library.Search("documents").First(record => record.Id != first.Id).MetadataPath;
            missingPath = SafeFiles.RelativePath(moved, missingMetadata);
            File.Delete(missingMetadata);
            check(library.Refresh() && library.LastRefresh.Removed == 1, "A missing authoritative JSON record is removed from the cache");
        }
        var movedAfter = Snapshot(moved);
        check(!movedAfter.ContainsKey(missingPath) && movedAfter[editedPath + ".bak"] == movedBefore[editedPath] &&
              movedBefore.Where(entry => entry.Key != editedPath && entry.Key != missingPath)
                  .All(entry => movedAfter.GetValueOrDefault(entry.Key) == entry.Value),
            "Metadata mutations preserve the original backup, remaining records, and attachment bytes");
    }

    static void ImportAndUndo(string samples, string scratch, Action<bool, string> check)
    {
        string root = Path.Combine(scratch, "import-library");
        Directory.CreateDirectory(root);
        string pdf = Path.Combine(samples, "import-sources", "wireless-demo.pdf");
        var extracted = DocumentAutofill.Read(pdf);
        check(extracted.Fields.TryGetValue("Details / keywords", out string? text) && text.Length > 80,
            "PDF text extraction returns selectable text from the supplied V3 PDF");

        string notes = Path.Combine(samples, "import-sources", "equipment-checklist.txt");
        var session = new DocumentImportSession("documents");
        var draft = session.Get(notes);
        draft.Value.Title = "Portable import conflict";
        draft.Checked = true;
        var history = new AdditionUndoHistory(root);
        using (var library = new Library(root, null, history))
        {
            int imported = DocumentImportSession.Import(session.Entries, root, library.CachePath, CancellationToken.None, additions: history);
            var first = library.Search("documents", "Portable import conflict").Single();
            check(imported == 1 && first.AddedVia == "Bulk" && File.ReadAllText(first.AttachmentPath) == File.ReadAllText(notes),
                "Bulk import copies source bytes into an indexed record");
            check(history.Latest?.Entries.Count == 1 && !draft.Checked && draft.Imported,
                "Successful bulk import records one undoable addition and marks the draft imported");

            var duplicateDraft = new ImportDraft(notes, "documents", "Bulk")
            {
                Value = new Record { Title = "Portable import conflict", Category = "documents" },
                Checked = true
            };
            int secondImport = DocumentImportSession.Import([duplicateDraft], root, library.CachePath, CancellationToken.None, additions: history);
            var duplicates = library.Search("documents", "Portable import conflict");
            check(secondImport == 1 && duplicates.Count == 2 && duplicates.Select(record => record.MetadataPath).Distinct().Count() == 2,
                "Filename conflicts create a separate record without overwriting the first import");
            var batch = history.Latest!;
            history.Undo(library, batch);
            check(library.Search("documents", "Portable import conflict").Count == 1,
                "Undo removes the complete current import batch and preserves prior records");
            history.Undo(library, history.Latest!);
            check(library.Search("documents", "Portable import conflict").Count == 0,
                "Undo removes imported JSON and attachment while leaving the source file intact");
        }
        check(File.Exists(notes), "Import and undo preserve source document bytes");
    }

    static void FilesystemInterchange(string scratch, Action<bool, string> check)
    {
        string root = Path.Combine(scratch, "unicode-case-library");
        Directory.CreateDirectory(Path.Combine(root, "documents"));
        string upperCasePath = Path.Combine(root, "documents", "Résumé.txt");
        string lowerCasePath = Path.Combine(root, "documents", "résumé.txt");
        File.WriteAllText(upperCasePath, "accented name");
        bool caseSensitive = !File.Exists(lowerCasePath);
        if (caseSensitive)
        {
            File.WriteAllText(lowerCasePath, "case variant");
            check(File.ReadAllText(upperCasePath) == "accented name" && File.ReadAllText(lowerCasePath) == "case variant",
                "Case-distinct Unicode filenames remain separate on a case-sensitive filesystem");
            string upperMetadata = Path.Combine(root, "documents", "Case.tracker.json");
            string lowerMetadata = Path.Combine(root, "documents", "case.tracker.json");
            File.WriteAllText(Path.Combine(root, "documents", "Case.txt"), "upper attachment");
            File.WriteAllText(Path.Combine(root, "documents", "case.txt"), "lower attachment");
            JsonIO.Write(upperMetadata, new Metadata { Records = [new Record { Id = "case-upper", Title = "Case Upper", Attachment = "Case.txt" }] });
            JsonIO.Write(lowerMetadata, new Metadata { Records = [new Record { Id = "case-lower", Title = "Case Lower", Attachment = "case.txt" }] });
            using var caseLibrary = new Library(root);
            caseLibrary.Refresh();
            check(caseLibrary.Search("documents").Where(record => record.Id.StartsWith("case-", StringComparison.Ordinal)).Select(record => record.Id).Order(StringComparer.Ordinal).SequenceEqual(["case-lower", "case-upper"]),
                "Case-only JSON sidecar names index as two independent records on a case-sensitive filesystem");
            var upperRecord = caseLibrary.Search("documents", "Case Upper").Single();
            caseLibrary.DeleteRecords([upperRecord]);
            var lowerRecord = caseLibrary.Search("documents", "Case Lower").Single();
            check(!File.Exists(upperMetadata) && !File.Exists(upperRecord.AttachmentPath) &&
                  File.Exists(lowerMetadata) && File.ReadAllText(lowerRecord.AttachmentPath) == "lower attachment",
                "Deleting one case-only sidecar and attachment preserves the other indexed record and its file");
        }
        else
        {
            check(File.ReadAllText(lowerCasePath) == "accented name", "Unicode filename round trips on the current case-insensitive filesystem");
        }

        string metadata = Path.Combine(root, "documents", "édition.tracker.json");
        JsonIO.Write(metadata, new Metadata { Records = [new Record { Id = "unicode-record", Title = "Édition", Attachment = "Résumé.txt" }] });
        using var library = new Library(root);
        library.Refresh();
        var result = library.Search("documents", "édition").Single();
        check(result.Id == "unicode-record" && File.ReadAllText(result.AttachmentPath) == "accented name",
            "Unicode metadata and attachment paths preserve record identity and resolve correctly");

        var snapshot = JsonIO.Hash(metadata);
        result.Title = "Edited";
        library.Save(result, snapshot);
        check(library.Search("documents", "Edited").Single().Id == "unicode-record", "Unicode-path edits persist through a staged JSON write");
    }

    static void CopyTree(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (string directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, directory)));
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }
}
