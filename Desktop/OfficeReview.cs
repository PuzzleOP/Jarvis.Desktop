using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Jarvis.Core;

namespace Jarvis.Desktop;

public partial class OfficeView
{
    void ReviewChange(OfficeJob job)
    {
        if(Busy||job.Original==null||job.Proposal==""||scope!=job.Scope||job.State!=JobState.Done)return;
        try
        {
            bool undo=job.Applied!=null;
            var before=job.Applied??job.Original;
            var after=undo?job.Original:ProjectFiles.Revision(job.Original,job.Proposal);
            string diff=ProjectFiles.Diff(ProjectFiles.OfficeText(before),ProjectFiles.OfficeText(after));
            if(before.SequenceEqual(after)){Hint("The proposed text is identical. Nothing to apply.");return;}
            var review=new Window{Style=(Style)FindResource(typeof(Window)),Title=undo?"Review rollback":"Review edit",Owner=Window.GetWindow(this),
                WindowStartupLocation=WindowStartupLocation.CenterOwner,Width=820,Height=630,MinHeight=360,MinWidth=520,ShowInTaskbar=false};
            var panel=new DockPanel{Margin=new Thickness(20)};
            var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,10,0,0)};
            var approve=new Button{Content=undo?"Restore original":"Apply edit",Style=(Style)FindResource("Primary"),Margin=new Thickness(8,0,0,0)};
            approve.Click+=(_,_)=>review.DialogResult=true;
            row.Children.Add(new Button{Content="Cancel",IsCancel=true});row.Children.Add(approve);
            DockPanel.SetDock(row,Dock.Bottom);panel.Children.Add(row);
            var file=Line(grant?.Label+"  /  "+job.Target,true,"Ink",16);DockPanel.SetDock(file,Dock.Top);panel.Children.Add(file);
            var help=Line("−  Removed lines     +  Added lines     ·     Review the complete change before writing.",false,"Muted");
            DockPanel.SetDock(help,Dock.Top);panel.Children.Add(help);
            var text=new TextBox{Text=diff,IsReadOnly=true,Style=(Style)FindResource("Edit"),TextWrapping=TextWrapping.NoWrap,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                FontFamily=new FontFamily("Cascadia Mono, Consolas")};
            panel.Children.Add(text);review.Content=panel;
            if(review.ShowDialog()!=true)return;
            var folder=db.OfficeFolder(job.Scope);
            ProjectFiles.ReplaceReviewed(folder,job.Target,before,after);
            job.Applied=undo?null:after;
            string result=(undo?"Restored ":"Applied reviewed edit to ")+job.Target;
            job.Say("You","Office",result);
            db.StoreJob(job);
            Hint(result);RefreshBoard();
        }
        catch(Exception ex){Hint(ex.Message);}
    }

    async void ReviewTests(object sender,RoutedEventArgs e)
    {
        if(Busy||demo!=null||paused||grant is not {Create:true,Automatic:true})return;
        var root=grant.Root;
        string summary=OfficeTests.Command+"\n\n"+root+"\n\nThis runs project code with your Windows account permissions. It can change files outside the folder and access the network. Only run tests in trusted projects. Output is stored in the local task log.";
        if(MessageBox.Show(Window.GetWindow(this),summary,"Run tests once?",MessageBoxButton.YesNo,
            MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        using var cancel=new CancellationTokenSource();
        var job=new OfficeJob{Goal=OfficeTests.Command,Scope=scope,IsTest=true,Crew=4,State=JobState.Working};
        job.Say("You","Kit",OfficeTests.Command);
        db.StoreJob(job);jobs.Insert(0,job);
        stop=cancel;current=job;focus=null;LogTab.IsChecked=true;Scene.States[2]="Testing";RefreshBoard();
        try
        {
            var result=await OfficeTests.Run(db.OfficeFolder(scope),cancel.Token);
            if(closed)return;
            cancel.Token.ThrowIfCancellationRequested();
            job.Say("Kit","You","Test process exit "+result.Exit+"\n"+result.Log);
            job.State=result.Exit==0?JobState.Done:JobState.Failed;
        }
        catch(Exception ex)
        {
            job.Error=cancel.IsCancellationRequested?"Test run stopped.":ex.Message;
            job.State=cancel.IsCancellationRequested?JobState.Stopped:JobState.Failed;
        }
        finally
        {
            if(!closed)db.StoreJob(job);
            FinishRun();
        }
        if(!closed&&job.State==JobState.Done&&paused){paused=false;Drain();}
    }
}
