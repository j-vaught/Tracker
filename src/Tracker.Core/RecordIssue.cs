namespace Tracker;

[Flags]
internal enum RecordIssueKind { None=0, AttachmentUnavailable=2, MetadataUnreadable=4 }

internal sealed record RecordIssue(RecordIssueKind Kind,string Hint)
{
    public string Summary=>string.Join("; ",new[]{
        (Kind&RecordIssueKind.MetadataUnreadable)!=0?"Metadata unreadable":"",
        (Kind&RecordIssueKind.AttachmentUnavailable)!=0?"Attachment unavailable":""}.Where(text=>text.Length>0)) is {Length:>0} text?text:"No issue";
    public static string Key(Record record)=>record.MetadataPath+"|"+record.Id;
    public static bool Same(IReadOnlyDictionary<string,RecordIssue> a,IReadOnlyDictionary<string,RecordIssue> b)=>
        a.Count==b.Count&&a.All(pair=>b.TryGetValue(pair.Key,out var issue)&&issue==pair.Value);
}
