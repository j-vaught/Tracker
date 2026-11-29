namespace Tracker;

internal sealed class ImportDraft
{
    public string SourceFile {get;}
    public Record Value {get;set;}
    public HashSet<string> EditedFields {get;set;}=[];
    public bool Checked {get;set;}
    public bool Imported {get;set;}
    public string Status {get;set;}="Not added";
    public ImportDraft(string source,string category,string addedVia="Single")
    {
        SourceFile=Path.GetFullPath(source);
        Value=new(){Title=Path.GetFileNameWithoutExtension(source),Category=category,Author="",Source="Internet",Year=DateTime.Today.Year.ToString(),AddedVia=addedVia};
    }
}

internal sealed class DocumentImportSession(string category,string addedVia="Bulk")
{
    readonly Dictionary<string,ImportDraft> drafts=new(SafeFiles.PathComparer);
    public IEnumerable<ImportDraft> Entries=>drafts.Values;
    public ImportDraft Get(string path)
    {
        path=Path.GetFullPath(path);if(!drafts.TryGetValue(path,out var draft)){draft=new(path,category,addedVia);drafts.Add(path,draft);}return draft;
    }
    public static readonly string[] SharedFields=["Title","Author","Year","Venue","Source","Score (0–100)","Review","Category","Details / keywords"];
    public static string Read(Record r,string field)=>field switch{"Title"=>r.Title,"Author"=>r.Author,"Year"=>r.Year,"Venue"=>r.Venue,"Source"=>r.Source,"Date"=>r.Date,"Score (0–100)"=>r.Score,"Review"=>r.Review,"Category"=>r.Category,"Details / keywords"=>r.Details,_=>""};
    public static void Write(Record r,string field,string value)
    {
        switch(field){case "Title":r.Title=value;break;case "Author":r.Author=value;break;case "Year":r.Year=value;break;case "Venue":r.Venue=value;break;case "Source":r.Source=value;break;case "Score (0–100)":r.Score=value;break;case "Review":r.Review=value;break;case "Category":r.Category=value;break;case "Details / keywords":r.Details=value;break;}
    }
    public static void ApplyShared(IEnumerable<ImportDraft> targets,Record source,IEnumerable<string> fields)
    {
        foreach(var draft in targets.Where(d=>!d.Imported))foreach(string field in fields){if(!SharedFields.Contains(field))continue;Write(draft.Value,field,Read(source,field));draft.EditedFields.Add(field);}
    }
    public static string? Validate(ImportDraft draft)
    {
        var r=draft.Value;
        if(!File.Exists(draft.SourceFile))return "Source attachment is missing or unavailable.";
        if(string.IsNullOrWhiteSpace(r.Title))return "Enter a title.";
        if(!DateTime.TryParseExact(r.Date,"yyyyMMdd",null,System.Globalization.DateTimeStyles.None,out _))return "Date must be YYYYMMDD.";
        if(r.Score.Length>0&&r.Score!="-"&&(!int.TryParse(r.Score,out int score)||score<0||score>100))return "Score must be blank, '-' or 0 to 100.";
        if(!Library.Categories.Contains(r.Category))return "Choose a valid category.";
        return null;
    }
    public static void Autofill(IEnumerable<ImportDraft> entries,CancellationToken cancellation,IProgress<string>? progress=null)
    {
        var selected=entries.Where(d=>d.Checked&&!d.Imported).ToArray();int number=0;
        foreach(var draft in selected)
        {
            cancellation.ThrowIfCancellationRequested();progress?.Report($"Autofill {++number}/{selected.Length}: {Path.GetFileName(draft.SourceFile)}");
            try
            {
                var result=DocumentAutofill.Read(draft.SourceFile,cancellation);cancellation.ThrowIfCancellationRequested();
                foreach(var (field,value) in result.Fields)if(!draft.EditedFields.Contains(field))Write(draft.Value,field,value);
                draft.Status=result.Message;
            }
            catch(OperationCanceledException){throw;}
            catch(Exception ex){draft.Status="Autofill failed; manual entry available: "+ex.Message;}
        }
    }
    public static int Import(IEnumerable<ImportDraft> entries,string root,string cache,CancellationToken cancellation,IProgress<string>? progress=null,AdditionUndoHistory? additions=null)
    {
        var selected=entries.Where(d=>d.Checked&&!d.Imported).ToArray();int added=0,number=0;
        using var library=additions==null?new Library(root,cache):new Library(root,cache,additions);
        using var batch=additions?.BeginBatch();
        try
        {
            foreach(var draft in selected)
            {
                cancellation.ThrowIfCancellationRequested();progress?.Report($"Adding {++number}/{selected.Length}: {Path.GetFileName(draft.SourceFile)}");
                draft.Value.Date=DateTime.Today.ToString("yyyyMMdd");
                if(Validate(draft) is {} problem){draft.Status="Not added: "+problem;continue;}
                try
                {
                    library.Add(draft.Value.Copy(),draft.SourceFile,refresh:false,addedVia:"Bulk");draft.Imported=true;draft.Checked=false;draft.Status="Added to library";added++;
                }
                catch(Exception ex){draft.Status="Not added: "+ex.Message;}
            }
        }
        finally{library.Refresh(message=>progress?.Report(message));}
        return added;
    }
}

