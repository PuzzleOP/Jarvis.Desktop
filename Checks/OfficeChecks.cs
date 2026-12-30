using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Jarvis.Core;
using Jarvis.Desktop;

internal static partial class Program
{
    static void OfficeChecks(string dir,Action pump)
    {
        using var db=new Library(Path.Combine(dir,"room.db"));
        var fake=new Fake();
        var w=new MainWindow(db,new LocalModel(fake)){ShowInTaskbar=false,ShowActivated=false,Width=1320,Height=880,
            WindowStartupLocation=WindowStartupLocation.Manual,Left=-20000,Top=-20000};
        void Screenshot(string label)
        {
            if(Environment.GetEnvironmentVariable("JARVIS_PREVIEW") is not string dest)return;
            var image=new RenderTargetBitmap((int)w.ActualWidth,(int)w.ActualHeight,96,96,PixelFormats.Pbgra32);
            image.Render((Visual)w.Content);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var stream=File.Create(Path.Combine(dest,label+".png"));encoder.Save(stream);
        }
        void Click(Button b)
        {
            if(!b.IsEnabled)throw new Exception("Office button disabled: "+b.Name);
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));pump();
        }
        w.Show();pump();
        var original=(TextBox)w.FindName("Prompt");
        original.Text="Keep this in chat";
        var open=(Button)w.FindName("OfficeButton");
        Click(open);
        var room=((Grid)w.Content).Children.OfType<OfficeView>().Single();
        T Get<T>(string name) where T:FrameworkElement=>(T)room.FindName(name);
        void Press(string name)=>Click(Get<Button>(name));
        void Wait(Func<bool> until)
        {
            var limit=DateTime.UtcNow.AddSeconds(6);
            while(!until()&&DateTime.UtcNow<limit){Thread.Sleep(15);pump();}
            if(!until())throw new Exception("Agent UI timeout: "+Get<TextBlock>("Feedback").Text);
        }
        var goal=Get<TextBox>("Goal");
        Check(room.IsVisible&&Get<System.Windows.Controls.Primitives.UniformGrid>("Roster").Children.Count==4&&fake.Calls==0,"Four office teammates start idle");
        Check(!Get<Button>("LinkFile").IsEnabled&&!Get<Button>("TestButton").IsEnabled,"No project starts without file or test access");
        Screenshot("office");
        Press("Tour");Screenshot("demo");
        WaitForDemo();
        void WaitForDemo(){Wait(()=>Get<StackPanel>("Feed").Children.Count>=2);Thread.Sleep(460);pump();Screenshot("demo-talk");}
        Check(!Get<Button>("Assign").IsEnabled&&db.Jobs(0).Count==0&&fake.Calls==0,"Scripted tour stays out of real task state");
        Press("Tour");
        w.Width=w.MinWidth;w.Height=w.MinHeight;pump();Screenshot("office-small");
        Check(Get<Button>("Assign").IsVisible&&Get<PixelOffice>("Scene").ActualHeight>130,"Office controls fit at minimum size");
        w.Width=1320;w.Height=880;pump();
        goal.Text="Check the sample";
        Press("Assign");Wait(()=>!room.Busy);
        var first=db.Jobs(0).Single();
        Check(first.State==JobState.Done&&first.Messages.Count==5&&fake.Calls==4,"One assignment runs all four roles and logs every handoff");
        Check(first.Messages[1].From=="Pip"&&first.Messages[1].To=="Byte"&&first.Messages[^1].To=="You"&&
            fake.Body!.Contains("missing guard"),"The reviewer receives earlier agent output");
        Check(Get<StackPanel>("Feed").Children.Count==5&&db.Conversations().Count==0,"Team channel is separate from personal conversations");
        Screenshot("handoff");
        Get<CheckBox>("Parallel").IsChecked=true;
        fake.Pause=true;
        goal.Text="Run both";Press("Assign");Wait(()=>fake.Calls==6);
        Check(Get<PixelOffice>("Scene").States.Count(v=>v=="Working")==2,"Parallel start shows two active desks");
        goal.Text="Next task";Press("Assign");
        Check(db.Jobs(0)[0].State==JobState.Queued,"Queued job persists while another runs");
        Screenshot("office-busy");
        Press("CancelActive");Wait(()=>!room.Busy);
        Check(db.Jobs(0)[1].State==JobState.Stopped&&db.Jobs(0)[0].State==JobState.Queued,"Cancel pauses the remaining queue");
        fake.Pause=false;Press("ResumeQueue");Wait(()=>!room.Busy);
        Check(db.Jobs(0)[0].State==JobState.Done&&fake.Calls==10,"Resume completes the next assignment");
        goal.Text="Keep this draft";Press("GoBack");
        Check(original.Text=="Keep this in chat"&&w.CaptureDraft().Office?.Goal=="Keep this draft","Chat and office drafts stay separate");
        Click(open);Check(goal.Text=="Keep this draft","Office draft reopens");
        var scope=db.SaveProject("Office sample",new FolderAccess(dir,true,false));
        var id=scope.ProjectId!.Value;
        var path=Path.Combine(dir,"edit-office.txt");
        File.WriteAllText(path,"before");
        var edit=OfficeTeam.New(id,"Change the sample",2,false,"edit-office.txt");
        edit.Original=File.ReadAllBytes(path);edit.Proposal="after";edit.State=JobState.Done;
        edit.Say("Byte","You","A sample revision");
        db.StoreJob(edit);
        var pending=OfficeTeam.New(id,"An interrupted assignment",4,false);
        pending.State=JobState.Working;db.StoreJob(pending);
        Press("GoBack");Click(open);
        Get<ComboBox>("Scopes").SelectedIndex=1;pump();
        Check(db.Jobs(id)[0].State==JobState.Interrupted&&fake.Calls==10,"Interrupted jobs wait for manual retry");
        Check(goal.Text==""&&!Get<Button>("TestButton").IsEnabled&&Get<Button>("EditTarget").IsEnabled,
            "Project switch isolates drafts and restricts tests on picked-only folders");
        Get<RadioButton>("TasksTab").IsChecked=true;pump();
        Screenshot("office-tasks");
        void Review(string action,bool accept)
        {
            var card=Get<StackPanel>("Cards").Children.OfType<Border>().Select(b=>(StackPanel)b.Child);
            var control=card.SelectMany(c=>c.Children.OfType<WrapPanel>()).SelectMany(c=>c.Children.OfType<Button>())
                .Single(b=>b.Content as string==action);
            bool opened=false;
            w.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,()=>{
                var review=w.OwnedWindows.OfType<Window>().Single();
                opened=true;
                var content=(DockPanel)review.Content;
                var diff=content.Children.OfType<TextBox>().Single().Text;
                var buttons=content.Children.OfType<StackPanel>().Single().Children.OfType<Button>();
                if(accept&&diff.Contains("before")&&diff.Contains("after"))
                    buttons.Last().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if(review.IsVisible)review.Close();
            });
            Click(control);
            Check(opened,"Review opens before "+action);
        }
        Review("Review edit",false);
        Check(File.ReadAllText(path)=="before","Closing review leaves the file unchanged");
        Review("Review edit",true);
        Check(File.ReadAllText(path)=="after"&&db.Jobs(id).Last().Applied!=null,"Approved change saves rollback state");
        Review("Roll back",true);
        Check(File.ReadAllText(path)=="before"&&db.Jobs(id).Last().Applied==null,"Rollback restores the selected file");
        w.Close();pump();
    }
}
