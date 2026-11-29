# Tracker V3

<img src="docs/images/tracker-icon.png" width="136" alt="Tracker's connected-books icon">

Tracker organizes papers, documents, project notes, and cabinets such as conference proceedings files. This branch adds a native desktop app for macOS, Linux, and Windows. It uses the V3 library format.

Long story short, I started coding the first version of Tracker in 2010, when I was starting my PhD, to help me digest the papers I was reading. It was originally written in Visual Basic 6.0, which is a legend, but quite outdated now. Unfortunately, the original Tracker became slow as the database grew over time. There were so many bugs here and there. So I couldn't use it in recent years. Recently, I wanted to give Codex a shot at resurrecting the code, but this time I wanted it to be much faster, less buggy, and easier to use. I think Codex did a remarkable job and took the original VB6 code, understood its functionality, and converted it to C#. I was also able to add new features. I'm quite happy with this new one.

The most important feature of this tool is Active Folder, which uses keywords to find records. This is essentially tagging (I think software like Zotero, etc may support it somehow). For me, this is essential because I go through many papers each week, and I don't want to lose them. I also don't want to store them in the usual Windows folders because I cannot find them later. Storing them all in a database alone isn't very useful either. So I came up with this Active Folder idea (around the 2010s, which was also supported by the original Tracker). Basically, you still have the database, but by adding keywords to virtual folders, you can find relevant papers with the corresponding keywords. I call it an "active" folder because the content can change over time as I add more papers to the database. One paper may relate to many projects I am working on. 

This tool has helped me a lot because it keeps me organized and quick. I hope it helps others too.

This new version has a much more stable database, supports indexing, and requires no installation or admin rights. I also use the same library on different computers, synced over the Dropbox app. The new version also supports drag-and-drop and bulk additions.

Originally created by **Alphan Sahin**, developed and improved with assistance from **OpenAI Codex**. Source-available under PolyForm Noncommercial 1.0.0.

**[Download Tracker V3 for Windows x64](downloads/Tracker-V3-win-x64.zip?raw=1)** · [Checksums](downloads/SHA256SUMS.txt) · [PDF manual](docs/Tracker-V3-User-Manual.pdf)

## Native desktop builds

Download the package for your operating system from the branch's **Desktop packages and GUI smoke checks** workflow. The macOS download contains `Tracker.app`. On Linux, extract the tarball and run `./Tracker`. On Windows, extract the complete ZIP and run `Tracker.Desktop.exe`.

Use **Open library** to select an existing V3 library root. The library workspace keeps Active Folders, category and keyword filtering, selected-record details, and attachment actions in one window. **New document** opens single, bulk, and drag-and-drop import, with local PDF autofill and undo. **New recording** records a WAV attachment on the local device.

See [desktop build and verification instructions](docs/DESKTOP.md) for supported architectures, dependencies, and troubleshooting. The following quick start describes the existing WinForms Windows download.

## Quick start

1. Download and extract the complete portable ZIP into a writable folder, then run `Tracker.exe`. Windows 10/11 x64 is required; no installer, administrator rights or separate .NET installation is needed.
2. Use the adjacent `library` folder, or choose **Library > New library** or **Open existing library** to use another location. To try the [example library](example-library/), copy it to a writable location and open that copy.
3. Choose **New document**, select a source file and complete its details. Optional PDF autofill copies the first `max(1, min(10, page count - 2))` pages: at least one page and at most ten, leaving the last two pages out when possible. Choose **Create** and confirm.
4. Keep the addition window open to try **Undo addition (Ctrl+Alt+Z)**. It reverses the latest addition or batch while preserving your original source files and drafts. Closing the window keeps completed additions and clears the Undo history.
5. Select a result to read its details, or double-click it to open its attachment. Use the checkboxes to select records for export or deletion.
6. To try **Active Folders**, add keyword rules such as `radio, network` for AND or `radio; MIMO` for OR. Note the different punctuation for AND and OR conditions. Select an **Active Folder** to apply its saved keyword rules; the content **Filter** further narrows those results using AND. The live filter above the tree finds folder names and, optionally, keywords.
7. Use **Settings** to manage your default author, check library health, locate files and view About information. **Refresh** updates the index, and **Issues** explains detected problems.

