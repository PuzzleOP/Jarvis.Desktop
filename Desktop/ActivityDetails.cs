using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using Jarvis.Core;

namespace Jarvis.Desktop;

public partial class OfficeView
{
    sealed class DetailChoice { public bool Open,Full; }
    readonly ConditionalWeakTable<OfficeActivity,DetailChoice> detailChoices=new();
    readonly List<Action> refreshDetails=[];

    void AddActivity(StackPanel card,Dispatch line,OfficeActivity work,int streaming,bool unsent)
    {
        var state=detailChoices.GetOrCreateValue(work);
        var section=new StackPanel{Margin=new Thickness(1,2,1,6)};
        var views=new StackPanel{Orientation=Orientation.Horizontal};
        RadioButton Mode(string title)
        {
            var option=new RadioButton{Content=title,Style=(Style)FindResource("Model"),FontSize=12};
            views.Children.Add(option);
            return option;
        }
        var summary=Mode("Summary");
        var full=Mode("Full activity");
        section.Children.Add(views);
        var brief=Line("",false,"Ink",12);brief.Margin=new Thickness(2,6,2,2);
        var detail=new TextBox{IsReadOnly=true,Style=(Style)FindResource("Edit"),TextWrapping=TextWrapping.Wrap,
            MaxHeight=310,FontSize=12,Padding=new Thickness(8),Margin=new Thickness(0,6,0,0)};
        section.Children.Add(brief);section.Children.Add(detail);
        bool live=streaming>=0;
        void Update()
        {
            if(!state.Open)return;
            var output=work.Planning?work.PlanJson:live?work.ReplySoFar:work.FirstText==null?"":line.Text;
            string status=unsent?"Stopped · unsent":!live?"Completed":work.FirstText==null?
                "Waiting for the local model":work.Planning?"Draft plan · awaiting validation":"Drafting · unsent";
            brief.Visibility=state.Full?Visibility.Collapsed:Visibility.Visible;
            detail.Visibility=state.Full?Visibility.Visible:Visibility.Collapsed;
            if(!state.Full)
            {
                var items=new List<string>{work.Step};
                if(work.Planning)items.Add(work.Assignment);
                if(work.Evidence!="")items.Add("Files · "+work.Evidence);
                if(work.Inputs.Length!=0)items.Add("Contributors · "+string.Join(", ",work.Inputs.Select(i=>i.Split(" · ")[0])));
                if(work.Planning)items.AddRange(OfficeActivity.Preview(output));
                items.Add(status);
                brief.Text=string.Join("\n",items.Select(i=>"•  "+i));
                return;
            }
            var rows=new List<string>{
                $"{work.Started:HH:mm:ss}   {line.From} · {work.Step}",
                work.Assignment,
                work.Evidence==""?"No file excerpts":"Files · "+work.Evidence
            };
            rows.AddRange(work.Inputs.Select(item=>"Input from "+item));
            if(work.FirstText is {} first)rows.Add($"{first:HH:mm:ss}   First text");
            if(output.Length>0)
            {
                rows.Add($"\n{(work.Planning?"Plan output":"Response")} · {output.Length:N0} characters");
                rows.Add(output);
            }
            if(work.Finished is {} finish)
                rows.Add($"\n{finish:HH:mm:ss}   {status} · {(finish-work.Started).TotalSeconds:N1}s"+
                    (work.Tokens>0?$" · {work.Tokens:N0} tokens":""));
            else rows.Add("\n"+status);
            string text=string.Join("\n",rows);
            if(detail.Text==text)return;
            bool follow=detail.VerticalOffset+detail.ViewportHeight>=detail.ExtentHeight-15;
            detail.Text=text;
            if(live&&follow)detail.ScrollToEnd();
        }
        var arrow=new Button{Padding=new Thickness(6,5,6,5),FontSize=12};
        arrow.SetResourceReference(ForegroundProperty,"Blue");
        arrow.HorizontalAlignment=HorizontalAlignment.Left;
        System.Windows.Automation.AutomationProperties.SetName(arrow,line.From+" work details");
        void Apply()
        {
            arrow.Content=(state.Open?"▾  ":"▸  ")+"Work details";
            section.Visibility=state.Open?Visibility.Visible:Visibility.Collapsed;
            Update();
        }
        arrow.Click+=(_,_)=>{
            state.Open=!state.Open;Apply();
            if(state.Open)Dispatcher.InvokeAsync(()=>section.BringIntoView());
        };
        summary.Checked+=(_,_)=>{state.Full=false;Update();};
        full.Checked+=(_,_)=>{state.Full=true;Update();if(section.IsVisible)Dispatcher.InvokeAsync(()=>section.BringIntoView());};
        (state.Full?full:summary).IsChecked=true;
        card.Children.Add(arrow);card.Children.Add(section);
        if(live)refreshDetails.Add(Update);
        Apply();
    }
}
