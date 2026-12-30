using System.Text;
using System.Net;
using System.Text.Json;
using Jarvis.Core;

namespace Jarvis.Tests;

public sealed class OfficeBehaviorTests:LocalFixture
{
    [Fact]
    public void SavedProjectsAndScratchSpaceAreIsolated()
    {
        long id,other;
        using(var db=Open())
        {
            id=db.SaveProject("One",Access).ProjectId!.Value;
            other=db.SaveProject("Two",Access).ProjectId!.Value;
            db.SaveOfficeNote(id,new("Be concise","Test only"));
            db.StoreJob(OfficeTeam.New(id,"Check a file",7,false));
            db.StoreJob(OfficeTeam.New(0,"Without files",1,false));
        }
        using var recovered=Open();
        Assert.Equal("Test only",recovered.ReadOfficeNote(id).Memory);
        Assert.Equal(new OfficeNote(),recovered.ReadOfficeNote(other));
        Assert.Empty(recovered.Jobs(other));
        Assert.Equal("Without files",Assert.Single(recovered.Jobs(0)).Goal);
        var job=Assert.Single(recovered.Jobs(id));
        Assert.Equal(JobState.Queued,job.State);
        recovered.RemoveJob(job.Id,other);
        Assert.Single(recovered.Jobs(id));
        recovered.ForgetProject(id);
        Assert.Empty(recovered.Jobs(id));
        Assert.Throws<UnauthorizedAccessException>(()=>recovered.StoreJob(job));
        Assert.Throws<UnauthorizedAccessException>(()=>recovered.ReadOfficeNote(id));
        Assert.Single(recovered.Jobs(0));
    }

    [Theory]
    [InlineData(1,false,"Pip")]
    [InlineData(2,true,"Byte")]
    [InlineData(5,true,"Pip,Kit")]
    [InlineData(8,false,"Nova")]
    [InlineData(9,false,"Pip,Nova")]
    [InlineData(15,true,"Pip + Byte,Kit,Nova")]
    [InlineData(15,false,"Pip,Byte,Kit,Nova")]
    [InlineData(16,false,"Iris")]
    public void TeamPlanning(int crew,bool parallel,string expected)=>
        Assert.Equal(expected,string.Join(",",OfficeTeam.Plan(crew,parallel).Select(OfficeTeam.Names)));

    [Theory]
    [InlineData("  ",1)]
    [InlineData("task",0)]
    [InlineData("task",32)]
    [InlineData("[[private]]",1)]
    [InlineData("[[chat:3]]",3)]
    public void InvalidAssignments(string text,int crew)=>
        Assert.Throws<ArgumentException>(()=>OfficeTeam.New(0,text,crew,false));

    [Fact]
    public void OfficeDoesNotRouteToCloudOrReadGlobalProfile()
    {
        using var db=Open();
        db.SaveMemory(new("Example","UniqueProfileMarker","Other","Test","SensitiveNotes"));
        Assert.Throws<ArgumentException>(()=>OfficeTeam.New(0,"Task",3,false,model:CodexBridge.Name));
        var job=OfficeTeam.New(0,"Task",3,false);
        var request=OfficeTeam.Request(job,0,"Byte",new("OfficeInstruction","ProjectMemory"),"",[]);
        Assert.Contains("OfficeInstruction",request.First().Content);
        Assert.Contains("ProjectMemory",request.First().Content);
        Assert.All(request,m=>{
            Assert.DoesNotContain("UniqueProfileMarker",m.Content);
            Assert.DoesNotContain("SensitiveNotes",m.Content);
        });
    }

    [Fact]
    public void SelectedFileMarkupDoesNotReachTheAgentsQuestion()
    {
        var job=OfficeTeam.New(1,"[[file:sample.txt]] Why did this change?",9,false);
        var notes=new OfficeNote();
        var messages=OfficeTeam.Request(job,3,"You",notes,"excerpt from the file",
            [new Dispatch("Pip","Nova","Evidence from the scout",DateTimeOffset.Now)]);
        var prompt=messages.Last().Content;
        Assert.EndsWith("Why did this change?",prompt);
        Assert.DoesNotContain("[[file:",prompt);
        Assert.Contains("excerpt from the file",prompt);
        Assert.Contains("Evidence from the scout",prompt);
    }

    [Fact]
    public void DraftPersistsWithoutMixingChatAndOffice()
    {
        var draft=new OfficeDraft(0,"Two",9,true,"","Reply","Local","Notes",true,LocalModel.Vision);
        using(var db=Open())db.SaveForRestart(new(null,"One",null,LocalModel.Coder,false,null,draft));
        using var check=Open();
        var fresh=check.TakeForRestart()!;
        Assert.Equal(draft,fresh.Office);
        Assert.Equal("One",fresh.Text);
        Assert.Null(check.TakeForRestart());
    }

    [Theory]
    [InlineData("explanation","")]
    [InlineData("```cs\nunfinished","")]
    [InlineData("```cs\nold\n```\n```cs\nnew\n```","")]
    [InlineData("proposal\n```cs\nnew\n```","new\n")]
    public void EditNeedsOneCompleteFile(string answer,string expected)=>Assert.Equal(expected,OfficeTeam.ExtractFile(answer));

