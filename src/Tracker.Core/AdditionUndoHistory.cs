using System.Security.Cryptography;
using System.Text.Json;

namespace Tracker;

// Session-only receipts describe files created by this Tracker instance, never source files.
internal sealed class AdditionUndoHistory(string root)
{
    internal sealed record Receipt(Record Record,string MetadataHash,string AttachmentHash,long Length,long Modified);
    internal sealed record Batch(IReadOnlyList<Receipt> Entries)
    {
        internal string Description=>Entries.Count==1?Entries[0].Record.Title:$"{Entries.Count:N0} added records";
    }
    readonly object gate=new();
    readonly List<Batch> history=[];
    List<Receipt>? pending;
    internal Batch? Latest {get{lock(gate)return history.LastOrDefault();}}
    internal void RequireRoot(string path)
    {
        if(!Path.GetFullPath(path).Equals(Path.GetFullPath(root),SafeFiles.PathComparison))throw new InvalidOperationException("Undo history belongs to a different library.");
    }
    internal IDisposable BeginBatch()
    {
        lock(gate){if(pending!=null)throw new InvalidOperationException("An addition batch is already running.");pending=[];}
        return new BatchScope(this);
    }
    sealed class BatchScope(AdditionUndoHistory owner):IDisposable
    {
        bool disposed;
        public void Dispose(){lock(owner.gate){if(disposed)return;disposed=true;if(owner.pending is {Count:>0} items)owner.Push(items);owner.pending=null;}}
    }
    void Push(IReadOnlyList<Receipt> entries)
    {
        history.Add(new(entries.ToArray()));
    }
    internal void Remember(Record record,string attachmentHash)
    {
        var file=new FileInfo(record.AttachmentPath);
        string hash=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new Metadata{Records=[record]},JsonIO.Options)));
        var receipt=new Receipt(new Record{Id=record.Id,Title=record.Title,Category=record.Category,Attachment=record.Attachment,MetadataPath=record.MetadataPath},hash,attachmentHash,file.Length,file.LastWriteTimeUtc.Ticks);
        lock(gate){if(pending!=null)pending.Add(receipt);else Push([receipt]);}
    }
    internal IReadOnlyList<Record> Undo(Library library,Batch expected)
    {
        RequireRoot(library.Root);
        lock(gate)
        {
            if(pending!=null||!ReferenceEquals(Latest,expected))throw new IOException("The latest addition changed. Review Undo again.");
            // Validate the entire batch before deleting anything. Do not undo later edits or
            // delete an attachment that has been replaced by another program or sync client.
            foreach(var entry in expected.Entries)
            {
                var r=entry.Record;var file=new FileInfo(r.AttachmentPath);
                if(!File.Exists(r.MetadataPath)||JsonIO.Hash(r.MetadataPath)!=entry.MetadataHash||File.Exists(r.MetadataPath+".bak")||
                    !file.Exists||file.Length!=entry.Length||file.LastWriteTimeUtc.Ticks!=entry.Modified)
                    throw new IOException("Undo stopped because an added record or attachment changed or is unavailable. No files were removed. Refresh and review it manually: "+r.Title);
                using var input=File.OpenRead(r.AttachmentPath);
                if(Convert.ToHexString(SHA256.HashData(input))!=entry.AttachmentHash)
                    throw new IOException("Undo stopped because an added attachment's contents changed. No files were removed: "+r.Title);
            }
            var records=expected.Entries.Select(entry=>entry.Record).ToArray();
            library.DeleteRecords(records);
            history.RemoveAt(history.Count-1);return records;
        }
    }
}
