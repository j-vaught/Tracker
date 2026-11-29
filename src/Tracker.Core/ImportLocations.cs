namespace Tracker;

internal static class ImportLocations
{
    public const string Filename="tracker-import-settings.json";
    public static string Find(string root,string category)
    {
        try
        {
            var saved=JsonIO.Read<Dictionary<string,string>>(Path.Combine(root,Filename));
            if(saved.TryGetValue(category,out string? location)){string path=Path.GetFullPath(Path.Combine(root,location));if(Directory.Exists(path))return path;}
        }
        catch(IOException){}catch(UnauthorizedAccessException){}catch(System.Text.Json.JsonException){}catch(ArgumentException){}
        return Path.GetFullPath(root);
    }
    public static void Remember(string root,string category,string folder)
    {
        if(!Directory.Exists(folder))return;
        var path=Path.Combine(root,Filename);Dictionary<string,string> saved=[];
        if(File.Exists(path))saved=JsonIO.Read<Dictionary<string,string>>(path);
        string location=SafeFiles.RelativePath(root,folder);if(saved.GetValueOrDefault(category)==location)return;
        saved[category]=location;JsonIO.Write(path,saved);
    }
}
