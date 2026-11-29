using System.Text;
using System.Text.Json;
namespace Tracker;

public sealed partial class Library : IDisposable
{
    public static readonly string[] Categories = ["documents", "chronicles", "cabinets"];
    public string Root { get; }
    readonly Sqlite db;
    public List<string> Issues { get; } = [];
    internal Dictionary<string,RecordIssue> RecordIssues {get;set;}=new(StringComparer.Ordinal);
    internal RecordIssue? IssueFor(Record record)=>RecordIssues.GetValueOrDefault(RecordIssue.Key(record));
    public string CachePath { get; }
    internal AdditionUndoHistory? Additions {get;private set;}
    public const string IndexFilename="tracker-index.sqlite";
    public Library(string root, string? cache = null)
    {
        Root=Path.GetFullPath(root);
        CachePath=Path.GetFullPath(cache ?? Path.Combine(Root,IndexFilename));
        db=new Sqlite(CachePath);
    }
    internal Library(string root,string? cache,AdditionUndoHistory additions):this(root,cache)
    {additions.RequireRoot(Root);Additions=additions;}
    public static bool IsIndexFile(string path)=>Path.GetFileName(path).StartsWith(IndexFilename,StringComparison.OrdinalIgnoreCase);
    string Relative(string path)=>SafeFiles.RelativePath(Root,path);
    static string Stamp(string path) { var f=new FileInfo(path); return f.Length+":"+f.LastWriteTimeUtc.Ticks; }
    public bool Refresh(Action<string>? progress=null,CancellationToken cancellation=default)
    {
        bool changed=false;int checkedCount=0,reusedCount=0,updatedCount=0;
        bool batchTransaction=false;int batchSize=0;
        void BeginBatch(){if(!batchTransaction){db.Execute("BEGIN IMMEDIATE");batchTransaction=true;}}
        void CommitBatch(){if(batchTransaction){db.Execute("COMMIT");batchTransaction=false;batchSize=0;}}
        try
        {
        Issues.Clear();RecoverPendingDeletions(); var seen=new HashSet<string>(SafeFiles.PathComparer);
        var availableFiles=new HashSet<string>(SafeFiles.PathComparer);
        var metadataErrors=new Dictionary<string,string>(SafeFiles.PathComparer);
        var reporter=new IndexProgressReporter(progress);reporter.Report("Reading search index…");
        var owners=AttachmentOwners();
        var old=db.Query("SELECT path,stamp FROM files").ToDictionary(x=>x[0],x=>x[1],SafeFiles.PathComparer);
        foreach(string category in Categories)
        {
            cancellation.ThrowIfCancellationRequested();
            string folder=Path.Combine(Root,category);
            if(!Directory.Exists(folder))
            {
                var retained=old.Keys.Where(path=>path.StartsWith(category+"/",StringComparison.OrdinalIgnoreCase)).ToArray();
                if(retained.Length>0)
                {
                    string error="Category folder is unavailable; its saved index was retained until the folder is available: "+category;
                    Issues.Add(error);reporter.Report(error,force:true);
                    reusedCount+=retained.Length;foreach(string relative in retained){seen.Add(relative);metadataErrors[relative]=error;}
                }
                continue;
            }
            // Enumeration errors abort reconciliation: never purge good cache entries after an incomplete scan.
            reporter.Report("Scanning "+category+"…");
            var discovered=new List<string>();
            foreach(string file in EnumerateLibraryFiles(folder,cancellation))
            {cancellation.ThrowIfCancellationRequested();discovered.Add(file);reporter.Report("Scanning "+category+"…",discovered.Count);}
            var files=discovered.ToArray();reporter.Report("Scanning "+category+"…",files.Length,force:true);
            availableFiles.UnionWith(files);
            var metadataFiles=files.Where(path=>path.EndsWith(".tracker.json",StringComparison.OrdinalIgnoreCase)).ToArray();int checkedMetadata=0;
            string metadataStage=(old.Count==0?"Building search index — ":"Checking metadata — ")+category;
            reporter.Report(metadataStage,0,metadataFiles.Length,force:true);
            foreach(var path in metadataFiles)
            {
                cancellation.ThrowIfCancellationRequested();
                reporter.Report(metadataStage,checkedMetadata++,metadataFiles.Length,Relative(path));
                string relative=Relative(path);seen.Add(relative);checkedCount++;
                try
                {
                    string stamp=Stamp(path);
                    if(!old.TryGetValue(relative,out var storedStamp)||stamp!=storedStamp)
                    {
                        if(MetadataRecordPolicy.KeepLast(path))stamp=Stamp(path);
                    }
                    if(old.TryGetValue(relative,out var previous) && stamp==previous&&!pendingAttachmentMetadata.Contains(path)&&!sharedAttachmentMetadata.Contains(path)){reusedCount++;continue;}
                    var meta=ReadMetadata(path);
                    bool ownershipChanged=OwnAttachment(path,meta,owners);
                    if(!ownershipChanged&&old.TryGetValue(relative,out previous)&&stamp==previous){reusedCount++;continue;}
                    stamp=Stamp(path);
                    BeginBatch();db.Execute("SAVEPOINT metadata_entry");
                    try
                    {
                        var activeRecords=meta.Records.Where(x=>!x.Deleted&&!x.PermanentlyDeleted).ToArray();int indexedRecords=0;
                        bool sameRecords=old.ContainsKey(relative)&&SameIndexedRecords(relative,activeRecords);
                        if(sameRecords)
                        {
                            // Timestamp/format changes from copying or syncing do not invalidate trigrams.
                            db.Execute("UPDATE files SET stamp=? WHERE path=?",stamp,relative);
                            db.Execute("DELETE FROM issues WHERE path=?",relative);reusedCount++;
                        }
                        else
                        {
                            RemoveIndex(relative);
                        foreach(var r in activeRecords)
                        {
                            cancellation.ThrowIfCancellationRequested();
                            indexedRecords++;if(progress!=null)reporter.Report(metadataStage,checkedMetadata-1,metadataFiles.Length,relative+$" • record {indexedRecords:N0}/{activeRecords.Length:N0}");
                            db.Execute("INSERT INTO records(path,payload,category) VALUES(?,?,?)",relative,JsonSerializer.Serialize(r,JsonIO.Options),r.Category);
                            string key=db.Query("SELECT last_insert_rowid()")[0][0];
                            db.ExecuteMany("INSERT INTO grams VALUES(?,?)",Grams(string.Join('\n',r.Fields).ToUpperInvariant()).Select(gram=>new[]{gram,key}));
                        }
                            db.Execute("INSERT INTO files VALUES(?,?)",relative,stamp);changed=true;updatedCount++;
                        }
                        db.Execute("RELEASE metadata_entry");batchSize++;
                    }
                    catch { db.Execute("ROLLBACK TO metadata_entry");db.Execute("RELEASE metadata_entry");throw; }
                }
                catch(OperationCanceledException){throw;}
                catch(Exception ex) { Issues.Add(path+": "+ex.Message);metadataErrors[relative]=ex.Message; }
                if(batchSize>=100)CommitBatch();
            }
            CommitBatch();
            reporter.Report(metadataStage,metadataFiles.Length,metadataFiles.Length,force:true);
        }
        cancellation.ThrowIfCancellationRequested();
        reporter.Report("Removing outdated index entries…");
        var obsolete=old.Keys.Where(x=>!seen.Contains(x)).ToArray();int removed=0;
        foreach(string path in obsolete){cancellation.ThrowIfCancellationRequested();BeginBatch();RemoveIndex(path);changed=true;batchSize++;reporter.Report("Removing outdated index entries",++removed,obsolete.Length,path);if(batchSize>=100)CommitBatch();}CommitBatch();
        // Availability can change without changing JSON. Reconcile it against the directory snapshot,
        // outside search and paint events, rather than retaining obsolete missing-file warnings.
        db.Execute("DELETE FROM issues");
        var nextIssues=new Dictionary<string,RecordIssue>(StringComparer.Ordinal);
        reporter.Report("Reading attachment index…");
        if(changed)attachmentReferences=ReadAttachmentReferences();
        int attachmentCount=attachmentReferences.Count;int checkedAttachments=0;
        reporter.Report("Checking attachments",0,attachmentCount,force:true);
        foreach(var indexed in attachmentReferences)
        {
            cancellation.ThrowIfCancellationRequested();
            string metadata=SafeFiles.Resolve(Root,indexed.Metadata);
            string attachment=SafeFiles.Resolve(Path.GetDirectoryName(metadata)!,indexed.Attachment);
            reporter.Report("Checking attachments",checkedAttachments++,attachmentCount,Relative(attachment));
            string id=indexed.Id;
            RecordIssueKind kind=RecordIssueKind.None;var messages=new List<string>();
            if(metadataErrors.TryGetValue(indexed.Metadata,out string? error))
            {kind|=RecordIssueKind.MetadataUnreadable;messages.Add("Metadata cannot be read (red): "+indexed.Metadata+"\n"+error+"\nShowing last indexed details. Repair the metadata, then Refresh (F5).");}
            if(!availableFiles.Contains(attachment)&&!File.Exists(attachment))
            {
                kind|=RecordIssueKind.AttachmentUnavailable;
                string message="Missing attachment: "+Relative(attachment);Issues.Add(message);
                messages.Add("Attachment unavailable (pink): "+Relative(attachment)+"\nRestore the file or finish syncing/downloading it, then Refresh (F5).");
            }
            if(kind!=RecordIssueKind.None)nextIssues[metadata+"|"+id]=new(kind,string.Join("\n\n",messages));
        }
        RecordIssues=nextIssues;
        reporter.Report("Checking attachments",attachmentCount,attachmentCount,force:true);
        LastRefresh=new(checkedCount,reusedCount,updatedCount,removed);
        reporter.Report("Index ready — "+LastRefresh.Description,force:true);
        return changed;
        }
        finally{if(batchTransaction)try{db.Execute("ROLLBACK");}catch{}if(changed)ResetSearchCache();}
    }
    void RemoveIndex(string path)
    {
        db.Execute("DELETE FROM grams WHERE key IN (SELECT key FROM records WHERE path=?)",path);
        db.Execute("DELETE FROM records WHERE path=?",path); db.Execute("DELETE FROM files WHERE path=?",path);
        db.Execute("DELETE FROM issues WHERE path=?",path);
    }
    public static HashSet<string> Grams(string value)
    {
        var grams=new HashSet<string>(StringComparer.Ordinal);
        for(int i=0;i<value.Length;i++)
        {
            if(char.IsLowSurrogate(value[i]))continue;
            int end=i,count=0;
            while(end<value.Length&&count<3){end+=char.IsHighSurrogate(value[end])&&end+1<value.Length&&char.IsLowSurrogate(value[end+1])?2:1;count++;}
            if(count==3)grams.Add(value[i..end]);
        }
        return grams;
    }
    public Dictionary<string,int> Counts()=>CachedCounts();
    public List<Record> Search(string category,string text="",IEnumerable<string>? rules=null,IEnumerable<string>? extraRules=null,Action<SearchProgress>? progress=null)
        =>SearchIndexed(category,rules==null?[[text]]:KeywordRules.Parse(rules),extraRules==null?null:KeywordRules.Parse(extraRules),progress);
    public static Metadata ReadMetadata(string path)
    {
        var meta=JsonIO.Read<Metadata>(path);
        if(meta.Records.Count>1)meta.Records=meta.Records.TakeLast(1).ToList();
        return ValidateMetadata(meta,path);
    }
    internal static Metadata ValidateMetadata(Metadata meta,string path)
    {
        if(meta.Version!=1) throw new InvalidDataException("Unsupported metadata version.");
        if(meta.Records.Select(x=>x.Id).Distinct().Count()!=meta.Records.Count) throw new InvalidDataException("Duplicate record IDs in metadata.");
        foreach(var r in meta.Records)
        {
            if(string.IsNullOrWhiteSpace(r.Id) || !Categories.Contains(r.Category)) throw new InvalidDataException("Invalid record ID or category.");
            r.MetadataPath=path; _=r.AttachmentPath;
        }
        return meta;
    }
    public void Save(Record record, string expectedHash)
    {
        if(JsonIO.Hash(record.MetadataPath)!=expectedHash) throw new IOException("Metadata changed outside Tracker. Refresh before editing again.");
        var meta=ReadMetadata(record.MetadataPath); int index=meta.Records.FindIndex(x=>x.Id==record.Id);
        if(index<0) throw new IOException("Record no longer exists.");
        meta.Records[index]=record; JsonIO.Write(record.MetadataPath,meta); Refresh();
    }
    public Record Add(Record r, string? sourceFile, string? note=null,bool refresh=true,string addedVia="Single")
    {
        if(sourceFile!=null)DocumentFiles.RequireAttachment(sourceFile);
        if(!Categories.Contains(r.Category))throw new InvalidDataException("Invalid category.");
        if(addedVia is not ("Single" or "Bulk" or "Unknown"))throw new InvalidDataException("Invalid addition method.");r.AddedVia=addedVia;
        if(!DateTime.TryParseExact(r.Date,"yyyyMMdd",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out _))throw new InvalidDataException("Added date must use YYYYMMDD.");
        // Open the source before creating any library files. A missing, locked or
        // inaccessible source must never become an empty attachment or metadata record.
        using var input=sourceFile==null?null:File.OpenRead(sourceFile);
        string folder=Path.Combine(Root,r.Category,r.Date);
        Directory.CreateDirectory(folder);
        string extension=sourceFile==null?".txt":SafeFiles.Name(Path.GetExtension(sourceFile));r.OriginalFilename=sourceFile==null?"":Path.GetFileName(sourceFile);
        string stem=string.Join('_',new[]{DocumentFilename.Part(r.Title,90),DocumentFilename.Part(r.Author,32),DocumentFilename.Part(r.Year,12)}.Where(value=>value.Length>0));
        if(stem.Length==0)stem="Document";
        for(int suffix=0;suffix<10000;suffix++)
        {
            string filename=DocumentFilename.Create(folder,stem,extension,suffix);
            string metadata=Path.Combine(folder,filename+".tracker.json");string attachment=Path.Combine(folder,filename);
            if(File.Exists(metadata)||File.Exists(attachment))continue;
            string staged=TrackerTemp.StagingFile(attachment);bool ownsAttachment=false;string undoHash="";
            try
            {
                using(var output=new FileStream(staged,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    if(input!=null){input.Position=0;input.CopyTo(output);}
                    else{byte[] text=Encoding.UTF8.GetBytes(note??"");output.Write(text);}
                    output.Flush(true);
                }
                if(Additions!=null){using var stagedInput=File.OpenRead(staged);undoHash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stagedInput));}
                TrackerTemp.RetryAccess(()=>File.Move(staged,attachment,false));ownsAttachment=true;
                r.Attachment=filename;r.Extension=extension.TrimStart('.');r.MetadataPath=metadata;
                JsonIO.Write(metadata,new Metadata{Records=[r]},true);
            }
            catch(IOException)when(!ownsAttachment&&File.Exists(attachment)){continue;}
            catch{if(ownsAttachment)File.Delete(attachment);throw;}
            finally{if(File.Exists(staged))File.Delete(staged);}
            Additions?.Remember(r,undoHash);
            if(refresh)Refresh();return r;
        }
        throw new IOException("Cannot find an unused document filename.");
    }
    public void Export(IEnumerable<Record> records,string destination)
    {
        Directory.CreateDirectory(destination);
        foreach(var original in records)
        {
            string name=Path.GetFileNameWithoutExtension(original.AttachmentPath),extension=Path.GetExtension(original.AttachmentPath);
            if(!File.Exists(original.AttachmentPath)) throw new FileNotFoundException("Cannot export missing attachment",original.AttachmentPath);
            bool copied=false;
            for(int suffix=0;suffix<10000;suffix++)
            {
                string filename=DocumentFilename.Create(destination,name,extension,suffix,withMetadata:false);
                string attachment=Path.Combine(destination,filename),metadata=attachment+".tracker.json";
                if(File.Exists(metadata)||File.Exists(attachment))continue;
                try
                {
                    TrackerTemp.CopyComplete(original.AttachmentPath,attachment);
                    copied=true;break;
                }
                catch(IOException)when(File.Exists(attachment)){continue;}
            }
            if(!copied)throw new IOException("Cannot find an unused export filename.");
        }
    }
    public void Dispose()=>db.Dispose();
}


