using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Jarvis.Core;

namespace Jarvis.Desktop;

public partial class OfficeView
{
    readonly Dictionary<int,TextBox> liveText=[];
    static TextBlock Line(string text,bool bold=false,string color="Ink",double size=13)
    {
        var block=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,FontSize=size,
            FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,Margin=new Thickness(0,1,0,5)};
        block.SetResourceReference(TextBlock.ForegroundProperty,color);
        return block;
    }
    Border Card(Panel dest,StackPanel content)
    {
        var card=new Border{Child=content,Padding=new Thickness(12,10,12,8),CornerRadius=new CornerRadius(10),
            BorderThickness=new Thickness(1),Margin=new Thickness(0,0,0,9)};
        card.SetResourceReference(Border.BackgroundProperty,"Surface");
        card.SetResourceReference(Border.BorderBrushProperty,"Line");
        dest.Children.Add(card);
        return card;
    }
    static Button ActionButton(string label,Action action,string color="Blue")
    {
        var button=new Button{Content=label,Padding=new Thickness(6,5,6,5),Margin=new Thickness(0,1,4,0),FontSize=12};
        button.SetResourceReference(ForegroundProperty,color);
        button.Click+=(_,_)=>action();
        return button;
    }
    void ShowAll(object sender,RoutedEventArgs e){focus=null;RenderLog();}
    void Show(OfficeJob job){focus=job;LogTab.IsChecked=true;RenderLog();}
    void JumpToBottom()
    {
        if(!FeedScroll.IsMouseOver||FeedScroll.ScrollableHeight-FeedScroll.VerticalOffset<40)FeedScroll.ScrollToEnd();
    }
    void UpdateStream(int index,string text)
    {
        if(!liveText.TryGetValue(index,out var block))return;
        block.Text=text;JumpToBottom();
    }
    void ChatLine(OfficeJob job,Dispatch line,int streaming=-1)
    {
        var body=new StackPanel();
        var person=OfficeTeam.Members.FirstOrDefault(m=>m.Name==line.From);
        var header=new DockPanel();
        var time=Line(line.Time.LocalDateTime.ToString("HH:mm"),false,"Muted",11);
        DockPanel.SetDock(time,Dock.Right);header.Children.Add(time);
        header.Children.Add(new Border{Width=8,Height=8,CornerRadius=new CornerRadius(2),VerticalAlignment=VerticalAlignment.Top,
            Margin=new Thickness(0,6,7,0),Background=Theme.Brush(person?.Color.TrimStart('#')??"7096E7")});
        header.Children.Add(Line(line.From+"  →  "+line.To,true));
        body.Children.Add(header);
        var value=new TextBox{Text=line.Text,Background=Brushes.Transparent,BorderThickness=new Thickness(0),IsReadOnly=true,
            Padding=new Thickness(0),FontSize=13,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Margin=new Thickness(-2,1,0,3)};
        value.SetResourceReference(ForegroundProperty,"Ink");
        body.Children.Add(value);
        if(streaming>=0)liveText[streaming]=value;
        if(demo==null&&person!=null&&!job.Pending)
        {
            var row=new WrapPanel();
            row.Children.Add(ActionButton("Reply",()=>{
                context=OfficeTeam.FollowUp(job,line);team=1<<Array.IndexOf(OfficeTeam.Members,person);
                ModelPicker.SelectedIndex=job.Model==LocalModel.Vision?1:0;
                if(target!="")team|=2;
                RefreshCrew();Hint();Goal.Focus();
            }));
            if(line==job.Messages.LastOrDefault())row.Children.Add(ActionButton("Task details",()=>{TasksTab.IsChecked=true;RenderTasks();}));
            body.Children.Add(row);
        }
        Card(Feed,body);
    }
    void RenderLog()
    {
        liveText.Clear();Feed.Children.Clear();
        AllMessages.Visibility=focus!=null&&demo==null?Visibility.Visible:Visibility.Collapsed;
        Channel.Text=demo!=null?"DEMO  /  SCRIPTED MESSAGES":focus?.Title??"TEAM CHANNEL";
        if(demo==null&&jobs.Count==0)
        {
            var start=new StackPanel();
            start.Children.Add(Line("Your team is ready",true,"Ink",17));
            start.Children.Add(Line("Pick one or more teammates, then give them an assignment. Their messages will appear here.",false,"Muted"));
            Card(Feed,start);
            Feed.Children.Add(Line("TRY A TASK",true,"Muted",12));
            foreach(var sample in new[]{"Plan a tiny game for a rainy day.","Review a feature and suggest edge cases.","Compare two files and explain what changed."})
            {
                var btn=ActionButton(sample,()=>{Goal.Text=sample;Goal.Focus();Goal.CaretIndex=Goal.Text.Length;});
                btn.Content=new TextBlock{Text=sample,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(2,3,2,3)};
                btn.HorizontalContentAlignment=HorizontalAlignment.Left;
                Feed.Children.Add(btn);
            }
            return;
        }
        IEnumerable<OfficeJob> visible=demo!=null?[demo]:focus!=null?[focus]:jobs.Take(30);
        var group=visible.ToList();
        if(focus==null&&demo==null&&jobs.Count>30)Feed.Children.Add(Line("Last 30 tasks shown. Open Tasks for older logs.",false,"Muted",12));
        foreach(var item in group.SelectMany(j=>j.Messages.Select(m=>(job:j,line:m))).OrderBy(p=>p.line.Time))
            ChatLine(item.job,item.line);
        foreach(var job in group.Where(j=>j.Error!=""))Feed.Children.Add(Line(job.Title+" · "+job.Error,false,"Danger",12));
        if(current!=null&&demo==null&&(focus==null||focus==current))
            foreach(var (n,text) in streams)
            {
                var plan=OfficeTeam.Plan(current.Crew,current.Parallel);
                int stage=plan.FindIndex(step=>step.Contains(n));
                var to=stage+1<plan.Count?OfficeTeam.Names(plan[stage+1]):"You";
                ChatLine(current,new(OfficeTeam.Members[n].Name,to,text.Length==0?"Working…":text,DateTimeOffset.Now),n);
            }
        JumpToBottom();
    }
    void RenderTasks()
    {
        Cards.Children.Clear();
        if(jobs.Count==0)Cards.Children.Add(Line("Your queue is empty. Assign a task to start.",false,"Muted"));
        foreach(var job in jobs)
        {
            var content=new StackPanel();
            content.Children.Add(Line(job.Title,true,"Ink",14));
            content.Children.Add(Line(job.State+"  ·  "+job.Created.LocalDateTime.ToString("g"),true,job.State==JobState.Failed?"Danger":"Blue",12));
            content.Children.Add(Line(job.IsTest?"Approved test process":(job.Model==LocalModel.Vision?"8B  ·  ":"30B  ·  ")+string.Join(" → ",OfficeTeam.Plan(job.Crew,job.Parallel).Select(OfficeTeam.Names)),false,"Muted"));
            if(job.Evidence!="")content.Children.Add(Line("Read · "+job.Evidence,false,"Muted",12));
            if(job.Target!="")content.Children.Add(Line("Edit · "+job.Target,false,"Muted",12));
            if(job.Error!="")content.Children.Add(Line(job.Error,false,"Danger"));
            if(job.Target!=""&&job.State==JobState.Done&&job.Proposal=="")
                content.Children.Add(Line("No complete code block for review. Nothing changed.",false,"Muted"));
            var row=new WrapPanel();
            row.Children.Add(ActionButton("View log",()=>Show(job)));
            if(job==current)row.Children.Add(ActionButton("Stop",()=>Stop(this,new()),"Danger"));
            else if(job.State==JobState.Queued)
                row.Children.Add(ActionButton("Cancel",()=>{
                    job.State=JobState.Stopped;db.StoreJob(job);
                    if(!jobs.Any(j=>j.State==JobState.Queued))paused=false;
                    RefreshBoard();
                },"Danger"));
            else
            {
                if(!job.IsTest)row.Children.Add(ActionButton("Reuse",()=>{
                    if(!string.IsNullOrWhiteSpace(Goal.Text)){Hint("Clear the current task draft before reusing another.");return;}
                    ModelPicker.SelectedIndex=job.Model==LocalModel.Vision?1:0;
                    Goal.Text=job.Goal;team=job.Crew;target=job.Target;context=job.Context;
                    Parallel.IsChecked=job.Parallel;Hint();RefreshCrew();Goal.Focus();
                }));
                if(!Busy&&job.Proposal!=""&&job.State==JobState.Done)
                    row.Children.Add(ActionButton(job.Applied==null?"Review edit":"Roll back",()=>ReviewChange(job)));
                if(!Busy&&grant?.Create==true&&job.State==JobState.Done&&!job.IsTest)
                    row.Children.Add(ActionButton("Save new file",()=>new SaveFileWindow(grant,"result.txt",
                        (job.Messages.LastOrDefault(m=>m.From=="Byte")??job.Messages.Last()).Text){Owner=Window.GetWindow(this)}.ShowDialog()));
                if(job.Applied==null)row.Children.Add(ActionButton("Remove",()=>{
                    db.RemoveJob(job.Id,scope);jobs.Remove(job);if(focus==job)focus=null;RefreshBoard();
                },"Danger"));
            }
            content.Children.Add(row);
            Card(Cards,content);
        }
    }

    static readonly string[] DemoLines=[
        "Can we give the office cat a job?",
        "The cat already guards the sofa. How about a snack inspector?",
        "I’ll add a tiny bell for snack deliveries. Kit, check what happens at nap time.",
        "One edge case! A sleeping inspector should get a silent alert.",
        "Let’s use a blinking fish icon during naps. The bell can wait."];
    void Demo(object sender,RoutedEventArgs e)
    {
        if(demo!=null){EndDemo();return;}
        demo=OfficeTeam.New(0,DemoLines[0],15,false);
        beat=0;LogTab.IsChecked=true;
        Array.Fill(Scene.States,"Waiting");Scene.States[0]="Working";
        Hint("Scripted demo only. No files, model requests or saved messages.");
        Scene.ClearMail();RefreshBoard();tourClock.Start();
    }
    void DemoStep()
    {
        if(demo==null)return;
        if(beat>=4){tourClock.Stop();return;}
        var people=OfficeTeam.Members;
        demo.Say(people[beat].Name,beat==3?"You":people[beat+1].Name,DemoLines[beat+1]);
        Scene.Bubble(beat,DemoLines[beat+1]);
        Scene.States[beat]="Done";
        if(beat<3){Scene.States[beat+1]="Typing";Scene.Fly(beat,beat+1);}
        else {Array.Fill(Scene.States,"Idle");tourClock.Stop();}
        beat++;UpdateActivity();RenderLog();
    }
    void EndDemo()
    {
        tourClock.Stop();demo=null;
        Scene.ClearMail();Array.Fill(Scene.States,"Idle");Hint();RefreshBoard();
    }
}
