namespace Tracker;

internal static class RecordIssueColors
{
    internal static Color Background(this RecordIssue issue)=>(issue.Kind&RecordIssueKind.MetadataUnreadable)!=0?Color.FromArgb(255,204,199):
        (issue.Kind&RecordIssueKind.AttachmentUnavailable)!=0?Color.FromArgb(255,225,239):SystemColors.Window;
    internal static Color SelectedBackground(this RecordIssue issue)=>(issue.Kind&RecordIssueKind.MetadataUnreadable)!=0?Color.FromArgb(245,173,164):
        (issue.Kind&RecordIssueKind.AttachmentUnavailable)!=0?Color.FromArgb(239,180,210):SystemColors.Highlight;
}
