namespace Tracker;

internal static class AdditionUndoPrompt
{
    internal const string Hint="Undo additions in reverse order while this window remains open, without a fixed history limit. Create saves directly to the library; temporary storage is only for file preparation. Undo removes library copies and JSON only; original source files stay untouched. Your entries stay available for correction. Closing keeps additions and clears Undo. Changed files cannot be undone.";
    internal const string CloseHint="Close this window and keep completed additions in the library. Create saves immediately; temporary files are used only while preparing files. Closing clears this window's undo history. During a batch, stop after the current file.";
    internal static bool Confirm(IWin32Window owner,AdditionUndoHistory.Batch batch)=>MessageBox.Show(owner,
        $"Undo addition: {batch.Description}?\n\nRemove {batch.Entries.Count:N0} added record(s) and their library attachments. Original source files stay untouched. Saved recordings and notes will be permanently removed.\n\nYou can correct your details and add the files again.",
        "Undo addition",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
}