**Create writes immediately** to the library. **Delete checked is permanent** and is not covered by addition Undo. Export copies attachments without JSON; back up or move a collection by copying the whole closed library. Let cloud syncing finish before opening it on another computer.

![Tracker V3 workspace with synthetic demonstration records](docs/images/01-workspace.png)

## Main features

- Add files individually, in bulk or by drag and drop; autofill details from PDFs locally and undo additions while the window remains open, without a fixed batch limit.
- Find content using Active Folders, independent AND/OR filters and fast indexed metadata search; retain each category’s view.
- Create notes, chronicles and audio recordings; export attachments and permanently delete records together with their attachments.
- Move libraries between computers using relative paths, identify issues through highlights, follow progress and locate JSON files through Settings.
- Use the same library across computers through Dropbox or similar folder-sync apps, even when the library’s folder path differs between computers.

Tracker V3 reads JSON metadata.

## Documentation

- **User manual:** [PDF](docs/Tracker-V3-User-Manual.pdf) or [Markdown](docs/Tracker-V3-User-Manual.md)
- **[Build from scratch](docs/BUILDING.md)** — prerequisites, compiling, testing and packaging
- **[Architecture and data](docs/ARCHITECTURE.md)** — components, JSON, indexing and file operations
- **[Licensing](docs/LICENSING.md)** — permitted noncommercial use and modification

## Source code

`src/Tracker/` contains the Windows desktop application. `src/Tracker.Core/` contains the shared C# library engine, and `src/Tracker.Core.Tests/` runs its compatibility checks on Linux, macOS and Windows. `src/scripts/` contains Windows build, test and package commands. [`example-library/`](example-library/) contains an example library with fictional records and sample import files, while `downloads/` contains the ready-to-run portable ZIP.

Run the core checks with the .NET 10 SDK on Linux, macOS or Windows. The checks use temporary copies of the example library.

```text
dotnet run --project src/Tracker.Core.Tests -c Release -- example-library
```

Build and test the desktop app with PowerShell 7 on Windows.

```powershell
pwsh -File src/scripts/Build-Release.ps1
pwsh -File src/scripts/Test.ps1 -InterfaceOnly
```

The portable output is `dist/win-x64/`. See [build instructions](docs/BUILDING.md) for the complete workflow.

## License

Tracker source and documentation use [PolyForm Noncommercial 1.0.0](LICENSE), with the attribution in [NOTICE](NOTICE). Keep [third-party notices](#third-party-notices) and bundled dependency licenses with redistributed builds.

## Third-party notices

Tracker source and this manual are licensed under PolyForm Noncommercial 1.0.0, copyright 2026 Alphan Sahin. Development assistance: OpenAI Codex.

### PdfPig 0.1.16

PDF reading is supplied by PdfPig, licensed under Apache License 2.0. Its complete supplied license/notices are retained in [src/Tracker/licenses/PdfPig-LICENSE.txt](src/Tracker/licenses/PdfPig-LICENSE.txt) and copied to the portable `licenses` folder. Upstream: <https://github.com/UglyToad/PdfPig>.

### .NET / Windows

The self-contained release embeds .NET runtime components. Microsoft publishes .NET under MIT with additional third-party notices: <https://github.com/dotnet/runtime/blob/main/LICENSE.TXT> and <https://github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT>. The runtime license and third-party notice files are included in the portable ZIP. No Microsoft endorsement is implied.

### Avalonia desktop and audio

The native app uses Avalonia and its DataGrid under the MIT license, and SoundFlow and miniaudio for WAV recording and playback. Desktop builds include their [license and notice files](src/Tracker.Desktop/licenses/) along with the notices for the platform's native rendering and runtime dependencies.

### SQLite

SQLitePCLRaw 3.0.5 is licensed under Apache License 2.0. The [license](src/Tracker/licenses/SQLitePCLRaw-LICENSE.txt) and [notice](src/Tracker/licenses/SQLitePCLRaw-NOTICE.txt) are included in portable builds. The bundle includes [SQLite 3.53.4](src/Tracker/licenses/SQLite-LICENSE.txt), which is in the public domain.

The Windows desktop app uses the operating system's `winmm.dll` for recording.
