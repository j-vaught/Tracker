namespace Tracker;

public sealed class FolderNode
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "New branch";
    public bool Expanded { get; set; }
    public bool KeywordsExpanded { get; set; }
    public List<string> Keywords { get; set; } = [];
    public List<FolderNode> Children { get; set; } = [];
}

public sealed class FolderMap
{
    public int Version { get; set; } = 1;
    public List<FolderNode> Roots { get; set; } = [];
    public static string FilePath(string root) => Path.Combine(root,"active-folders.tracker-map.json");
    public static FolderMap Load(string root)
    {
        string path=FilePath(root);
        if(File.Exists(path))
        {
            return ReadSaved(path);
        }
        string legacy=Path.Combine(root,"map.txt");
        var result=File.Exists(legacy) ? Parse(LegacyMapText.Read(legacy),File.Exists(Path.Combine(root,"expansion.txt")) ? LegacyMapText.Read(Path.Combine(root,"expansion.txt")) : "") : new FolderMap();
        JsonIO.Write(path,result,true); return result;
    }
    internal static FolderMap ReadSaved(string path)
    {
        var map=JsonIO.Read<FolderMap>(path);
        if(map.Version!=1)throw new InvalidDataException("Unsupported active-folder map version.");
        var ids=new HashSet<string>();Validate(map.Roots,ids,0);return map;
    }
    static void Validate(List<FolderNode> nodes,HashSet<string> ids,int depth)
    {
        var pending=new Stack<FolderNode>(nodes);
        while(pending.TryPop(out var node)){if(string.IsNullOrWhiteSpace(node.Id)||!ids.Add(node.Id))throw new InvalidDataException("Duplicate or empty map ID.");foreach(var child in node.Children)pending.Push(child);}
    }
    public static FolderMap Parse(string text,string expansion="")
    {
        var map=new FolderMap(); var parents=new FolderNode?[5]; var display=new List<Action<bool>>();
        using var reader=new StringReader(text); string? line; bool ended=false;
        while((line=reader.ReadLine())!=null)
        {
            if(string.IsNullOrWhiteSpace(line)) continue;
            if(line=="end") { ended=true; break; }
            if(line.Length!=4 || !line.StartsWith("<L") || line[3]!='>' || line[2]<'0' || line[2]>'4') throw new InvalidDataException("Unexpected legacy map line: "+line);
            int level=line[2]-'0'; string title=reader.ReadLine() ?? throw new InvalidDataException("Missing map title.");
            if(!int.TryParse(reader.ReadLine(),out int count)||count<0||count>100000) throw new InvalidDataException("Invalid map keyword count.");
            if(level>0 && parents[level-1]==null) throw new InvalidDataException("Map has an orphan branch at level "+level);
            var node=new FolderNode { Title=title };
            display.Add(v=>node.Expanded=v);
            if(count>0) display.Add(v=>node.KeywordsExpanded=v);
            for(int i=0;i<count;i++)
            {
                string keyword=reader.ReadLine() ?? throw new InvalidDataException("Missing map keyword.");
                // saveMapRec appends exactly one delimiter to each entire keyword row.
                node.Keywords.Add(keyword.EndsWith(',') ? keyword[..^1] : keyword); display.Add(_=>{});
            }
            if(reader.ReadLine()!=$"</L{level}>") throw new InvalidDataException("Missing closing map marker.");
            if(level==0) map.Roots.Add(node); else parents[level-1]!.Children.Add(node);
            parents[level]=node; for(int i=level+1;i<5;i++) parents[i]=null;
        }
        if(!ended) throw new InvalidDataException("Legacy map is incomplete (missing end marker).");
        string[] states=expansion.Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries);
        for(int i=0;i<Math.Min(states.Length,display.Count);i++) if(states[i] is "0" or "1") display[i](states[i]=="1");
        return map;
    }
}
