using System.Text.Json;

namespace Tracker;

public sealed partial class Library
{
    const long RecordCacheLimit=64L*1024*1024;
    sealed record CachedRecord(string Key,Record Value,long Bytes);
    readonly Dictionary<string,LinkedListNode<CachedRecord>> recordCache=new(StringComparer.Ordinal);
    readonly Dictionary<string,WeakReference<Record>> visibleSources=new(StringComparer.Ordinal);
    readonly LinkedList<CachedRecord> recordLru=[];
    readonly Dictionary<string,long> gramCounts=new(StringComparer.Ordinal);
    readonly Dictionary<string,string[]> searchResults=new(StringComparer.Ordinal);
    readonly Queue<string> searchOrder=[];
    Dictionary<string,int>? cachedCounts;
    string dataVersion="",recordVersion="";long searchRevision,recordBytes;
    internal long SearchRevision {get{CheckSearchCache();return searchRevision;}}
    internal int SearchExecutions {get;private set;}
    internal int SearchPayloadReads {get;private set;}
    internal long SearchRecordCacheBytes=>recordBytes;
    void CheckSearchCache()
    {
        string current=db.Query("PRAGMA data_version")[0][0];
        if(current==dataVersion&&recordVersion.Length>0)return;
        string records=db.Query("SELECT value FROM index_revision WHERE id=1")[0][0];
        if(records!=recordVersion){ClearSearchCache();recordVersion=records;}
        dataVersion=current;
    }
    void ClearSearchCache()
    {
        recordCache.Clear();visibleSources.Clear();recordLru.Clear();gramCounts.Clear();searchResults.Clear();searchOrder.Clear();cachedCounts=null;recordBytes=0;searchRevision++;
    }
    void ResetSearchCache(){ClearSearchCache();dataVersion=recordVersion="";}
    Dictionary<string,int> CachedCounts()
    {
        CheckSearchCache();cachedCounts??=db.Query("SELECT category,count(*) FROM records GROUP BY category").ToDictionary(row=>row[0],row=>int.Parse(row[1]));
        return new(cachedCounts);
    }
    HashSet<string> CandidateKeys(string category,string[][] groups)
    {
        var keys=new HashSet<string>(StringComparer.Ordinal);
        foreach(var terms in groups)
        {
            var grams=terms.SelectMany(term=>Grams(term.ToUpperInvariant())).Distinct().ToArray();
            var candidates=grams.Take(24).Concat(grams.TakeLast(24)).Distinct().ToArray();
            var missing=candidates.Where(term=>!gramCounts.ContainsKey(term)).ToArray();
            if(missing.Length>0)
            {
                foreach(string term in missing)gramCounts[term]=0;
                foreach(var count in db.Read("SELECT term,count(*) FROM grams WHERE term IN ("+string.Join(',',missing.Select(_=>"?"))+") GROUP BY term",missing))gramCounts[count[0]]=long.Parse(count[1]);
            }
            if(candidates.Any(term=>gramCounts[term]==0))continue;
            var selected=candidates.OrderBy(term=>gramCounts[term]).Take(3).ToArray();
            string sql="SELECT key FROM records INDEXED BY records_category_key WHERE category=?";var parameters=new List<string>{category};
            if(selected.Length>0)
            {
                sql+=" AND key IN ("+string.Join(" INTERSECT ",selected.Select(_=>"SELECT key FROM grams WHERE term=?"))+")";
                parameters.AddRange(selected);
            }
            foreach(var row in db.Read(sql,parameters.ToArray()))keys.Add(row[0]);
        }
        return keys;
    }
    void CacheRecord(string key,Record record)
    {
        visibleSources[key]=new(record);
        long bytes=512L+2L*(record.Fields.Sum(field=>(long)field.Length)+record.Attachment.Length+record.MetadataPath.Length+record.OriginalFilename.Length);
        if(bytes>RecordCacheLimit)return;
        if(recordCache.Remove(key,out var previous)){recordLru.Remove(previous);recordBytes-=previous.Value.Bytes;}
        var node=recordLru.AddLast(new CachedRecord(key,record,bytes));recordCache[key]=node;recordBytes+=bytes;
        while(recordBytes>RecordCacheLimit&&recordLru.First is {} first){recordBytes-=first.Value.Bytes;recordCache.Remove(first.Value.Key);recordLru.RemoveFirst();}
    }
    IEnumerable<(string Key,Record Value)> LoadRecords(IEnumerable<string> keys)
    {
        var missing=new List<string>();
        // Read all cache hits before inserting misses, so a large sequential result does not
        // evict the next batch's hits and repeatedly deserialize the entire working set.
        foreach(string key in keys)
        {
            if(recordCache.TryGetValue(key,out var cached)){recordLru.Remove(cached);recordLru.AddLast(cached);yield return (key,cached.Value.Value);}
            else if(visibleSources.TryGetValue(key,out var visible)&&visible.TryGetTarget(out var source))yield return(key,source);
            else missing.Add(key);
        }
        foreach(var batch in missing.Chunk(200))
        {
            foreach(var row in db.Read("SELECT key,path,payload FROM records WHERE key IN ("+string.Join(',',batch.Select(_=>"?"))+")",batch))
            {
                var record=JsonSerializer.Deserialize<Record>(row[2],JsonIO.Options)!;record.MetadataPath=SafeFiles.Resolve(Root,row[1]);SearchPayloadReads++;
                CacheRecord(row[0],record);yield return (row[0],record);
            }
        }
    }
    static bool MatchesGroups(string[] fields,string[][] groups)=>groups.Any(terms=>terms.All(term=>fields.Any(field=>field.Contains(term,StringComparison.OrdinalIgnoreCase))));
    List<Record> SearchIndexed(string category,string[][] groups,string[][]? extra,Action<SearchProgress>? progress)
    {
        CheckSearchCache();if(groups.Length==0||extra?.Length==0)return [];
        string signature=JsonSerializer.Serialize(new{category,groups,extra});
        if(searchResults.TryGetValue(signature,out var known))
        {
            var cached=new List<Record>();progress?.Invoke(new("Loading cached matches",0,known.Length));
            foreach(var entry in LoadRecords(known)){cached.Add(entry.Value.Snapshot());if(cached.Count%128==0||cached.Count==known.Length)progress?.Invoke(new("Loading cached matches",cached.Count,known.Length));}
            progress?.Invoke(new("Ordering matches",0,0));
            return cached.OrderByDescending(r=>r.Date,StringComparer.Ordinal).ThenBy(r=>r.Title,StringComparer.OrdinalIgnoreCase).ToList();
        }
        SearchExecutions++;
        progress?.Invoke(new("Finding indexed candidates",0,0));
        var candidates=CandidateKeys(category,groups);
        if(extra!=null)candidates.IntersectWith(CandidateKeys(category,extra));
        var matched=new List<string>();var results=new List<Record>();int processed=0;
        progress?.Invoke(new("Checking candidates",0,candidates.Count));
        foreach(var (key,record) in LoadRecords(candidates))
        {
            var fields=record.Fields;
            if(MatchesGroups(fields,groups)&&(extra==null||MatchesGroups(fields,extra))){matched.Add(key);results.Add(record.Snapshot());}
            processed++;if(processed%128==0||processed==candidates.Count)progress?.Invoke(new("Checking candidates",processed,candidates.Count));
        }
        // Keep query identities small; document bodies have a separate byte-limited LRU cache.
        if(matched.Count<=100000)
        {
            while(searchOrder.Count>=16)searchResults.Remove(searchOrder.Dequeue());
            searchOrder.Enqueue(signature);searchResults[signature]=matched.ToArray();
        }
        progress?.Invoke(new("Ordering matches",0,0));
        return results.OrderByDescending(r=>r.Date,StringComparer.Ordinal).ThenBy(r=>r.Title,StringComparer.OrdinalIgnoreCase).ToList();
    }
}
