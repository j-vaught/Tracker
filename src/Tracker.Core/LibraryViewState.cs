namespace Tracker;

public sealed class LibraryViewState
{
    public int Version{get;set;}=1;
    public string Category{get;set;}="documents";
    public bool DocumentsUseActiveFolder{get;set;}
    public bool TreeFilterIncludeKeywords{get;set;}=true;
    public string FolderId{get;set;}="";
    public string NodeKind{get;set;}="branch";
    public int KeywordIndex{get;set;}=-1;
    public string KeywordText{get;set;}="";
    public Dictionary<string,string> Searches{get;set;}=[];
    public static string FilePath(string root)=>Path.Combine(root,"tracker-view.json");
    public static LibraryViewState Load(string root)
    {
        string path=FilePath(root);if(!File.Exists(path))return new();
        var state=JsonIO.Read<LibraryViewState>(path);if(state.Version!=1)throw new InvalidDataException("Unsupported library view version.");return state;
    }
}
