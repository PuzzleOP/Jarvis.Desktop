using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jarvis.Core;

public record ArchiveEntry(string Source,string Id,string Project,string Title,string File,int Count,bool Partial)
{
    public string Reference => $"[[{(Source=="Live"?"chat":Source=="Jarvis"?"snapshot":Source.ToLowerInvariant())}:{Id}]]";
    public string Detail => $"{Source}  ·  {Count:N0} messages{(Partial?"  ·  Partial":"")}  ·  {Project}";
}
public record ArchivedMessage(string Role,string Text,string? Phase=null,bool Truncated=false,int ImageCount=0)
{
    public string Label => Role=="user"?"You":Phase=="commentary"?"Progress":"Assistant";
}


public sealed class ArchiveCatalog
{
    static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    readonly string root;
    public string Folder=>root;
    public IReadOnlyList<ArchiveEntry> Entries {get;}
    public static string DefaultRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"JarvisDesktop","Archive");
    public static ArchiveCatalog Latest()
    {
        var folder=Directory.Exists(DefaultRoot)?Directory.EnumerateDirectories(DefaultRoot)
            .Where(p=>File.Exists(Path.Combine(p,"catalog.json"))).OrderDescending(StringComparer.Ordinal).FirstOrDefault():null;
        return new ArchiveCatalog(folder??Path.Combine(DefaultRoot,DateTime.Today.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture)));
    }

    public ArchiveCatalog(string directory)
    {
        root=directory;
        string path=Path.Combine(root,"catalog.json");
        Entries=File.Exists(path)?JsonSerializer.Deserialize<List<ArchiveEntry>>(File.ReadAllBytes(path),Json)??[]:[];
    }

    public List<ArchivedMessage> Read(ArchiveEntry entry)
    {
        if(!Regex.IsMatch(entry.File,@"\A(?:desktop|codex|gpt)-[a-zA-Z0-9-]+\.json\z"))
            throw new InvalidDataException("Invalid archive file name.");
        string path=Path.Combine(root,"incoming",entry.File);
        using var file=File.OpenRead(path);
        using var doc=JsonDocument.Parse(file);
        var data=doc.RootElement;
        if(data.GetProperty("id").GetString()!=entry.Id || data.GetProperty("source").GetString()!=entry.Source)
            throw new InvalidDataException("This reference does not match the saved conversation. Refresh the archive.");
        return data.GetProperty("messages").Deserialize<List<ArchivedMessage>>(Json)??[];
    }
}

