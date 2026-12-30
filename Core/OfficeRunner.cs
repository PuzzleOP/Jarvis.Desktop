namespace Jarvis.Core;

// Called from the owning UI context. Only file collection and the model transports run off-thread.
public sealed partial class OfficeRunner(Library db,LocalModel model)
{
    // Limit silence, not total generation time. Cold starts get the full initial window.
    async Task<Reply> Generate(OfficeJob job,int person,string to,List<Message> messages,int layers,int limit,
        Action<int,string?> update,CancellationToken token,Dispatch[] previous,object? schema=null)
    {
        using var watch=CancellationTokenSource.CreateLinkedTokenSource(token);
        watch.CancelAfter(TimeSpan.FromMinutes(5));
        var work=OfficeActivity.Begin(job,person,schema!=null,previous);
        string stream="";
        update(person,"");
        try
        {
            var answer=await model.Chat(job.Model,messages,part=>{
                if(watch.IsCancellationRequested)return;
                watch.CancelAfter(TimeSpan.FromMinutes(2));
                stream+=part;
                work.FirstText??=DateTimeOffset.Now;
                work.ReplySoFar=stream;
                if(work.Planning)work.PlanJson=stream;
                update(person,schema==null?stream:$"Planning tickets… {stream.Length:N0} characters");
            },watch.Token,limit:limit,coderLayers:layers,format:schema,officeText:true);
            watch.Token.ThrowIfCancellationRequested();
            work.Tokens=answer.OutputTokens;
            if(answer.Truncated)throw new InvalidDataException("Response limit reached. Simplify the assignment or try another model.");
            return answer;
        }
        catch(Exception ex)
        {
            job.KeepDraft(OfficeTeam.Members[person].Name,schema==null?to:"Team");
            if(ex is OperationCanceledException&&!token.IsCancellationRequested)
                throw new TimeoutException(stream.Length==0?"No reply within five minutes. Check Ollama or try the smaller model.":
                    "No new text for two minutes. The assignment paused. Check local memory or try the smaller model.",ex);
            throw;
        }
    }
    public async Task Run(OfficeJob job,int layers,Action<int,string?> update,CancellationToken token)
    {
        if(job.IsTest||job.State!=JobState.Queued)throw new InvalidOperationException("Only a new local assignment can run.");
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(token);
        job.State=JobState.Working;
        db.StoreJob(job);
        try
        {
            var scope=db.OfficeFolder(job.Scope);
            var note=db.ReadOfficeNote(job.Scope);
            var plan=OfficeTeam.Plan(job.Crew,job.Parallel);
            token.ThrowIfCancellationRequested();
            if(job.Target!="")
            {
                var original=ProjectFiles.ReadTarget(scope,job.Target);
                if(job.Original!=null&&!job.Original.SequenceEqual(original))
                    throw new IOException("The selected file changed since planning. Reuse the brief to start from the current file.");
                job.Original=original;
            }
            var evidence=await Task.Run(()=>ProjectFiles.Collect(scope,job.Goal,stop.Token),stop.Token);
            job.Evidence=evidence?.Caption??"";
            if(job.Delegate)
            {
                await Delegate(job,note,evidence?.Text??"",layers,update,token);
                return;
            }
            for(int n=0;n<plan.Count;n++)
            {
                token.ThrowIfCancellationRequested();
                var to=n+1<plan.Count?OfficeTeam.Names(plan[n+1]):"You";
                var prior=job.Messages.Skip(1).ToArray();
                await Task.WhenAll(plan[n].Select(RunStep));
                async Task RunStep(int index)
                {
                    try
                    {
                        stop.Token.ThrowIfCancellationRequested();
                        db.OfficeFolder(job.Scope);
                        var person=OfficeTeam.Members[index];
                        var messages=OfficeTeam.Request(job,index,to,note,evidence?.Text??"",prior);
                        int limit=job.Model==LocalModel.Vision||(job.Target!=""&&index==1)?1536:650;
                        var reply=await Generate(job,index,to,messages,layers,limit,update,stop.Token,prior);
                        stop.Token.ThrowIfCancellationRequested();
                        db.OfficeFolder(job.Scope);
                        if(index==1&&job.Original!=null)job.Proposal=OfficeTeam.ExtractFile(reply.Text);
                        job.Say(person.Name,to,reply.Text);
                        db.StoreJob(job);
                        update(index,null);
                    }
                    catch {stop.Cancel();throw;}
                }
            }
            job.State=JobState.Done;
        }
        catch(Exception ex)
        {
            foreach(var (name,activity) in job.Active.ToArray())
                job.KeepDraft(name,activity.Planning?"Team":name=="Atlas"?"You":"Atlas");
            job.State=token.IsCancellationRequested?JobState.Stopped:JobState.Failed;
            foreach(var ticket in job.Tickets.Where(t=>t.State==JobState.Working))ticket.State=job.State;
            job.Error=token.IsCancellationRequested?"Stopped by you.":ex.Message;
        }
        db.StoreJob(job);
    }
}
