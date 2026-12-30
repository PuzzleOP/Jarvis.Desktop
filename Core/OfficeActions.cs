using System.Diagnostics;
using System.Text;

namespace Jarvis.Core;

public static partial class ProjectFiles
{
    static FileStream EditStream(FolderAccess? folder,string target,bool write)
    {
        if(folder?.Create!=true)throw new UnauthorizedAccessException("Select a project with write access.");
        var path=Resolve(folder.Root,target);
        if(!TextTypes.Contains(Path.GetExtension(path)))throw new ArgumentException("Pick a small UTF-8 text or source file.");
        var stream=new FileStream(path,FileMode.Open,write?FileAccess.ReadWrite:FileAccess.Read,FileShare.None);
        try
        {
            CheckHandle(stream,path);
            if(stream.Length>65536)throw new IOException("Pick a smaller file for the edit.");
            return stream;
        }
        catch {stream.Dispose();throw;}
    }
    public static string OfficeText(byte[] bytes)
    {
        var text=new UTF8Encoding(false,true).GetString(bytes).TrimStart('\uFEFF');
        if(text.Contains('\0'))throw new InvalidDataException("The file must be UTF-8 text.");
        return text;
    }
    public static byte[] ReadTarget(FolderAccess? folder,string target)
    {
        using var stream=EditStream(folder,target,false);
        var data=new byte[stream.Length];
        stream.ReadExactly(data);
        if(OfficeText(data).Length>6000)throw new IOException("Choose a file under 6,000 characters for a complete edit.");
        return data;
    }
    public static byte[] Revision(byte[] original,string revised)
    {
        if(string.IsNullOrWhiteSpace(revised)||revised.Length>16000||revised.Contains('\0'))throw new ArgumentException("Review the proposed text before applying.");
        var newline=OfficeText(original).Contains("\r\n")?"\r\n":"\n";
        var bom=original.AsSpan().StartsWith(Encoding.UTF8.Preamble);
        return Encoding.UTF8.GetBytes((bom?"\uFEFF":"")+revised.ReplaceLineEndings(newline));
    }
    public static void ReplaceReviewed(FolderAccess? folder,string target,byte[] expected,byte[] replacement)
    {
        using var stream=EditStream(folder,target,true);
        var now=new byte[stream.Length];
        stream.ReadExactly(now);
        if(!now.SequenceEqual(expected))throw new IOException("The file changed since review. No changes were made.");
        void Write(byte[] bytes){stream.Position=0;stream.Write(bytes);stream.SetLength(bytes.Length);stream.Flush(true);}
        try {Write(replacement);}
        catch {Write(now);throw;}
    }
    public static string Diff(string before,string after)
    {
        string[] a=before.ReplaceLineEndings("\n").Split('\n'),b=after.ReplaceLineEndings("\n").Split('\n');
        var rows=new StringBuilder();
        // Match nearby lines so an insertion doesn't highlight the remainder of a file.
        int x=0,y=0;
        while(x<a.Length||y<b.Length)
        {
            if(x<a.Length&&y<b.Length&&a[x]==b[y]){rows.AppendLine("  "+a[x++]);y++;continue;}
            int skipA=-1,skipB=-1;
            if(x<a.Length&&y<b.Length)
            {
                skipA=Array.IndexOf(a,b[y],x,Math.Min(40,a.Length-x));
                skipB=Array.IndexOf(b,a[x],y,Math.Min(40,b.Length-y));
            }
            if(skipA>=0&&(skipB<0||skipA-x<=skipB-y))rows.AppendLine("- "+a[x++]);
            else if(skipB>=0)rows.AppendLine("+ "+b[y++]);
            else
            {
                if(x<a.Length)rows.AppendLine("- "+a[x++]);
                if(y<b.Length)rows.AppendLine("+ "+b[y++]);
            }
        }
        return rows.ToString();
    }
}

public static class OfficeTests
{
    public const string Command="dotnet test --no-restore --nologo";
    public static async Task<(int Exit,string Log)> Run(FolderAccess? folder,CancellationToken token)
    {
        if(folder is not {Create:true,Automatic:true})
            throw new UnauthorizedAccessException("Test runs require an approved project with automatic reading and writing enabled.");
        var root=ProjectFiles.Root(folder.Root);
        var exe=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"dotnet","dotnet.exe");
        var start=new ProcessStartInfo(exe,"test --no-restore --nologo")
        {
            WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardOutput=true,RedirectStandardError=true,RedirectStandardInput=true
        };
        using var process=new Process{StartInfo=start};
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        token.ThrowIfCancellationRequested();
        process.Start();
        process.StandardInput.Close();
        using var kill=timeout.Token.Register(()=>{
            try {if(!process.HasExited)process.Kill(entireProcessTree:true);}
            catch(InvalidOperationException){}
            catch(System.ComponentModel.Win32Exception){}
        });
        async Task<string> Tail(StreamReader reader)
        {
            var buffer=new char[1024];
            string tail="";
            while(await reader.ReadAsync(buffer.AsMemory(),timeout.Token) is int n&&n>0)
            {
                tail+=new string(buffer,0,n);
                if(tail.Length>6000)tail=tail[^6000..];
            }
            return tail;
        }
        var stdout=Tail(process.StandardOutput);
        var stderr=Tail(process.StandardError);
        await process.WaitForExitAsync(timeout.Token);
        await Task.WhenAll(stdout,stderr);
        return (process.ExitCode,(stdout.Result+"\n"+stderr.Result).Trim());
    }
}
