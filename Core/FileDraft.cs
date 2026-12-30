using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace Jarvis.Core;

public record FileDraft(string Name)
{
    static readonly Regex Command=new(@"^/(pdf|txt|file)\b",RegexOptions.IgnoreCase);
    static readonly Regex Named=new(@"(?i)(?<![\w.:/\\-])([\w-]+(?:\.[\w-]+)*\.(?:pdf|txt|md|csv|json|xml|yaml|yml|html|css|js|ts|cs|py|sql|dart|cpp|rs|java|go|xaml|ps1))\b");
    static readonly Regex Request=new(@"(?i)\b(?:give|generate|create|make|produce|draft|save|export|convert|turn|write|prepare|provide|output|put|send)\b");
    public static FileDraft? Detect(string prompt)
    {
        string text=ProjectFiles.Clean(ThreadReferences.Clean(prompt));
        var cmd=Command.Match(text);
        if(cmd.Success)
        {
            var rest=text[cmd.Length..].Trim();
            if(cmd.Value.Equals("/file",StringComparison.OrdinalIgnoreCase))
                return new(Named.Match(rest).Success?Named.Match(rest).Groups[1].Value:"document.txt");
            var ext=cmd.Value[1..].ToLowerInvariant();
            var name=Named.Match(rest);
            return new(name.Success&&name.Value.EndsWith("."+ext,StringComparison.OrdinalIgnoreCase)?name.Value:"document."+ext);
        }
        var verb=Request.Match(text);
        if(!verb.Success||Regex.IsMatch(text,@"(?i)\b(?:do not|don't|never|how do I|how to|how can I)\b"))return null;
        var target=text[verb.Index..];
        var format=Regex.Match(target,@"(?i)\b(?:as|into|to|in)\s+(?:a\s+)?\.?(pdf|txt|text file|markdown|csv)\b");
        if(!format.Success)
            format=Regex.Match(target,@"(?i)^(?:give|generate|create|make|produce|draft|save|export|write|prepare|provide|output|send)\s+(?:me\s+)?(?:an?\s+|the\s+)?(?:new\s+)?(pdf|txt|text file|markdown file|csv file)\b(?!\.)");
        var nameMatch=Named.Match(target);
        if(!format.Success && nameMatch.Success && !Regex.IsMatch(target[..nameMatch.Index],@"(?i)\b(?:about|from|using|read|of|explain|review)\s*$"))
            return new(nameMatch.Value);
        if(!format.Success && nameMatch.Success)return null;
        if(!format.Success)format=Regex.Match(target,@"(?i)\b(?:a |an |the |me |my |new |this )?\.?(pdf|txt|text file|markdown file|csv file)\b(?!\.)");
        if(!format.Success)return null;
        var extension=format.Groups[1].Value.ToLowerInvariant() switch{
            "pdf"=>"pdf","markdown" or "markdown file"=>"md","csv" or "csv file"=>"csv",_=>"txt"};
        var outputName=nameMatch.Success && nameMatch.Value.EndsWith("."+extension,StringComparison.OrdinalIgnoreCase) &&
            !Regex.IsMatch(target[..nameMatch.Index],@"(?i)\b(?:from|using|of|reading)\s*$");
        return new(outputName?nameMatch.Value:"document."+extension);
    }

    // Rendering is handled by the desktop. Ask the model only for the content.
    public string ContentQuestion(string text)
    {
        string task=Command.Replace(text,"").Trim();
        if(task.StartsWith(Name,StringComparison.OrdinalIgnoreCase))task=task[Name.Length..].Trim();
        task=Regex.Replace(task,@"(?i)^(?:give|generate|create|make|produce|draft|save|export|write|prepare|provide|output|send)\s+(?:me\s+)?(?:an?\s+|the\s+)?(?:new\s+)?(?:pdf|txt|text file|markdown file|csv file)\b(?!\.)(?:\s+(?:file|document))?(?:\s+(?:containing|with|of|about))?\s*","").Trim();
        if(task.Length==0)return "Write the requested content based on the provided information and current conversation.";
        if(task==text)return text;
        if(task.StartsWith("only ",StringComparison.OrdinalIgnoreCase))return "Return "+task;
        return "Write the following content:\n"+task;
    }

