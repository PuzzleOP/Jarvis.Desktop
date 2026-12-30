using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Jarvis.Core;
using Microsoft.Win32;

namespace Jarvis.Desktop;

public partial class OfficeView:UserControl
{
    readonly Library db;
    readonly OfficeRunner runner;
    readonly Func<int> layers;
    readonly DispatcherTimer tourClock=new(){Interval=TimeSpan.FromSeconds(2.7)};
    readonly Button[] choices=new Button[OfficeTeam.Lead];
    readonly Dictionary<int,string> streams=[];
    readonly Dictionary<long,OfficeDraft> drafts=[];
    List<FolderAccess> scopes=[];
    List<OfficeJob> jobs=[];
    FolderAccess? grant;
    long scope;
    bool loaded,changing,closed,paused;
    int team=OfficeTeam.Workers;
    bool Delegating=>UseLead.IsChecked==true;
    string target="",context="";
    CancellationTokenSource? stop;
    OfficeJob? current,focus,demo;
    int beat;
    public bool Busy=>stop!=null;
    public event Action? Leave,Changed;
    public OfficeView(Library library,LocalModel local,Func<int> gpu,IDesktopSpeech speech,Func<DesktopOptions> settings)
    {
        db=library;runner=new(library,local);layers=gpu;voice=speech;voiceOptions=settings;
        InitializeComponent();
        Scene.Pick+=Pick;
        for(int i=0;i<OfficeTeam.Lead;i++)
        {
            int index=i;
            var button=new Button{Margin=new Thickness(0,0,7,0),Padding=new Thickness(3,6,3,6),BorderThickness=new Thickness(1)};
            button.Click+=(_,_)=>Pick(index);
            var agent=OfficeTeam.Members[i];
            button.ToolTip=agent.Focus;
            System.Windows.Automation.AutomationProperties.SetName(button,agent.Name+" "+agent.Role);
            choices[i]=button;
            Roster.Children.Add(button);
        }
        tourClock.Tick+=(_,_)=>DemoStep();
        progressClock.Tick+=(_,_)=>RefreshProgress();
    }
    string Model=>ModelPicker.SelectedIndex==1?LocalModel.Vision:LocalModel.Coder;
    public OfficeDraft Capture()=>new(scope,Goal.Text,team,Parallel.IsChecked==true,target,context,Instructions.Text,Memory.Text,IsVisible,Model,Delegating,Hold.IsChecked==true,BoardSwitch.IsChecked==true,1);
    public void Open(long? initial,OfficeDraft? restore=null)
    {
        if(restore!=null)drafts[restore.Scope]=restore;
        if(!loaded||!Busy)
        {
            if(loaded)drafts[scope]=Capture();
            Reload(restore?.Scope??(loaded?scope:initial??0));
        }
        if(restore?.Visible==false){Leave?.Invoke();return;}
        Goal.Focus();
    }
    void Reload(long wanted)
    {
        changing=true;
        scopes=db.Projects();
        Scopes.ItemsSource=new[]{"No folder · Local only"}.Concat(scopes.Select(p=>p.Label)).ToArray();
        Scopes.SelectedIndex=scopes.FindIndex(p=>p.ProjectId==wanted)+1;
        changing=false;
        LoadScope();
    }
    void ScopeChanged(object sender,SelectionChangedEventArgs e)
    {
        if(changing||!loaded||Scopes.SelectedIndex<0)return;
        drafts[scope]=Capture();
        LoadScope();
    }
    void LoadScope()
    {
        grant=Scopes.SelectedIndex>0?scopes[Scopes.SelectedIndex-1]:null;
        scope=grant?.ProjectId??0;
        loaded=true;
        focus=null;
        jobs=db.Jobs(scope);
        foreach(var job in jobs.Where(j=>j.State==JobState.Working))
        {
            foreach(var ticket in job.Tickets.Where(t=>t.State==JobState.Working))ticket.State=JobState.Interrupted;
            job.State=JobState.Interrupted;job.Error="Interrupted before completion. Retry to start again.";
            db.StoreJob(job);
        }
        paused=jobs.Any(j=>j.State==JobState.Queued);
        var saved=db.ReadOfficeNote(scope);
        drafts.TryGetValue(scope,out var draft);
        Instructions.Text=draft?.Instructions??saved.Instructions;
        Memory.Text=draft?.Memory??saved.Memory;
        ModelPicker.SelectedIndex=draft?.Model==LocalModel.Vision?1:0;
        team=draft is {Version:0,Team:15}?OfficeTeam.Workers:draft?.Team??OfficeTeam.Workers;Parallel.IsChecked=draft?.Parallel??false;
        UseLead.IsChecked=draft?.Delegate??true;Hold.IsChecked=draft?.ReviewFirst??false;
        selectedPlan=null;
        if(draft?.Board==true)BoardSwitch.IsChecked=true;
        else RoomSwitch.IsChecked=true;
        target=draft?.Target??"";context=draft?.Context??"";
        Goal.Text=draft?.Goal??"";
        ScopeInfo.Text=grant==null?"LOCAL  /  No folder access":grant.Label+"  /  "+(grant.Automatic?"Folder search":"Picked files only")+"  /  Local";
        ScopeInfo.ToolTip=grant?.Root;
        AccessDetail.Text=grant==null?"No folder. Only your task, saved notes and linked replies are shared. Use Projects to select a saved folder.":
            grant.Root+"\n"+(grant.Automatic?"Automatic file search":"Explicit file picks only")+"\n"+
            (grant.Create?"New files and edits require approval.":"Read only.")+
            (grant.Automatic&&grant.Create?"":"\nTests require a writable project with automatic reading.");
        Scopes.ToolTip=grant?.Root;
        Array.Fill(Scene.States,"Idle");Scene.ClearMail();
        if(paused)TasksTab.IsChecked=true;
        else LogTab.IsChecked=true;
        Hint();RefreshBoard();
    }
    void ManageProjects(object sender,RoutedEventArgs e)
    {
        drafts[scope]=Capture();
        var picker=new FolderWindow(db,grant,true){Owner=Window.GetWindow(this)};
        var applied=picker.ShowDialog()==true;
        Reload(applied?picker.Selection?.ProjectId??0:scope);
        if(applied&&picker.Selection is {ProjectId:null})Hint("Use a saved project for the office. Chat-only access stays in chat.");
    }
    void StoreNotes(object sender,RoutedEventArgs e)
    {
        db.SaveOfficeNote(scope,new(Instructions.Text,Memory.Text));Hint("Saved for this project.");
    }
    void Back(object sender,RoutedEventArgs e)
    {
        StopOfficeAudio();
        if(demo!=null)EndDemo();
        Leave?.Invoke();
    }
    public void Shutdown()
    {
        closed=true;StopOfficeAudio();tourClock.Stop();progressClock.Stop();
        if(current!=null)foreach(int index in streams.Keys)
            current.KeepDraft(OfficeTeam.Members[index].Name,Destination(current,index));
        if(current!=null){current.State=JobState.Interrupted;current.Error="App closed. Retry to run again.";db.StoreJob(current);}
        stop?.Cancel();
    }
    void Tab(object sender,RoutedEventArgs e)
    {
        if(LogPage==null)return;
        LogPage.Visibility=sender==LogTab?Visibility.Visible:Visibility.Collapsed;
        TasksPage.Visibility=sender==TasksTab?Visibility.Visible:Visibility.Collapsed;
        NotesPage.Visibility=sender==NotesTab?Visibility.Visible:Visibility.Collapsed;
    }
    void Pick(int index)
    {
        if(demo!=null||InVoice)return;
        if(index==OfficeTeam.Lead){UseLead.IsChecked=!Delegating;return;}
        if(index==1&&target!=""){Hint("Byte is required for an edit. Clear the target first.");return;}
        team^=1<<index;
        RefreshCrew();
    }
    void RefreshCrew()
    {
        Scene.Selected=demo==null?team|(Delegating?32:0):63;
        Scene.InvalidateVisual();
        for(int i=0;i<OfficeTeam.Lead;i++)
        {
            var a=OfficeTeam.Members[i];
            bool selected=(Scene.Selected&(1<<i))!=0;
            var button=choices[i];
            var hue=Theme.Brush(a.Color.TrimStart('#'));
            button.SetResourceReference(BackgroundProperty,selected?"Surface":"Canvas");
            if(selected)button.BorderBrush=hue;
            else button.SetResourceReference(BorderBrushProperty,"Line");
            var panel=new StackPanel();
            var line=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
            line.Children.Add(new Border{Width=8,Height=8,CornerRadius=new CornerRadius(2),Background=selected?hue:Brushes.Gray,Margin=new Thickness(0,0,6,0)});
            line.Children.Add(new TextBlock{Text=a.Name,FontWeight=FontWeights.SemiBold});
            panel.Children.Add(line);
            panel.Children.Add(new TextBlock{Text=a.Role,FontSize=11,HorizontalAlignment=HorizontalAlignment.Center,FontWeight=FontWeights.Normal});
            button.Content=panel;button.Opacity=selected?1:.56;
        }
        Parallel.Visibility=Delegating?Visibility.Collapsed:Visibility.Visible;
        Hold.Visibility=Delegating?Visibility.Visible:Visibility.Collapsed;
        Hold.IsEnabled=UseLead.IsEnabled=demo==null&&!InVoice;
        Parallel.IsEnabled=demo==null&&!InVoice&&(team&3)==3;
        TaskHint.Text=Delegating?"Tell Atlas what you want to achieve…":"Give the selected teammates a task…";
        UpdateAssign();
    }
    void Typed(object sender,TextChangedEventArgs e){if(Assign!=null)UpdateAssign();}
    void UpdateAssign()
    {
        TaskHint.Visibility=Goal.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        Assign.IsEnabled=demo==null&&!InVoice&&team>0&&!string.IsNullOrWhiteSpace(Goal.Text);
        Assign.Content=Busy||paused?"Queue   ↑":Delegating?"Send to Atlas   ↑":"Assign   ↑";
    }
    void KeyPressed(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.Control&&Assign.IsEnabled)
        {e.Handled=true;Enqueue(sender,e);}
    }
    void Hint(string? value=null)
    {
        var links=new[]{target.Length>0?"Edit · "+target:"",context.Length>0?"Previous reply attached":""}.Where(v=>v!="");
        ClearLinks.Visibility=links.Any()&&demo==null?Visibility.Visible:Visibility.Collapsed;
        Feedback.Text=value??(links.Any()?string.Join("  ·  ",links):paused?"Saved tasks are paused. Resume in Tasks.":Delegating?"Atlas can assign tickets to the selected teammates.":"Click a desk to include or exclude a teammate.");
        Feedback.ToolTip=Feedback.Text;
    }
    void DropLinks(object sender,RoutedEventArgs e){target=context="";Hint();}
    void PickEdit(object sender,RoutedEventArgs e)=>Choose(true);
    void PickFiles(object sender,RoutedEventArgs e)=>Choose(false);
    void Choose(bool edit)
    {
        if(grant==null)return;
        try
        {
            var picker=new OpenFileDialog{InitialDirectory=grant.Root,Multiselect=!edit,Title=edit?"Choose a small UTF-8 file for review":"Choose up to four project files"};
            if(picker.ShowDialog(Window.GetWindow(this))!=true)return;
            if(picker.FileNames.Length>4)throw new ArgumentException("Pick up to four files.");
            var paths=picker.FileNames.Select(name=>Path.GetRelativePath(grant.Root,name)).ToArray();
            foreach(var path in paths)ProjectFiles.Resolve(grant.Root,path);
            if(edit)
            {
                ProjectFiles.ReadTarget(grant,paths[0]);
                target=paths[0];team|=2;RefreshCrew();
            }
            else Goal.Text=string.Join(" ",paths.Select(p=>"[[file:"+p+"]]"))+" "+Goal.Text;
            Hint();Goal.Focus();Goal.CaretIndex=Goal.Text.Length;
        }
        catch(Exception ex){Hint(ex.Message);}
    }
    void Enqueue(object sender,RoutedEventArgs e)
    {
        if(demo!=null||InVoice)return;
        try
        {
            CreateAssignment(context);
            if(!paused&&!Busy)Drain();
        }
        catch(Exception ex){Hint(ex.Message);}
    }
    OfficeJob CreateAssignment(string prior)
    {
        db.OfficeFolder(scope);
        var job=OfficeTeam.New(scope,Goal.Text,team,Parallel.IsChecked==true,target,prior,Model,Delegating,Hold.IsChecked==true);
        db.StoreJob(job);jobs.Insert(0,job);
        if(job.Delegate)selectedPlan=job;
        Goal.Clear();target=context="";focus=null;
        LogTab.IsChecked=true;Hint();RefreshBoard();
        return job;
    }
    void Resume(object sender,RoutedEventArgs e){paused=false;Drain();}
    void Stop(object sender,RoutedEventArgs e)
    {
        paused=true;stop?.Cancel();
    }
    async void Drain(OfficeJob? first=null)=>await DrainAsync(first);
    async Task DrainAsync(OfficeJob? first=null)
    {
        if(Busy||closed||demo!=null)return;
        using var cancel=new CancellationTokenSource();
        stop=cancel;
        try
        {
            while(!closed&&(!paused||first!=null)&&(first??jobs.LastOrDefault(j=>j.State==JobState.Queued)) is {} job)
            {
                first=null;
                current=job;streams.Clear();Scene.ClearMail();
                if(job.Delegate)selectedPlan=job;
                Scene.States[OfficeTeam.Lead]="Idle";
                for(int i=0;i<OfficeTeam.Lead;i++)Scene.States[i]=(job.Crew&(1<<i))!=0?"Waiting":"Idle";
                focus=null;RefreshBoard();
                await runner.Run(job,layers(),(index,partial)=>{
                    if(closed)return;
                    TrackProgress(index,partial);
                    if(job.Delegate)
                    {
                        TicketEvent(job,index,partial);
                        return;
                    }
                    if(partial==null)
                    {
                        streams.Remove(index);
                        Scene.States[index]="Done";
                        var last=job.Messages[^1];
                        Scene.Bubble(index,last.Text);
                        for(int i=0;i<OfficeTeam.Lead;i++)if(last.To.Contains(OfficeTeam.Members[i].Name))Scene.Fly(index,i);
                        RenderLog();
                    }
                    else
                    {
                        streams[index]=partial;
                        Scene.States[index]=partial.Length==0?"Working":"Typing";
                        if(partial.Length==0){RenderLog();RenderTasks();}
                        else UpdateStream(index,partial);
                    }
                    UpdateActivity();
                },cancel.Token);
                if(job.State==JobState.Planned)
                {
                    selectedPlan=job;BoardSwitch.IsChecked=true;
                    Hint("Atlas prepared the tickets. Review the board, then start when ready.");
                    if(jobs.Any(j=>j.State==JobState.Queued))paused=true;
                }
                if(job.State==JobState.Failed)paused=true;
            }
        }
        catch(Exception ex) {if(!closed)Hint(ex.Message);}
        finally {FinishRun();}
    }
    void FinishRun()
    {
        current=null;stop=null;streams.Clear();
        progressClock.Stop();activityTimes.Clear();progressLabels.Clear();
        if(closed)return;
        paused=jobs.Any(j=>j.State==JobState.Queued);
        Array.Fill(Scene.States,"Idle");
        if(paused)Hint();
        RefreshBoard();
    }
    void UpdateActivity()
    {
        int n=Scene.States.Count(s=>s is "Working" or "Typing" or "Testing");
        int waiting=Scene.States.Count(s=>s=="Waiting");
        int queued=jobs.Count(j=>j.State==JobState.Queued&&j!=current);
        Activity.Text=(demo!=null?"DEMO   ·   ":"")+(n==0&&waiting==0?"6 idle":$"{n} working  ·  {waiting} waiting")+
            (queued>0?$"  ·  {queued} queued":"");
        Scene.InvalidateVisual();
    }
    void RefreshBoard()
    {
        bool sandbox=demo!=null;
        Scopes.IsEnabled=Manage.IsEnabled=!Busy&&!sandbox&&!InVoice;
        Tour.IsEnabled=!Busy&&!InVoice;
        Tour.Content=sandbox?"End demo":"▷   Play demo";
        ModelPicker.IsEnabled=Roster.IsEnabled=NotesTab.IsEnabled=TasksTab.IsEnabled=!sandbox&&!InVoice;
        Goal.IsEnabled=!sandbox;
        Goal.IsReadOnly=InVoice;
        LinkFile.IsEnabled=!sandbox&&grant!=null;
        EditTarget.IsEnabled=!sandbox&&grant?.Create==true;
        TestButton.IsEnabled=!Busy&&!paused&&!InVoice&&grant is {Create:true,Automatic:true};
        CancelActive.Visibility=Busy?Visibility.Visible:Visibility.Collapsed;
        ResumeQueue.Visibility=paused&&!Busy?Visibility.Visible:Visibility.Collapsed;
        RefreshCrew();UpdateActivity();RenderLog();RenderTasks();RefreshTickets();RefreshAudio();Changed?.Invoke();
    }
}
