# Architecture and data guide

The Tracker desktop application uses Windows Forms and targets `net10.0-windows`. It references `Tracker.Core`, a `net10.0` library with the library engine, embedded SQLite and PdfPig. The core runs on Windows, macOS and Linux. The self-contained Windows x64 application owns the desktop interface and calls `winmm.dll` for audio recording.

## Authoritative data

```
library/
  documents/YYYYMMDD/attachment.pdf
  documents/YYYYMMDD/attachment.pdf.tracker.json
  chronicles/YYYYMMDD/entry.txt[.tracker.json]
  cabinets/YYYYMMDD/reference.ext[.tracker.json]
  active-folders.tracker-map.json
  tracker-view.json                 # created when preferences are saved
  tracker-import-settings.json      # remembered source folders
  tracker-index.sqlite              # rebuildable library-relative search cache
```

The bracket notation above denotes separate attachment and metadata files, not literal brackets in filenames. `tracker-settings.json` lives beside the executable and holds its library locator and default personal author. It is not part of the public package.

Record metadata version 1 has a `Records` array with one current record. Stable `Id` and relative `Attachment` are essential. Date is the addition folder date; Year is publication year. `AddedVia` is Single/Bulk for new additions or Unknown when unspecified. Multi-record JSON keeps its final array entry. Backups are `*.json.bak`, not separate active records. Unknown custom root properties are retained as inert JSON.

The same V3 library directories, JSON versions and index schema are used by the shared core. Existing V3 libraries can be opened directly.

The tree uses `Version`, `Roots` and nodes with `Id`, `Title`, `Expanded`, `KeywordsExpanded`, `Keywords`, `Children`. Folder paths organize navigation; a selected branch uses its own keyword rows, not inherited ancestor rules. The separate old `map.txt`/`expansion.txt` tree importer remains available when a JSON map is absent.

## Search and views

Metadata is indexed into SQLite records and Unicode-aware trigram candidate tables. Queries check substring conditions after candidate intersection. Commas form AND groups; semicolons and separate rule rows form OR alternatives. An Active Folder group is ANDed with the independent Filter group. Search is over metadata, including PDF text copied into Details, not every attached file's complete contents.

Revision-aware caches reuse results, counts, parsed payloads and sorted virtual grids. Category views keep their selection/scroll position; changed records invalidate relevant cached data. Watcher events are debounced, with a quiet fallback reconciliation check. UI progress is throttled and read/issue results are cached for row painting.

## Writes, Undo and deletion

Imports validate/open source files before creating destination metadata. Attachments are copied; existing ones are not overwritten. Generated names are shortened safely with numeric collision suffixes. JSON replacements are flushed and atomic, retaining one rotating backup.

Addition windows hold lightweight in-memory receipts for their own successful additions. Each operation is one batch, with no fixed count cap. Create writes immediately. Undo preflights all receipts against JSON/attachment hashes and attributes, then uses transactional paired deletion. Source files and drafts remain; closing the window ends its Undo history. There is no undo JSON store.

Normal deletion permanently removes metadata, backup and owned attachment. `.tracker-delete-pending/<operation>/operation.json` supports rollback before commitment. After commitment, cleanup can move to `%TEMP%/TrackerV3/committed-deletions`; locked leftovers are retried. Pending journals must not be edited manually. Shared attachment links are repaired into independently owned copies; unavailable sources keep pending-copy information.

## Temporary files and privacy

Owned leased sessions under the system temporary directory's `TrackerV3` folder hold recordings. Windows also uses that directory for same-drive staging when available. On macOS and Linux, the engine stages attachment and JSON writes beside their destinations to keep each replacement on one filesystem. SQLite transaction files and uncommitted recovery journals stay beside library data; a separate `%TEMP%/.net` runtime cache may remain. Cleanup is scoped to Tracker-owned sessions and protects active instances. Cloud synchronization is supported for moving a closed collection, not simultaneous multi-user database writes.

No external metadata/autofill service is used. Launching an attachment delegates to its Windows file association, which can have its own behavior. See the [manual](Tracker-V3-User-Manual.pdf) for recovery and user procedures.

## Source components

`src/Tracker.Core/` contains the library engine and storage code. `src/Tracker/` contains WinForms and Windows integrations. `src/Tracker.Core.Tests/` exercises the library engine across operating systems.

| Area | Main files | Responsibility |
|---|---|---|
| Workspace and tree | MainForm*.cs, FolderMap.cs, TreeIcons.cs | Category views, virtual grids, navigation, keyword hierarchy and saved openings |
| Metadata and search | Library*.cs, Models.cs, Sqlite.cs, KeywordRules.cs | JSON records, Unicode substring candidates, AND/OR evaluation and revision-aware caches |
| Imports and editing | NewDocumentDialog.cs, DocumentImport.cs, DroppedDocumentsPanel.cs, RecordEditor.cs | Per-file drafts, single/bulk/drop addition, field editing and review state |
| PDF suggestions | DocumentAutofill.cs | Local text/metadata extraction; PDF page count is max(1, min(10, total pages - 2)); no Details character cap |
| Addition confirmation/Undo | AdditionConfirmation.cs, AdditionUndoHistory.cs | Confirmation and in-memory receipts scoped to the open addition window |
| File safety | Library.Deletion.cs, Library.Ownership.cs, TrackerTemp.cs | Independent attachment ownership, paired deletion/rollback and leased temporary sessions |
| Preferences and identity | SettingsDialog.cs, LibraryLocation.cs, LibraryViewState.cs, ImportLocations.cs | User/library preferences, data locations and UI state |
| Integrity and audio | BuildIntegrity.cs, BuildInfo.cs, Recorder.cs | Compile/hash display and Windows recording controls |
| Tests | *Tests.cs | Isolated synthetic data, UI/workflows, recovery and search checks |

## Request/data flow

At startup the chosen root is resolved, the saved tree/view is loaded, and an existing index can provide results while background verification checks file changes. Refresh writes changed metadata into the index and reconciles attachment issues; UI grids reuse revision-aware caches until the indexed data changes. Background work reports progress back to the UI thread rather than rescanning files during painting.

For an addition, the dialog retains a separate editable draft per source. Create confirms the destination, opens/validates each source, stages a complete attachment copy, writes its JSON sidecar, then updates the index. Original source files are not modified. The dialog's Undo receipts identify only its own successful additions. Receipt hashes are checked for the whole batch before paired deletion, and the drafts remain available for correction. Closing ends that window's history; ordinary metadata edits and permanent deletion do not become a global Undo stack.

JSON and attachment files are authoritative. The SQLite index is a derived cache; deleting or editing index rows is not a way to safely remove a document. Finished ICO/PNG and K/key assets are embedded at build time, so neither runtime operation nor source compilation needs artwork-generation code.
