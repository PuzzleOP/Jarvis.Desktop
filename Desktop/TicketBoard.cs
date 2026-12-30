using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Jarvis.Core;

namespace Jarvis.Desktop;

public partial class OfficeView
{
    OfficeJob? selectedPlan;
    List<OfficeJob> plans=[];
    bool syncing;
    void ChangeMode(object sender,RoutedEventArgs e)
    {
        if(!loaded||Assign==null)return;
        RefreshCrew();Hint();
    }
    void ViewChanged(object sender,RoutedEventArgs e)
    {
        if(BoardPanel==null)return;
        bool board=sender==BoardSwitch;
        BoardPanel.Visibility=board?Visibility.Visible:Visibility.Collapsed;
        RoomPanel.Visibility=board?Visibility.Collapsed:Visibility.Visible;
        if(board)RefreshTickets();
    }
    void SwitchPlan(object sender,SelectionChangedEventArgs e)
    {
        if(syncing||PlanPicker.SelectedIndex<0)return;
        selectedPlan=plans[PlanPicker.SelectedIndex];
        DrawLanes();
        if(demo==null)Show(selectedPlan);
    }
    void RefreshTickets()
    {
        syncing=true;
        plans=demo!=null?[demo]:jobs.Where(j=>j.Delegate).ToList();
        if(selectedPlan==null||!plans.Contains(selectedPlan))selectedPlan=plans.FirstOrDefault();
        PlanPicker.ItemsSource=plans.Count==0?new[]{"No briefs yet"}:plans.Select(j=>
            (j==demo?"Demo":$"J{j.Id}")+" · "+(j.Title.Length>36?j.Title[..36]+"…":j.Title)).ToArray();
        PlanPicker.SelectedIndex=selectedPlan!=null?plans.IndexOf(selectedPlan):0;
        PlanPicker.IsEnabled=plans.Count>1;
        syncing=false;
        DrawLanes();
    }

