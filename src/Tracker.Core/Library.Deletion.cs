namespace Tracker;

public sealed partial class Library
{
    sealed class DeleteMove{public DeleteMove(){}public string Original{get;set;}="";public string Staged{get;set;}="";}
    sealed class DeleteOperation{public DeleteOperation(){}public bool Committed{get;set;}public List<DeleteMove> Moves{get;set;}=[];}
    internal const string DeletePending=".tracker-delete-pending";
    string DeletionLibraryKey=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(OperatingSystem.IsWindows()?Root.ToUpperInvariant():Root)))[..24];
    internal string DeletionCleanupRoot=>Path.Combine(TrackerTemp.Root,"committed-deletions",DeletionLibraryKey);
    void PruneLocalCleanupFolders()
    {
        // Nonrecursive deletion cannot remove another operation/library's files.
        foreach(string path in new[]{DeletionCleanupRoot,Path.GetDirectoryName(DeletionCleanupRoot)!,TrackerTemp.Root})
            try{if(Directory.Exists(path))Directory.Delete(path,false);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    void FinishCommittedDeletion(string directory)
    {
        // Only committed deletions may leave the portable library. Keep the journal
        // and its files together in an atomic same-volume rename, then clean outside sync.
        if(Path.GetPathRoot(directory)!.Equals(Path.GetPathRoot(DeletionCleanupRoot),StringComparison.OrdinalIgnoreCase))
        {
            string target=Path.Combine(DeletionCleanupRoot,Path.GetFileName(directory));
            try{Directory.CreateDirectory(DeletionCleanupRoot);RetryDelete(()=>Directory.Move(directory,target));directory=target;}
            catch(Exception ex)when(ex is IOException or UnauthorizedAccessException)
            {
                // Some cloud filters refuse a move outside their sync root. Cleanup
                // can still finish in place; if locked, its intact journal is retried.
                if(!Directory.Exists(directory)&&Directory.Exists(target))directory=target;
            }
        }
        try{RemoveDeleteDirectory(directory);}finally{PruneLocalCleanupFolders();}
    }
    void RemoveDeleteDirectory(string directory)
    {
        if(!Directory.Exists(directory))return;
        string allowed=Path.GetFullPath(Path.Combine(Root,DeletePending))+Path.DirectorySeparatorChar;
        string localAllowed=Path.GetFullPath(DeletionCleanupRoot)+Path.DirectorySeparatorChar;
        var info=new DirectoryInfo(directory);
        string full=Path.GetFullPath(directory);
        if((!full.StartsWith(allowed,SafeFiles.PathComparison)&&!full.StartsWith(localAllowed,SafeFiles.PathComparison))||SkipTraversalLink(info.Attributes,info.LinkTarget))throw new IOException("Unsafe deletion staging path.");
        if(Directory.EnumerateDirectories(directory).Any())throw new IOException("Unexpected subfolder in deletion staging; files were retained for review.");
        // Keep the authoritative journal until every staged file and backup is gone.
        // Dropbox/antivirus may lock one file after earlier files were removed.
        string manifest=Path.Combine(directory,"operation.json");
        foreach(string file in Directory.EnumerateFiles(directory).Where(file=>!file.Equals(manifest,SafeFiles.PathComparison)))RemoveStagedFile(file);
        RemoveStagedFile(manifest);
        RetryDelete(()=>Directory.Delete(directory,false));
    }
    static void RetryDelete(Action action)
    {
        for(int attempt=0;;attempt++)
        {
            try{action();return;}
            catch(IOException)when(attempt<3){Thread.Sleep(40*(attempt+1));}
            catch(UnauthorizedAccessException)when(attempt<3){Thread.Sleep(40*(attempt+1));}
        }
    }
    static void RemoveStagedFile(string path)=>RetryDelete(()=>{if(File.Exists(path)){File.SetAttributes(path,File.GetAttributes(path)&~FileAttributes.ReadOnly);File.Delete(path);}});
    void RollBackDeletion(string directory,DeleteOperation operation)
    {
        foreach(var move in operation.Moves.AsEnumerable().Reverse())
        {
            string staged=SafeFiles.Resolve(directory,move.Staged),original=SafeFiles.Resolve(Root,move.Original);if(!File.Exists(staged))continue;
            if(File.Exists(original))throw new IOException("Cannot restore deletion staging because a newer file exists: "+original+". Preserved files are in "+directory);
            Directory.CreateDirectory(Path.GetDirectoryName(original)!);File.Move(staged,original,false);
        }
        RemoveDeleteDirectory(directory);
    }
    void RecoverPendingDeletions()
    {
        foreach(string cleanupRoot in new[]{DeletionCleanupRoot})
        {
        try
        {
        if(Directory.Exists(cleanupRoot))
        {
            var localInfo=new DirectoryInfo(cleanupRoot);
            if(SkipTraversalLink(localInfo.Attributes,localInfo.LinkTarget))throw new IOException("Local deletion cleanup must not be a linked folder.");
            foreach(string local in Directory.EnumerateDirectories(cleanupRoot))
            {
                try
                {
                    var info=new DirectoryInfo(local);if(SkipTraversalLink(info.Attributes,info.LinkTarget))throw new IOException("Linked local cleanup folders are not supported.");
                    if(!Directory.EnumerateFileSystemEntries(local).Any()){Directory.Delete(local);continue;}
                    if(!JsonIO.Read<DeleteOperation>(Path.Combine(local,"operation.json")).Committed)throw new IOException("Uncommitted files were retained for review.");
                    RemoveDeleteDirectory(local);
                }
                catch(Exception ex){Issues.Add("Deletion cleanup pending: committed temporary files will be retried during Refresh and background checks: "+local+": "+ex.Message);}
            }
            PruneLocalCleanupFolders();
        }
        }
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException)
        {Issues.Add("Temporary deletion cleanup is unavailable; library operations can continue without administrator rights. Pending temporary files will be retried: "+ex.Message);}
        }
        string pending=Path.Combine(Root,DeletePending);if(!Directory.Exists(pending))return;
        var pendingInfo=new DirectoryInfo(pending);if(SkipTraversalLink(pendingInfo.Attributes,pendingInfo.LinkTarget))throw new IOException("Deletion staging must be a normal folder inside the library.");
        foreach(string directory in Directory.EnumerateDirectories(pending))
        {
            try
            {
                var info=new DirectoryInfo(directory);if(SkipTraversalLink(info.Attributes,info.LinkTarget))throw new IOException("Linked deletion staging folders are not supported.");
                if(!Directory.EnumerateFileSystemEntries(directory).Any()){Directory.Delete(directory);continue;}
                var operation=JsonIO.Read<DeleteOperation>(Path.Combine(directory,"operation.json"));
                if(operation.Committed)
                {
                    try{FinishCommittedDeletion(directory);}
                    catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){Issues.Add("Deletion cleanup pending: records are deleted; The operating system or a sync application is still using staged files. Tracker retries during Refresh and background checks: "+directory+": "+ex.Message);}
                }
                else RollBackDeletion(directory,operation);
            }
            catch(Exception ex){Issues.Add("Interrupted deletion needs attention: "+directory+": "+ex.Message);}
        }
    }
    internal void CleanupTemporaryDeletions()=>RecoverPendingDeletions();
    public void DeleteRecords(IReadOnlyCollection<Record> selected,bool permanent=true)
    {
        if(!permanent)throw new InvalidOperationException("New deletions permanently remove metadata and attachments; records are no longer hidden in Tracker trash.");
        if(selected.Count==0)return;Refresh();
        string Identity(Record record)=>(OperatingSystem.IsWindows()?record.MetadataPath.ToUpperInvariant():record.MetadataPath)+"|"+record.Id;
        var wanted=selected.Select(Identity).ToHashSet(StringComparer.Ordinal);var all=new List<Record>();
        foreach(string category in Categories)
        {
            string folder=Path.Combine(Root,category);if(!Directory.Exists(folder))continue;
            foreach(string path in EnumerateLibraryFiles(folder,default).Where(path=>path.EndsWith(".tracker.json",StringComparison.OrdinalIgnoreCase)))all.AddRange(ReadMetadata(path).Records.Where(record=>!record.PermanentlyDeleted));
        }
        var current=all.Where(record=>wanted.Contains(Identity(record))).ToArray();if(current.Length!=wanted.Count)throw new IOException("A selected record changed or disappeared. Refresh and try again.");
        var shared=current.FirstOrDefault(record=>all.Any(other=>!wanted.Contains(Identity(other))&&other.AttachmentPath.Equals(record.AttachmentPath,SafeFiles.PathComparison)));
        if(shared!=null)throw new IOException("Deletion stopped: this attachment still has more than one owner. Resolve its indexing issue, then retry: "+shared.AttachmentPath);
        var paths=new HashSet<string>(SafeFiles.PathComparer);
        foreach(var record in current)
        {
            paths.Add(record.MetadataPath);paths.Add(record.MetadataPath+".bak");paths.Add(record.AttachmentPath);
        }
        var operation=new DeleteOperation();foreach(string path in paths.Where(File.Exists))
        {
            for(string? parent=Path.GetDirectoryName(path);parent!=null&&!parent.Equals(Root,SafeFiles.PathComparison);parent=Path.GetDirectoryName(parent)){var info=new DirectoryInfo(parent);if(SkipTraversalLink(info.Attributes,info.LinkTarget))throw new IOException("Import an independent attachment copy before deleting files through a linked folder: "+path);}
            operation.Moves.Add(new(){Original=Relative(path),Staged=operation.Moves.Count.ToString("D6")+".data"});
        }
        string pendingRoot=Path.Combine(Root,DeletePending);var pendingInfo=new DirectoryInfo(pendingRoot);if(pendingInfo.Exists&&SkipTraversalLink(pendingInfo.Attributes,pendingInfo.LinkTarget))throw new IOException("Deletion staging must be a normal folder inside the library.");
        string directory=Path.Combine(Root,DeletePending,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);string manifest=Path.Combine(directory,"operation.json");JsonIO.Write(manifest,operation,true);
        try
        {
            foreach(var move in operation.Moves)File.Move(SafeFiles.Resolve(Root,move.Original),SafeFiles.Resolve(directory,move.Staged),false);
            operation.Committed=true;JsonIO.Write(manifest,operation);
        }
        catch
        {
            operation.Committed=false;RollBackDeletion(directory,operation);Refresh();throw;
        }
        // Refresh attempts committed cleanup. A temporary sync lock is reported in
        // Issues and retried later, rather than presenting a successful deletion as failure.
        Refresh();
    }
}
