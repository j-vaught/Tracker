using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tracker;

public sealed partial class Library
{
    readonly HashSet<string> pendingAttachmentMetadata=new(SafeFiles.PathComparer);
    readonly HashSet<string> sharedAttachmentMetadata=new(SafeFiles.PathComparer);
    sealed record IndexedAttachment(string Metadata,string Attachment,string Id,string Pending);
    List<IndexedAttachment> attachmentReferences=[];
    List<IndexedAttachment> ReadAttachmentReferences()
    {
        var result=new List<IndexedAttachment>();
        foreach(var row in db.Read("SELECT path,payload FROM records"))
        {
            using var json=JsonDocument.Parse(row[1]);var value=json.RootElement;
            result.Add(new(row[0],value.GetProperty("Attachment").GetString()!,value.GetProperty("Id").GetString()!,
                value.TryGetProperty("PendingAttachmentSource",out var pending)?pending.GetString()??"":""));
        }
        return result;
    }
    Dictionary<string,string> AttachmentOwners()
    {
        var owners=new Dictionary<string,string>(SafeFiles.PathComparer);
        pendingAttachmentMetadata.Clear();sharedAttachmentMetadata.Clear();
        attachmentReferences=ReadAttachmentReferences();
        foreach(var row in attachmentReferences)
        {
            string metadata=SafeFiles.Resolve(Root,row.Metadata);
            string attachment=SafeFiles.Resolve(Path.GetDirectoryName(metadata)!,row.Attachment);
            if(!owners.TryAdd(attachment,metadata)&&!owners[attachment].Equals(metadata,SafeFiles.PathComparison)){sharedAttachmentMetadata.Add(metadata);sharedAttachmentMetadata.Add(owners[attachment]);}
            if(row.Pending.Length>0&&File.Exists(SafeFiles.Resolve(Path.GetDirectoryName(metadata)!,row.Pending)))pendingAttachmentMetadata.Add(metadata);
        }
        return owners;
    }
    bool OwnAttachment(string path,Metadata metadata,Dictionary<string,string> owners)
    {
        if(metadata.Records.Count!=1)return false;var record=metadata.Records[0];if(record.PermanentlyDeleted)return false;
        string source=record.AttachmentPath;bool pending=record.PendingAttachmentSource.Length>0;
        if(pending){source=SafeFiles.Resolve(Path.GetDirectoryName(path)!,record.PendingAttachmentSource);if(!File.Exists(source)){owners[record.AttachmentPath]=path;return false;}}
        else if(!owners.TryGetValue(source,out string? owner)||owner.Equals(path,SafeFiles.PathComparison)||!File.Exists(owner)){owners[source]=path;return false;}
        bool available=File.Exists(source);string original=record.PendingAttachmentSource.Length>0?record.PendingAttachmentSource:record.Attachment;
        string directory=Path.GetDirectoryName(path)!,extension=Path.GetExtension(source),stem=Path.GetFileNameWithoutExtension(source)+" - copy "+Guid.NewGuid().ToString("N")[..8];
        for(int suffix=0;suffix<10000;suffix++)
        {
            string name=DocumentFilename.Create(directory,stem,extension,suffix),target=Path.Combine(directory,name);if(File.Exists(target)||File.Exists(target+".tracker.json"))continue;
            if(owners.ContainsKey(target))continue;
            if(available)
            {
                try{TrackerTemp.CopyComplete(source,target);}catch(IOException)when(File.Exists(target)){continue;}
            }
            try
            {
                var json=JsonNode.Parse(File.ReadAllText(path))!.AsObject();var records=(JsonArray)json.First(pair=>pair.Key.Equals("Records",StringComparison.OrdinalIgnoreCase)).Value!;
                var value=records[^1]!.AsObject();string key=value.FirstOrDefault(pair=>pair.Key.Equals("Attachment",StringComparison.OrdinalIgnoreCase)).Key??"Attachment";value[key]=name;
                value["PendingAttachmentSource"]=available?"":original;
                JsonIO.Write(path,json);record.Attachment=name;record.PendingAttachmentSource=available?"":original;owners[target]=path;return true;
            }
            catch{if(available)File.Delete(target);throw;}
        }
        throw new IOException("Cannot allocate an independent attachment filename.");
    }
}