public record SourceContext(string Text,string Description);
public static class ThreadReferences
{
    static readonly Regex Start=new(@"\[\[(?:chat|codex|chatgpt|snapshot):",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex Token=new(@"\[\[(?:chat|codex|chatgpt|snapshot):[a-zA-Z0-9-]{1,80}\]\]",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    public const string PrivateTag="[[private]]";
    public static bool IncludePrivate(string text)=>text.Contains(PrivateTag,StringComparison.OrdinalIgnoreCase);
    public static bool HasSource(string text)=>Start.IsMatch(text);
    public static bool IsLocalOnly(string text)=>HasSource(text)||IncludePrivate(text);
    public static string Clean(string text)=>Token.Replace(text," ").Replace(PrivateTag," ",StringComparison.OrdinalIgnoreCase).Trim();

    public static SourceContext? Resolve(string prompt,Library database,ArchiveCatalog? catalog=null)
    {
        if(!HasSource(prompt))return null;
        if(HasSource(Token.Replace(prompt,"")))throw new ArgumentException("Incomplete thread reference. Copy it again from a chat.");
        var requested=Token.Matches(prompt).Select(m=>m.Value.ToLowerInvariant()).Distinct().ToArray();
        if(requested.Length>3)throw new ArgumentException("Use up to three thread references per message.");
        var question=Clean(prompt);
        if(question.Length>8500)throw new ArgumentException("Shorten your question to leave room for referenced chats.");
        int allowance=Math.Min(7200,Math.Max(2100,10900-question.Length))/requested.Length;
        var sources=new List<string>();
        var descriptions=new List<string>();
        foreach(string token in requested)
        {
            string title;
            bool partial=false;
            List<ArchivedMessage> messages;
            if(token.StartsWith("[[chat:",StringComparison.Ordinal))
            {
                var chat=database.Conversations().FirstOrDefault(x=>token==$"[[chat:{x.Id}]]")
                    ?? throw new ArgumentException("This local chat no longer exists. Check the copied reference.");
                title="Jarvis · "+chat.Title;
                messages=database.ChatText(chat.Id);
            }
            else
            {
                catalog??=ArchiveCatalog.Latest();
                var entry=catalog.Entries.FirstOrDefault(x=>x.Reference.Equals(token,StringComparison.OrdinalIgnoreCase))
                    ?? throw new ArgumentException("This thread isn't in your local archive. Copy its reference again.");
                title=entry.Source+" · "+entry.Title;
                partial=entry.Partial;
                messages=catalog.Read(entry);
            }
            var selected=messages.Where(m=>m.Role is "user" or "assistant" && !string.IsNullOrWhiteSpace(m.Text)).ToList();
            if(selected.Count==0)throw new ArgumentException("This chat has no readable text to reference.");
            var all=string.Join("\n",selected.Select(m=>$"{m.Label}: {m.Text}{(m.Truncated?" [cut short]":"")}"));
            bool excerpted=all.Length>allowance;
            if(excerpted)
            {
                // Include speaker labels on every fragment, even deep inside long answers.
                var blocks=selected.SelectMany(m=>Retrieval.Chunks(m.Text,Math.Min(680,allowance/2))
                    .Select(s=>$"{m.Label}: {s}"));
                all=Retrieval.Pick(blocks,question,allowance,preferEnd:true);
            }
            string label=Library.Title(title)+(excerpted?" · excerpts":" · text")+(partial?" · partial archive":"");
            descriptions.Add(label);
            sources.Add(JsonSerializer.Serialize(new {source=label,transcript=all},new JsonSerializerOptions{
                Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}));
        }
        return new(string.Join("\n",sources),string.Join("  |  ",descriptions));
    }
}

// Use an explicit text budget, independent of how much is saved on disk.
internal static class Retrieval
{
    static readonly HashSet<string> Noise=new("what which who when why whom how did does was were would could should have has been are the this that from with for any tell about please can you your and our thread chat earlier previous answer just give remember".Split(' '));
    static readonly Regex Words=new(@"[\p{L}\p{N}_+#-]{2,}");
    static IEnumerable<string> Terms(string s)=>Words.Matches(s.ToLowerInvariant()).Select(m=>m.Value).Where(w=>!Noise.Contains(w));
    public static IEnumerable<string> Chunks(string value,int width)
    {
        for(int i=0;i<value.Length;)
        {
            int n=Math.Min(value.Length-i,width);
            if(n==width && char.IsHighSurrogate(value[i+n-1]))n--;
            if(i+n<value.Length)
            {
                var end=value.LastIndexOfAny([' ','\n'],i+n-1,n/3);
                if(end>i)n=end-i+1;
            }
            var piece=value.Substring(i,n).Trim();
            if(piece.Length>0)yield return piece;
            i+=n;
        }
    }

    public static string Pick(IEnumerable<string> source,string question,int budget,bool preferEnd=false)
    {
        var parts=source.ToArray();
        if(parts.Length==0 || budget<=0)return "";
        if(parts.Sum(s=>s.Length+1)<=budget+1)return string.Join('\n',parts);
        var query=Terms(question).Distinct().Take(75).ToHashSet();
        var weights=parts.Select(p=>Terms(p).Where(query.Contains).Distinct().Sum(s=>Math.Min(s.Length,10))).ToArray();
        double Score(int i)=>weights[i]+(i>0?weights[i-1]*.42:0)+(i+1<parts.Length?weights[i+1]*.28:0)
            +(preferEnd?(i==0?.6:0)+(double)i/parts.Length:(i==0?1000:0)-(double)i/parts.Length)
            -(parts[i].StartsWith("Progress: ",StringComparison.Ordinal)?.8:0);
        var included=new SortedSet<int>();
        foreach(var i in Enumerable.Range(0,parts.Length).OrderByDescending(Score))
        {
            if(parts[i].Length+1>budget)continue;
            included.Add(i);
            budget-=parts[i].Length+1;
            if(budget<12)break;
        }
        return string.Join('\n',included.Select(i=>parts[i]));
    }

    public static string Notes(string value,string question,int budget)
        =>Pick(value.Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(line=>Chunks(line,Math.Min(350,budget/2))),question,budget);
}
