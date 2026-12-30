namespace Jarvis.Core;

public enum ColorMode { Light=0, Dark=1, Midnight=2, System=3 }
public enum Accent { Indigo=0, Ocean=1, Teal=2, Plum=3, Rose=4 }
public sealed record Appearance(ColorMode Mode=ColorMode.Dark,Accent Accent=Accent.Indigo,int TextSize=16,bool Compact=false)
{
    public Appearance Validated()=>new(
        Enum.IsDefined(Mode)?Mode:ColorMode.Dark,
        Enum.IsDefined(Accent)?Accent:Accent.Indigo,
        TextSize is 14 or 16 or 18 or 20?TextSize:16,Compact);
    public ColorMode Resolve(bool systemDark)=>Mode==ColorMode.System?(systemDark?ColorMode.Dark:ColorMode.Light):Mode;
}

public sealed partial class Library
{
    public Appearance ReadAppearance()
    {
        using var cmd=Command("SELECT mode,accent,text_size,compact FROM appearance WHERE id=1");
        using var r=cmd.ExecuteReader();
        return r.Read()?new Appearance((ColorMode)r.GetInt32(0),(Accent)r.GetInt32(1),r.GetInt32(2),r.GetBoolean(3)).Validated():new();
    }

    public void SaveAppearance(Appearance settings)=>SaveAppearance(settings,null);
    void SaveAppearance(Appearance settings,Microsoft.Data.Sqlite.SqliteTransaction? transaction)
    {
        var value=settings.Validated();
        using var cmd=Command("""
            INSERT INTO appearance(id,mode,accent,text_size,compact) VALUES(1,$v0,$v1,$v2,$v3)
            ON CONFLICT(id) DO UPDATE SET mode=excluded.mode,accent=excluded.accent,
                text_size=excluded.text_size,compact=excluded.compact
            """,(int)value.Mode,(int)value.Accent,value.TextSize,value.Compact);
        cmd.Transaction=transaction;
        cmd.ExecuteNonQuery();
    }
}
