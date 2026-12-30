using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Jarvis.Core;

namespace Jarvis.Desktop;

public partial class OfficeView
{
    readonly DispatcherTimer progressClock=new(){Interval=TimeSpan.FromSeconds(1)};
    readonly Dictionary<int,long> activityTimes=[];
    readonly Dictionary<int,TextBlock> progressLabels=[];

    static string Destination(OfficeJob job,int index)
    {
        if(job.Delegate)return index==OfficeTeam.Lead?(job.Tickets.Count==0?"Team":"You"):"Atlas";
        var plan=OfficeTeam.Plan(job.Crew,job.Parallel);
        int stage=plan.FindIndex(step=>step.Contains(index));
        return stage+1<plan.Count?OfficeTeam.Names(plan[stage+1]):"You";
    }

    void TrackProgress(int index,string? partial)
    {
        if(partial==null)
        {
            activityTimes.Remove(index);
            if(activityTimes.Count==0)progressClock.Stop();
            return;
        }
        activityTimes[index]=Environment.TickCount64;
        if(!progressClock.IsEnabled)progressClock.Start();
    }
    void RefreshProgress()
    {
        foreach(var update in refreshDetails)update();
        foreach(var (index,label) in progressLabels)
        {
            if(!activityTimes.TryGetValue(index,out long last)||!streams.TryGetValue(index,out string? stream))continue;
            long age=Math.Max(0,(Environment.TickCount64-last)/1000);
            bool planning=index==OfficeTeam.Lead&&current?.Tickets.Count==0;
            string state=stream.Length==0?$"Waiting for local model · {age}s":
                (planning?"":$"{stream.Length:N0} characters · ")+(age==0?"Receiving text":$"Last text {age}s ago");
            label.Text=state+(age<30?"":stream.Length==0?" · Loading or queued":" · No new text · Stop keeps draft");
            label.SetResourceReference(TextBlock.ForegroundProperty,age>=30?"Danger":"Muted");
        }
    }
    void AddHandoffs(OfficeJob job,Dispatch line,StackPanel body)
    {
        int id=job.Messages.IndexOf(line);
        var inputs=job.Handoffs.Where(item=>item.Message==id).ToArray();
        var actions=new WrapPanel();
        if(line.From!="You"||line.Text.Length>350)
            actions.Children.Add(ActionButton("Full message",()=>ReadMessage(line.From+"  →  "+line.To,line.Text,"Complete message in this task log")));
        foreach(var input in inputs)
        {
            string what=input.Count==line.Text.Length?"Full":"Excerpt";
            string caption=$"{what} · {input.Count:N0} of {line.Text.Length:N0} characters included in the local request";
            var button=ActionButton(input.To+" input · "+what.ToLowerInvariant(),()=>
                ReadMessage(line.From+"  →  "+input.To,input.Included(line),caption));
            button.ToolTip=caption;
            actions.Children.Add(button);
        }
        if(actions.Children.Count>0)body.Children.Add(actions);
    }
    void ReadMessage(string title,string text,string detail)
    {
        var owner=Window.GetWindow(this);
        var dialog=new Window{Owner=owner,Title=title,Width=640,Height=520,MinWidth=350,MinHeight=270,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Style=(Style)FindResource(typeof(Window)),ShowInTaskbar=false};
        var root=new DockPanel{Margin=new Thickness(18)};
        var heading=Line(title,true,"Ink",18);DockPanel.SetDock(heading,Dock.Top);root.Children.Add(heading);
        var summary=Line(detail,false,"Muted");DockPanel.SetDock(summary,Dock.Top);root.Children.Add(summary);
        var close=new Button{Content="Close",IsCancel=true,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0)};
        DockPanel.SetDock(close,Dock.Bottom);root.Children.Add(close);
        root.Children.Add(new TextBox{IsReadOnly=true,Text=text,Style=(Style)FindResource("Edit"),TextWrapping=TextWrapping.Wrap});
        dialog.Content=root;dialog.ShowDialog();
    }
}
