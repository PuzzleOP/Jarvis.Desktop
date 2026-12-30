using System.Windows;
using System.IO;
using System.Diagnostics;
using Microsoft.Win32;
using System.Windows.Controls;
using Jarvis.Core;

namespace Jarvis.Desktop;

public partial class ArchiveWindow : Window
{
    ArchiveCatalog catalog;
    bool importing;
    readonly List<ArchiveEntry> entries;
    readonly Library db;
    CancellationTokenSource? pending;
    string preview="";
    int page;
    const int PageSize=12000;
    public string? Selection {get;private set;}
    public ArchiveWindow(ArchiveCatalog archive,Library storage)
    {
        InitializeComponent();
        catalog=archive;
        db=storage;
        entries=db.Conversations().Select(c=>new ArchiveEntry("Live",c.Id.ToString(),"Jarvis",c.Title,"",db.ChatMessageCount(c.Id),false))
            .Concat(catalog.Entries).ToList();
        Filter.ItemsSource=new[]{"All sources","Live","Jarvis","Codex","ChatGPT"};
        Filter.SelectedIndex=0;
        Filter.SelectionChanged+=(_,_)=>Refresh();
        Search.TextChanged+=(_,_)=>Refresh();
        Deep.Checked+=(_,_)=>Refresh();
        Deep.Unchecked+=(_,_)=>Refresh();
        Closing+=(_,e)=>e.Cancel=importing;
        Closed+=(_,_)=>pending?.Cancel();
        Refresh();
        Loaded+=(_,_)=>Search.Focus();
    }
    List<ArchivedMessage> Messages(ArchiveEntry entry)=>entry.Source=="Live"?db.ChatText(long.Parse(entry.Id)):catalog.Read(entry);
    async void Refresh()
    {
        pending?.Cancel();
        using var job=new CancellationTokenSource();
        pending=job;
        var token=job.Token;
        var query=Search.Text.Trim();
        var source=Filter.SelectedIndex>0?(string)Filter.SelectedItem:null;
        bool deep=Deep.IsChecked==true && query.Length>0;
        Placeholder.Visibility=Search.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        bool Matches(string value)=>value.Contains(query,StringComparison.OrdinalIgnoreCase);
        var subset=entries.Where(e=>source==null||source==e.Source).ToList();
        bool InTitle(ArchiveEntry e)=>Matches(e.Title)||Matches(e.Project)||Matches(e.Reference);
        try
        {
            List<ArchiveEntry> matches;
            if(deep)
            {
                Total.Text="Searching on this PC…";
                Results.ItemsSource=null;
                await Task.Delay(280,token);
                var live=subset.Where(e=>e.Source=="Live").Where(e=>InTitle(e)||Messages(e).Any(m=>Matches(m.Text))).ToList();
                matches=await Task.Run(()=>{
                    foreach(var entry in subset.Where(e=>e.Source!="Live"))
                    {
                        token.ThrowIfCancellationRequested();
                        if(InTitle(entry)||catalog.Read(entry).Any(m=>Matches(m.Text)))live.Add(entry);
                    }
                    return live;
                },token);
            }
            else matches=subset.Where(InTitle).ToList();
            if(token.IsCancellationRequested)return;
            Total.Text=$"{matches.Count:N0} of {entries.Count:N0} conversations";
            Results.ItemsSource=matches;
            if(matches.Count==0)ClearPreview();
            else Results.SelectedIndex=0;
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(!token.IsCancellationRequested)Total.Text=ex.Message;}
        finally{if(pending==job)pending=null;}
    }
    async void ImportExport(object sender,RoutedEventArgs e)
    {
        var choose=new OpenFileDialog{Filter="ChatGPT export|*.zip;conversations*.json",Title="Choose your ChatGPT conversation export"};
        if(choose.ShowDialog(this)!=true)return;
        if(MessageBox.Show(this,"Merge visible chat text into this local archive and rebuild the unreviewed training file? This stores unencrypted data on this PC. Existing matching records are backed up. No model training will run.",
            "Import chats",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        pending?.Cancel();
        importing=true;
        ((Grid)Content).IsEnabled=false;
        Total.Text="Importing chat text locally…";
        try
        {
            var python=Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!,"Python314","python.exe");
            if(!File.Exists(python))throw new FileNotFoundException("Python 3.14 was not found in the standard location. See the local import guide.");
            var tool=Path.Combine(AppContext.BaseDirectory,"Tools","import_chatgpt.py");
            var start=new ProcessStartInfo(python){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=AppContext.BaseDirectory};
            foreach(var arg in new[]{"-E","-s","-B",tool,catalog.Folder,choose.FileName})start.ArgumentList.Add(arg);
            using var proc=Process.Start(start)??throw new IOException("Could not start the local importer.");
            await proc.WaitForExitAsync();
            if(proc.ExitCode!=0)throw new InvalidDataException("Could not import the archive. Choose a ChatGPT ZIP or conversations JSON file.");
            catalog=new ArchiveCatalog(catalog.Folder);
            entries.RemoveAll(e=>e.Source!="Live");
            entries.AddRange(catalog.Entries);
            Deep.IsChecked=false;
            Search.Clear();
            Filter.SelectedItem="ChatGPT";
            Refresh();
            Total.Text=$"Archive updated. {catalog.Entries.Count(e=>e.Source=="ChatGPT")} ChatGPT records.";
        }
        catch(Exception ex){MessageBox.Show(this,ex.Message,"Import failed");}
        finally{importing=false;((Grid)Content).IsEnabled=true;}
    }
    void ClearPreview()
    {
        preview="";
        page=0;
        TitleLabel.Text="No chat selected";
        Subtitle.Text="";
        Use.IsEnabled=Copy.IsEnabled=false;
        ShowPage();
    }
    void PreviewChat(object sender,SelectionChangedEventArgs args)
    {
        ClearPreview();
        if(Results.SelectedItem is not ArchiveEntry entry)return;
        try
        {
            TitleLabel.Text=entry.Title;
            Subtitle.Text=entry.Detail;
            var messages=Messages(entry);
            preview=string.Join("\n\n",messages.Select(m=>m.Label+"\n"+m.Text+
                (m.Truncated?"\n[Message shortened by the connector]":"")+(m.ImageCount>0?"\n[Image omitted]":"")));
            if(preview.Length==0)preview="No conversation text available.";
            Use.IsEnabled=Copy.IsEnabled=messages.Any(m=>!string.IsNullOrWhiteSpace(m.Text));
            int hit=Deep.IsChecked==true?preview.IndexOf(Search.Text.Trim(),StringComparison.OrdinalIgnoreCase):-1;
            page=Math.Max(0,hit)/PageSize;
            ShowPage();
            if(hit>=0)
            {
                Transcript.Select(hit%PageSize,Math.Min(Search.Text.Trim().Length,Transcript.Text.Length-hit%PageSize));
                Transcript.ScrollToLine(Math.Max(0,Transcript.GetLineIndexFromCharacterIndex(hit%PageSize)));
            }
        }
        catch(Exception ex){Total.Text=ex.Message;}
    }
    void ShowPage()
    {
        int start=page*PageSize,end=Math.Min(preview.Length,start+PageSize);
        if(start>0&&char.IsHighSurrogate(preview[start-1]))start--;
        if(end>0&&end<preview.Length&&char.IsHighSurrogate(preview[end-1]))end--;
        Transcript.Text=preview[start..end];
        Transcript.ScrollToHome();
        int count=(preview.Length+PageSize-1)/PageSize;
        PageLabel.Text=count>0?$"Page {page+1} of {count}":"";
        Previous.IsEnabled=page>0;
        Next.IsEnabled=page+1<count;
    }
    void NextPage(object sender,RoutedEventArgs e){page++;ShowPage();}
    void PreviousPage(object sender,RoutedEventArgs e){page--;ShowPage();}
    void CopyReference(ArchiveEntry entry)
    {
        try { Clipboard.SetText(entry.Reference);Total.Text="Thread reference copied."; }
        catch(Exception ex){Total.Text=ex.Message;}
    }
    void CopySelected(object sender,RoutedEventArgs e)=>CopyReference((ArchiveEntry)Results.SelectedItem);
    void CopyMenu(object sender,RoutedEventArgs e)
    {
        var menu=(ContextMenu)((MenuItem)sender).Parent;
        if(((FrameworkElement)menu.PlacementTarget).DataContext is ArchiveEntry entry && entry.Count>0)CopyReference(entry);
    }
    void UseThread(object sender,RoutedEventArgs e)
    {
        Selection=((ArchiveEntry)Results.SelectedItem).Reference;
        DialogResult=true;
    }
}
