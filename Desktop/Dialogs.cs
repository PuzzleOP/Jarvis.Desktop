using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Jarvis.Core;
using Microsoft.Win32;

namespace Jarvis.Desktop;

internal static class Dialogs
{
    static (Window, DockPanel) Shell(Window owner, string title)
    {
        var body=new DockPanel { Margin=new Thickness(24) };
        var window=new Window { Owner=owner, Title=title, Width=675,Height=625,
            MinWidth=510,MinHeight=440,ShowInTaskbar=false,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=body };
        return (window,body);
    }

    static TextBlock Text(string value, double size=14) => new() {Text=value, FontSize=size,
        TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,0,0,12)};
    static TextBox Box(string value)=>new() { Text=value, Style=(Style)Application.Current.Resources["Edit"] };
    static Button Button(string text, Action click, bool primary=false)
    {
        var b=new Button { Content=text, Margin=new Thickness(6,0,0,0),
            Style=(Style)Application.Current.Resources[primary?"Primary":"Outline"] };
        b.Click+=(_,_)=>click();
        return b;
    }
    static void Add(DockPanel body,UIElement item,Dock dock)
    {
        DockPanel.SetDock(item,dock);
        body.Children.Add(item);
    }

    public static (string Prompt,string Answer)? Review(Window owner,string prompt,string? reply)
    {
        bool cloud=reply==null;
        var (w,body)=Shell(owner,cloud?"Ask Codex":"Learn from this");
        Add(body,Text(w.Title,23),Dock.Top);
        Add(body,Text(cloud?
            "Only the text below is passed to the Codex CLI. It runs in a separate empty folder with a read-only sandbox. Codex uses your ChatGPT allowance and its own account settings. Remove private details before sending.":
            "Keep a standalone text example. Remove secrets and identifying details from both fields. Images and other turns are excluded. This saves a separate local copy without training a model."),Dock.Top);
        var bottom=new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Right, Margin=new Thickness(0,18,0,0) };
        var question=Box(prompt);
        var answer=Box(reply??"");
        question.MaxLength=16000;
        question.SetValue(AutomationPropertiesName,"Prompt");
        answer.SetValue(AutomationPropertiesName,"Approved reply");
        bottom.Children.Add(Button("Cancel",()=>w.DialogResult=false));
        bottom.Children.Add(Button(cloud?"Send to Codex":"Save reviewed example",()=>{
            if(string.IsNullOrWhiteSpace(question.Text)||(!cloud&&string.IsNullOrWhiteSpace(answer.Text)))
            {MessageBox.Show(w,"Please complete the text fields.");return;}
            w.DialogResult=true;
        },true));
        Add(body,bottom,Dock.Bottom);
        Add(body,Text(cloud?"Text to share":"Prompt"),Dock.Top);
        if(!cloud)
        {
            question.Height=100;
            Add(body,question,Dock.Top);
            var label=Text("Approved reply");
            label.Margin=new Thickness(0,12,0,6);
            Add(body,label,Dock.Top);
        }
        body.Children.Add(cloud?question:answer);
        return w.ShowDialog()==true ? (question.Text.Trim(), answer.Text.Trim()) : null;
    }
    static readonly DependencyProperty AutomationPropertiesName=System.Windows.Automation.AutomationProperties.NameProperty;

    public static void Examples(Window owner,Library db)
    {
        var (w,body)=Shell(owner,"Reviewed examples");
        Add(body,Text("Reviewed examples",23),Dock.Top);
        Add(body,Text("Select reviewed text pairs to export for training. Deleting a chat leaves its reviewed examples here. Exported files are plain text."),Dock.Top);
        var list=new ListBox { SelectionMode=SelectionMode.Multiple, DisplayMemberPath="Title", Height=155,
            BorderBrush=Brushes.LightGray, ItemsSource=db.Examples() };
        Add(body,list,Dock.Top);
        var buttons=new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Right, Margin=new Thickness(0,16,0,0) };
        Add(body,buttons,Dock.Bottom);
        var count=Text("");
        count.Margin=new Thickness(0,12,0,8);
        Add(body,count,Dock.Top);
        var preview=Box("");
        preview.IsReadOnly=true;
        body.Children.Add(preview);
        Example[] Selected()=>list.SelectedItems.Cast<Example>().ToArray();
        void Update()
        {
            var rows=Selected();
            count.Text=$"{rows.Length} selected  ·  {list.Items.Count} saved";
            preview.Text=list.Items.Count==0?"Use “Learn from this” below a local reply to save your first example.":
                rows.Length==0?"Select an example to preview both fields.":
                string.Join("\n\n────────────\n\n",rows.Select(x=>$"PROMPT\n{x.Prompt}\n\nREPLY\n{x.Answer}"));
            preview.ScrollToHome();
        }
        list.SelectionChanged+=(_,_)=>Update();
        buttons.Children.Add(Button("Remove selected",()=>{
            var rows=Selected();
            if(rows.Length>0 && MessageBox.Show(w,$"Remove {rows.Length} examples from the local library?","Remove",MessageBoxButton.YesNo)==MessageBoxResult.Yes)
            {
                foreach(var item in rows)db.RemoveExample(item.Id);
                list.ItemsSource=db.Examples();
                Update();
            }
        }));
        buttons.Children.Add(Button("Close",()=>w.Close()));
        buttons.Children.Add(Button("Export JSONL",()=>{
            var rows=Selected();
            if(rows.Length==0){MessageBox.Show(w,"Select at least one reviewed example.");return;}
            var dialog=new SaveFileDialog { Filter="JSON Lines|*.jsonl",DefaultExt=".jsonl",FileName="jarvis-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".jsonl" };
            if(dialog.ShowDialog(w)!=true)return;
            try {db.Export(dialog.FileName,rows.Select(x=>x.Id).ToArray());count.Text=$"Exported {rows.Length} examples.";}
            catch(Exception ex){MessageBox.Show(w,ex.Message+" Choose a new file name.","Export failed");}
        },true));
        Update();
        w.ShowDialog();
    }
}
