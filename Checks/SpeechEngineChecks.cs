using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Jarvis.Core;
using Jarvis.Desktop;

internal static partial class Program
{
    static int VoiceRoundTrip(bool office=false)
    {
        using var input=new MemoryStream();
        using var output=new MemoryStream();
        using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var render=new WindowsSpeech(testOutput:input);
        var settings=new DesktopOptions(render.Recognizers().First(s=>s!=LocalTranscription.Name&&s.Contains("English")),
            render.Speakers().First(s=>s.Contains("David")));
        render.Speak(settings,"Tell me the answer to two plus two",limit.Token).GetAwaiter().GetResult();
        input.Position=0;
        var app=new App{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.InitializeComponent();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var temp=Directory.CreateTempSubdirectory("Jarvis-Speech-");
        try {return Run(temp.FullName);}
        finally
        {
            foreach(var file in temp.GetFiles())file.Delete();
            temp.Delete();
        }

        int Run(string dir)
        {
            using var db=new Library(Path.Combine(dir,"check.db"));
            db.SaveSettings(new(),settings);
            var speech=new WindowsSpeech(testInput:input,testOutput:output);
            var window=new MainWindow(db,new LocalModel(cpuOnly:true),speech){ShowActivated=false,ShowInTaskbar=false,
                WindowStartupLocation=WindowStartupLocation.Manual,Left=-20000,Top=-20000};
            void Pump()
            {
                var frame=new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,()=>frame.Continue=false);
                Dispatcher.PushFrame(frame);
            }
            try
            {
                window.Show();Pump();
                if(office)
                {
                    ((Button)window.FindName("OfficeButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Pump();
                    var room=((Grid)window.Content).Children.OfType<OfficeView>().Single();
                    T Find<T>(string name) where T:FrameworkElement=>(T)room.FindName(name);
                    Find<ComboBox>("ModelPicker").SelectedIndex=1;
                    Find<CheckBox>("UseLead").IsChecked=false;
                    foreach(var button in Find<Panel>("Roster").Children.OfType<Button>().Where((_,i)=>i!=1).ToArray())
                        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Find<Button>("OfficeVoice").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    while(!limit.IsCancellationRequested&&Find<TextBox>("Goal").IsReadOnly&&output.Length==0)
                    {Thread.Sleep(20);Pump();}
                    var job=db.Jobs(0).Single();
                    Check(job.Crew==2&&job.Model==LocalModel.Vision&&job.State==JobState.Done,
                        "Office speech reached the selected local teammate");
                    Check(job.Goal.Contains("two plus two",StringComparison.OrdinalIgnoreCase)||job.Goal.Contains("2 + 2"),
                        "Office speech recognized the spoken math question");
                    var answer=job.Messages.Last().Text;
                    Check(answer.Contains('4')||answer.Contains("four",StringComparison.OrdinalIgnoreCase),
                        "The teammate answered the spoken question correctly");
                    while(!limit.IsCancellationRequested&&Find<TextBlock>("OfficeAudioStatus").Text.StartsWith("Speaking")&&
                        Find<TextBox>("Goal").IsReadOnly)
                    {Thread.Sleep(25);Pump();}
                    room.StopOfficeAudio();Pump();
                    Check(output.Length>5000&&db.Conversations().Count==0,
                        "Office answer became speech without creating a personal conversation");
                    return 0;
                }
                ((RadioButton)window.FindName("Vision")).IsChecked=true;
                ((Button)window.FindName("VoiceButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var prompt=(TextBox)window.FindName("Prompt");
                while(!limit.IsCancellationRequested&&prompt.IsReadOnly&&output.Length==0)
                {
                    Thread.Sleep(20);Pump();
                }
                Check(db.Conversations().Count==1,"A synthetic voice question reached local Ollama");
                var turn=db.History(db.Conversations().Single().Id).Single();
                Check(turn.Prompt.Contains("two plus two",StringComparison.OrdinalIgnoreCase)||
                    turn.Prompt.Contains("2 + 2"),"The spoken math question survived recognition");
                Check(turn.Model==LocalModel.Vision&&
                    (turn.Answer.Contains('4')||turn.Answer.Contains("four",StringComparison.OrdinalIgnoreCase)),
                    "Local voice answer contains the correct sum");
                while(!limit.IsCancellationRequested&&prompt.IsReadOnly&&
                    ((TextBlock)window.FindName("AudioStatus")).Text.StartsWith("Speaking"))
                {Thread.Sleep(25);Pump();}
                Check(output.Length>5000,"The local model reply became speech in memory");
                return 0;
            }
            finally {window.Close();Pump();}
        }
    }

    // Optional speech integration check. Never capture a microphone or play a sound.
    static async Task<int> CheckSpeechEngine()
    {
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(45));
        using var wave=new MemoryStream();
        var speech=new WindowsSpeech(testInput:wave,testOutput:wave);
        var voice=speech.Speakers().First(v=>v.Contains("David",StringComparison.OrdinalIgnoreCase));
        var language=speech.Recognizers().First(v=>v!=LocalTranscription.Name&&v.Contains("English",StringComparison.OrdinalIgnoreCase));
        var settings=new DesktopOptions(language,voice);
        await speech.Speak(settings,"Can you help me write some code",limit.Token);
        Check(wave.Length>5000,"Built-in voice rendered a sentence in memory");
        foreach(bool single in new[]{true,false})
        {
            wave.Position=0;
            var result=await speech.Listen(settings,single,new Progress<string>(),CancellationToken.None,limit.Token);
            Console.WriteLine($"Synthetic phrase heard as '{result.Text}' with confidence {result.Confidence:F2}");
            Check(result.Text.Contains("write some code",StringComparison.OrdinalIgnoreCase)&&
                (!single||SpeechText.CanSend(result.Text,result.Confidence)),
                single?"Local voice turn recognized":"Local continuous dictation recognized");
        }
        return 0;
    }
}
