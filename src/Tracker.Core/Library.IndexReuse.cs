using System.Text.Json;

namespace Tracker;

internal sealed record IndexRefreshSummary(int Checked,int Reused,int Updated,int Removed)
{
    public string Description=>$"{Reused:N0} reused, {Updated:N0} updated, {Removed:N0} removed";
}

public sealed partial class Library
{
    internal bool HasCachedIndex=>db.Query("SELECT 1 FROM files LIMIT 1").Count>0;
    internal IndexRefreshSummary LastRefresh {get;private set;}=new(0,0,0,0);
    bool SameIndexedRecords(string relative,Record[] records)
    {
        var indexed=db.Query("SELECT payload,category FROM records WHERE path=? ORDER BY key",relative);
        return indexed.Count==records.Length&&indexed.Select((row,i)=>row[1]==records[i].Category&&row[0]==JsonSerializer.Serialize(records[i],JsonIO.Options)).All(equal=>equal);
    }
    internal static bool SkipTraversalLink(FileAttributes attributes,string? target)=>(attributes&FileAttributes.ReparsePoint)!=0&&target!=null;
    static IEnumerable<string> EnumerateLibraryFiles(string folder,CancellationToken cancellation)
    {
        var pending=new Stack<DirectoryInfo>();pending.Push(new(folder));
        var options=new EnumerationOptions{AttributesToSkip=0,IgnoreInaccessible=false,RecurseSubdirectories=false};
        while(pending.TryPop(out var directory))
        {
            cancellation.ThrowIfCancellationRequested();
            foreach(var entry in directory.EnumerateFileSystemInfos("*",options))
            {
                cancellation.ThrowIfCancellationRequested();
                var attributes=entry.Attributes;
                // Cloud placeholders are reparse points too. Skip actual symbolic links/junctions,
                // rather than dropping cloud files and incorrectly purging their cached records.
                if(SkipTraversalLink(attributes,(attributes&FileAttributes.ReparsePoint)!=0?entry.LinkTarget:null))continue;
                if((attributes&FileAttributes.Directory)!=0)pending.Push((DirectoryInfo)entry);
                else yield return entry.FullName;
            }
        }
    }
}
