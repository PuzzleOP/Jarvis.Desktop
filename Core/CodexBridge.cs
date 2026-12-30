using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Jarvis.Core;

public static class CodexBridge
{
    public const string Name = "Codex";
    static ProcessStartInfo Hidden(string file, string folder) => new(file)
    {
        UseShellExecute=false, RedirectStandardOutput=true, RedirectStandardError=true,
        StandardOutputEncoding=Encoding.UTF8, WorkingDirectory=folder, CreateNoWindow=true
    };

    static async Task<string> DesktopCli(string folder, CancellationToken token)
    {
        var info=Hidden(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),folder);
        foreach(var arg in new[]{"-NoProfile","-NonInteractive","-Command",
            "(Get-AppxPackage -Name OpenAI.Codex | Select-Object -First 1).InstallLocation"})
            info.ArgumentList.Add(arg);
        string path=Path.Combine((await Run(info,null,token)).Trim(),"app","resources","codex.exe");
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path))
            throw new InvalidOperationException("Install the Codex Windows app to use this option.");
        return path;
    }

    static async Task<string> Run(ProcessStartInfo info,string? input,CancellationToken token)
    {
        if(input!=null)
        {
            info.RedirectStandardInput=true;
            info.StandardInputEncoding=new UTF8Encoding(false);
        }
        using var p=Process.Start(info) ?? throw new InvalidOperationException("Could not start the Codex client.");
        using var cancel=token.Register(()=>{
            try { if(!p.HasExited)p.Kill(entireProcessTree:true); }
            catch(InvalidOperationException) { }
            catch(System.ComponentModel.Win32Exception) { }
        });
        var output=p.StandardOutput.ReadToEndAsync(token);
        var error=p.StandardError.ReadToEndAsync(token);
        if(input!=null)
        {
            await p.StandardInput.WriteAsync(input.AsMemory(),token);
            p.StandardInput.Close();
        }
        await p.WaitForExitAsync(token);
        string result=await output;
        string diagnostic=await error;
        token.ThrowIfCancellationRequested();
        if(p.ExitCode!=0)
            throw new InvalidOperationException("Codex could not complete the request. Check the desktop sign-in, network and allowance.");
        return input==null ? result+diagnostic : result;
    }

    public static async Task<string> ResolveSignedInCli(CancellationToken token)
    {
        var file=await DesktopCli(Path.GetTempPath(),token);
        var check=Hidden(file,Path.GetTempPath());
        check.ArgumentList.Add("login");
        check.ArgumentList.Add("status");
        var status=await Run(check,null,token);
        if(!status.Contains("ChatGPT",StringComparison.OrdinalIgnoreCase)||status.Contains("not logged",StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Sign in to Codex with ChatGPT before handing off.");
        return file;
    }

    public static async Task<string> Ask(string text,CancellationToken token)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        var file=await ResolveSignedInCli(timeout.Token);
        var temp=Directory.CreateTempSubdirectory("Jarvis-Codex-");
        try
        {
            var info=Hidden(file,temp.FullName);
            foreach(var name in new[]{"OPENAI_API_KEY","CODEX_API_KEY","OPENAI_BASE_URL","CODEX_THREAD_ID"})
                info.Environment.Remove(name);
            foreach(var arg in new[]{"exec","--ephemeral","--no-subagents","--ignore-user-config",
                "--skip-git-repo-check","--sandbox","read-only","--disable","shell_tool","--disable","unified_exec",
                "--disable","apps","--disable","plugins","--disable","in_app_browser","--disable","browser_use_external",
                "-c","web_search=\"disabled\"","--json","-"})
                info.ArgumentList.Add(arg);
            return ExtractAnswer(await Run(info,text,timeout.Token));
        }
        finally
        {
            try {temp.Delete(false);} catch(IOException) { }
        }
    }

    public static string ExtractAnswer(string events)
    {
        string? answer=null;
        foreach(string line in events.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
        {
            if(!line.StartsWith('{'))continue;
            using var doc=JsonDocument.Parse(line);
            var root=doc.RootElement;
            if(root.GetProperty("type").GetString()=="item.completed" && root.TryGetProperty("item",out var item)
               && item.GetProperty("type").GetString()=="agent_message")
                answer=item.GetProperty("text").GetString();
        }
        return !string.IsNullOrWhiteSpace(answer) ? answer : throw new InvalidOperationException("Codex returned no final answer.");
    }
}
