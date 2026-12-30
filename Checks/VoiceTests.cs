using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Jarvis.Core;
using Jarvis.Desktop;

internal static partial class Program
{
    sealed class FakeSpeech:IDesktopSpeech
    {
        public bool None,Fail,HoldAudio,KeepOnStop;
        public bool FinishOnStop(DesktopOptions options)=>KeepOnStop;
        public string[] Recognizers()=>None?[]:["English (United States)","Second language"];
        public string[] Speakers()=>None?[]:["Windows voice","Second voice"];
        public int Listens;
        public List<string> Spoken=[];
        public bool Playing,Listening;
        public DesktopOptions? LastSettings;
        public IProgress<string>? Progress;
        public TaskCompletionSource<HeardSpeech> Result=new();
        public async Task<HeardSpeech> Listen(DesktopOptions settings,bool single,IProgress<string> progress,
            CancellationToken finish,CancellationToken cancel,IProgress<string>? status=null)
        {
            if(Fail)throw new IOException("No input");
            if(Playing||Listening)throw new InvalidOperationException("Two audio streams at once");
            Listens++;
            Listening=true;
            Progress=progress;
            Result=new(TaskCreationOptions.RunContinuationsAsynchronously);
            using var stop=finish.Register(()=>Result.TrySetResult(new("dictated words",0.9f)));
            try {return await Result.Task.WaitAsync(cancel);}
            finally {Listening=false;}
        }
        public async Task Speak(DesktopOptions settings,string text,CancellationToken cancel)
        {
            if(Fail)throw new IOException("No output");
            if(Listening||Playing)throw new InvalidOperationException("Overlapping speech");
            Spoken.Add(text);
            LastSettings=settings;
            Playing=true;
            try {if(HoldAudio)await Task.Delay(Timeout.Infinite,cancel);}
            finally {Playing=false;}
        }
    }

