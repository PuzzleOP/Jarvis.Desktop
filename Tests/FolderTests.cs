using Jarvis.Core;

namespace Jarvis.Tests;

public abstract class LocalFixture : IDisposable
{
    protected readonly string Root=Directory.CreateTempSubdirectory("Jarvis-unit-").FullName;
    protected FolderAccess Access=>new(Root);
    protected Library Open()=>new(Path.Combine(Root,"test.db"));
    public void Dispose()
    {
        Assert.Equal(Path.TrimEndingDirectorySeparator(Path.GetTempPath()),Path.GetDirectoryName(Root),ignoreCase:true);
        Directory.Delete(Root,true);
        GC.SuppressFinalize(this);
    }
}

public class FolderTests : LocalFixture
{
    [Theory]
    [InlineData("../neighbor.txt")]
    [InlineData("sub/../neighbor.txt")]
    [InlineData("..\\escape.cs")]
    [InlineData("/rooted.txt")]
    [InlineData("\\rooted.md")]
    [InlineData("C:relative.txt")]
    [InlineData("x.md:secret.txt")]
    [InlineData("file.txt ")]
    [InlineData(" .txt")]
    [InlineData("name?.txt")]
    [InlineData(".git/config")]
    [InlineData(".env.json")]
    [InlineData("app.secrets.json")]
    [InlineData("service-account.json")]
    [InlineData("credentials.txt")]
    [InlineData("tmp/NUL.txt")]
    [InlineData("COM1.md")]
    [InlineData("aux.json")]
    [InlineData("LPT2.txt")]
    [InlineData("private-key.txt")]
    [InlineData("key.pfx")]
    [InlineData("binary.exe")]
    [InlineData("image.png")]
    [InlineData("unsafe].txt")]
    [InlineData("database.sqlite")]
    [InlineData("ignore.zip")]
    public void BlockNonProjectPathsAtResolution(string name)
    {
        Assert.ThrowsAny<ArgumentException>(()=>ProjectFiles.Resolve(Root,name,true));
        Assert.Empty(Directory.GetFiles(Root));
    }
    [Theory]
    [InlineData("main.cs")]
    [InlineData("普通のメモ.txt")]
    [InlineData("résumé 2026.md")]
    [InlineData("settings.json")]
    [InlineData("Interface.xaml")]
    [InlineData("server.py")]
    [InlineData("screen.dart")]
    [InlineData("queries.sql")]
    [InlineData("sample.test.ts")]
    [InlineData("Build.props")]
    public void ExactFileSelectionReturnsCurrentContent(string name)
    {
        var grant=Access with {Automatic=false};
        var file=Path.Combine(Root,name);
        File.WriteAllText(file,"First version");
        var prompt="[[file:"+name+"]] Read this file";
        Assert.Contains("First version",ProjectFiles.Collect(grant,prompt,default)!.Text);
        File.WriteAllText(file,"Changed on disk");
        var context=ProjectFiles.Collect(grant,prompt,default)!;
        Assert.Contains("Changed on disk",context.Text);
        Assert.DoesNotContain("First version",context.Text);
        Assert.Contains(name,context.Caption);
    }
    [Fact]
    public void ExplicitSelectionDoesNotLoadASecondFile()
    {
        File.WriteAllText(Path.Combine(Root,"chosen.txt"),"Selected sample");
        File.WriteAllText(Path.Combine(Root,"other.txt"),"Hidden marker");
        var context=ProjectFiles.Collect(Access,"[[file:chosen.txt]] Look for Hidden marker in other.txt",default)!;
        Assert.Contains("Selected sample",context.Text);
        Assert.DoesNotContain("Hidden marker",context.Text);
    }
    [Fact]
    public void IncompleteReferenceDoesNotFallBackToAutomaticReading()
        =>Assert.Throws<ArgumentException>(()=>ProjectFiles.Collect(Access,"[[file:report",default));
    [Fact]
    public void ReferenceLimitIsEnforcedBeforeOpeningFiles()
        =>Assert.Throws<ArgumentException>(()=>ProjectFiles.Collect(Access,string.Concat(Enumerable.Range(0,5).Select(i=>$"[[file:{i}.txt]]")),default));
    [Fact]
    public void DuplicateReferencesConsumeOneSlot()
    {
        File.WriteAllText(Path.Combine(Root,"example.txt"),"Text");
        var context=ProjectFiles.Collect(Access,string.Concat(Enumerable.Repeat("[[file:example.txt]]",6)),default)!;
        Assert.Equal("example.txt",context.Caption);
    }
    [Fact]
    public void LongSourcePullsRelevantPassage()
    {
        File.WriteAllText(Path.Combine(Root,"source.md"),new string('a',16000)+"\nOrchardCounter uses 183 rows\n"+new string('z',9000));
        var context=ProjectFiles.Collect(Access,"[[file:source.md]] What is the OrchardCounter value?",default)!;
        Assert.Contains("183",context.Text);
        Assert.Contains("excerpts",context.Caption);
        Assert.True(context.Text.Length<7000);
    }
    [Fact]
    public void OnlyExplicitSelectionIsAllowedWhenSearchIsOff()
    {
        File.WriteAllText(Path.Combine(Root,"notes.md"),"Test");
        Assert.Null(ProjectFiles.Collect(Access with {Automatic=false},"Read notes.md",default));
    }
    [Fact]
    public void CancellationIsObservedDuringLookup()
        =>Assert.Throws<OperationCanceledException>(()=>ProjectFiles.Collect(Access,"Inspect project",new CancellationToken(true)));
    [Fact]
    public void LargerThanLimitDoesNotReadPartialBytes()
    {
        using(var stream=File.Create(Path.Combine(Root,"large.txt")))stream.SetLength(2097153);
        Assert.Throws<IOException>(()=>ProjectFiles.Read(Access,"large.txt"));
    }
    [Fact]
    public void BinaryFileWithMisleadingExtensionRejected()
    {
        File.WriteAllBytes(Path.Combine(Root,"invalid.txt"),[65,0,65]);
        Assert.Throws<InvalidDataException>(()=>ProjectFiles.Read(Access,"invalid.txt"));
    }
    [Fact]
    public void HiddenFilesFailClosed()
    {
        string path=Path.Combine(Root,"hidden.txt");
        File.WriteAllText(path,"Canary");
        File.SetAttributes(path,FileAttributes.Hidden);
        Assert.Throws<UnauthorizedAccessException>(()=>ProjectFiles.Read(Access,"hidden.txt"));
        Assert.Null(ProjectFiles.Collect(Access,"Canary",default));
    }
    [Fact]
    public void TwoConcurrentCreatesLeaveOneCompleteFile()
    {
        int successes=0;
        Parallel.ForEach(new[]{"red","green"},color=>{
            try {ProjectFiles.Create(Access,"test.txt",FileDraft.Encode("test.txt",color));Interlocked.Increment(ref successes);}
            catch(IOException){}
        });
        Assert.Equal(1,successes);
        Assert.Contains(File.ReadAllText(Path.Combine(Root,"test.txt")),new[]{"red","green"});
    }
}
