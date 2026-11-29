# Build Tracker V3 from scratch

## Run the shared core checks

Install the .NET 10 SDK on Linux, macOS or Windows. From the repository root, run the executable test project against the supplied V3 example library.

```text
dotnet run --project src/Tracker.Core.Tests -c Release -- example-library
```

The checks use disposable copies. They cover indexing and moving a V3 library, Active Folders, metadata edits, PDF extraction, import and Undo. The desktop app and its interactive tests run on Windows.

## 1. Install Windows development tools

Use Windows 10/11 x64, the **.NET 10 SDK** and **PowerShell 7** (`pwsh`). Git is optional if you download the repository as a ZIP. The SDK is needed to compile Tracker; people running the portable download do not need it.

Check the tools from PowerShell:

```powershell
dotnet --list-sdks
pwsh --version
```

The application targets `net10.0-windows` and references the shared `net10.0` core, which bundles SQLite and PdfPig 0.1.16. An initial build needs internet access to restore NuGet packages and Windows runtime packs unless they are already cached. No OCX registration, database server or icon-generation tool is required. Finished application and tree icons are included in the source.

## 2. Get the source

Clone the repository or extract its source archive, then open PowerShell in the folder containing README.md and src/:

```powershell
git clone https://github.com/alphansahin/Tracker.git
cd Tracker
```

You can also use GitHub Desktop to clone it. Keep a personal library outside the source tree.

## 3. Build the portable application

```powershell
pwsh -File src/scripts/Build-Release.ps1
```

This publishes a self-contained x64 executable to `dist/win-x64/Tracker.exe`, stamps its embedded integrity reference, and copies required license/notice files. Third-party notices are taken from the README, so retain that section when editing. The output contains the .NET runtime; a separate runtime installation is not needed on the destination computer. For a subsequent offline build with restored packages, use `-NoRestore`.

For a compile-only development check:

```powershell
dotnet build src/Tracker/Tracker.csproj -c Release
```

Normal development output is under src/Tracker/bin. Use the self-contained dist output when distributing Tracker.

## 4. Test using the example library

```powershell
pwsh -File src/scripts/Test.ps1 -InterfaceOnly
pwsh -File src/scripts/Test.ps1
```

The first command runs the interface/workflow subset. The full suite also includes a 10,000-record search benchmark and can take several minutes. Use an interactive Windows desktop for GUI checks. The script uses `example-library` and isolated temporary copies; never point tests at a real library. Reports go to ignored `artifacts/tests/`.

Microphone hardware, external file associations and simultaneous real-world Dropbox clients require separate manual checks. File-lock, metadata and deletion tests use disposable data.

For manual library compatibility validation, copy a closed V3 library and open the copy in the new Windows build. Check the category counts, run a saved Active Folder query and open an existing PDF. Import a PDF or edit a record, close the app and reopen the copy in V3.0.1. Check that the edited record, attachment and Active Folder results are available. On Linux, run the same core check command above. The workflow publishes a Windows x64 build artifact for manual testing.

## 5. Package a build

```powershell
pwsh -File src/scripts/Package-Release.ps1
```

The package script uses the built executable, notices and existing user manual. It writes portable/source ZIPs and SHA-256 checksums under ignored `release-assets/`, then refreshes the curated portable ZIP and checksum in `downloads/`. The unpacked executable stays outside Git history. Source ZIPs exclude build products, personal settings and indexes.

Rebuilding changes the compilation date and executable hash. Always package the final stamped binary and commit the matching downloads checksum. About's Expected/Current integrity pair excludes its stored reference field; it is different from the whole-file SHA-256 used for independent verification.

## 6. Understand or change the code

See [architecture](ARCHITECTURE.md) for the source/component map and data flow, [licensing](LICENSING.md) for noncommercial terms. The public repository includes finished documentation and screenshots; private icon-rendering and screenshot-capture tools are not needed to compile or run Tracker.
