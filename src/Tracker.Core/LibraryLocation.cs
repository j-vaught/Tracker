namespace Tracker;

// Prefer a relative pointer for a portable bundle. A custom library on a different
// drive uses its chosen location; library contents and index paths remain relative.
internal static class LibraryLocation
{
    sealed class Settings
    {
        public Settings(){}public string Library{get;set;}="";public string? DefaultUserName{get;set;}
        [System.Text.Json.Serialization.JsonExtensionData]public Dictionary<string,System.Text.Json.JsonElement>? Extra{get;set;}
    }
    static Settings ReadSettings(string applicationFolder)
    {
        string path=SettingsPath(applicationFolder);if(!File.Exists(path))return new();
        try{return JsonIO.Read<Settings>(path);}catch(System.Text.Json.JsonException){return new();}catch(InvalidDataException){return new();}
    }
    public static string UserName(string applicationFolder)
    {
        try{return ReadSettings(applicationFolder).DefaultUserName??Environment.UserName;}catch(IOException){return Environment.UserName;}catch(UnauthorizedAccessException){return Environment.UserName;}
    }
    public static void SaveUserName(string applicationFolder,string value)
    {
        var saved=ReadSettings(applicationFolder);string normalized=System.Text.RegularExpressions.Regex.Replace(value,@"\s+"," ").Trim();if(saved.DefaultUserName==normalized)return;saved.DefaultUserName=normalized;JsonIO.Write(SettingsPath(applicationFolder),saved);
    }
    public static string SettingsPath(string applicationFolder)=>Path.Combine(applicationFolder,"tracker-settings.json");
    public static string? Find(string applicationFolder)
    {
        string settings=SettingsPath(applicationFolder);
        if(File.Exists(settings))
        {
            try
            {
                string relative=JsonIO.Read<Settings>(settings).Library;
                if(!string.IsNullOrWhiteSpace(relative))
                {string candidate=Path.GetFullPath(Path.IsPathRooted(relative)?relative:Path.Combine(applicationFolder,relative));return Directory.Exists(candidate)?candidate:null;}
            }
            catch{ /* Invalid or stale optional pointers fall back to explicit folder selection. */ }
        }
        string adjacent=Path.Combine(applicationFolder,"library");if(Directory.Exists(adjacent))return adjacent;
        if(Library.Categories.Any(category=>Directory.Exists(Path.Combine(applicationFolder,category))))return Path.GetFullPath(applicationFolder);
        return null;
    }
    public static void Remember(string applicationFolder,string libraryRoot)
    {
        string relative=Path.GetRelativePath(applicationFolder,libraryRoot);
        var saved=ReadSettings(applicationFolder);saved.Library=Path.IsPathRooted(relative)?Path.GetFullPath(libraryRoot):relative.Replace(Path.DirectorySeparatorChar,'/');JsonIO.Write(SettingsPath(applicationFolder),saved);
    }
    public static string CreateDefault(string applicationFolder)
    {
        string root=Path.Combine(applicationFolder,"library");Directory.CreateDirectory(root);
        foreach(string category in Library.Categories)Directory.CreateDirectory(Path.Combine(root,category));return root;
    }
    public static bool IsLibrary(string root)=>Directory.Exists(root)&&
        (Library.Categories.Any(category=>Directory.Exists(Path.Combine(root,category)))||
         File.Exists(Path.Combine(root,"map.txt"))||File.Exists(FolderMap.FilePath(root))||File.Exists(Path.Combine(root,Library.IndexFilename)));
    public static void RequireExisting(string root)
    {
        if(!IsLibrary(root))throw new InvalidDataException("This folder is not an existing Tracker library. Choose the root containing documents, chronicles, cabinets or Tracker library files. Use Library > New library to create one.");
    }
    public static string CreateNew(string parent,string name)
    {
        if(!Directory.Exists(parent))throw new DirectoryNotFoundException("Choose an existing parent folder.");
        name=name.Trim();
        if(string.IsNullOrWhiteSpace(name)||name is "." or ".."||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||name.EndsWith('.'))throw new InvalidDataException("Enter a valid library name without path separators or a trailing period.");
        string root=Path.GetFullPath(Path.Combine(parent,name));
        if(Directory.Exists(root)||File.Exists(root))throw new IOException("That name already exists. Choose a new library name, or use Open existing library.");
        Directory.CreateDirectory(root);foreach(string category in Library.Categories)Directory.CreateDirectory(Path.Combine(root,category));
        FolderMap.Load(root);using(var index=new Library(root)){}return root;
    }
}
