using System.Text;
using System.Text.RegularExpressions;

namespace Tracker;

internal static class DocumentFilename
{
    public static string Part(string text,int maximum)
    {
        string value=SafeFiles.Name(text);if(value.Length>maximum)value=value[..maximum];
        if(value.Length>0&&char.IsHighSurrogate(value[^1]))value=value[..^1];return value.Trim().TrimEnd('.');
    }
    public static string Create(string directory,string stem,string extension,int suffix,bool withMetadata=true)
    {
        extension=SafeFiles.Name(extension);
        string ending=suffix==0?"":$" ({suffix+1})";
        int companion=withMetadata?".tracker.json".Length:0;
        int room=Math.Min(255-companion,240-Path.GetFullPath(directory).Length-1-companion)-extension.Length-ending.Length;
        if(room<1)throw new PathTooLongException("The library or destination folder is too deep to store this file and its metadata. Choose a shorter library folder path; the source file has not been changed.");
        string safe=Part(stem,room);if(safe.Length==0)safe="D";
        if(Regex.IsMatch(safe.Split('.')[0],@"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])$",RegexOptions.IgnoreCase))safe=Part("_"+safe,room);
        // Unix filesystems can enforce a byte limit even when the UTF-16 name fits.
        int utf8Room=255-companion-Encoding.UTF8.GetByteCount(ending+extension);
        if(utf8Room<1)throw new PathTooLongException("The file extension is too long to store this attachment and its metadata.");
        while(Encoding.UTF8.GetByteCount(safe)>utf8Room)safe=Part(safe, safe.Length-1);
        if(safe.Length==0)safe="D";
        return safe+ending+extension;
    }
}
