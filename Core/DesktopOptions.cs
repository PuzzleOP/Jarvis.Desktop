using System.Text.RegularExpressions;

namespace Jarvis.Core;

public sealed record DesktopOptions(string Recognizer="",string Speaker="",int Rate=0,bool ReadReplies=false,bool MaxGpu=false)
{
    public DesktopOptions Validated()=>this with { Rate=Math.Clamp(Rate,-4,4) };
}

public sealed partial class Library
{
    public DesktopOptions ReadOptions()
    {
        using var cmd=Command("SELECT recognizer,speaker,rate,read_replies,max_gpu FROM desktop_options WHERE id=1");
        using var row=cmd.ExecuteReader();
        return row.Read()?new DesktopOptions(row.GetString(0),row.GetString(1),row.GetInt32(2),row.GetBoolean(3),row.GetBoolean(4)).Validated():new();
    }

    public void SaveSettings(Appearance appearance,DesktopOptions settings)
    {
        var value=settings.Validated();
        using var tx=db.BeginTransaction();
        SaveAppearance(appearance,tx);
        using var cmd=Command("""
            INSERT INTO desktop_options(id,recognizer,speaker,rate,read_replies,max_gpu) VALUES(1,$v0,$v1,$v2,$v3,$v4)
            ON CONFLICT(id) DO UPDATE SET recognizer=excluded.recognizer,speaker=excluded.speaker,
                rate=excluded.rate,read_replies=excluded.read_replies,max_gpu=excluded.max_gpu
            """,value.Recognizer,value.Speaker,value.Rate,value.ReadReplies,value.MaxGpu);
        cmd.Transaction=tx;
        cmd.ExecuteNonQuery();
        tx.Commit();
    }
}

public static class SpeechText
{
    public static string Append(string previous,string heard)
    {
        string next=heard.Trim();
        if(next.Length==0)return previous;
        if(previous.Length==0||char.IsWhiteSpace(previous[^1]))return previous+next;
        return previous+" "+next;
    }

    // Automatic turns only accept ordinary speech. Explicit context and commands require review.
    public static bool CanSend(string text,float confidence)=>
        confidence>=0.55f && !string.IsNullOrWhiteSpace(text) && text.Length<=16000 &&
        !text.TrimStart().StartsWith('/') && !text.Contains("[[",StringComparison.Ordinal);

    public static string ForReading(string answer)
    {
        var parts=answer.Split("```");
        string prose=string.Join(" ",parts.Where((_,i)=>i%2==0));
        prose=Regex.Replace(prose,@"\[([^\]\r\n]+)\]\(https?://\S+?\)","$1");
        prose=Regex.Replace(prose,@"https?://\S+|\[\[.*?\]\]|\*\*|`|(?m)^#{1,6} "," ");
        prose=Regex.Replace(prose,@"\s+"," ").Trim();
        return prose.Length==0 && parts.Length>1?"The code is in the chat.":prose;
    }
}