    static void VoiceChecks(string dir,Action pump)
    {
        using var db=new Library(Path.Combine(dir,"voice-checks.db"));
        var fake=new Fake();
        var audio=new FakeSpeech();
        var window=new MainWindow(db,new LocalModel(fake),audio){ShowActivated=false,ShowInTaskbar=false,
            WindowStartupLocation=WindowStartupLocation.Manual,Left=-20000,Top=-20000};
        window.Show();pump();
        T Get<T>(string name) where T:FrameworkElement=>(T)window.FindName(name);
        void Click(string name)
        {
            var b=Get<Button>(name);
            if(!b.IsEnabled)throw new Exception("Disabled button "+name);
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));pump();
        }
        void Wait(Func<bool> until)
        {
            var limit=DateTime.UtcNow.AddSeconds(4);
            while(!until()&&DateTime.UtcNow<limit){Thread.Sleep(10);pump();}
            if(!until())throw new Exception("Voice UI timeout "+Get<TextBlock>("AudioStatus").Text+" "+Get<TextBlock>("Notice").Text);
        }
        void Snapshot(Window target,string name)
        {
            if(Environment.GetEnvironmentVariable("JARVIS_PREVIEW") is not string dest)return;
            var image=new RenderTargetBitmap((int)target.ActualWidth,(int)target.ActualHeight,96,96,PixelFormats.Pbgra32);
            image.Render(target is SettingsWindow?target:(Visual)target.Content);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var stream=File.Create(Path.Combine(dest,name+".png"));
            encoder.Save(stream);
        }
        var prompt=Get<TextBox>("Prompt");
        bool Idle()=>!prompt.IsReadOnly&&!Get<Border>("AudioBar").IsVisible;
        Check(Get<Button>("SettingsButton").IsVisible&&Idle()&&audio.Listens==0,"Settings accessible and microphone off on startup");
        window.Width=window.MinWidth;pump();
        Snapshot(window,"narrow");
        var voiceButton=Get<Button>("VoiceButton");
        Check(voiceButton.TranslatePoint(new Point(voiceButton.ActualWidth,0),window).X<=window.ActualWidth,
            "Voice controls fit at minimum width");
        window.Width=1150;pump();
        prompt.Text="My draft";
        Click("VoiceButton");
        Check(audio.Listens==0&&prompt.Text=="My draft","Voice chat cannot automatically send existing text");
        Click("DictateButton");
        audio.Progress!.Report("partial words");pump();
        Check(prompt.Text=="My draft partial words"&&prompt.IsReadOnly&&!Get<Button>("Ask").IsEnabled,
            "Live partial dictation stays in the composer");
        Snapshot(window,"dictating");
        var late=audio.Progress;
        Click("FinishDictation");Wait(Idle);
        late.Report("late event");pump();
        Check(prompt.Text=="My draft dictated words"&&fake.Calls==0&&db.Conversations().Count==0,
            "Done preserves editable dictation without sending or saving and ignores late events");
        prompt.Clear();
        Click("VoiceButton");
        audio.Result.SetResult(new("uncertain question",0.5361f));Wait(Idle);
        Check(fake.Calls==0&&prompt.Text=="uncertain question","Uncertain speech waits for review");
        prompt.Clear();
        Click("VoiceButton");
        audio.Result.SetResult(new("/remember test",1));Wait(Idle);
        Check(fake.Calls==0&&db.ReadMemory().IsEmpty,"Voice cannot run a memory command");
        prompt.Clear();
        Click("VoiceButton");
        audio.Result.SetResult(new("",0));Wait(Idle);
        Check(fake.Calls==0&&prompt.Text=="","Silence ends voice chat without a model request");
        Click("VoiceButton");
        audio.Result.SetResult(new("Where is the issue",0.8f));
        Wait(()=>audio.Listening&&audio.Spoken.Count==1);
        Check(audio.Spoken.Single()=="The issue is a missing guard."&&fake.Calls==1&&db.Conversations().Count==1&&
            db.History(db.Conversations()[0].Id).Single().Prompt=="Where is the issue",
            "Voice chat sends one local turn, reads its response and returns to listening");
        Snapshot(window,"voicechat");
        audio.HoldAudio=true;
        audio.Result.SetResult(new("Continue",0.89f));Wait(()=>audio.Playing);
        Check(!audio.Listening&&fake.Calls==2&&db.History(db.Conversations()[0].Id).Count==2,
            "Second turn stays in the same chat and microphone is off during playback");
        Click("StopAudio");Wait(Idle);
        Check(!audio.Playing&&!audio.Listening,"End voice chat cancels playback without reopening the microphone");
        Click("VoiceButton");
        audio.Progress!.Report("words to keep");pump();
        Check(window.CaptureDraft().Text=="words to keep","A rebuild can preserve partial dictation");
        Click("StopAudio");Wait(Idle);
        Check(!audio.Listening&&fake.Calls==2&&prompt.Text=="words to keep","Stop while listening retains the draft");
        prompt.Clear();
        fake.Pause=true;
        Click("VoiceButton");
        audio.Result.SetResult(new("Paused",0.9f));Wait(()=>fake.Calls==3);
        Click("StopAudio");Wait(Idle);
        Check(prompt.Text=="Paused"&&db.History(db.Conversations()[0].Id).Count==2,
            "Ending voice during generation cancels the request and retains the prompt");
        fake.Pause=false;
        audio.HoldAudio=false;
        audio.Fail=true;
        Click("DictateButton");Wait(Idle);
        Check(prompt.Text=="Paused"&&Get<TextBlock>("Notice").Text.Contains("microphone"),
            "Missing microphone leaves text chat usable");
        audio.Fail=false;
        Click("Send");Wait(Idle);
        Check(audio.Spoken.Count==2&&fake.Calls==4,"Typed replies are silent by default");
        var last=(StackPanel)Get<StackPanel>("Messages").Children[^1];
        var read=last.Children.OfType<WrapPanel>().Single().Children.OfType<Button>().Single(b=>b.Content as string=="Read aloud");
        read.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));pump();
        Check(audio.Spoken.Count==3&&audio.Listens>0&&!audio.Listening,"Read aloud plays an existing reply without opening the microphone");
        audio.Fail=true;
        read.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));pump();
        Check(Idle()&&Get<TextBlock>("Notice").Text.Contains("output device"),"Output device errors are recoverable");
        audio.Fail=false;
        SettingsWindow Settings()=>new(db,audio){Owner=window,ShowInTaskbar=false,ShowActivated=false,
            WindowStartupLocation=WindowStartupLocation.Manual,Left=-20000,Top=-20000};
        var settings=Settings();
        T Control<T>(string name) where T:FrameworkElement=>(T)settings.FindName(name);
        void Tab(string name){Control<RadioButton>(name).IsChecked=true;pump();}
        audio.None=true;
        settings.Show();Tab("VoiceTab");
        Check(!Control<Button>("ListenSample").IsEnabled&&Control<TextBlock>("DeviceNotice").IsVisible,
            "Missing Windows speech packs are explained in settings");
        settings.Close();pump();
        audio.None=false;
        settings=Settings();
        settings.Show();Tab("VoiceTab");
        Snapshot(settings,"voice-settings");
        int callsBefore=fake.Calls;
        var test=Control<Button>("TestMic");
        test.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));pump();
        Check(audio.Listening&&!Control<Button>("ListenSample").IsEnabled,"Microphone test runs independently of playback");
        audio.Result.SetResult(new HeardSpeech("sample without a message",.9f));
        Wait(()=>!audio.Listening&&Control<TextBlock>("Heard").Text=="sample without a message");
        Check(fake.Calls==callsBefore&&db.Jobs(0).Count==0,"Test microphone shows the transcript without submission");
        test.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));pump();
        test.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Wait(()=>!audio.Listening);
        Check(Control<TextBlock>("Heard").Text=="","Stopping the microphone test clears the sample");
        Control<ComboBox>("Speaker").SelectedIndex=1;
        Control<ComboBox>("Recognizer").SelectedIndex=1;
        Control<CheckBox>("ReadReplies").IsChecked=true;
        ((RadioButton)Control<Panel>("Speeds").Children[3]).IsChecked=true;
        Control<Button>("ListenSample").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));pump();
        Check(audio.LastSettings?.Speaker=="Second voice"&&audio.LastSettings.Rate==2&&db.ReadOptions()==new DesktopOptions(),
            "Test voice previews unsaved settings");
        settings.Close();pump();
        Check(db.ReadOptions()==new DesktopOptions(),"Cancel discards voice changes");
        settings=Settings();
        settings.Loaded+=(_,_)=>{
            Control<RadioButton>("VoiceTab").IsChecked=true;
            Control<CheckBox>("ReadReplies").IsChecked=true;
            Control<ComboBox>("Speaker").SelectedIndex=1;
            Control<RadioButton>("PerformanceTab").IsChecked=true;
            Control<CheckBox>("MaxGpu").IsChecked=true;
            Control<Button>("SaveButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        settings.ShowDialog();pump();
        Check(db.ReadOptions() is {MaxGpu:true,ReadReplies:true,Speaker:"Second voice"},
            "Voice and performance choices persist together");
        window.Close();pump();
        using var reopened=new Library(Path.Combine(dir,"voice-checks.db"));
        window=new MainWindow(reopened,new LocalModel(new Fake()),audio){ShowActivated=false,ShowInTaskbar=false,
            WindowStartupLocation=WindowStartupLocation.Manual,Left=-20000,Top=-20000};
        window.Show();pump();
        prompt=Get<TextBox>("Prompt");
        prompt.Text="Test saved preference";
        int spoken=audio.Spoken.Count;
        Click("Send");Wait(Idle);
        Check(audio.Spoken.Count==spoken+1&&audio.LastSettings?.Speaker=="Second voice"&&window.CaptureDraft().MaxGpu,
            "Auto-read and performance preferences survive desktop restart");
        Click("DictateButton");
        window.Close();Wait(()=>!audio.Listening);
        Check(!audio.Listening,"Closing the app releases the microphone");
    }
}
