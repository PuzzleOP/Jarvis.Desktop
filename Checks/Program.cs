using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Jarvis.Core;

internal static partial class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if(args is ["--live-lead"])return LiveLead().GetAwaiter().GetResult();
        if(args is ["--live-office"])return LiveOffice().GetAwaiter().GetResult();
        if(args is ["--live-speech"])return VoiceRoundTrip();
        if(args is ["--live-office-speech"])return VoiceRoundTrip(office:true);
        if(args is ["--check-whisper"])return CheckWhisper().GetAwaiter().GetResult();
        if(args is ["--check-speech"])return CheckSpeechEngine().GetAwaiter().GetResult();
        if(args is ["--live-files"])return LiveFilesOnly();
        if(args is ["--live-reference"])return RunChecks(true,true).GetAwaiter().GetResult();
        if(args is ["--install-profile",var source])
        {
            var profile=PersonalMemory.Import(source);
            if(profile.IsEmpty)throw new InvalidDataException("Profile is empty.");
            string store=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"JarvisDesktop","history.db");
            using(var db=new Library(store))
            {
                var existing=db.ReadMemory();
                if(existing!=profile && !existing.IsEmpty)
                    throw new InvalidOperationException("Existing personal memory found. Use Import in the editor to review the replacement.");
                db.SaveMemory(profile);
            }
            using var reopened=new Library(store);
            var saved=reopened.ReadMemory();
            Check(saved==profile,"All five profile fields persisted");
            var local=saved.SystemMessage(LocalModel.Coder,"Who am I?");
            Check(local.Contains(saved.Name) && !local.Contains('@'),"Preferred name reaches local chat without contact addresses");
            Check(saved.SystemMessage(LocalModel.Coder,"[[private]] business email").Contains('@'),"Private references available by explicit request");
            return 0;
        }
        if(args is ["--verify-archive",var snapshot])
        {
            var catalog=new ArchiveCatalog(snapshot);
            int complete=0;
            foreach(var entry in catalog.Entries)
            {
                var items=catalog.Read(entry);
                if(items.Count!=entry.Count)throw new Exception("Message count mismatch");
                complete+=items.Count;
            }
            Check(catalog.Entries.Select(x=>x.Reference).Distinct().Count()==catalog.Entries.Count,"Unique thread references");
            Console.WriteLine($"{catalog.Entries.Count} entries, {complete} messages opened.");
            return 0;
        }
        if (args is ["--benchmark"] or ["--benchmark",_])
        {
            var fixture = SampleScreen();
            Benchmark(fixture,args.Length==2?int.Parse(args[1]):31).GetAwaiter().GetResult();
            return 0;
        }
        return RunChecks(args is ["--live-check"]).GetAwaiter().GetResult();
    }

    static byte[] SampleScreen()
    {
        var surface = new DrawingVisual();
        using (var d = surface.RenderOpen())
        {
            void Box(Brush color, int x, int y, int w, int h) =>
                d.DrawRoundedRectangle(color, null, new Rect(x,y,w,h),8,8);
            void Label(string s, int x, int y, double pt, Brush color) =>
                d.DrawText(new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"),pt,color,1),new Point(x,y));
            Box(Brushes.WhiteSmoke,0,0,760,420);
            Box(Brushes.White,24,24,712,372);
            Label("Workspace settings",58,54,32,Brushes.Black);
            Label("Project name",58,131,19,Brushes.DimGray);
            Box(Brushes.AliceBlue,58,165,630,58);
            Label("Orchard",72,177,24,Brushes.Black);
            Box(Brushes.LightGray,368,293,184,68);
            Label("Cancel",404,307,26,Brushes.Black);
            Box(Brushes.RoyalBlue,461,308,208,68);
            Label("Save changes",482,325,24,Brushes.White);
        }
        var bitmap = new RenderTargetBitmap(760,420,96,96,PixelFormats.Pbgra32);
        bitmap.Render(surface);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var buffer = new MemoryStream();
        encoder.Save(buffer);
        return buffer.ToArray();
    }

    [DllImport("kernel32.dll")]
    static extern bool GlobalMemoryStatusEx([In,Out] ulong[] info);
    static double FreeRam()
    {
        ulong[] info = new ulong[8];
        info[0] = 64;
        if (!GlobalMemoryStatusEx(info)) throw new InvalidOperationException("RAM sampling failed.");
        return info[2] / 1073741824.0;
    }

    static async Task Benchmark(byte[] fixture,int layers)
    {
        using var models = new LocalModel();
        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        var token = stop.Token;
        var names = await models.Models(token);
        foreach (var id in new[]{ LocalModel.Coder, LocalModel.Vision })
        {
            if (!names.Contains(id)) throw new InvalidOperationException("Ollama is missing " + id);
            for(int run = 1;run<=(id==LocalModel.Coder?3:2);run++)
            {
                string prompt = id==LocalModel.Coder
                    ? "Fix the C# function static bool Overlaps(int a, int b, int c, int d) => a <= d && c <= b; for half-open intervals [a,b) and [c,d). Empty or reversed intervals never overlap, and touching endpoints must return false. Use comparisons and boolean operators only. Output the corrected single expression-bodied method in a csharp block, a brief explanation, and six explicit regression tests in a table with expected results."
                    : "Review this screenshot. Identify the page title, the value in the text field, both button labels, and the most visible layout bug. Explain how to fix it. Use under 110 words.";
                if(run==3) prompt+=" Your previous solution returned true for (2,2,1,4) and (3,2,1,4). Both must be false. Check both intervals independently. Give just the corrected method.";
                var msg = new Message("user",prompt,id==LocalModel.Vision?fixture:null);
                Console.WriteLine($"{id} run {run}, context {LocalModel.Context}");
                using var sample = CancellationTokenSource.CreateLinkedTokenSource(token);
                double minRam=FreeRam(), startRam=minRam;
                int peak=0;
                var monitor = Task.Run(async () => {
                    while(!sample.IsCancellationRequested)
                    {
                        minRam=Math.Min(minRam,FreeRam());
                        using var proc = Process.Start(new ProcessStartInfo("nvidia-smi.exe",
                            "--query-gpu=memory.used --format=csv,noheader,nounits -i 0")
                            {UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true})!;
                        string line = await proc.StandardOutput.ReadToEndAsync();
                        await proc.WaitForExitAsync();
                        if(int.TryParse(line.Trim(),out int mib))peak=Math.Max(peak,mib);
                        await Task.Delay(350);
                    }
                });
                Reply answer;
                try { answer=await models.Chat(id,[msg],_=>{},token,480,0,layers); }
                finally { sample.Cancel(); await monitor; }
                Console.WriteLine(answer.Text);
                Console.WriteLine(FormattableString.Invariant($"RESULT TTFT {answer.FirstTokenSeconds:0.00}s total {answer.Seconds:0.00}s load {answer.LoadSeconds:0.00}s tokens {answer.OutputTokens} decode {answer.OutputRate:0.0}t/s prompt {answer.PromptTokens} prefill {answer.InputRate:0.0}t/s GPU used peak {peak}MiB RAM avail {startRam:0.0}GiB min {minRam:0.0}GiB truncated {answer.Truncated}"));
            }
        }
    }
}
