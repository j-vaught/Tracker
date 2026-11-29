using System.Text;
namespace Tracker;

// Encoding support solely for importing the Active Folders map/expansion files.
internal static class LegacyMapText
{
    internal static string Read(string path)
    {
        byte[] bytes=File.ReadAllBytes(path);
        if(bytes.Length>=2&&((bytes[0]==255&&bytes[1]==254)||(bytes[0]==254&&bytes[1]==255)))return File.ReadAllText(path);
        try{return new UTF8Encoding(false,true).GetString(bytes).TrimStart('\uFEFF');}
        catch(DecoderFallbackException)
        {
            int codePage=System.Globalization.CultureInfo.CurrentCulture.TextInfo.ANSICodePage;
            return (CodePagesEncodingProvider.Instance.GetEncoding(codePage)??Encoding.Latin1).GetString(bytes);
        }
    }
}
