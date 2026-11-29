# Tracker desktop builds

Tracker Desktop runs on macOS, Linux, and Windows. The same project builds each package. It uses the same V3 JSON records, relative attachment paths, Active Folder map, and SQLite index as the existing Windows app.

## Open an existing library

Close Tracker and allow syncing to finish before moving a library between computers. Copy the entire library, then use **Open library** and choose the root containing `documents`, `chronicles`, `cabinets`, and its Tracker data. Existing V3 records open directly. Each OS uses its own local app settings and can remember a different path to the same library. Use disposable data when testing import, undo, and permanent deletion.

Select an Active Folder to apply its saved keywords. **All documents** clears the Active Folder selection. The **Filter records** field adds a metadata filter, and **Category** switches between documents, chronicles, and cabinets. Folder editing, reordering, and save/reload are in **Actions**. On macOS, Command+F focuses the record filter. On Linux and Windows, use Ctrl+F. Enter opens an attachment when its result row has focus.

**New document** provides single, bulk, and drag-and-drop import. Review the suggested fields before adding. An import writes copies of the source files. **Undo latest addition** is available while the import window stays open. **New recording** requests microphone access when you choose **Record** and saves the result as a WAV attachment.

## Build and validate

Install the .NET 10 SDK and PowerShell 7. From the repository root, choose a runtime identifier matching your operating system and CPU.

```powershell
pwsh -File src/scripts/Build-Desktop.ps1 -RuntimeIdentifier osx-arm64
```

The supported package identifiers are `osx-arm64`, `osx-x64`, `linux-x64`, `linux-arm64`, `win-x64`, and `win-arm64`. The output is in `dist/<runtime-identifier>/`. Self-contained packages include the app runtime. Linux requires a desktop with X11 or XWayland, glibc 2.34 or newer, and the system libraries used by Avalonia (including X11 and Fontconfig). For Windows audio, install Microsoft's Visual C++ Redistributable for the relevant architecture if the driver cannot load. The Mac test bundle is ad-hoc signed. Public Mac distribution requires a Developer ID and notarization.

On macOS, open `Tracker.app`. On Linux, run `./Tracker` from the extracted folder. On Windows, run `Tracker.Desktop.exe` from the extracted folder.

Run the native desktop smoke check with the fixture library. It opens actual windows, verifies the V3 sample library, exercises folder and record filters, and checks the audio codec without activating the microphone.

```text
dotnet run --project src/Tracker.Desktop -c Release -- --smoke-test example-library
```

For a separate interactive test, copy the sample library, select **Wireless systems**, search or open a PDF, and import, edit, and undo a record. Check microphone permissions, physical recording, and playback with the device you will use.
