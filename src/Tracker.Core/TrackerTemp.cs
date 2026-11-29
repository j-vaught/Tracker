namespace Tracker;

// Only directories created and marked by Tracker are eligible for session cleanup.
// The exclusive lease keeps a second running instance from removing live files.
internal sealed class TrackerTempSession : IDisposable
{
    const string Marker="Tracker disposable session v1";
    readonly string root;
    FileStream? lease;
    internal string Folder {get;}
    internal TrackerTempSession(string root)
    {
        this.root=Path.GetFullPath(root);Directory.CreateDirectory(root);RequireNormal(root);
        CleanupAbandoned(root);
        Folder=Path.Combine(root,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Folder);
        lease=new FileStream(Path.Combine(Folder,"session.lock"),FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None);
        File.WriteAllText(Path.Combine(Folder,"tracker-session.txt"),Marker);
    }
    static void RequireNormal(string path)
    {
        if(new DirectoryInfo(path).Attributes.HasFlag(FileAttributes.ReparsePoint))throw new IOException("Tracker temporary folders must not be links or redirected folders.");
    }
    static void RemoveSession(string root,string folder)
    {
        string full=Path.GetFullPath(folder);
        if(!Path.GetDirectoryName(full)!.Equals(Path.GetFullPath(root),SafeFiles.PathComparison)||!Guid.TryParseExact(Path.GetFileName(full),"N",out _))return;
        RequireNormal(root);RequireNormal(full);
        if(File.ReadAllText(Path.Combine(full,"tracker-session.txt"))!=Marker)return;
        // Session files are flat; never recurse into links, folders or unrelated data.
        if(Directory.EnumerateDirectories(full).Any())return;
        foreach(string file in Directory.EnumerateFiles(full).Where(file=>Path.GetFileName(file) is not ("tracker-session.txt" or "session.lock")))File.Delete(file);
        File.Delete(Path.Combine(full,"session.lock"));File.Delete(Path.Combine(full,"tracker-session.txt"));Directory.Delete(full,false);
    }
    internal static void CleanupAbandoned(string root)
    {
        if(!Directory.Exists(root))return;
        try
        {
            RequireNormal(root);
            foreach(string folder in Directory.EnumerateDirectories(root))
            {
                try
                {
                    if(!Guid.TryParseExact(Path.GetFileName(folder),"N",out _))continue;
                    RequireNormal(folder);
                    if(File.ReadAllText(Path.Combine(folder,"tracker-session.txt"))!=Marker)continue;
                    // Opening fails while another Tracker process owns this session.
                    string lockFile=Path.Combine(folder,"session.lock");
                    if(File.Exists(lockFile))using(var probe=new FileStream(lockFile,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){}
                    RemoveSession(root,folder);
                }
                catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
        catch(IOException){}catch(UnauthorizedAccessException){}
    }
    public void Dispose()
    {
        lease?.Dispose();lease=null;
        try{if(Directory.Exists(Folder))RemoveSession(root,Folder);}catch(IOException){}catch(UnauthorizedAccessException){}
        TrackerTemp.Prune(root);
    }
}

internal static class TrackerTemp
{
    internal static string Root=>Path.Combine(Path.GetTempPath(),"TrackerV3");
    static readonly object Gate=new();
    static TrackerTempSession? session;
    internal static string NewFile(string extension)
    {
        lock(Gate)
        {
            session??=new TrackerTempSession(Path.Combine(Root,"sessions"));
            return Path.Combine(session.Folder,Guid.NewGuid().ToString("N")+extension);
        }
    }
    internal static string StagingFile(string destination)
    {
        // Unix mount points can share the "/" root while residing on different volumes.
        // Stage beside the destination there so replacement always uses the same volume.
        if(OperatingSystem.IsWindows()&&string.Equals(Path.GetPathRoot(Path.GetFullPath(destination)),Path.GetPathRoot(Root),SafeFiles.PathComparison))
            try{return NewFile(".tmp");}catch(IOException){}catch(UnauthorizedAccessException){}
        return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination))!,".t-"+Guid.NewGuid().ToString("N")[..16]+".tmp");
    }
    internal static void CopyComplete(string source,string destination)
    {
        using var input=File.OpenRead(source);string staged=StagingFile(destination);
        try
        {
            using(var output=new FileStream(staged,FileMode.CreateNew,FileAccess.Write,FileShare.None)){input.CopyTo(output);output.Flush(true);}
            RetryAccess(()=>File.Move(staged,destination,false));
        }
        finally{if(File.Exists(staged))File.Delete(staged);}
    }
    internal static void RetryAccess(Action operation)
    {
        for(int attempt=0;;attempt++)
        {
            try{operation();return;}
            catch(IOException ex)when(attempt<3&&(ex.HResult&0xffff) is 5 or 32 or 33){Thread.Sleep(40*(attempt+1));}
            catch(UnauthorizedAccessException)when(attempt<3){Thread.Sleep(40*(attempt+1));}
        }
    }
    internal static void Prune(string folder)
    {
        try{if(Directory.Exists(folder))Directory.Delete(folder,false);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    internal static void CleanupCommitted(string root)
    {
        string pending=Path.Combine(root,"committed-deletions");
        try
        {
            if(!Directory.Exists(pending)||new DirectoryInfo(pending).Attributes.HasFlag(FileAttributes.ReparsePoint))return;
            foreach(string bucket in Directory.EnumerateDirectories(pending))
            {
                string key=Path.GetFileName(bucket);if(key.Length!=24||!key.All(Uri.IsHexDigit)||new DirectoryInfo(bucket).Attributes.HasFlag(FileAttributes.ReparsePoint))continue;
                foreach(string folder in Directory.EnumerateDirectories(bucket))
                {
                    try
                    {
                        if(!Guid.TryParseExact(Path.GetFileName(folder),"N",out _)||new DirectoryInfo(folder).Attributes.HasFlag(FileAttributes.ReparsePoint)||Directory.EnumerateDirectories(folder).Any())continue;
                        string journal=Path.Combine(folder,"operation.json");
                        using var metadata=System.Text.Json.JsonDocument.Parse(File.ReadAllText(journal));
                        if(metadata.RootElement.ValueKind!=System.Text.Json.JsonValueKind.Object)continue;
                        if(!metadata.RootElement.TryGetProperty("Committed",out var committed)||committed.ValueKind!=System.Text.Json.JsonValueKind.True)continue;
                        foreach(string file in Directory.EnumerateFiles(folder).Where(file=>!file.Equals(journal,SafeFiles.PathComparison)))File.Delete(file);
                        File.Delete(journal);Directory.Delete(folder,false);
                    }
                    catch(IOException){}catch(UnauthorizedAccessException){}catch(System.Text.Json.JsonException){}
                }
                Prune(bucket);
            }
            Prune(pending);
        }
        catch(IOException){}catch(UnauthorizedAccessException){}
    }
    internal static void Cleanup(bool includeCommitted=true)
    {
        lock(Gate){session?.Dispose();session=null;}
        if(includeCommitted)CleanupCommitted(Root);
        string sessions=Path.Combine(Root,"sessions");TrackerTempSession.CleanupAbandoned(sessions);Prune(sessions);Prune(Root);
    }
}
