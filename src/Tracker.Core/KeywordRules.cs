namespace Tracker;

internal static class KeywordRules
{
    public const string Hint="Separate terms with commas for AND; semicolons mean OR.\nExample: radio, network; MIMO means (radio AND network) OR MIMO.\nSeparate keyword rows mean OR too.\nA term can match title, author, source, venue, year, or details. Folder paths organize the tree; only the selected folder's own rows form its filter.";
    public const string SearchHint="Filter syntax: commas mean AND; semicolons mean OR.\nExample: radio, network; MIMO means (radio AND network) OR MIMO.\nThe Filter expression works independently in Documents, Chronicles and Cabinets.";
    public static string[][] Parse(IEnumerable<string> rows)=>rows.SelectMany(row=>row.Split(';',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)).Select(row=>row.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)).Where(row=>row.Length>0).ToArray();
    public static string[] SearchRows(string text)=>text.Split(';',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
    public static string Describe(IEnumerable<string> rows)
    {
        static string Quote(string term)=>"\""+term.Replace("\"","\\\"")+"\"";
        return string.Join(" OR ",Parse(rows).Select(row=>row.Length==1?Quote(row[0]):"("+string.Join(" AND ",row.Select(Quote))+")"));
    }
    public static bool Matches(Record record,IEnumerable<string> rows)=>Parse(rows).Any(row=>row.All(term=>record.Fields.Any(field=>field.Contains(term,StringComparison.OrdinalIgnoreCase))));
}
