using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace Tracker;

internal sealed record AutofillResult(Dictionary<string,string> Fields,string Message);

internal static class DocumentAutofill
{
    public static bool Supports(string? path)=>path!=null&&new[]{".pdf",".txt",".md"}.Contains(Path.GetExtension(path).ToLowerInvariant());

    public static AutofillResult Read(string path,CancellationToken cancellation=default)
    {
        cancellation.ThrowIfCancellationRequested();
        if(!Supports(path))return new([],"Autofill supports PDF, TXT and MD attachments. Enter other formats manually.");
        if(!File.Exists(path))return new([],"Attachment is unavailable. Check its location or Dropbox download status.");
        if(!Path.GetExtension(path).Equals(".pdf",StringComparison.OrdinalIgnoreCase))
        {
            using var reader=new StreamReader(path,true);
            string contents=reader.ReadToEndAsync(cancellation).GetAwaiter().GetResult();
            cancellation.ThrowIfCancellationRequested();
            return new(new(){{"Details / keywords",contents}},"Copied text to Details / keywords. Review before saving.");
        }
        // PDF parsing stays on a worker thread. Nothing is uploaded or written.
        using var document=PdfDocument.Open(path);
        cancellation.ThrowIfCancellationRequested();
        if(document.NumberOfPages==0)return new([],"This PDF has no pages. Enter details manually.");
        var page=document.GetPage(1);
        string text=ContentOrderTextExtractor.GetText(page,true).Replace("\0","").Trim();
        int pageCount=Math.Max(1,Math.Min(10,document.NumberOfPages-2));
        var pageTexts=new List<string>{text};
        for(int number=2;number<=pageCount;number++)
        {
            cancellation.ThrowIfCancellationRequested();
            pageTexts.Add(ContentOrderTextExtractor.GetText(document.GetPage(number),true).Replace("\0","").Trim());
        }
        string details=string.Join(Environment.NewLine+Environment.NewLine,pageTexts.Where(t=>t.Length>0));
        cancellation.ThrowIfCancellationRequested();
        var fields=new Dictionary<string,string>();
        string title=Clean(document.Information.Title),author=Clean(document.Information.Author);
        if(UsefulTitle(title))fields["Title"]=title;
        if(author.Length>1&&!Regex.IsMatch(author,@"^(unknown|author|admin|user|administrator)$",RegexOptions.IgnoreCase))fields["Author"]=author;
        if(details.Length==0)return new(fields,$"No selectable text in the first {pageCount} PDF page(s); OCR is needed for scanned pages. Available PDF metadata was used.");
        fields["Details / keywords"]=details;
        var words=page.GetWords().Where(w=>w.Letters.Count>0&&w.BoundingBox.Bottom>page.Height*0.5&&w.BoundingBox.Left>page.Width*0.03).ToList();
        var lines=words.GroupBy(w=>Math.Round(w.BoundingBox.Bottom/3)*3).OrderByDescending(g=>g.Key)
            .Select(g=>new{Y=g.Key,Text=string.Join(" ",g.OrderBy(w=>w.BoundingBox.Left).Select(w=>w.Text)),Size=g.Average(w=>w.Letters.Average(l=>l.PointSize))}).ToList();
        if(!fields.ContainsKey("Title")&&lines.Count>0)
        {
            double biggest=lines.Where(l=>UsefulTitle(l.Text)).Select(l=>l.Size).DefaultIfEmpty(0).Max();
            var heading=lines.Where(l=>l.Size>=biggest*0.9&&UsefulTitle(l.Text)).ToList();
            if(biggest>=11&&heading.Count is >0 and <=5)
            {
                // Avoid mixing distant headings with a title of the same font size.
                var selected=heading.TakeWhile(l=>heading[0].Y-l.Y<biggest*5).ToList();
                fields["Title"]=string.Join(" ",selected.Select(l=>l.Text));
                if(!fields.ContainsKey("Author"))
                {
                    var next=lines.FirstOrDefault(l=>l.Y<selected.Last().Y-3);
                    string names=next==null?"":Regex.Split(next.Text,@",\s*(?:(?:The\s+)?University|Texas Instruments|Department|Institute|School|Laborator)",RegexOptions.IgnoreCase)[0];
                    if(names.Length is >3 and <180&&Regex.IsMatch(names,@"^[\p{L} .,'’\-†‡*0-9&]+$")&&
                        !Regex.IsMatch(names,@"university|department|institute|abstract|copyright|journal|school|laborator|@",RegexOptions.IgnoreCase)&&names.Split(' ',StringSplitOptions.RemoveEmptyEntries).Length>=2)
                        fields["Author"]=names;
                }
            }
        }
        string header=Regex.Split(text,@"\bAbstract\b",RegexOptions.IgnoreCase)[0];
        var copyright=Regex.Match(text,@"(?:©|copyright|\(c\))\s*((?:19|20)\d{2})",RegexOptions.IgnoreCase);
        var arxiv=Regex.Match(text,@"arXiv:\s*(\d{2})\d{2}\.\d+",RegexOptions.IgnoreCase);
        var years=Regex.Matches(header,@"\b(?:19|20)\d{2}\b").Select(m=>m.Value).Distinct().ToList();
        if(copyright.Success)fields["Year"]=copyright.Groups[1].Value;
        else if(arxiv.Success)fields["Year"]=(int.Parse(arxiv.Groups[1].Value)<91?"20":"19")+arxiv.Groups[1].Value;
        else if(years.Count==1)fields["Year"]=years[0];
        if(Regex.IsMatch(text,@"\bIEEE\b"))fields["Source"]="IEEE";
        else if(arxiv.Success)fields["Source"]="arXiv";
        foreach(string line in text.Split('\n').Select(Clean))
            if(line.Length is >8 and <180&&Regex.IsMatch(line,@"^(IEEE\s+(TRANSACTIONS|JOURNAL|COMMUNICATIONS|ACCESS)|(?:[A-Z][\w-]*\s+){0,5}Journal of )",RegexOptions.IgnoreCase))
            {fields["Venue"]=line;break;}
        return new(fields,$"Copied text from the first {pageCount} PDF page(s) and suggested metadata. Review before saving.");
    }

    static string Clean(string? value)=>Regex.Replace(value??"",@"\s+"," ").Trim();
    static bool UsefulTitle(string title)=>title.Length is >=8 and <=500&&Regex.IsMatch(title,@"\p{L}{3}")&&
        !Regex.IsMatch(title,@"^(untitled|layout\s*\d+|Microsoft (Word|PowerPoint)|document\d*|arxiv:|https?://)|\.(docx?|pptx?|pdf|tex)$",RegexOptions.IgnoreCase);
}
