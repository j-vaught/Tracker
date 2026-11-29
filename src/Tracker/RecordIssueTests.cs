namespace Tracker;

internal static class RecordIssueTests
{
    public static void Run(string scratch,Action<bool,string> check)
    {
        string root=LibraryLocation.CreateNew(scratch,"Issue fixtures");
        using var library=new Library(root);
        var healthy=library.Add(new Record{Title="Healthy attachment"},null,"fixture");
        var sibling=healthy.Copy();sibling.Id=Guid.NewGuid().ToString("N");sibling.Attachment="unavailable-shared.txt";sibling.MetadataPath=Path.Combine(Path.GetDirectoryName(healthy.MetadataPath)!,"sibling.tracker.json");JsonIO.Write(sibling.MetadataPath,new Metadata{Records=[sibling]});library.Refresh();
        check(library.IssueFor(healthy)==null&&library.IssueFor(sibling)?.Kind==RecordIssueKind.AttachmentUnavailable,"A missing attachment highlights only its own record");
        File.Delete(sibling.MetadataPath);library.Refresh();
        var missing=library.Add(new Record{Title="Unavailable attachment"},null,"fixture");
        File.Delete(missing.AttachmentPath);library.Refresh();
        check(library.IssueFor(missing)?.Kind==RecordIssueKind.AttachmentUnavailable&&library.IssueFor(healthy)==null,"Missing attachments are flagged per record without highlighting healthy records");
        check(library.IssueFor(missing)!.Hint.Contains(Path.GetFileName(missing.AttachmentPath))&&library.IssueFor(missing)!.Hint.Contains("F5"),"Missing attachment hover identifies the file and recovery action");
        File.WriteAllText(missing.AttachmentPath,"restored");library.Refresh();
        check(library.IssueFor(missing)==null&&!library.Issues.Any(message=>message.Contains("Missing attachment:")),"Restoring an attachment clears its warning without modifying metadata");
        File.Delete(missing.AttachmentPath);library.Refresh();check(library.IssueFor(missing)!=null,"Deleting an attachment is detected even when its JSON is unchanged");
        string healthyJson=File.ReadAllText(healthy.MetadataPath);File.WriteAllText(healthy.MetadataPath,"{ broken JSON");library.Refresh();
        check(library.IssueFor(healthy)?.Kind==RecordIssueKind.MetadataUnreadable&&library.IssueFor(healthy)!.Hint.Contains("last indexed"),"Unreadable metadata highlights retained cached rows with a stale-details explanation");
        File.Delete(healthy.AttachmentPath);library.Refresh();
        var combined=library.IssueFor(healthy)!;
        check(combined.Kind.HasFlag(RecordIssueKind.MetadataUnreadable|RecordIssueKind.AttachmentUnavailable)&&combined.Hint.Contains("Metadata cannot be read")&&combined.Hint.Contains("Attachment unavailable"),"Multiple issues on one row are all listed in its hover hint");
        check(combined.Background()==new RecordIssue(RecordIssueKind.MetadataUnreadable,"").Background(),"Metadata errors take color priority over missing attachments");
        File.WriteAllText(healthy.MetadataPath,healthyJson);File.WriteAllText(healthy.AttachmentPath,"fixture");library.Refresh();
        check(library.IssueFor(healthy)==null,"Repairing metadata and restoring the attachment clears all row highlighting");
        var snapshot=library.RecordIssues.ToDictionary(pair=>pair.Key,pair=>pair.Value);library.Refresh();
        check(RecordIssue.Same(snapshot,library.RecordIssues),"Unchanged issue snapshots compare equal and do not request table redraws");
        check(!library.Refresh(),"Issue checks do not rebuild unchanged search records");
        File.WriteAllText(missing.AttachmentPath,"restored");
        using var background=new Library(root,library.CachePath);background.Refresh();
        check(!RecordIssue.Same(library.RecordIssues,background.RecordIssues),"Background reconciliation notices issue-only changes for attachment restoration");
    }
}

