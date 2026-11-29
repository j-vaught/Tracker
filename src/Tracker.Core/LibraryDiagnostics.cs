namespace Tracker;

internal static class LibraryDiagnostics
{
    internal static string Describe(string? root)
    {
        if(root==null)return "No library selected. Use New library or Open existing library.";
        if(!Directory.Exists(root))return "Library unavailable: the folder cannot be found.";
        if(!LibraryLocation.IsLibrary(root))return "Not a recognized Tracker library: no category folders, map or index were found.";
        var lines=new List<string>();bool valid=true;
        string[] absent=Library.Categories.Where(category=>!Directory.Exists(Path.Combine(root,category))).ToArray();
        if(absent.Length>0){valid=false;lines.Add("Missing category folders: "+string.Join(", ",absent)+". Check the library location and Dropbox availability.");}
        try
        {
            FolderMap? map=null;string path=FolderMap.FilePath(root);
            if(File.Exists(path)){map=FolderMap.ReadSaved(path);lines.Add("Active Folders tree JSON: valid (version "+map.Version+").");}
            else if(File.Exists(Path.Combine(root,"map.txt")))
            {
                string expansion=Path.Combine(root,"expansion.txt");map=FolderMap.Parse(LegacyMapText.Read(Path.Combine(root,"map.txt")),File.Exists(expansion)?LegacyMapText.Read(expansion):"");
                lines.Add("Legacy tree map: valid; modern tree JSON has not been created yet.");
            }
            else{valid=false;lines.Add("Active Folders tree JSON is missing. No tree was created or repaired by this check.");}
            if(map!=null)
            {
                int branches=0,keywords=0,depth=0,expanded=0;var pending=new Stack<(FolderNode Node,int Depth)>();foreach(var node in map.Roots)pending.Push((node,1));
                while(pending.TryPop(out var entry)){branches++;keywords+=entry.Node.Keywords.Count;depth=Math.Max(depth,entry.Depth);if(entry.Node.Expanded)expanded++;foreach(var child in entry.Node.Children)pending.Push((child,entry.Depth+1));}
                lines.Add($"Tree: {branches:N0} folders • {keywords:N0} keyword entries • {depth:N0} levels • {expanded:N0} saved open folders.");
            }
        }
        catch(Exception ex){valid=false;lines.Add("Tree map needs attention: "+ex.Message);}
        lines.Add(File.Exists(Path.Combine(root,Library.IndexFilename))?"Search index: present (rebuildable cache; database contents are not checked here).":"Search index: not present; Tracker builds it when the library is opened.");
        return (valid?"Valid Tracker library (folder and tree checks passed).":"Library recognized — attention needed.")+"\r\n\r\n"+string.Join("\r\n\r\n",lines)+"\r\n\r\nThis check is read-only; it does not inspect every attachment or rebuild the index. Use Issues and Refresh for record and attachment problems.";
    }
}