    [Theory]
    [InlineData(true,"\r\n")]
    [InlineData(false,"\n")]
    public void EditAndRollbackAreByteExact(bool bom,string newline)
    {
        var file=Path.Combine(Root,"hello.cs");
        File.WriteAllText(file,"old"+newline+"end"+newline,new UTF8Encoding(bom));
        var original=ProjectFiles.ReadTarget(Access,"hello.cs");
        var proposal=ProjectFiles.Revision(original,"new\nend\n");
        Assert.Equal("new"+newline+"end"+newline,ProjectFiles.OfficeText(proposal));
        Assert.Equal(bom,proposal.AsSpan().StartsWith(Encoding.UTF8.Preamble));
        Assert.Equal(original,File.ReadAllBytes(file));
        ProjectFiles.ReplaceReviewed(Access,"hello.cs",original,proposal);
        Assert.Equal(proposal,File.ReadAllBytes(file));
        ProjectFiles.ReplaceReviewed(Access,"hello.cs",proposal,original);
        Assert.Equal(original,File.ReadAllBytes(file));
    }

    [Fact]
    public void RefusesExternalChangesAndReadOnlyTargets()
    {
        var file=Path.Combine(Root,"sample.txt");
        File.WriteAllText(file,"original");
        var original=ProjectFiles.ReadTarget(Access,"sample.txt");
        var edited=ProjectFiles.Revision(original,"new");
        Assert.Throws<UnauthorizedAccessException>(()=>ProjectFiles.ReplaceReviewed(Access with {Create=false},"sample.txt",original,edited));
        File.WriteAllText(file,"someone else");
        Assert.Throws<IOException>(()=>ProjectFiles.ReplaceReviewed(Access,"sample.txt",original,edited));
        Assert.Equal("someone else",File.ReadAllText(file));
    }

    [Theory]
    [InlineData("../other.txt")]
    [InlineData(".env")]
    [InlineData("secrets.txt")]
    [InlineData("test.pdf")]
    public void TargetBoundaries(string path)
    {
        File.WriteAllText(Path.Combine(Root,"test.pdf"),"content");
        Assert.ThrowsAny<ArgumentException>(()=>ProjectFiles.ReadTarget(Access,path));
    }

    [Fact]
    public void ReviewDiffShowsInsertDeleteReplaceAndContext()
    {
        string diff=ProjectFiles.Diff("a\nb\nc\nd","added\na\nc\ne");
        foreach(var line in new[]{"+ added","  a","- b","  c","- d","+ e"})Assert.Contains(line,diff);
    }

    [Theory]
    [InlineData(false,false)]
    [InlineData(false,true)]
    [InlineData(true,false)]
    public async Task NoTestProcessWithoutFullProjectScope(bool write,bool search)
        =>await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>OfficeTests.Run(new FolderAccess(Root,write,search),default));

    [Fact]
    public async Task RunsFixedTestTargetAndCollectsOutput()
    {
        string path=Path.Combine(Root,"Sample.csproj");
        File.WriteAllText(path,"""
          <Project>
            <Target Name="VSTest">
              <Message Importance="high" Text="Fixture completed" />
            </Target>
          </Project>
          """);
        var result=await OfficeTests.Run(Access,default);
        Assert.Equal(0,result.Exit);
        Assert.Contains("Fixture completed",result.Log);
    }

    [Fact]
    public async Task NeverReplayApprovedTestCommand()
    {
        using var db=Open();
        using var model=new LocalModel(new Reply());
        var job=new OfficeJob{IsTest=true,Goal=OfficeTests.Command};
        await Assert.ThrowsAsync<InvalidOperationException>(()=>new OfficeRunner(db,model).Run(job,31,(_,_)=>{},default));
        Assert.Empty(db.Jobs(0));
    }

    sealed class Reply:HttpMessageHandler
    {
        public readonly List<string> Requests=[];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Assert.True(request.RequestUri!.IsLoopback);
            Requests.Add(await request.Content!.ReadAsStringAsync(token));
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new{
                message=new{content="```cs\nreplacement\n```"},done=true,eval_count=16}))};
        }
    }
    [Fact]
    public async Task AgentCannotApplyItsOwnProposal()
    {
        var file=Path.Combine(Root,"target.cs");
        File.WriteAllText(file,"start");
        using var db=Open();
        long id=db.SaveProject("Fixture",Access with {Automatic=false}).ProjectId!.Value;
        var job=OfficeTeam.New(id,"Propose an edit",2,false,"target.cs");
        var reply=new Reply();
        using var model=new LocalModel(reply);
        await new OfficeRunner(db,model).Run(job,31,(_,_)=>{},default);
        var proposal=Assert.Single(db.Jobs(id));
        Assert.Equal("replacement\n",proposal.Proposal);
        Assert.Equal("start",File.ReadAllText(file));
        Assert.Equal(JobState.Done,proposal.State);
        Assert.Contains("start",Assert.Single(reply.Requests));
    }

    [Fact]
    public async Task RejectedFileSkipsModel()
    {
        using var db=Open();
        var job=OfficeTeam.New(0,"[[file:test.txt]] review",1,false);
        var handler=new Reply();
        using var model=new LocalModel(handler);
        await new OfficeRunner(db,model).Run(job,31,(_,_)=>{},default);
        Assert.Equal(JobState.Failed,job.State);
        Assert.Empty(handler.Requests);
    }
}
