namespace Jarvis.Core;

// Called from the owning UI context. Only file collection and the model transports run off-thread.
public sealed class OfficeRunner(Library db,LocalModel model)
{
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
            if(job.Target!="")job.Original=ProjectFiles.ReadTarget(scope,job.Target);
            var evidence=await Task.Run(()=>ProjectFiles.Collect(scope,job.Goal,stop.Token),stop.Token);
            job.Evidence=evidence?.Caption??"";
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
                        update(index,"");
                        string stream="";
                        var reply=await model.Chat(job.Model,messages,part=>{
                            if(stop.IsCancellationRequested)return;
                            stream+=part;
                            update(index,stream);
                        },stop.Token,limit:job.Model==LocalModel.Vision||(job.Target!=""&&index==1)?1536:650,coderLayers:layers);
                        stop.Token.ThrowIfCancellationRequested();
                        db.OfficeFolder(job.Scope);
                        if(index==1&&job.Original!=null&&!reply.Truncated)job.Proposal=OfficeTeam.ExtractFile(reply.Text);
                        job.Say(person.Name,to,reply.Text+(reply.Truncated?"\n[Response limit reached]":""));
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
            job.State=token.IsCancellationRequested?JobState.Stopped:JobState.Failed;
            job.Error=token.IsCancellationRequested?"Stopped by you.":ex.Message;
        }
        db.StoreJob(job);
    }
}
