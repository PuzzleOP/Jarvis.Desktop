using Microsoft.Data.Sqlite;
using System.Text.Json;
using System.Text;

namespace Jarvis.Core;

public record Conversation(long Id, string Title);
public record RestartDraft(long? Chat,string Text,byte[]? Attachment,string Model,bool MaxGpu,FolderAccess? PendingFolder,OfficeDraft? Office=null);
public record Turn(long Id, string Model, string Prompt, string Answer, byte[]? Image, string Stats);
public record Example(long Id, string Prompt, string Answer)
{
    public string Title => Library.Title(Prompt);
}

public sealed partial class Library : IDisposable
{
    readonly SqliteConnection db;
    public Library(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString());
        db.Open();
        using var schema = Command("""
            PRAGMA secure_delete = ON;
            PRAGMA foreign_keys = ON;
            CREATE TABLE IF NOT EXISTS chats(id INTEGER PRIMARY KEY AUTOINCREMENT,title TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS turns(id INTEGER PRIMARY KEY AUTOINCREMENT,
                chat INTEGER NOT NULL REFERENCES chats(id) ON DELETE CASCADE,
                model TEXT NOT NULL,prompt TEXT NOT NULL,answer TEXT NOT NULL,image BLOB,stats TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS by_chat ON turns(chat,id);
            CREATE TABLE IF NOT EXISTS appearance(
                id INTEGER PRIMARY KEY CHECK(id=1),mode INTEGER NOT NULL,accent INTEGER NOT NULL,
                text_size INTEGER NOT NULL,compact INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS desktop_options(
                id INTEGER PRIMARY KEY CHECK(id=1),recognizer TEXT NOT NULL, speaker TEXT NOT NULL,
                rate INTEGER NOT NULL,read_replies INTEGER NOT NULL,max_gpu INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS restart_drafts(
                id INTEGER PRIMARY KEY AUTOINCREMENT, has_input INTEGER NOT NULL, state TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS file_projects(
                id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL UNIQUE COLLATE NOCASE,
                path TEXT NOT NULL, can_create INTEGER NOT NULL, automatic INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS office_jobs(
                id INTEGER PRIMARY KEY AUTOINCREMENT,project INTEGER REFERENCES file_projects(id) ON DELETE CASCADE,
                state TEXT NOT NULL, body TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS office_scope ON office_jobs(project,id);
            CREATE TABLE IF NOT EXISTS office_notes(
                scope INTEGER PRIMARY KEY,instructions TEXT NOT NULL,memory TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS chat_folders(
                chat INTEGER PRIMARY KEY REFERENCES chats(id) ON DELETE CASCADE,
                project INTEGER REFERENCES file_projects(id) ON DELETE CASCADE,
                path TEXT, can_create INTEGER, automatic INTEGER);
            CREATE TABLE IF NOT EXISTS examples(id INTEGER PRIMARY KEY AUTOINCREMENT,
                prompt TEXT NOT NULL,answer TEXT NOT NULL,UNIQUE(prompt,answer));
            CREATE TABLE IF NOT EXISTS personal_memory(
                id INTEGER PRIMARY KEY CHECK(id=1),display_name TEXT NOT NULL,
                facts TEXT NOT NULL,preferences TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS memory_details(
                id INTEGER PRIMARY KEY REFERENCES personal_memory(id) ON DELETE CASCADE,
                identity_text TEXT NOT NULL,private_notes TEXT NOT NULL);
            """);
        schema.ExecuteNonQuery();
    }

    SqliteCommand Command(string sql, params object?[] args)
    {
        var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        for(int i=0;i<args.Length;i++) cmd.Parameters.AddWithValue("$v"+i,args[i]??DBNull.Value);
        return cmd;
    }

    public static string Title(string prompt)
    {
        string clean = string.Join(' ',prompt.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));
        return clean.Length <= 56 ? clean : clean[..(char.IsHighSurrogate(clean[55]) ? 55 : 56)]+"…";
    }

    public long Append(long? chat, string model, string prompt, string answer, byte[]? image, string stats, FolderAccess? initialFolder=null)
    {
        using var transaction = db.BeginTransaction();
        if (chat == null)
        {
            var question=ProjectFiles.Clean(ThreadReferences.Clean(prompt));
            using var create=Command("INSERT INTO chats(title) VALUES($v0) RETURNING id",Title(question.Length>0?question:ProjectFiles.HasToken(prompt)?"Referenced files":"Referenced conversation"));
            create.Transaction = transaction;
            chat=(long)create.ExecuteScalar()!;
            if(initialFolder!=null)BindFolder(chat.Value,initialFolder,transaction);
        }
        using var add=Command("INSERT INTO turns(chat,model,prompt,answer,image,stats) VALUES($v0,$v1,$v2,$v3,$v4,$v5)",
            chat,model,prompt,answer,image,stats);
        add.Transaction = transaction;
        add.ExecuteNonQuery();
        transaction.Commit();
        return chat.Value;
    }

    public List<Conversation> Conversations()
    {
        using var cmd=Command("""
            SELECT c.id,c.title FROM chats c JOIN turns t ON t.chat=c.id
            GROUP BY c.id ORDER BY max(t.id) DESC
            """);
        using var r=cmd.ExecuteReader();
        var list=new List<Conversation>();
        while(r.Read()) list.Add(new(r.GetInt64(0),r.GetString(1)));
        return list;
    }

    public List<Turn> History(long chat)
    {
        using var cmd=Command("SELECT id,model,prompt,answer,image,stats FROM turns WHERE chat=$v0 ORDER BY id",chat);
        using var r=cmd.ExecuteReader();
        var list=new List<Turn>();
        while(r.Read()) list.Add(new(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetString(3),
            r.IsDBNull(4)?null:(byte[])r[4],r.GetString(5)));
        return list;
    }

    public int ChatMessageCount(long chat)
    {
        using var cmd=Command("SELECT 2*COUNT(*) FROM turns WHERE chat=$v0",chat);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    public List<ArchivedMessage> ChatText(long chat)
    {
        using var cmd=Command("SELECT prompt,answer FROM turns WHERE chat=$v0 ORDER BY id",chat);
        using var r=cmd.ExecuteReader();
        List<ArchivedMessage> messages=[];
        while(r.Read())
        {
            messages.Add(new("user",r.GetString(0)));
            messages.Add(new("assistant",r.GetString(1)));
        }
        return messages;
    }

    public void DeleteChat(long id)
    {
        using var cmd=Command("DELETE FROM chats WHERE id=$v0",id);
        cmd.ExecuteNonQuery();
    }

    public PersonalMemory ReadMemory()
    {
        using var cmd=Command("""
            SELECT display_name,facts,preferences,COALESCE(identity_text,''),COALESCE(private_notes,'')
            FROM personal_memory LEFT JOIN memory_details USING(id) WHERE id=1
            """);
        using var row=cmd.ExecuteReader();
        return row.Read() ? new(row.GetString(0),row.GetString(1),row.GetString(2),row.GetString(3),row.GetString(4)) : new();
    }

    public void SaveMemory(PersonalMemory input)
    {
        var value=input.Normalize();
        if(value.IsEmpty)
        {
            using var clear=Command("DELETE FROM personal_memory WHERE id=1");
            clear.ExecuteNonQuery();
            return;
        }
        using var transaction=db.BeginTransaction();
        using var cmd=Command("""
            INSERT INTO personal_memory(id,display_name,facts,preferences) VALUES(1,$v0,$v1,$v2)
            ON CONFLICT(id) DO UPDATE SET display_name=excluded.display_name,
                facts=excluded.facts,preferences=excluded.preferences;
            INSERT INTO memory_details(id,identity_text,private_notes) VALUES(1,$v3,$v4)
            ON CONFLICT(id) DO UPDATE SET identity_text=excluded.identity_text,private_notes=excluded.private_notes;
            """,value.Name,value.Facts,value.Preferences,value.Identity,value.PrivateNotes);
        cmd.Transaction=transaction;
        cmd.ExecuteNonQuery();
        transaction.Commit();
    }

    public bool Remember(string text)
    {
        text=text.Trim();
        if(text.Length==0)throw new ArgumentException("Add a fact after /remember.");
        var value=ReadMemory();
        if(value.Facts.Split('\n',StringSplitOptions.TrimEntries).Contains(text,StringComparer.OrdinalIgnoreCase))return false;
        SaveMemory(value with { Facts = value.Facts.Length==0 ? text : value.Facts+Environment.NewLine+text });
        return true;
    }

    public void SaveForRestart(RestartDraft draft)
    {
        using var cmd=Command("""
            INSERT INTO restart_drafts(has_input,state) VALUES($v0,$v1)
            """,draft.Text.Length>0||draft.Attachment!=null,JsonSerializer.Serialize(draft));
        cmd.ExecuteNonQuery();
    }

    public RestartDraft? TakeForRestart()
    {
        using var transaction=db.BeginTransaction();
        using var cmd=Command("""
            DELETE FROM restart_drafts WHERE id=(
                SELECT id FROM restart_drafts ORDER BY has_input DESC,id DESC LIMIT 1
            ) RETURNING state
            """);
        cmd.Transaction=transaction;
        var serialized=cmd.ExecuteScalar() as string;
        var draft=serialized==null?null:JsonSerializer.Deserialize<RestartDraft>(serialized);
        using var dropEmpty=Command("DELETE FROM restart_drafts WHERE has_input=0");
        dropEmpty.Transaction=transaction;
        dropEmpty.ExecuteNonQuery();
        transaction.Commit();
        return draft;
    }

    public bool Approve(string prompt,string answer)
    {
        if (string.IsNullOrWhiteSpace(prompt)||string.IsNullOrWhiteSpace(answer))
            throw new ArgumentException("Both fields are required.");
        using var cmd=Command("INSERT OR IGNORE INTO examples(prompt,answer) VALUES($v0,$v1)",prompt.Trim(),answer.Trim());
        return cmd.ExecuteNonQuery()==1;
    }
    public void RemoveExample(long id)
    {
        using var cmd=Command("DELETE FROM examples WHERE id=$v0",id);
        cmd.ExecuteNonQuery();
    }
    public List<Example> Examples()
    {
        using var cmd=Command("SELECT id,prompt,answer FROM examples ORDER BY id DESC");
        using var r=cmd.ExecuteReader();
        var list=new List<Example>();
        while(r.Read()) list.Add(new(r.GetInt64(0),r.GetString(1),r.GetString(2)));
        return list;
    }

    public void Export(string path, IReadOnlyCollection<long> ids)
    {
        if (!path.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Choose a .jsonl file.");
        var chosen=Examples().Where(x=>ids.Contains(x.Id)).ToList();
        if(chosen.Count==0) throw new ArgumentException("Select reviewed examples first.");
        using var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        using var writer=new StreamWriter(stream, new UTF8Encoding(false));
        foreach(var item in chosen)
            writer.WriteLine(JsonSerializer.Serialize(new { messages=new[]{
                new {role="user",content=item.Prompt},new {role="assistant",content=item.Answer}
            }}));
    }

    public void Dispose()=>db.Dispose();
}
