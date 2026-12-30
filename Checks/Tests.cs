using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Jarvis.Core;
using Jarvis.Desktop;

internal static partial class Program
{
    static int passed;
    static void Check(bool value,string name)
    {
        if(!value)throw new Exception(name);
        Console.WriteLine("PASS "+name);
        passed++;
    }

    static async Task<int> RunChecks(bool live,bool referenceOnly=false)
    {
        string dir=Directory.CreateTempSubdirectory("Jarvis-Checks-").FullName;
        try
        {
            CheckOverlaps();
            FileTests(dir);
            ScreenTest(dir,live,referenceOnly);
            await CoreTests(dir);
            if(live)
            {
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
                var file=await CodexBridge.ResolveSignedInCli(timeout.Token);
                Check(File.Exists(file),"Installed Codex sign-in detected, no cloud prompt sent");
            }
            Console.WriteLine($"{passed} checks passed.");
            return 0;
        }
        finally
        {
            foreach(string path in Directory.GetFiles(dir))File.Delete(path);
            Directory.Delete(dir);
        }
    }

    // Reviewed transcriptions of the model's two candidate expressions. Never execute generated source.
    static void CheckOverlaps()
    {
        static bool Original(int a,int b,int c,int d)=>a<d && c<b;
        static bool Corrected(int a,int b,int c,int d)=>a<b && c<d && a<d && c<b;
        int misses=0,after=0,count=0;
        for(int a=-3;a<=3;a++)
        for(int b=-3;b<=3;b++)
        for(int c=-3;c<=3;c++)
        for(int d=-3;d<=3;d++)
        {
            var expected=Math.Max(a,c)<Math.Min(b,d);
            if(Original(a,b,c,d)!=expected)misses++;
            if(Corrected(a,b,c,d)!=expected)after++;
            count++;
        }
        Check(misses>0 && after==0,$"C# regression grid {count} cases, first answer {misses} errors, revised {after} errors");
    }

