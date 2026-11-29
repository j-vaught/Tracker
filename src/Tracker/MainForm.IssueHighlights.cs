namespace Tracker;

public sealed partial class MainForm
{
    void FormatIssueCell(object? sender,DataGridViewCellFormattingEventArgs e)
    {
        var records=sender is ResultsGrid view?view.Items:rows;
        if(e.RowIndex<0||e.RowIndex>=records.Count||library?.IssueFor(records[e.RowIndex]) is not {} issue)return;
        e.CellStyle!.BackColor=issue.Background();e.CellStyle.ForeColor=Color.Black;
        e.CellStyle.SelectionBackColor=issue.SelectedBackground();e.CellStyle.SelectionForeColor=Color.Black;
    }
    void IssueToolTip(object? sender,DataGridViewCellToolTipTextNeededEventArgs e)
    {
        var current=sender as ResultsGrid??grid;var records=current.Items;
        if(e.RowIndex>=0&&e.RowIndex<records.Count)e.ToolTipText=library?.IssueFor(records[e.RowIndex])?.Hint??
            (e.ColumnIndex>=0&&current.Columns[e.ColumnIndex].Name=="Issue"?"No metadata or attachment-link issue detected during the last library refresh.":"");
    }
    void VerifyIssueHighlights(Action<bool,string> check,string output)
    {
        if(rows.Count==0)throw new InvalidOperationException("Issue rendering tests require a sample row.");
        string key=RecordIssue.Key(rows[0]);var original=library!.RecordIssues.ToDictionary(pair=>pair.Key,pair=>pair.Value);
        var colors=new HashSet<Color>();
        try
        {
            foreach(var kind in new[]{RecordIssueKind.AttachmentUnavailable,RecordIssueKind.MetadataUnreadable})
            {
                var issue=new RecordIssue(kind,"Specific reason for "+kind);library.RecordIssues[key]=issue;
                check(grid.Rows[0].Cells["Issue"].Value?.ToString()==issue.Summary&&issue.Summary!="No issue","Issue column displays the diagnostic summary for "+kind);
                for(int column=0;column<grid.Columns.Count;column++)
                {
                    var format=new DataGridViewCellFormattingEventArgs(column,0,null,typeof(string),new DataGridViewCellStyle());FormatIssueCell(grid,format);
                    string tooltip=grid.Rows[0].Cells[column].ToolTipText;
                    check(format.CellStyle!.BackColor==issue.Background()&&format.CellStyle.SelectionBackColor==issue.SelectedBackground()&&tooltip==issue.Hint,"Issue row color, selection and hover apply to column "+grid.Columns[column].Name+" for "+kind);
                }
                colors.Add(issue.Background());
            }
            check(colors.Count==2,"Metadata and missing attachment issues use distinct row colors");
            library.RecordIssues.Remove(key);
            var healthy=new DataGridViewCellFormattingEventArgs(1,0,null,typeof(string),new DataGridViewCellStyle{BackColor=Color.White});FormatIssueCell(grid,healthy);
            string clearedHint=grid.Rows[0].Cells[1].ToolTipText;
            check(grid.Rows[0].Cells["Issue"].Value?.ToString()=="No issue","Healthy records explicitly display No issue in the Issue column");
            check(healthy.CellStyle!.BackColor==Color.White&&(string.IsNullOrEmpty(clearedHint)||clearedHint==rows[0].Date),"Healthy rows retain normal colors and normal value tooltips after issues clear");
            var examples=new[]{RecordIssueKind.MetadataUnreadable,RecordIssueKind.AttachmentUnavailable};
            for(int index=0;index<Math.Min(examples.Length,rows.Count);index++)library.RecordIssues[RecordIssue.Key(rows[index])]=new(examples[index],"Preview: "+examples[index]);
            grid.Invalidate();Application.DoEvents();using var bitmap=new Bitmap(Width,Height);DrawToBitmap(bitmap,new Rectangle(0,0,Width,Height));bitmap.Save(output);
        }
        finally{library.RecordIssues=original;grid.Invalidate();}
    }
}