    public static string Body(string text)
    {
        var m=Regex.Match(text.Trim(),@"\A\x60{3}[^\n]*\n([\s\S]*?)\r?\n\x60{3}\z");
        return m.Success?m.Groups[1].Value:text.Trim();
    }
    public static byte[] Encode(string name,string text)
    {
        if(string.IsNullOrWhiteSpace(text))throw new ArgumentException("Enter the contents of the file.");
        if(!name.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase))
            return new UTF8Encoding(false,true).GetBytes(text);
        return PortableDocument.Render(Path.GetFileNameWithoutExtension(name),text);
    }
}

internal static class PortableDocument
{
    static readonly Lazy<bool> Fonts=new(()=>{
        PdfSharp.Fonts.GlobalFontSettings.UseWindowsFontsUnderWindows=true;
        return true;
    });
    public static byte[] Render(string name,string text)
    {
        _=Fonts.Value;
        using var doc=new PdfDocument();
        doc.Info.Title=name;
        var options=new XPdfFontOptions(PdfFontEncoding.Unicode);
        var regular=new XFont("Arial",11,XFontStyleEx.Regular,options);
        var heading=new XFont("Arial",16,XFontStyleEx.Bold,options);
        var small=new XFont("Arial",9,XFontStyleEx.Regular,options);
        var ink=new XSolidBrush(XColor.FromArgb(31,43,62));
        var blue=new XSolidBrush(XColor.FromArgb(45,75,162));
        var muted=new XSolidBrush(XColor.FromArgb(95,108,129));
        XGraphics? graphics=null;
        double y=0,width=0,height=0;
        const double edge=54;
        void NewPage()
        {
            graphics?.Dispose();
            var page=doc.AddPage();
            page.Size=PdfSharp.PageSize.A4;
            graphics=XGraphics.FromPdfPage(page);
            width=page.Width.Point-2*edge;
            height=page.Height.Point;
            graphics.DrawLine(new XPen(XColor.FromArgb(212,220,233),.8),edge,height-55,edge+width,height-55);
            graphics.DrawString(doc.PageCount.ToString(CultureInfo.InvariantCulture),small,muted,
                new XRect(edge,height-48,width,15),XStringFormats.CenterRight);
            y=54;
        }
        NewPage();
        try
        {
            foreach(var input in text.ReplaceLineEndings("\n").Split('\n'))
            {
                var title=Regex.Match(input,@"^#{1,6}\s+(.+)");
                var line=(title.Success?title.Groups[1].Value:input).Replace("\t","    ");
                var font=title.Success?heading:regular;
                double step=title.Success?24:16;
                if(string.IsNullOrWhiteSpace(line)){y+=10;continue;}
                if(title.Success)y+=5;
                while(line.Length>0)
                {
                    if(y+step+(title.Success?16:0)>height-67)NewPage();
                    int length=Math.Min(line.Length,180);
                    while(length>1&&graphics!.MeasureString(line[..length],font).Width>width)length--;
                    if(length<line.Length)
                    {
                        var split=line.LastIndexOf(' ',length-1,length);
                        if(split>length/2)length=split+1;
                        if(char.IsHighSurrogate(line[length-1])&&length>1)length--;
                    }
                    graphics!.DrawString(line[..length].TrimEnd(),font,title.Success?blue:ink,
                        new XRect(edge,y,width,step),XStringFormats.TopLeft);
                    y+=step;
                    line=line[length..];
                }
            }
        }
        finally{graphics?.Dispose();}
        using var output=new MemoryStream();
        doc.Save(output,false);
        return output.ToArray();
    }
}