    sealed class Fake : HttpMessageHandler
    {
        public bool Pause;
        public bool Incomplete;
        public string? PlanResponse;
        public int Calls;
        public string? Body;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            if(request.RequestUri!.Host!="127.0.0.1")throw new InvalidOperationException();
            if(request.Method==HttpMethod.Get)return new HttpResponseMessage(HttpStatusCode.OK)
                {Content=new StringContent("""{"models":[{"name":"qwen3-coder:30b"},{"name":"qwen3-vl:8b"},{"name":"outside:cloud"}]}""")};
            Calls++;
            Body=await request.Content!.ReadAsStringAsync(token);
            if(Pause)await Task.Delay(Timeout.Infinite,token);
            if(PlanResponse!=null&&Body.Contains("\"format\""))
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(
                    System.Text.Json.JsonSerializer.Serialize(new{message=new{content=PlanResponse},done=true}))};
            string lines="""
                {"message":{"content":"The issue is "},"done":false}
                {"message":{"content":"a missing guard."},"done":false}
                """;
            if(!Incomplete)lines+="\n"+"""{"done":true,"eval_count":12,"eval_duration":500000000}""";
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(lines)};
        }
    }

    static async Task CoreTests(string dir)
    {
        var fake=new Fake();
        using var local=new LocalModel(fake);
        var models=await local.Models(default);
        Check(models.Length==2,"Local model allowlist");
        string reply="";
        var result=await local.Chat(LocalModel.Coder,[new("user","test")],t=>reply+=t,default);
        Check(reply=="The issue is a missing guard." && result.Text==reply && result.OutputRate==24,"Stream fragments and token rates");
        fake.Incomplete=true;
        try{await local.Chat(LocalModel.Coder,[],_=>{},default);throw new Exception("Truncated stream saved.");}
        catch(EndOfStreamException){Check(true,"Incomplete response rejected");}
        fake.Pause=true;
        using var timeout=new CancellationTokenSource(30);
        try{await local.Chat(LocalModel.Coder,[],_=>{},timeout.Token);throw new Exception("Cancel failed.");}
        catch(OperationCanceledException){Check(true,"Cancellation reaches the transport");}
        var dbFile=Path.Combine(dir,"test.db");
        long id;
        using(var db=new Library(dbFile))
        {
            Check(db.ReadMemory().IsEmpty,"Profile starts blank");
            db.SaveMemory(new("Morgan","I develop apps.","Keep replies short."));
            Check(db.Remember("I work in C#.") && !db.Remember("I work in C#."),"Save and deduplicate facts");
            id=db.Append(null,LocalModel.Vision,"message","private response",[1,2,3],"");
            db.Append(id,LocalModel.Coder,"next","reply",null,"");
            Check(db.Examples().Count==0,"History excluded from training by default");
            Check(db.Approve("Hello","A\nB") && !db.Approve("Hello","A\nB"),"Explicit approval and deduplication");
            db.Approve("Other","unselected");
        }
        using(var db=new Library(dbFile))
        {
            var memory=db.ReadMemory();
            Check(memory.Name=="Morgan"&&memory.Facts.Contains("C#")&&memory.Preferences=="Keep replies short.","Memory survives reopening the database");
            foreach(var name in new[]{LocalModel.Coder,LocalModel.Vision})
            {
                var fresh=ContextBuilder.Build([],name,"Who am I?",null,memory);
                Check(fresh.Count==2 && fresh.First().Role=="system" && fresh.First().Content.Contains("Morgan") &&
                      fresh.First().Content.Contains("Jarvis") && fresh.Last().Role=="user","New local chat includes identity on "+name);
            }
            try { ContextBuilder.Build([],CodexBridge.Name,"test",null,memory);throw new Exception("Memory leaked."); }
            catch(ArgumentException) { Check(true,"Cloud handoff excluded from memory builder"); }
            var extended=memory with {Facts=memory.Facts+"\n"+new string('x',9000)+"\nThe walnut orchard is in Selby.",Identity="Local assistant.",PrivateNotes="SampleID-42"};
            db.SaveMemory(extended);
            var recalled=db.ReadMemory().SystemMessage(LocalModel.Coder,"Where is the walnut orchard?");
            Check(db.ReadMemory()==extended&&recalled.Contains("Selby")&&recalled.Length<5500&&!recalled.Contains("SampleID-42"),"Long profile uses relevant passages and protects private notes");
            Check(db.ReadMemory().SystemMessage(LocalModel.Coder,"[[private]] question").Contains("SampleID-42"),"Private details require an explicit tag");
            string profileFile=Path.Combine(dir,"profile.json");
            extended.Export(profileFile);
            Check(PersonalMemory.Import(profileFile)==extended,"All profile fields round trip");
            db.SaveMemory(memory);
            string token=$"[[chat:{id}]]";
            var context=ThreadReferences.Resolve(token+" What did we discuss?",db)!;
            Check(context.Text.Contains("private response")&&context.Description.Contains("Jarvis")&&!context.Text.Contains("SampleID-42"),"Chat reference resolves only the requested text");
            Check(ThreadReferences.Resolve("Who am I?",db)==null,"No implicit archive recall");
            try{ThreadReferences.Resolve("[[chat:99999]] missing",db);throw new Exception("Unresolved reference accepted.");}
            catch(ArgumentException){Check(true,"Invalid reference rejected");}
            var incoming=Directory.CreateDirectory(Path.Combine(dir,"incoming")).FullName;
            string fakePath=Path.Combine(incoming,"gpt-001.json");
            var entry=new ArchiveEntry("ChatGPT","abc-123","fiction","A greenhouse","gpt-001.json",2,true);
            File.WriteAllText(Path.Combine(dir,"catalog.json"),JsonSerializer.Serialize(new[]{entry}));
            var archiveText=new string('n',18000)+"\nThe sundial was commissioned by Rowan.\n"+new string('m',13000);
            File.WriteAllText(fakePath,JsonSerializer.Serialize(new{id=entry.Id,source=entry.Source,messages=new[]{
                new{role="user",text="What is the origin?"},new{role="assistant",text=archiveText}}}));
            try
            {
                var cat=new ArchiveCatalog(dir);
                var archived=ThreadReferences.Resolve(entry.Reference+" Who commissioned the sundial?",db,cat)!;
                Check(archived.Text.Contains("Rowan") && archived.Description.Contains("excerpts") && archived.Description.Contains("partial") &&
                    archived.Text.Length<8000,"Long archived thread retrieves relevant passage and labels partial source");
                Check(!archived.Text.Contains("private response"),"Unreferenced chat absent");
                try{cat.Read(entry with {File="../example.json"});throw new Exception("Unsafe path accepted.");}
                catch(InvalidDataException){Check(true,"Reference cannot read an arbitrary path");}
                var combined=ThreadReferences.Resolve(token+" "+entry.Reference+" Who commissioned the sundial?",db,cat)!;
                Check(combined.Text.Contains("Rowan")&&combined.Text.Contains("private response"),"Two explicit references across sources");
            }
            finally {File.Delete(fakePath);Directory.Delete(incoming);}
            var turns=db.History(id);
            Check(turns.Count==2&&turns[0].Image?.Length==3,"Saved chat and image restored");
            Check(ContextBuilder.Build(turns,LocalModel.Coder,"test",null).All(t=>t.Image==null),"Coder receives text only");
            Check(ContextBuilder.Build(turns,LocalModel.Vision,"test",null).Count(t=>t.Image!=null)==1,"Vision receives latest prior image");
            var example=db.Examples().Single(e=>e.Prompt=="Hello");
            string path=Path.Combine(dir,"examples.jsonl");
            db.Export(path,[example.Id]);
            using var doc=JsonDocument.Parse(File.ReadLines(path).Single());
            var messages=doc.RootElement.GetProperty("messages");
            Check(messages.GetArrayLength()==2 && messages[0].GetProperty("content").GetString()=="Hello" &&
                messages[1].GetProperty("content").GetString()=="A\nB","Only selected pair exported as one JSONL record");
            db.DeleteChat(id);
            Check(db.ReadMemory()==memory && !File.ReadAllText(path).Contains("Morgan"),"Memory separate from deletion and JSONL");
            db.SaveMemory(new());
            Check(db.ReadMemory().IsEmpty,"Clear personal profile");
            Check(db.Conversations().Count==0&&db.History(id).Count==0&&db.Examples().Count==2,"Chat deletion keeps reviewed examples separate");
            db.RemoveExample(example.Id);
            Check(db.Examples().Count==1,"Remove approved example");
        }
        Check(CodexBridge.ExtractAnswer("""
            {"type":"thread.started"}
            {"type":"item.completed","item":{"type":"agent_message","text":"draft"}}
            {"type":"item.completed","item":{"type":"agent_message","text":"final"}}
            """)=="final","Codex reply extraction without a cloud call");
    }

    static void ScreenTest(string dir,bool live,bool referenceOnly)
    {
        var app=new App {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.InitializeComponent();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var fake=new Fake();
        using var db=new Library(Path.Combine(dir,"screen.db"));
        var window=new MainWindow(db,new LocalModel(fake)) {ShowActivated=false,ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-20000,Top=-20000};
        T Find<T>(string name) where T:FrameworkElement => (T)window.FindName(name);
        void Click(string name)=>Find<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Pump()
        {
            var frame=new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,()=>frame.Continue=false);
            Dispatcher.PushFrame(frame);
        }
        void Capture(string label)
        {
            if(Environment.GetEnvironmentVariable("JARVIS_PREVIEW") is not string dest)return;
            var img=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);
            img.Render((Visual)window.Content);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(img));
            Directory.CreateDirectory(dest);
            using var file=File.Create(Path.Combine(dest,label+".png"));
            encoder.Save(file);
        }
        window.Show();
        Pump();
        Check(Find<TextBlock>("Connection").Text=="Ollama connected","Desktop opens and discovers local models");
        Check(window.CanReplacePreview,"Idle desktop can be replaced by a new preview");
        WindowGeometry[] displays=[new(0,0,1920,1040,false),new(-1920,0,0,1080,false)];
        var previous=new WindowGeometry(-1550,30,-350,880,false);
        Check(WindowGeometry.Choose(previous,displays)==previous,"A custom window position survives negative display coordinates");
        Check(WindowGeometry.Choose(previous with {Maximized=true},displays)==previous with {Maximized=true},
            "Maximized restores on the same display with its original normal bounds");
        var center=new WindowGeometry(300,66,1620,974,false);
        Check(WindowGeometry.Choose(null,displays)==center,"First launch defaults to the rightmost screen");
        Check(WindowGeometry.Choose(previous,[displays[0]])==center,"A disconnected monitor moves the window back into view");
        Check(WindowGeometry.Choose(previous with {Bottom=12},displays)==center,"Invalid saved bounds recover safely");
        Check(WindowGeometry.Capture(window) is {Right:>int.MinValue},"Windows can capture the live window placement");
        Find<TextBox>("Prompt").Text="Unsaved draft";
        Check(window.CanReplacePreview&&window.CaptureDraft().Text=="Unsaved draft","Preview restart captures unsent text");
        var pending=new RestartDraft(null,"Next request",null,LocalModel.Vision,false,new FolderAccess(dir,false,false));
        window.RestoreDraft(pending);
        Check(window.CaptureDraft()==pending,"Window restores text, model and pending folder for a new chat");
        window.RestoreDraft(new(null,"",null,LocalModel.Coder,false,null));
        Find<TextBox>("Prompt").Clear();
        Capture("welcome");
        var editor=new MemoryWindow(db){Owner=window,ShowActivated=false,ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-20000,Top=-20000};
        editor.Show();
        Pump();
        Check(!window.CanReplacePreview,"Preview replacement preserves an open editor");
        Check(editor.IsLoaded && editor.FindName("UserName") is TextBox,"Personal memory editor loads");
        if(Environment.GetEnvironmentVariable("JARVIS_PREVIEW") is string dest)
        {
            var bmp=new RenderTargetBitmap((int)editor.ActualWidth,(int)editor.ActualHeight,96,96,PixelFormats.Pbgra32);
            bmp.Render(editor);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using var file=File.Create(Path.Combine(dest,"profile.png"));
            encoder.Save(file);
        }
        editor.Close();
        FolderScreenTests(window,db,dir,Pump);
        FileFlowTest(dir,Pump,false);
        Find<TextBox>("Prompt").Text="/remember I work in C#.";
        Check(!Find<Button>("Ask").IsEnabled,"Memory commands disable Ask Codex");
        Click("Send");Pump();
        Check(db.ReadMemory().Facts.Contains("C#") && db.Conversations().Count==0 && fake.Calls==0,"Save a fact without a chat request");
        Find<TextBox>("Prompt").Text="Can you review the boundary condition in this C# method?";
        Click("Send"); Pump();
        Check(db.Conversations().Count==1 && Find<TextBox>("Prompt").Text=="" && fake.Calls==1,"Send from the WPF composer and persist a turn");
        Capture("chat");
        CheckAppearance(window,db,Pump);
        VoiceChecks(dir,Pump);
        OfficeChecks(dir,Pump);
        OfficeVoiceChecks(dir,Pump);
        PhraseChecks();
        CheckLivePhrases().GetAwaiter().GetResult();
        Click("NewButton");Pump();
        Check(Find<StackPanel>("Welcome").IsVisible,"New conversation");
        Find<ListBox>("Chats").SelectedIndex=0;
        Pump();
        Check(Find<StackPanel>("Messages").Children.Count==2,"Reopen saved chat");
        Click("NewButton"); Pump();
        var item=(ListBoxItem)Find<ListBox>("Chats").ItemContainerGenerator.ContainerFromIndex(0);
        var host=(Border)item.Template.FindName("Card",item);
        var contextMenu=host.ContextMenu;
        contextMenu.PlacementTarget=host;
        ((MenuItem)contextMenu.Items[1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(Find<TextBox>("Prompt").Text=="[[chat:1]] ","Right-click action inserts a reference from the clicked chat");
        Find<TextBox>("Prompt").AppendText("What was missing?");
        Check(!Find<Button>("Ask").IsEnabled,"Reference disables cloud handoff");
        Click("Send");Pump();
        Check(db.Conversations().Count==2&&db.History(2).Single().Stats.Contains("Referenced"),"Referenced reply and source label stored in new chat");
        Capture("linked");
        var browser=new ArchiveWindow(new ArchiveCatalog(dir),db){Owner=window,ShowActivated=false,ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-20000,Top=-20000};
        browser.Show();Pump();
        var list=(ListBox)browser.FindName("Results");
        Check(list.Items.Count==2&&((ArchiveEntry)list.SelectedItem).Reference=="[[chat:2]]","Archive shows recent chats with distinct IDs");
        if(Environment.GetEnvironmentVariable("JARVIS_PREVIEW") is string preview)
        {
            var image=new RenderTargetBitmap((int)browser.ActualWidth,(int)browser.ActualHeight,96,96,PixelFormats.Pbgra32);
            image.Render(browser);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            using var file=File.Create(Path.Combine(preview,"browser.png"));
            png.Save(file);
        }
        browser.Close();
        Find<TextBox>("Prompt").Text="[[chat:999999]] missing";
        Click("Send");Pump();
        Check(Find<TextBox>("Prompt").Text.Contains("missing")&&fake.Calls==2,"Missing chat preserves draft and sends no request");
        fake.Pause=true;
        Find<TextBox>("Prompt").Text="Keep this draft";
        Click("Send");Pump();
        Check(window.CanReplacePreview&&window.CaptureDraft().Text=="Keep this draft","Restart keeps the prompt during generation");
        Click("Send");
        for(int i=0;i<50&&Find<TextBox>("Prompt").IsReadOnly;i++){Thread.Sleep(10);Pump();}
        Check(!Find<TextBox>("Prompt").IsReadOnly && Find<TextBox>("Prompt").Text=="Keep this draft" &&
            db.History(db.Conversations()[0].Id).Count==1,"Stop keeps draft and excludes partial reply");
        window.Close();
        if(live)
        {
            var livePath=Path.Combine(dir,"live.db");
            using(var firstRun=new Library(livePath))
            {
                firstRun.SaveMemory(new("Morgan","I work with C#.","Keep answers short."));
                firstRun.Remember("My favorite color is teal.");
            }
            using var liveDb=new Library(livePath);
            window=new MainWindow(liveDb,new LocalModel(cpuOnly:referenceOnly)) {ShowActivated=false,ShowInTaskbar=false,
                WindowStartupLocation=WindowStartupLocation.Manual,Left=-20000,Top=-20000};
            window.Show();
            Pump();
            var until=DateTime.UtcNow.AddMinutes(5);
            if(!referenceOnly)
            {
            Find<TextBox>("Prompt").Text="Write a one-line C# expression-bodied method called Add that sums two integers. Return only the method.";
            Click("Send");
            until=DateTime.UtcNow.AddMinutes(5);
            while(Find<TextBox>("Prompt").IsReadOnly && DateTime.UtcNow<until){Thread.Sleep(25);Pump();}
            Pump();
            var saved=liveDb.Conversations();
            Check(saved.Count==1,"Live WPF to Ollama request saved");
            var turn=liveDb.History(saved.Single().Id).Single();
            Console.WriteLine(turn.Answer+" "+turn.Stats);
            Check(turn.Answer.Contains("Add") && turn.Answer.Contains('+'),"Live coding answer contains addition");
            Capture("live");
            Click("NewButton"); Pump();
            until=DateTime.UtcNow.AddMinutes(5);
            Find<TextBox>("Prompt").Text="Who are you? What is my name and favorite color? Answer in one sentence.";
            Click("Send");
            while(Find<TextBox>("Prompt").IsReadOnly && DateTime.UtcNow<until){Thread.Sleep(25);Pump();}
            Pump();
            var answer=liveDb.History(liveDb.Conversations().First().Id).Single().Answer;
            Console.WriteLine(answer);
            Check(new[]{"Jarvis","Morgan","teal"}.All(s=>answer.Contains(s,StringComparison.OrdinalIgnoreCase)),
                "Live fresh chat recalls assistant identity, name and fact after database reopen");
            Capture("memory");
            }
            until=DateTime.UtcNow.AddMinutes(5);
            var other=liveDb.Append(null,LocalModel.Coder,"The greenhouse project's codeword is MapleCircuit42.","I understand.",null,"");
            Click("NewButton"); Pump();
            if(referenceOnly)Find<RadioButton>("Vision").IsChecked=true;
            Find<TextBox>("Prompt").Text=$"[[chat:{other}]] What was the greenhouse project's codeword? Return only that codeword.";
            Click("Send");
            while(Find<TextBox>("Prompt").IsReadOnly && DateTime.UtcNow<until){Thread.Sleep(25);Pump();}
            Pump();
            Check(liveDb.Conversations().First().Id!=other,"New linked chat persisted via WPF");
            var referenceReply=liveDb.History(liveDb.Conversations().First().Id).Single();
            Check(referenceReply.Answer.Contains("MapleCircuit42")&&referenceReply.Stats.Contains("Referenced"),
                "Live local model answers from a different thread in a new chat");
            Console.WriteLine(referenceReply.Stats.Split('\n')[0]);
            Capture("crosschat");
            window.Close();
            if(referenceOnly)FileFlowTest(dir,Pump,true);
        }
        app.Shutdown();
        SynchronizationContext.SetSynchronizationContext(null);
    }
}
