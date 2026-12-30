using System.Net;
using System.Text.Json;
using Jarvis.Core;

namespace Jarvis.Tests;

public sealed class TicketTests:LocalFixture
{
    const string Plan="""
        {"plan":"Explore, draft, review.","tickets":[
            {"owner":"Iris","title":"Research","outcome":"Two ideas","after":0},
            {"owner":"Byte","title":"Draft","outcome":"One example","after":1},
            {"owner":"Nova","title":"Review","outcome":"A verdict","after":2}]}
        """;
    static OfficeJob Brief(bool hold=false)=>OfficeTeam.New(0,"Example",26,true,delegateWork:true,reviewFirst:hold);
    sealed class Model(params string[] answers):HttpMessageHandler
    {
        public readonly List<JsonElement> Calls=[];
        public bool Short;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Assert.True(request.RequestUri!.IsLoopback);
            string raw=await request.Content!.ReadAsStringAsync(token);
            Calls.Add(JsonSerializer.Deserialize<JsonElement>(raw));
            string response=answers[Calls.Count-1];
            if(response=="fail")return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            if(Calls[^1].TryGetProperty("format",out var schema)&&schema.GetProperty("type").GetString()=="string")
                response=JsonSerializer.Serialize(response);
            var data=request.RequestUri.AbsolutePath=="/api/generate"?
                JsonSerializer.Serialize(new {response,done=true,done_reason="stop"}):
                JsonSerializer.Serialize(new {message=new{content=response},done=true,done_reason=Short?"length":"stop"});
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(data)};
        }
        public string Question(int i)=>Calls[i].GetProperty("messages")[1].GetProperty("content").GetString()!;
    }

    sealed class Fragments(string wire):HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Assert.Equal("/api/generate",request.RequestUri!.AbsolutePath);
            var frames=wire.Select(c=>JsonSerializer.Serialize(new{response=c.ToString(),done=false}))
                .Append(JsonSerializer.Serialize(new{response="",done=true}));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(string.Join("\n",frames))});
        }
    }
    [Theory]
    [InlineData("One\nTwo\tThree")]
    [InlineData("A \"quoted\" reply with \\ slashes. ")]
    [InlineData("Cat 🐱 and Юникод")]
    public async Task StreamedOfficeTextKeepsEscapedCharacters(string expected)
    {
        using var model=new LocalModel(new Fragments(JsonSerializer.Serialize(expected)));
        string transcript="";
        var reply=await model.Chat(LocalModel.Vision,[new("user","Test")],s=>transcript+=s,default,officeText:true);
        Assert.Equal(expected,reply.Text);
        Assert.Equal(expected,transcript);
    }
    [Fact]
    public void LivePlanningPreviewOnlyUsesCompleteFields()
    {
        var partial=Plan[..Plan.IndexOf("Two ideas",StringComparison.Ordinal)];
        var bullets=OfficeActivity.Preview(partial);
        Assert.Contains("Explore, draft, review.",bullets);
        Assert.Contains("Iris · Research",bullets);
        Assert.DoesNotContain(bullets,b=>b.Contains("Nova"));
        Assert.Empty(OfficeActivity.Preview("{?"));
        Assert.Contains("Depends on ticket 1",OfficeActivity.Preview(Plan));
    }
    [Theory]
    [InlineData("Compare arguments for and against censorship in literature.")]
    [InlineData("What is the history of religious criticism and political dissent?")]
    [InlineData("How do people discuss addiction and recovery without stigma?")]
    [InlineData("Why are some books about sexuality controversial?")]
    public async Task LocalQuestionsAndRepliesPreserveDiscussionTopics(string topic)
    {
        var reply="Discussed verbatim · "+topic;
        var fake=new Model(reply,reply);
        using var db=Open();
        using var model=new LocalModel(fake);
        string streamed="";
        var text=await model.Chat(LocalModel.Coder,ContextBuilder.Build([],LocalModel.Coder,topic,null),s=>streamed+=s,default);
        Assert.Equal(topic,fake.Question(0));
        Assert.Equal(reply,text.Text);
        Assert.Equal(reply,streamed);
        var job=OfficeTeam.New(0,topic,16,false);
        await new OfficeRunner(db,model).Run(job,31,(_,_)=>{},default);
        Assert.Equal(topic,fake.Question(1));
        Assert.Equal(reply,job.Messages.Last().Text);
    }
    [Fact]
    public async Task VisionOfficePlansAndReturnsDecodedReplies()
    {
        using var db=Open();
        var fake=new Model(Plan,"notes","draft","review","recap");
        using var model=new LocalModel(fake);
        var job=OfficeTeam.New(0,"Sample request",26,false,model:LocalModel.Vision,delegateWork:true);
        var events=new List<string?>();
        await new OfficeRunner(db,model).Run(job,31,(_,part)=>events.Add(part),default);
        Assert.Equal(JobState.Done,job.State);
        var first=fake.Calls.First();
        Assert.True(first.GetProperty("raw").GetBoolean());
        Assert.True(first.TryGetProperty("format",out _));
        Assert.Contains("Sample request",first.GetProperty("prompt").GetString());
        Assert.DoesNotContain(Plan,events);
        Assert.All(fake.Calls.Skip(1),c=>Assert.Equal("string",c.GetProperty("format").GetProperty("type").GetString()));
        Assert.Contains("notes",events);
        Assert.Equal("recap",job.Messages.Last().Text);
    }
    [Fact]
    public void OldDraftAndTaskRecordsStillOpen()
    {
        var job=JsonSerializer.Deserialize<OfficeJob>("""{"Crew":15,"Goal":"Original"}""")!;
        Assert.False(job.Delegate);
        Assert.Empty(job.Handoffs);Assert.Empty(job.Unsent);Assert.Empty(job.Tickets);
        var draft=JsonSerializer.Deserialize<OfficeDraft>("""{"Team":15,"Goal":"Existing"}""")!;
        Assert.True(draft.Delegate);
        Assert.Equal(0,draft.Version);
    }
    [Fact]
    public void AssignmentUsesOnlySelectedWorkers()
    {
        var job=Brief();
        Assert.False(job.Parallel);
        Assert.Equal("Atlas",Assert.Single(job.Messages).To);
        TicketPlan.Parse(job,Plan);
        Assert.Equal(new[]{"Iris","Byte","Nova"},job.Tickets.Select(t=>t.Name));
        Assert.Equal(new[]{1,2},job.Tickets.Last().Needs);
        Assert.Equal("Ready",job.Tickets[0].Lane(job));
        Assert.Equal("Waiting",job.Tickets[1].Lane(job));
        job.Tickets[0].State=JobState.Working;
        Assert.Equal("Working",job.Tickets[0].Lane(job));
        job.Tickets[0].State=JobState.Done;
        Assert.Equal("Done",job.Tickets[0].Lane(job));
        Assert.Equal("Ready",job.Tickets[1].Lane(job));
    }
    [Theory]
    [InlineData("Iris","Pip")]
    [InlineData("Iris","Atlas")]
    [InlineData("Iris","Unknown")]
    [InlineData("Two ideas","  ")]
    [InlineData("Research","")]
    [InlineData("Explore, draft, review.","")]
    [InlineData("after\":0","after\":1")]
    [InlineData("after\":1","after\":4")]
    [InlineData("after\":1","after\":-1")]
    public void BadPlanCannotCreateAnyTickets(string old,string value)
    {
        var job=Brief();
        Assert.Throws<InvalidDataException>(()=>TicketPlan.Parse(job,Plan.Replace(old,value)));
        Assert.Empty(job.Tickets);
        Assert.Single(job.Messages);
    }
    [Fact]
    public void EditRequestMustKeepByte()
    {
        var job=OfficeTeam.New(1,"Edit",26,false,"sample.txt",delegateWork:true);
        Assert.Throws<InvalidDataException>(()=>TicketPlan.Parse(job,Plan.Replace("Byte","Iris")));
        TicketPlan.Parse(job,Plan);job.State=JobState.Planned;
        Assert.Throws<InvalidOperationException>(()=>TicketPlan.Edit(job,job.Tickets[1],4,"Idea","Options"));
        Assert.Throws<InvalidOperationException>(()=>TicketPlan.Edit(job,job.Tickets[0],0,"Idea","Options"));
        Assert.Throws<ArgumentException>(()=>TicketPlan.Edit(job,job.Tickets[0],4,"Idea",""));
        Assert.Throws<InvalidOperationException>(()=>TicketPlan.Edit(job,new(),4,"Idea","Options"));
    }
    [Fact]
    public async Task HoldThenReopenEditAndDispatch()
    {
        var fake=new Model(Plan,"research-17","draft-31","checked-49","summary");
        using var model=new LocalModel(fake);
        using(var first=Open())
        {
            var job=Brief(true);
            await new OfficeRunner(first,model).Run(job,31,(_,_)=>{},default);
            Assert.Equal(JobState.Planned,job.State);
            var options=Assert.Single(fake.Calls).GetProperty("format").GetProperty("properties").GetProperty("tickets")
                .GetProperty("items").GetProperty("properties").GetProperty("owner").GetProperty("enum");
            Assert.Equal(new[]{"Byte","Nova","Iris"},options.EnumerateArray().Select(v=>v.GetString()));
        }
        using var db=Open();
        var saved=Assert.Single(db.Jobs(0));
        TicketPlan.Edit(saved,saved.Tickets[0],1,"New title","Revised outcome");
        Assert.Equal("Byte",saved.Tickets[0].Name);
        TicketPlan.Resume(saved);
        Assert.Throws<InvalidOperationException>(()=>TicketPlan.Resume(saved));
        var runner=new OfficeRunner(db,model);
        await runner.Run(saved,31,(_,_)=>{},default);
        var done=Assert.Single(db.Jobs(0));
        Assert.Equal(JobState.Done,done.State);
        Assert.Equal(5,fake.Calls.Count);
        Assert.Contains("Revised outcome",fake.Question(1));
        Assert.Contains("research-17",fake.Question(2));
        Assert.Contains("draft-31",fake.Question(3));Assert.Contains("research-17",fake.Question(3));
        Assert.Contains("checked-49",fake.Question(4));
        Assert.All(fake.Calls.Skip(1),call=>Assert.False(call.TryGetProperty("format",out _)));
        Assert.Equal(6,done.Handoffs.Count);
        var trace=done.Messages[1].Activity!;
        Assert.True(trace.Planning);
        Assert.Equal(Plan,trace.PlanJson);
        Assert.NotNull(trace.FirstText);Assert.NotNull(trace.Finished);
        Assert.Equal("",trace.ReplySoFar);
        Assert.Empty(done.Active);
        Assert.Equal(3,done.Messages.Last().Activity!.Inputs.Length);
        Assert.Equal("summary",done.Messages.Last().Text);
        Assert.Equal("You",done.Messages.Last().To);
        Assert.Throws<InvalidOperationException>(()=>TicketPlan.Resume(done));
        Assert.Throws<InvalidOperationException>(()=>TicketPlan.Edit(done,done.Tickets[0],4,"Title","Check"));
    }
    [Fact]
    public async Task RevisitingAPlanCannotReplaceAnUpdatedFile()
    {
        var path=Path.Combine(Root,"draft.txt");
        File.WriteAllText(path,"old contents");
        using var db=Open();
        long id=db.SaveProject("Test project",Access).ProjectId!.Value;
        var job=OfficeTeam.New(id,"Edit the draft",26,false,"draft.txt",delegateWork:true,reviewFirst:true);
        var fake=new Model(Plan);
        using var model=new LocalModel(fake);
        var runner=new OfficeRunner(db,model);
        await runner.Run(job,31,(_,_)=>{},default);
        Assert.Equal(JobState.Planned,job.State);
        File.WriteAllText(path,"new contents");
        TicketPlan.Resume(job);
        await runner.Run(job,31,(_,_)=>{},default);
        Assert.Equal(JobState.Failed,job.State);
        Assert.Contains("changed",job.Error);
        Assert.Equal("new contents",File.ReadAllText(path));
        Assert.Single(fake.Calls);
    }
    [Fact]
    public async Task ResumeOnlyUnfinishedWork()
    {
        var fake=new Model(Plan,"first-result","fail","second","third","recap");
        using var db=Open();
        using var model=new LocalModel(fake);
        var runner=new OfficeRunner(db,model);
        var job=Brief();
        await runner.Run(job,31,(_,_)=>{},default);
        Assert.Equal(JobState.Failed,job.State);
        Assert.Equal(JobState.Done,job.Tickets[0].State);
        Assert.Equal(JobState.Failed,job.Tickets[1].State);
        var fresh=Assert.Single(db.Jobs(0));
        TicketPlan.Resume(fresh);
        await runner.Run(fresh,31,(_,_)=>{},default);
        Assert.Equal(JobState.Done,fresh.State);
        Assert.Equal(6,fake.Calls.Count);
        Assert.Contains("first-result",fake.Question(3));
        Assert.Single(fresh.Messages,m=>m.Text.Contains("first-result"));
    }
    [Fact]
    public async Task CancellationKeepsDraftOutOfRequests()
    {
        using var stop=new CancellationTokenSource();
        var fake=new Model(Plan,"unfinished","revised","draft","review","recap");
        using var model=new LocalModel(fake);
        using var db=Open();
        var runner=new OfficeRunner(db,model);
        var job=Brief();
        await runner.Run(job,31,(_,text)=>{if(text=="unfinished")stop.Cancel();},stop.Token);
        var fresh=Assert.Single(db.Jobs(0));
        Assert.Equal(JobState.Stopped,fresh.State);
        Assert.Equal("unfinished",Assert.Single(fresh.Unsent).Text);
        Assert.DoesNotContain(fresh.Messages,m=>m.Text=="unfinished");
        TicketPlan.Resume(fresh);
        await runner.Run(fresh,31,(_,_)=>{},default);
        Assert.Equal(JobState.Done,fresh.State);
        Assert.All(fake.Calls,call=>Assert.DoesNotContain("unfinished",call.GetRawText()));
    }
    [Fact]
    public async Task FailureBeforeFirstWordIsDistinguishableFromAnUnsentDraft()
    {
        using var db=Open();
        using var model=new LocalModel(new Model("fail"));
        var job=Brief();
        await new OfficeRunner(db,model).Run(job,31,(_,_)=>{},default);
        var saved=Assert.Single(db.Jobs(0));
        var note=Assert.Single(saved.Unsent);
        Assert.Null(note.Activity!.FirstText);
        Assert.NotNull(note.Activity.Finished);
        Assert.Empty(saved.Tickets);
        Assert.Single(saved.Messages);
    }
    [Fact]
    public async Task GenerationLimitDoesNotStartNextTeammate()
    {
        using var db=Open();
        var fake=new Model("incomplete"){Short=true};
        using var model=new LocalModel(fake);
        var job=OfficeTeam.New(0,"Brief",3,false);
        await new OfficeRunner(db,model).Run(job,31,(_,_)=>{},default);
        Assert.Single(fake.Calls);
        Assert.Equal(JobState.Failed,job.State);
        Assert.Equal("Byte",Assert.Single(job.Unsent).To);
        Assert.Single(job.Messages);Assert.Empty(job.Handoffs);
    }
    [Theory]
    [InlineData(203,203)]
    [InlineData(4400,4400)]
    [InlineData(12000,10000)]
    public async Task HandoffMatchesTheLocalRequest(int count,int included)
    {
        var text=new string('z',count);
        using var db=Open();
        var fake=new Model(text,"done");
        using var model=new LocalModel(fake);
        var job=OfficeTeam.New(0,"Brief",3,false);
        await new OfficeRunner(db,model).Run(job,31,(_,_)=>{},default);
        var stored=Assert.Single(db.Jobs(0));
        var input=Assert.Single(stored.Handoffs);
        Assert.Equal(included,input.Count);
        Assert.Equal("Byte",input.To);
        Assert.Equal(text,stored.Messages[input.Message].Text);
        Assert.Contains(input.Included(stored.Messages[input.Message]),fake.Question(1));
        Assert.Equal(count>included,fake.Question(1).Contains("[excerpt]"));
    }
    [Fact]
    public void FairBudgetKeepsShortInputsIntactAndHandlesSurrogates()
    {
        var job=Brief();
        job.Say("Pip","Nova",new string('m',9994)+"🐱end");
        job.Say("Byte","Nova","short");
        var text=OfficeTeam.Reports(job,"Nova",job.Messages.Skip(1).ToArray(),0);
        Assert.Equal(9994,job.Handoffs[0].Count);
        Assert.Equal(5,job.Handoffs[1].Count);
        Assert.DoesNotContain("\uD83D",text);
        Assert.Contains("short",text);
    }
}