    bool Resumable(OfficeJob j)=>!Busy&&!InVoice&&demo==null&&j.Tickets.Count>0&&
        j.State is JobState.Planned or JobState.Stopped or JobState.Failed or JobState.Interrupted;
    void DrawLanes()
    {
        Lanes.Children.Clear();
        var job=selectedPlan;
        LaunchPlan.Visibility=job!=null&&Resumable(job)?Visibility.Visible:Visibility.Collapsed;
        LaunchPlan.Content=job?.State==JobState.Planned?"Start tickets":"Resume plan";
        string text=job==null?"Send a brief to Atlas to open your first tickets. Choose Review plan first to edit them before work starts.":
            job.Error!=""?job.Error:job.Summary==""?(job.State==JobState.Working?"Atlas is breaking the brief into tickets…":"Waiting for Atlas to plan this brief."):
            $"{job.Tickets.Count(t=>t.State==JobState.Done)}/{job.Tickets.Count} done  ·  "+job.Summary;
        PlanDetail.Text=text;PlanDetail.ToolTip=text;
        foreach(var (lane,color) in new[]{("Waiting","979EB7"),("Ready","61AFF7"),("Working","EDAD50"),("Done","42C49E")})
        {
            var items=job?.Tickets.Where(t=>t.Lane(job)==lane).ToList()??[];
            var column=new StackPanel{Margin=new Thickness(3)};
            var head=new DockPanel{Margin=new Thickness(3,2,0,5)};
            head.Children.Add(new Border{Width=7,Height=7,CornerRadius=new CornerRadius(3),Background=Theme.Brush(color),Margin=new Thickness(0,0,6,3)});
            head.Children.Add(Line(lane+"  "+items.Count,true,"Ink",12));
            column.Children.Add(head);
            if(job!=null)foreach(var ticket in items)
            {
                var body=new StackPanel();
                var badge=Line(ticket.Key(job)+" · "+ticket.Name,true,"Blue",12);
                body.Children.Add(badge);
                body.Children.Add(Line(ticket.Title,true));
                body.Children.Add(Line(ticket.Outcome,false,"Muted",12));
                if(ticket.Needs.Length>0)body.Children.Add(Line("After "+string.Join(", ",ticket.Needs.Select(n=>$"J{job.Id}-{n}")),false,"Muted",11));
                if(ticket.State is JobState.Failed or JobState.Interrupted or JobState.Stopped)body.Children.Add(Line(ticket.State.ToString(),true,"Danger",12));
                if(demo==null&&ticket.State==JobState.Done)
                    body.Children.Add(ActionButton("Read result",()=>OpenTicket(job,ticket,false)));
                else if(Resumable(job))body.Children.Add(ActionButton("Edit ticket",()=>OpenTicket(job,ticket,true)));
                var card=Card(column,body);
                card.BorderThickness=new Thickness(2,0,0,0);
                card.BorderBrush=Theme.Brush(OfficeTeam.Members[ticket.Owner].Color.TrimStart('#'));
            }
            Lanes.Children.Add(column);
        }
    }
    void OpenTicket(OfficeJob job,WorkTicket ticket,bool edit)
    {
        var dialog=new Window{Owner=Window.GetWindow(this),Title=ticket.Key(job)+"  ·  "+ticket.Name,Width=530,Height=485,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Style=(Style)FindResource(typeof(Window)),ShowInTaskbar=false};
        var root=new DockPanel{Margin=new Thickness(21)};
        var controls=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0)};
        controls.Children.Add(new Button{Content=edit?"Cancel":"Close",IsCancel=true});
        DockPanel.SetDock(controls,Dock.Bottom);root.Children.Add(controls);
        if(!edit)
        {
            var title=Line(ticket.Title,true,"Ink",17);DockPanel.SetDock(title,Dock.Top);root.Children.Add(title);
            root.Children.Add(new TextBox{Text=ticket.Result,IsReadOnly=true,Style=(Style)FindResource("Edit")});
        }
        else
        {
            var form=new StackPanel();
            var owners=TicketPlan.Available(job.Crew);
            var owner=new ComboBox{ItemsSource=owners.Select(i=>OfficeTeam.Members[i].Name).ToArray(),
                SelectedIndex=Array.IndexOf(owners,ticket.Owner),Margin=new Thickness(0,0,0,15)};
            var title=new TextBox{Text=ticket.Title,MaxLength=150,MaxHeight=72,Style=(Style)FindResource("Edit"),Margin=new Thickness(0,0,0,15)};
            var outcome=new TextBox{Text=ticket.Outcome,MaxLength=600,MinHeight=90,MaxHeight=135,Style=(Style)FindResource("Edit")};
            var error=Line("",false,"Danger");
            form.Children.Add(Line("Assigned to",true));form.Children.Add(owner);
            form.Children.Add(Line("Title",true));form.Children.Add(title);
            form.Children.Add(Line("Expected outcome",true));form.Children.Add(outcome);form.Children.Add(error);
            var save=new Button{Content="Save ticket",Style=(Style)FindResource("Primary"),Margin=new Thickness(8,0,0,0)};
            save.Click+=(_,_)=>{
                try
                {
                    TicketPlan.Edit(job,ticket,owners[owner.SelectedIndex],title.Text,outcome.Text);
                    db.StoreJob(job);dialog.DialogResult=true;
                }
                catch(Exception ex){error.Text=ex.Message;}
            };
            controls.Children.Add(save);
            root.Children.Add(new ScrollViewer{Content=form,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        }
        dialog.Content=root;
        if(dialog.ShowDialog()==true){RefreshTickets();RenderLog();}
    }
    void StartPlan(object sender,RoutedEventArgs e)
    {
        if(selectedPlan is not {} job||!Resumable(job))return;
        try
        {
            TicketPlan.Resume(job);db.StoreJob(job);LogTab.IsChecked=true;Hint();Drain(job);
        }
        catch(Exception ex){Hint(ex.Message);}
    }

    void TicketEvent(OfficeJob job,int index,string? partial)
    {
        if(partial==null)
        {
            streams.Remove(index);
            Scene.States[index]="Done";
            if(job.State==JobState.Done)Scene.Bubble(index,job.Messages[^1].Text);
            else if(index==OfficeTeam.Lead)Scene.Bubble(index,job.Summary);
            else {Scene.Bubble(index,job.Messages[^1].Text);Scene.Fly(index,OfficeTeam.Lead);}
            RenderLog();RenderTasks();RefreshTickets();
        }
        else
        {
            streams[index]=partial;
            if(partial.Length==0)
            {
                Array.Fill(Scene.States,"Idle");
                foreach(var ticket in job.Tickets.Where(t=>t.State==JobState.Queued))Scene.States[ticket.Owner]="Waiting";
                if(index!=OfficeTeam.Lead)
                {
                    Scene.Fly(OfficeTeam.Lead,index);
                    Scene.States[OfficeTeam.Lead]="Waiting";
                }
                Scene.States[index]="Working";
                RenderLog();RenderTasks();RefreshTickets();
            }
            else {Scene.States[index]="Typing";UpdateStream(index,partial);}
        }
        UpdateActivity();
    }
}
