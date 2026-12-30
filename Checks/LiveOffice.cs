using System.IO;
using Jarvis.Core;

internal static partial class Program
{
    static async Task<int> LiveOffice()
    {
        var root=Directory.CreateTempSubdirectory("Jarvis-office-");
        try
        {
            using var db=new Library(Path.Combine(root.FullName,"scratch.db"));
            File.WriteAllText(Path.Combine(root.FullName,"desk.txt"),"The office cat is named Juniper.");
            var folder=db.SaveProject("Sample",new(root.FullName,false,false));
            var job=OfficeTeam.New(folder.ProjectId!.Value,
                "[[file:desk.txt]] What is the name of the office cat? Answer with only the name.",
                9,false,model:LocalModel.Vision);
            db.StoreJob(job);
            using var model=new LocalModel(cpuOnly:true);
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(8));
            var runner=new OfficeRunner(db,model);
            await runner.Run(job,31,(index,msg)=>{
                if(msg?.Length==0)Console.WriteLine("Started "+OfficeTeam.Members[index].Name);
                if(msg==null)Console.WriteLine("Received "+OfficeTeam.Members[index].Name+" response");
            },timeout.Token);
            var copy=db.Jobs(job.Scope).Single();
            Console.WriteLine($"State {copy.State}, messages {copy.Messages.Count}, error {copy.Error}");
            Check(copy.State==JobState.Done&&copy.Messages.Count==3,"Two live agents completed");
            Check(copy.Messages[1].To=="Nova"&&copy.Messages[2].To=="You"&&
                copy.Messages.Skip(1).All(m=>m.Text.Contains("Juniper",StringComparison.OrdinalIgnoreCase)),
                "Both agents returned the selected file fact and their handoff was saved");
            return 0;
        }
        finally
        {
            foreach(var file in root.GetFiles())file.Delete();
            root.Delete();
        }
    }
}
