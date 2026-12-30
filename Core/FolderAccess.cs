using Microsoft.Data.Sqlite;

namespace Jarvis.Core;

public record FolderAccess(string Root,bool Create=true,bool Automatic=true,long? ProjectId=null,string? Name=null)
{
    public string Label=>Name??Path.GetFileName(Root);
    public string Mode=>(ProjectId==null?"This chat":"Project")+" · "+(Create?"Read + create":"Read only");
}

public sealed partial class Library
{
    public List<FolderAccess> Projects()
    {
        using var cmd=Command("SELECT path,can_create,automatic,id,name FROM file_projects ORDER BY name COLLATE NOCASE");
        using var rows=cmd.ExecuteReader();
        List<FolderAccess> result=[];
        while(rows.Read())result.Add(new(rows.GetString(0),rows.GetBoolean(1),rows.GetBoolean(2),rows.GetInt64(3),rows.GetString(4)));
        return result;
    }
    public FolderAccess SaveProject(string name,FolderAccess folder)
    {
        name=name.Trim();
        if(name.Length is <1 or >80)throw new ArgumentException("Give this project a name up to 80 characters long.");
        var root=ProjectFiles.Root(folder.Root);
        if(Projects().Any(p=>string.Equals(p.Name,name,StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Choose a unique project name or select the existing project.");
        using var cmd=Command("INSERT INTO file_projects(name,path,can_create,automatic) VALUES($v0,$v1,$v2,$v3) RETURNING id",
            name,root,folder.Create,folder.Automatic);
        return folder with {Root=root,ProjectId=(long)cmd.ExecuteScalar()!,Name=name};
    }
    public void ForgetProject(long id)
    {
        using var cmd=Command("DELETE FROM office_notes WHERE scope=$v0 AND scope>0; DELETE FROM file_projects WHERE id=$v0",id);
        cmd.ExecuteNonQuery();
    }
    public FolderAccess? ChatFolder(long chat)
    {
        using var cmd=Command("""
            SELECT coalesce(p.path,c.path),coalesce(p.can_create,c.can_create),
              coalesce(p.automatic,c.automatic),p.id,p.name
            FROM chat_folders c LEFT JOIN file_projects p ON c.project=p.id
            WHERE c.chat=$v0
            """,chat);
        using var r=cmd.ExecuteReader();
        if(!r.Read())return null;
        return new(r.GetString(0),r.GetBoolean(1),r.GetBoolean(2),r.IsDBNull(3)?null:r.GetInt64(3),r.IsDBNull(4)?null:r.GetString(4));
    }
    public void SetChatFolder(long chat,FolderAccess? folder)
    {
        using var tr=db.BeginTransaction();
        BindFolder(chat,folder,tr);
        tr.Commit();
    }
    void BindFolder(long chat,FolderAccess? folder,SqliteTransaction tr)
    {
        using var drop=Command("DELETE FROM chat_folders WHERE chat=$v0",chat);
        drop.Transaction=tr;
        drop.ExecuteNonQuery();
        if(folder==null)return;
        using var cmd=folder.ProjectId is long project
            ?Command("INSERT INTO chat_folders(chat,project) VALUES($v0,$v1)",chat,project)
            :Command("INSERT INTO chat_folders(chat,path,can_create,automatic) VALUES($v0,$v1,$v2,$v3)",
                chat,folder.Root,folder.Create,folder.Automatic);
        cmd.Transaction=tr;
        cmd.ExecuteNonQuery();
    }
}
