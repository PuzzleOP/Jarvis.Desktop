using System.IO;
using System.Windows;
using System.Windows.Controls;
using Jarvis.Core;
using Jarvis.Desktop;

internal static partial class Program
{
    static void OfficeVoiceChecks(string dir,Action pump)
    {
        using var db=new Library(Path.Combine(dir,"office-audio.db"));
        db.SaveSettings(db.ReadAppearance(),new DesktopOptions(Speaker:"Second voice",Rate:2));
        var engine=new Fake();
        var sound=new FakeSpeech();
        var w=new MainWindow(db,new LocalModel(engine),sound){ShowInTaskbar=false,ShowActivated=false,
            WindowStartupLocation=WindowStartupLocation.Manual,Top=-18000,Left=-18000};
        w.Show();pump();
        var chat=(TextBox)w.FindName("Prompt");
        chat.Text="Unrelated chat draft";
        void Open(){((Button)w.FindName("OfficeButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));pump();}
        Open();
        var view=((Grid)w.Content).Children.OfType<OfficeView>().Single();
        T Get<T>(string name) where T:FrameworkElement=>(T)view.FindName(name);
        void Press(string name)
        {
            var b=Get<Button>(name);
            if(!b.IsEnabled||!b.IsVisible)throw new Exception("Office audio action unavailable: "+name);
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));pump();
        }
        void Wait(Func<bool> until)
        {
            var untilTime=DateTime.UtcNow.AddSeconds(7);
            while(!until()&&DateTime.UtcNow<untilTime){Thread.Sleep(12);pump();}
            if(!until())throw new Exception("Voice office timeout "+Get<TextBlock>("Feedback").Text);
        }
        bool Idle()=>!Get<Border>("OfficeAudioBar").IsVisible&&!sound.Listening&&!sound.Playing;
        var field=Get<TextBox>("Goal");
        Check(Idle()&&Get<Button>("OfficeVoice").IsEnabled&&sound.Listens==0,"Office never activates the microphone on entry");
        field.Text="Draft";
        Press("OfficeVoice");
        Check(Idle()&&sound.Listens==0,"Voice cannot silently send an existing team draft");
        Press("OfficeDictate");
        var preview=sound.Progress!;
        preview.Report("partial");pump();
        Check(field.Text=="Draft partial"&&field.IsReadOnly&&!Get<Button>("Assign").IsEnabled&&
            !Get<ComboBox>("Scopes").IsEnabled,"Office dictation appends live text and locks sending and project changes");
        Check(w.CaptureDraft().Office?.Goal=="Draft partial","Preview handoff preserves partial office dictation");
        Press("FinishOfficeDictation");Wait(Idle);
        preview.Report("late event");pump();
        Check(field.Text=="Draft dictated words"&&!field.IsReadOnly&&engine.Calls==0&&db.Jobs(0).Count==0,
            "Done keeps editable speech without submitting or accepting late events");
        foreach(string value in new[]{"unclear brief","/remember this","[[file:example.txt]]",new string('t',3001)})
        {
            field.Clear();Press("OfficeVoice");
            sound.Result.SetResult(new(value,value=="unclear brief"?.1f:.98f));Wait(Idle);
            Check(field.Text==value&&engine.Calls==0,"Uncertain speech, commands, file references and long input require review");
        }
        field.Clear();Press("OfficeVoice");
        sound.Result.SetResult(new("",0));Wait(Idle);
        Check(engine.Calls==0&&field.Text=="","Office silence ends listening without a task");
        sound.KeepOnStop=true;
        Press("OfficeVoice");Press("EndOfficeAudio");Wait(Idle);
        Check(field.Text=="dictated words"&&engine.Calls==0,"Ending speech flushes buffered words without submitting");
        field.Clear();
        Press("OfficeDictate");view.FinishOrEndAudio();Wait(Idle);
        Check(field.Text=="dictated words"&&engine.Calls==0,"Losing focus finishes office dictation without sending");
        field.Clear();sound.KeepOnStop=false;
        Get<CheckBox>("Hold").IsChecked=true;
        engine.PlanResponse="""
          {"plan":"Check two ideas.","tickets":[{"owner":"Iris","title":"Generate options","outcome":"Two names","after":0}]}
          """;
        Press("OfficeVoice");
        sound.Result.SetResult(new("Name a cat",.98f));Wait(Idle);
        Check(db.Jobs(0).Single().State==JobState.Planned&&engine.Calls==1&&Get<Button>("LaunchPlan").IsVisible&&
            sound.Spoken.Single().Contains("Check two ideas"),"Spoken Atlas brief respects manual review and reads the plan once");
        Get<CheckBox>("Hold").IsChecked=false;
        Press("OfficeVoice");
        sound.Result.SetResult(new("Name a kitten",.91f));
        Wait(()=>sound.Spoken.Count==2&&sound.Listening);
        Check(db.Jobs(0)[0].State==JobState.Done&&engine.Calls==4&&sound.LastSettings is {Speaker:"Second voice",Rate:2}
            &&sound.Spoken[1]=="The issue is a missing guard.","Voice delegates, speaks the recap in the selected voice and listens again");
        sound.HoldAudio=true;
        sound.Result.SetResult(new("What about a puppy",.88f));Wait(()=>sound.Playing);
        Check(!sound.Listening&&db.Jobs(0)[0].Context.Contains("missing guard")&&db.Jobs(0)[0].Context.Contains("Name a kitten"),
            "The next spoken brief includes the previous outcome without microphone feedback");
        Press("EndOfficeAudio");Wait(Idle);sound.HoldAudio=false;
        Check(db.Conversations().Count==0&&chat.Text=="Unrelated chat draft","Office voice stays out of personal chat");
        Get<CheckBox>("UseLead").IsChecked=false;
        foreach(var button in Get<Panel>("Roster").Children.OfType<Button>().Take(4).ToArray())
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        engine.Pause=true;
        Press("OfficeVoice");
        sound.Result.SetResult(new("A quick idea",.96f));Wait(()=>engine.Calls==8);
        Check(!sound.Listening&&view.Busy&&db.Jobs(0)[0].Crew==16,"Direct voice honors selected teammates and pauses while waiting");
        Press("EndOfficeAudio");Wait(Idle);
        Check(view.Busy&&Get<Button>("CancelActive").IsVisible,"End voice leaves submitted work under its own stop control");
        Press("CancelActive");Wait(()=>!view.Busy);
        Check(db.Jobs(0)[0].State==JobState.Stopped,"Stop cancels a spoken assignment without reopening audio");
        engine.Pause=false;
        Press("OfficeDictate");sound.Progress!.Report("keep this");pump();
        Press("GoBack");Wait(()=>!sound.Listening);
        Open();
        Check(Idle()&&field.Text=="keep this","Returning to chat releases the office microphone and retains unsent words");
        field.Clear();sound.Fail=true;Press("OfficeDictate");Wait(Idle);
        Check(Get<TextBlock>("Feedback").Text.Contains("microphone")&&!field.IsReadOnly,"Office voice failure leaves typing available");
        sound.Fail=false;
        Press("OfficeDictate");w.Close();Wait(()=>!sound.Listening);
        Check(!sound.Listening&&!sound.Playing,"Closing the window stops office audio");
    }
}
