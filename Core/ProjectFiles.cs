using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using Microsoft.Win32.SafeHandles;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace Jarvis.Core;

public sealed record FileEvidence(string Text,string Caption);

public static partial class ProjectFiles
{
    static readonly HashSet<string> TextTypes=new(
        ".txt .md .markdown .csv .tsv .json .jsonl .xml .yaml .yml .toml .ini .config .log .rst .tex .html .htm .css .scss .svg .sql .cs .csproj .sln .slnx .props .targets .xaml .razor .cshtml .fs .vb .js .jsx .ts .tsx .mjs .py .java .kt .kts .php .go .rs .c .cpp .h .hpp .dart .swift .rb .vue .svelte .gradle .sh .ps1 .bat .cmd .lua .r .proto .graphql .swiftui".Split(' '),StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> Ignore=new(
        "node_modules bin obj packages target dist build vendor __pycache__ artifacts coverage certificates secrets credentials keys id_rsa id_ed25519 desktop.ini thumbs.db".Split(' '),StringComparer.OrdinalIgnoreCase);
    static readonly Regex Token=new(@"\[\[file:([^\]\r\n]+)\]\]",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex Devices=new(@"^(?:con|conin\$|conout\$|prn|aux|nul|com[0-9¹²³]|lpt[0-9¹²³])(?:\.|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex Sensitive=new(@"(?:^|[.\-_])(?:secrets?|credentials?|passwords?|tokens?|private[-_]?key|service[-_]?account|api[-_]?keys?)(?:[.\-_]|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex Words=new(@"[\p{L}\p{N}_]{3,}");
    static readonly HashSet<string> Noise=new("and the for can should what which why how there from this that project folder with read file files new give please about your create make write code explain show into does pdf txt".Split(' '));
    public static bool HasToken(string s)=>s.Contains("[[file:",StringComparison.OrdinalIgnoreCase);
    public static string Clean(string s)=>Token.Replace(s," ").Trim();

    public static string Root(string root)
    {
        if(!Path.IsPathFullyQualified(root)||root.StartsWith('\\')||root.StartsWith('/'))
            throw new ArgumentException("Select a local folder on this computer.");
        var full=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var volume=Path.GetPathRoot(full)!;
        if(full.Length<=volume.Length || new DriveInfo(volume).DriveType is not (DriveType.Fixed or DriveType.Removable))
            throw new ArgumentException("Choose a local subfolder, not a drive or network location.");
        if(!Directory.Exists(full))throw new DirectoryNotFoundException("The selected folder is unavailable. Choose a folder again.");
        for(var dir=new DirectoryInfo(full);dir!=null;dir=dir.Parent)
            if((dir.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Links and junctions are outside folder access.");
        return full;
    }
    static bool AllowedPart(string part)=>part.Length>0 && !part.StartsWith('.') && !part.EndsWith('.') &&
        part==part.Trim() && part.IndexOfAny(Path.GetInvalidFileNameChars())<0 && !part.Contains(']') &&
        !Devices.IsMatch(part)&&!Ignore.Contains(part)&&!Sensitive.IsMatch(part);
    static bool Supported(string file,bool creating=false)
    {
        var ext=Path.GetExtension(file).ToLowerInvariant();
        return TextTypes.Contains(ext)||ext==".pdf" || (!creating && (ext==".docx" || Path.GetFileName(file).ToLowerInvariant() is "readme" or "dockerfile" or "makefile" or "license"));
    }
    static bool Excluded(FileAttributes attr)=>(attr&(FileAttributes.ReparsePoint|FileAttributes.System|FileAttributes.Hidden))!=0;
    public static string Resolve(string root,string relative,bool creating=false)
    {
        root=Root(root);
        if(string.IsNullOrWhiteSpace(relative)||Path.IsPathRooted(relative)||relative.Contains(':'))
            throw new ArgumentException("Use a relative file path inside the selected folder.");
        string[] parts=relative.Split(['\\','/']);
        if(!parts.All(AllowedPart)||!Supported(relative,creating))
            throw new ArgumentException("Choose a supported file. Hidden, credential, build and parent paths are excluded.");
        string path=root;
        for(int i=0;i<parts.Length;i++)
        {
            path=Path.GetFullPath(Path.Combine(path,parts[i]));
            if(!path.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                throw new UnauthorizedAccessException("The path leaves the selected folder.");
            if(creating&&i==parts.Length-1)break;
            var attributes=File.GetAttributes(path);
            if(Excluded(attributes))throw new UnauthorizedAccessException("Hidden files, system files and links are excluded.");
            if(attributes.HasFlag(FileAttributes.Directory)!=(i<parts.Length-1))
                throw new IOException("Select a file in an existing folder.");
        }
        return path;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct HandleInfo
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Creation,Access,Written;
        public uint Serial,SizeHigh,SizeLow,Links,IndexHigh,IndexLow;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern uint GetFinalPathNameByHandle(SafeFileHandle handle,StringBuilder value,uint length,uint flags);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle handle,out HandleInfo info);
    static void CheckHandle(FileStream file,string expected)
    {
        var path=new StringBuilder(32768);
        uint count=GetFinalPathNameByHandle(file.SafeFileHandle,path,(uint)path.Capacity,0);
        if(count==0||count>=path.Capacity||!string.Equals(path.ToString(),@"\\?\"+expected,StringComparison.OrdinalIgnoreCase)
            ||!GetFileInformationByHandle(file.SafeFileHandle,out var info)||info.Links!=1 ||
            Excluded((FileAttributes)info.Attributes))
            throw new UnauthorizedAccessException("Only regular, unlinked files in the selected folder are allowed.");
    }
    public static string Create(FolderAccess folder,string relative,byte[] contents)
    {
        if(!folder.Create)throw new UnauthorizedAccessException("This folder is read-only.");
        var path=Resolve(folder.Root,relative,true);
        using var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        CheckHandle(stream,path);
        stream.Write(contents);
        return path;
    }
    public static string Read(FolderAccess folder,string relative,bool auto=false)
    {
        var path=Resolve(folder.Root,relative);
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        CheckHandle(stream,path);
        var ext=Path.GetExtension(path).ToLowerInvariant();
        bool doc=ext is ".docx" or ".pdf";
        if(stream.Length>(auto?262144:doc?12582912:2097152))
            throw new IOException("Choose text files under 2 MB or documents under 12 MB.");
        if(ext==".pdf")
        {
            using var pdf=UglyToad.PdfPig.PdfDocument.Open(stream);
            if(pdf.NumberOfPages>150)throw new IOException("Select a PDF with at most 150 pages.");
            var text=new StringBuilder();
            foreach(var page in pdf.GetPages())
            {
                text.AppendLine(ContentOrderTextExtractor.GetText(page));
                if(text.Length>2000000)throw new IOException("Too much PDF text. Select a smaller document.");
            }
            if(string.IsNullOrWhiteSpace(text.ToString()))throw new IOException("No selectable PDF text. Attach a page as a screenshot in Vision.");
            return text.ToString();
        }
        if(ext==".docx")
        {
            using var zip=new ZipArchive(stream,ZipArchiveMode.Read);
            var docEntry=zip.GetEntry("word/document.xml")??throw new InvalidDataException("Invalid Word document.");
            if(docEntry.Length>8388608)throw new IOException("Word document is too large.");
            using var input=docEntry.Open();
            using var xml=XmlReader.Create(input,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=8388608});
            var text=new StringBuilder();
            while(xml.Read())
            {
                if(xml.NodeType==XmlNodeType.Element && xml.LocalName=="t")text.Append(xml.ReadString());
                if(xml.NodeType==XmlNodeType.EndElement&&xml.LocalName=="p")text.AppendLine();
            }
            return text.ToString();
        }
        using var reader=new StreamReader(stream,new UTF8Encoding(false,true),true);
        string value=reader.ReadToEnd();
        if(value.Contains('\0'))throw new InvalidDataException("Choose a text file instead of a binary file.");
        return value;
    }
    static IEnumerable<string> Walk(string root,CancellationToken ct)
    {
        var dirs=new Queue<string>();
        dirs.Enqueue(root);
        int inspected=0;
        while(dirs.TryDequeue(out string? dir))
        {
            ct.ThrowIfCancellationRequested();
            FileSystemInfo[] entries;
            try
            {
                if(Excluded(File.GetAttributes(dir)))continue;
                entries=new DirectoryInfo(dir).EnumerateFileSystemInfos().Take(5000).ToArray();
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){continue;}
            foreach(var item in entries)
            {
                if(++inspected>7000)yield break;
                if(!AllowedPart(item.Name)||Excluded(item.Attributes))continue;
                if(item is DirectoryInfo)dirs.Enqueue(item.FullName);
                else if(Supported(item.Name))yield return Path.GetRelativePath(root,item.FullName);
            }
        }
    }
    public static FileEvidence? Collect(FolderAccess? folder,string prompt,CancellationToken ct)
    {
        if(HasToken(Clean(prompt)))throw new ArgumentException("Incomplete file reference. Pick the file again.");
        if(folder==null)
        {
            if(HasToken(prompt))throw new ArgumentException("Choose a project or chat folder before referencing files.");
            return null;
        }
        var paths=Token.Matches(prompt).Select(m=>m.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if(paths.Count>4)throw new ArgumentException("Select up to four files per message.");
        bool explicitFiles=paths.Count>0;
        if(!explicitFiles&&!folder.Automatic)return null;
        var query=Clean(ThreadReferences.Clean(prompt));
        var terms=Words.Matches(query.ToLowerInvariant()).Select(m=>m.Value).Distinct().Where(s=>!Noise.Contains(s)).Take(24).ToList();
        List<(string Path,string Text,int Score)> found=[];
        string inventory="";
        if(!explicitFiles)
        {
            var root=Root(folder.Root);
            ct.ThrowIfCancellationRequested();
            bool list=Regex.IsMatch(query,@"(?i)\b(?:list|structure|tree|overview|contains?|files|directory|project)\b");
            if(!list&&terms.Count==0)return null;
            var choices=Walk(root,ct).Take(1500).ToList();
            int Weight(string path)
            {
                var name=Path.GetFileName(path);
                if(query.Contains(path,StringComparison.OrdinalIgnoreCase)||query.Contains(name,StringComparison.OrdinalIgnoreCase))return 500;
                return terms.Count(t=>name.Contains(t,StringComparison.OrdinalIgnoreCase))*10+
                    (list&&name.StartsWith("readme",StringComparison.OrdinalIgnoreCase)?12:0);
            }
            paths=choices.OrderByDescending(Weight).ThenBy(s=>s.Length).Take(180).ToList();
            if(list)inventory=string.Join("\n",paths.Take(28));
            int searched=0;
            foreach(string path in paths)
            {
                ct.ThrowIfCancellationRequested();
                int score=Weight(path);
                if(score<500 && (searched>=4000000 || Path.GetExtension(path).ToLowerInvariant() is ".pdf" or ".docx"))continue;
                try
                {
                    string body=Read(folder,path,score<500);
                    searched+=body.Length;
                    score+=terms.Count(t=>body.Contains(t,StringComparison.OrdinalIgnoreCase))*2;
                    if(score>0&&!string.IsNullOrWhiteSpace(body))found.Add((path,body,score));
                }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
                {
                    if(score==500)throw;
                }
                if(found.Count(x=>x.Score>=500)>=4)break;
            }
        }
        else foreach(var path in paths)
        {
            ct.ThrowIfCancellationRequested();
            found.Add((path,Read(folder,path),1));
        }
        var top=found.OrderByDescending(v=>v.Score).Take(explicitFiles?4:3).ToList();
        if(top.Count==0&&inventory.Length==0)return null;
        int budget=Math.Min(ThreadReferences.HasSource(prompt)?2800:6200,10500-prompt.Length);
        if(budget<1300)throw new ArgumentException("Shorten your question to leave room for files.");
        inventory=inventory[..Math.Min(inventory.Length,budget/4)];
        int perFile=(budget-inventory.Length)/Math.Max(1,top.Count);
        var data=top.Select(x=>new {path=x.Path,excerpt=x.Text.Length>perFile,
            text=x.Text.Length<=perFile?x.Text:Retrieval.Pick(Retrieval.Chunks(x.Text,Math.Min(500,perFile/2)),query,perFile)}).ToList();
        var caption=string.Join(", ",data.Select(v=>v.path+(v.excerpt?" (excerpts)":"")));
        if(inventory.Length>0)caption=caption.Length==0?"Folder listing (sample)":caption+" · folder sample";
        return new(JsonSerializer.Serialize(new {inventory,files=data},new JsonSerializerOptions{
            Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}),caption);
    }
}
