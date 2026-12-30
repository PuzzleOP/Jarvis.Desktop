using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Jarvis.Core;
using Microsoft.Win32;

namespace Jarvis.Desktop;

public partial class MainWindow : Window
{
    readonly Library db;
    OfficeView? office;
    void OpenOffice(object sender,RoutedEventArgs e)=>EnterOffice();
    void EnterOffice(OfficeDraft? resume=null)
    {
        if(active!=null||session!=null)return;
        if(office==null)
        {
            office=new OfficeView(db,local,()=>options.MaxGpu?-1:31,speech,()=>options);
            office.Leave+=()=>{
                office.Visibility=Visibility.Collapsed;
                foreach(UIElement child in Workspace.Children)if(child!=office)child.Visibility=Visibility.Visible;
                RefreshAccess();UpdateControls();Prompt.Focus();
            };
            office.Changed+=()=>OfficeBadge.Text=office.Busy?"Working":"›";
            Grid.SetColumnSpan(office,2);
            Workspace.Children.Add(office);
        }
        foreach(UIElement child in Workspace.Children)if(child!=office)child.Visibility=Visibility.Collapsed;
        office.Visibility=Visibility.Visible;
        office.Open(folder?.ProjectId,resume);
    }
    readonly LocalModel local;
    readonly CancellationTokenSource lifetime = new();
    CancellationTokenSource? active;
    readonly bool standalone;
    public bool CanReplacePreview => IsEnabled && IsVisible && OwnedWindows.Count==0;
    public RestartDraft CaptureDraft()=>new(current,Prompt.Text,attachment,Model,options.MaxGpu,current==null?folder:null,office?.Capture());
    EventWaitHandle? previewReplacement;
    RegisteredWaitHandle? previewWait;
    bool refreshing;
    bool online;
    long? current;
    FolderAccess? folder;
    byte[]? attachment;
    List<Turn> history=[];
    string Model => Vision.IsChecked==true ? LocalModel.Vision : LocalModel.Coder;

    public MainWindow() : this(new Library(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"JarvisDesktop","history.db")),new LocalModel()) { standalone=true; }

    public MainWindow(Library storage, LocalModel engine,IDesktopSpeech? audio=null)
    {
        db=storage;
        local=engine;
        options=db.ReadOptions();
        speech=audio??new WindowsSpeech();
        Theme.Apply(db.ReadAppearance());
        InitializeComponent();
        LoadChats();
        UpdateMemory();
        UpdateControls();
    }

    async void OnReady(object sender,RoutedEventArgs e)
    {
        if(standalone)
        {
            WindowGeometry.Restore(this);
            Closing+=(_,_)=>WindowGeometry.Remember(this);
            if(Environment.GetCommandLineArgs().Skip(1).Contains("--preview"))
            {
                Title="Jarvis · Live preview";
                if(db.TakeForRestart() is {} draft)RestoreDraft(draft);
            }
            previewReplacement=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Jarvis.Desktop.Replace."+Environment.ProcessId);
            previewWait=ThreadPool.RegisterWaitForSingleObject(previewReplacement,(_,_)=>{
                if(lifetime.IsCancellationRequested)return;
                Dispatcher.BeginInvoke(ReplaceAfterEditor);
            },null,Timeout.Infinite,false);
        }
        Prompt.Focus();
        await CheckServer();
        if(IsVisible && Environment.GetCommandLineArgs().Skip(1).Contains("--memory"))
            Personalize(sender,e);
    }

    public void RestoreDraft(RestartDraft state)
    {
        bool valid=state.Chat is long id && db.Conversations().Any(chat=>chat.Id==id);
        Open(valid?state.Chat:null);
        if(state.Chat==null)
        {
            folder=state.PendingFolder;
            RefreshAccess();
        }
        Prompt.Text=state.Text;
        Prompt.CaretIndex=Prompt.Text.Length;
        options=options with {MaxGpu=state.MaxGpu};
        Vision.IsChecked=state.Model==LocalModel.Vision||state.Attachment!=null;
        Code.IsChecked=Vision.IsChecked!=true;
        SetImage(state.Attachment);
        if(state.Office!=null)EnterOffice(state.Office);
        if(state.Text.Length>0||state.Attachment!=null)ShowNotice("Draft restored. Review it before sending.");
    }

    async void ReplaceAfterEditor()
    {
        while(!lifetime.IsCancellationRequested&&!CanReplacePreview)
            await Task.Delay(250);
        if(lifetime.IsCancellationRequested)return;
        try
        {
            db.SaveForRestart(CaptureDraft());
            Close();
        }
        catch(Exception ex){ShowNotice("Could not save restart state. "+ex.Message,true);}
    }

    void OnClosed(object? sender,EventArgs e)
    {
        office?.Shutdown();
        lifetime.Cancel();
        StopSpeech();
        previewWait?.Unregister(null);
        previewReplacement?.Dispose();
        active?.Cancel();
        local.Dispose();
        db.Dispose();
    }

    void ShowNotice(string? message=null,bool error=false)
    {
        Notice.Visibility=string.IsNullOrEmpty(message)?Visibility.Collapsed:Visibility.Visible;
        Notice.Text=message;
        Notice.SetResourceReference(TextBlock.ForegroundProperty,error?"Danger":"Muted");
    }

    async Task CheckServer(bool retry=false)
    {
        Refresh.IsEnabled=false;
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            var models=await local.Models(timeout.Token);
            online=true;
            Connection.Text="Ollama connected";
            Dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,"Online");
            Refresh.ToolTip="Check local models again";
            if(!models.Contains(Model)) ShowNotice("The selected model is missing in Ollama.",true);
            else if(retry) ShowNotice("Connected to local Ollama.");
        }
        catch(Exception) when(!lifetime.IsCancellationRequested)
        {
            online=false;
            Connection.Text="Start Ollama";
            Dot.Fill=Brushes.DarkOrange;
            Refresh.ToolTip="Start a local-only Ollama service";
            ShowNotice("Ollama is offline. Use Start Ollama at the bottom left to connect.",true);
        }
        catch(Exception) when(lifetime.IsCancellationRequested) { }
        finally { Refresh.IsEnabled=active==null&&session==null; }
    }

    async void RefreshClick(object sender,RoutedEventArgs e)
    {
        if(!online)
        {
            Refresh.IsEnabled=false;
            try
            {
                var exe=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Programs","Ollama","ollama.exe");
                if(!File.Exists(exe))throw new FileNotFoundException("Start Ollama manually, then retry.");
                var info=new ProcessStartInfo(exe,"serve") {CreateNoWindow=true,UseShellExecute=false};
                info.Environment["OLLAMA_HOST"]="127.0.0.1:11434";
                info.Environment["OLLAMA_NO_CLOUD"]="1";
                info.Environment["OLLAMA_MAX_LOADED_MODELS"]="1";
                info.Environment["OLLAMA_NUM_PARALLEL"]="1";
                info.Environment["OLLAMA_FLASH_ATTENTION"]="1";
                info.Environment["OLLAMA_KV_CACHE_TYPE"]="q8_0";
                using var proc=Process.Start(info);
                await Task.Delay(1500,lifetime.Token);
            }
            catch(Exception ex) { ShowNotice(ex.Message,true);Refresh.IsEnabled=true;return; }
        }
        await CheckServer(true);
    }

    void UpdateControls()
    {
        bool busy=active!=null||session!=null;
        ComposeActions.Visibility=session!=null?Visibility.Collapsed:Visibility.Visible;
        AudioBar.Visibility=session!=null?Visibility.Visible:Visibility.Collapsed;
        Ideas.IsEnabled=DictateButton.IsEnabled=VoiceButton.IsEnabled=!busy;
        Mode.IsEnabled=Ask.IsEnabled=AttachButton.IsEnabled=RemoveButton.IsEnabled=NewButton.IsEnabled=
            Chats.IsEnabled=DeleteButton.IsEnabled=LibraryButton.IsEnabled=Refresh.IsEnabled=!busy;
        Prompt.IsReadOnly=busy;
        OfficeButton.IsEnabled=SettingsButton.IsEnabled=MemoryButton.IsEnabled=ArchiveButton.IsEnabled=ThreadButton.IsEnabled=!busy;
        FolderButton.IsEnabled=FileButton.IsEnabled=!busy;
        FolderLabel.Text=folder==null?"＋   Project folder":folder.Label+"  ▾";
        FolderButton.ToolTip=folder==null?"Choose a folder for this chat or select a saved project":folder.Root+"\n"+folder.Mode;
        bool localOnly=ThreadReferences.IsLocalOnly(Prompt.Text)||folder!=null||ProjectFiles.HasToken(Prompt.Text);
        Foot.Text=localOnly?"Local only  ·  "+(ThreadReferences.HasSource(Prompt.Text)?"Referenced chat text  ":"")+
            (ThreadReferences.IncludePrivate(Prompt.Text)?"Private notes":""):"Saved on this PC  ·  8K context";
        if(folder!=null)Foot.Text=folder.Mode+" · "+(folder.Automatic?"Auto search":"Picked files only")+" · Local only"+(ThreadReferences.IncludePrivate(Prompt.Text)?" · Private notes":"");
        else if(ProjectFiles.HasToken(Prompt.Text))Foot.Text="Choose a folder to use file references";
        Ask.IsEnabled=!busy && !localOnly && attachment==null && !string.IsNullOrWhiteSpace(Prompt.Text) && !IsMemoryCommand(Prompt.Text);
        Code.IsEnabled=attachment==null;
        Send.Content=busy ? "Stop  ■" : "Send   ↑";
        Send.IsEnabled=session==null&&(busy || attachment!=null || !string.IsNullOrWhiteSpace(Prompt.Text));
        Hint.Visibility=Prompt.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        DeleteButton.Visibility=current!=null ? Visibility.Visible : Visibility.Collapsed;
        Welcome.Visibility=history.Count==0 && active==null && Messages.Children.Count==0 ? Visibility.Visible:Visibility.Collapsed;
    }

    void LoadChats()
    {
        refreshing=true;
        try
        {
            List<Conversation> list=db.Conversations();
            Chats.ItemsSource=list;
            Chats.SelectedItem=list.FirstOrDefault(x=>x.Id==current);
            EmptyHistory.Visibility=list.Count==0?Visibility.Visible:Visibility.Collapsed;
            ExampleCount.Text=db.Examples().Count.ToString();
        }
        finally {refreshing=false;}
    }

    bool CanLeave()
    {
        if(active!=null||session!=null)return false;
        return (string.IsNullOrWhiteSpace(Prompt.Text) && attachment==null) ||
            MessageBox.Show(this,"Discard the current draft?","Jarvis",MessageBoxButton.YesNo)==MessageBoxResult.Yes;
    }

    void Open(long? id)
    {
        current=id;
        folder=id is long chat?db.ChatFolder(chat):null;
        history=id is long value ? db.History(value) : [];
        Messages.Children.Clear();
        foreach(var turn in history)
        {
            AddUser(turn.Prompt,turn.Image);
            AddReply(turn);
        }
        Prompt.Clear();
        SetImage(null);
        if(history.Count>0 && history.Last().Model==LocalModel.Vision)Vision.IsChecked=true;
        else Code.IsChecked=true;
        if(Vision.IsChecked!=true)Code.IsChecked=true;
        ShowNotice();
        LoadChats();
        UpdateControls();
        Prompt.Focus();
        Scroll.ScrollToEnd();
    }

    void SelectChat(object sender,SelectionChangedEventArgs e)
    {
        if(refreshing || Chats.SelectedItem is not Conversation chat || chat.Id==current)return;
        if(CanLeave())Open(chat.Id);
        else LoadChats();
    }
    // Right-click opens the context menu on mouse-up without switching conversations.
    void KeepDraft(object sender,MouseButtonEventArgs e)=>e.Handled=true;
    static string LiveReference(object sender)
    {
        var menu=(ContextMenu)((MenuItem)sender).Parent;
        var chat=(Conversation)((FrameworkElement)menu.PlacementTarget).DataContext;
        return $"[[chat:{chat.Id}]]";
    }
    void CopyThread(object sender,RoutedEventArgs e)
    {
        try { Clipboard.SetText(LiveReference(sender));ShowNotice("Thread reference copied. Paste it with a question in a new chat."); }
        catch(Exception ex){ShowNotice(ex.Message,true);}
    }
    void AddReference(string token)
    {
        if(session!=null||active!=null)return;
        if(!Prompt.Text.Contains(token,StringComparison.OrdinalIgnoreCase))
            Prompt.Text=token+" "+Prompt.Text;
        Prompt.CaretIndex=Prompt.Text.Length;
        Prompt.Focus();
    }
    void InsertThread(object sender,RoutedEventArgs e)=>AddReference(LiveReference(sender));
    void BrowseArchive(object sender,RoutedEventArgs e)
    {
        try
        {
            var browser=new ArchiveWindow(ArchiveCatalog.Latest(),db){Owner=this};
            if(browser.ShowDialog()==true && browser.Selection is string token)AddReference(token);
        }
        catch(Exception ex){ShowNotice(ex.Message,true);}
    }
    void NewChat(object sender,RoutedEventArgs e) { if(CanLeave())Open(null); }
    void DeleteChat(object sender,RoutedEventArgs e)
    {
        if(current is not long id || !CanLeave())return;
        if(MessageBox.Show(this,"Delete this chat and its saved images? Separate archive snapshots, exports and reviewed examples will remain.",
            "Delete chat",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        db.DeleteChat(id);
        Open(null);
    }
    void RefreshAccess()
    {
        if(current is long id)folder=db.ChatFolder(id);
        else if(folder?.ProjectId is long project)folder=db.Projects().FirstOrDefault(p=>p.ProjectId==project);
    }
    void ChooseFolder(object sender,RoutedEventArgs e)
    {
        if(office?.Busy==true){ShowNotice("Finish or stop the office task before changing projects.");return;}
        try
        {
            RefreshAccess();
            var picker=new FolderWindow(db,folder){Owner=this};
            if(picker.ShowDialog()==true)
            {
                if(current is long chat)db.SetChatFolder(chat,picker.Selection);
                folder=picker.Selection;
                ShowNotice(folder==null?"Folder disconnected. Saved messages remain in history.":folder.Mode+"  ·  "+folder.Root);
            }
            RefreshAccess();
        }
        catch(Exception ex){ShowNotice(ex.Message,true);}
        UpdateControls();
        Prompt.Focus();
    }
    void AttachFile(object sender,RoutedEventArgs e)
    {
        RefreshAccess();
        if(folder==null)ChooseFolder(sender,e);
        if(folder==null)return;
        try
        {
            var picker=new OpenFileDialog{Title="Choose up to four files in this folder",InitialDirectory=folder.Root,
                Multiselect=true,Filter="Project files and documents|*.*"};
            if(picker.ShowDialog(this)!=true)return;
            if(picker.FileNames.Length>4)throw new ArgumentException("Choose up to four files at a time.");
            var names=picker.FileNames.Select(f=>Path.GetRelativePath(folder.Root,f)).ToArray();
            foreach(var name in names)ProjectFiles.Resolve(folder.Root,name);
            foreach(var name in names.Reverse())AddReference("[[file:"+name.Replace('\\','/')+"]]");
            ShowNotice("These files will be read locally when you send.");
        }
        catch(Exception ex){ShowNotice(ex.Message,true);}
    }
    void ReviewFile(string text,string name)
    {
        if(active!=null||session!=null)return;
        try
        {
            RefreshAccess();
            if(folder?.Create==false){ShowNotice("Read-only access. Change the folder permissions to create files.",true);return;}
            var review=new SaveFileWindow(folder,name,text){Owner=this};
            if(review.ShowDialog()==true)ShowNotice("Created  ·  "+review.Created);
            else ShowNotice("Nothing saved. Use Save file under the reply to try again.");
        }
        catch(Exception ex){ShowNotice(ex.Message,true);}
    }
    void UpdateMemory()
    {
        var profile=db.ReadMemory();
        MemoryStatus.Text=profile.IsEmpty?"Set up":"Edit";
        Greeting.Text=profile.Name.Length is >0 and <=22 ? $"Hello, {profile.Name}" : "What are we working on?";
    }
    void OpenSettings(object sender,RoutedEventArgs e)
    {
        if(session!=null||active!=null)return;
        if(new SettingsWindow(db,speech,options){Owner=this}.ShowDialog()==true)
            options=db.ReadOptions();
        Prompt.Focus();
    }
    void Personalize(object sender,RoutedEventArgs e)
    {
        if(new MemoryWindow(db){Owner=this}.ShowDialog()==true)
        {
            UpdateMemory();
            ShowNotice(db.ReadMemory().IsEmpty?"Personal memory cleared. Old messages remain in chat history.":
                "Personal memory saved. Your next local message will use it.");
        }
        Prompt.Focus();
    }
    static bool IsMemoryCommand(string text)
    {
        var first=text.TrimStart().Split((char[]?)null,2,StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return string.Equals(first,"/memory",StringComparison.OrdinalIgnoreCase)
            || string.Equals(first,"/remember",StringComparison.OrdinalIgnoreCase);
    }
    void OpenExamples(object sender,RoutedEventArgs e)
    {
        Dialogs.Examples(this,db);
        LoadChats();
    }
    void Suggest(object sender,RoutedEventArgs e)
    {
        Prompt.Text=((Button)sender).Tag+Environment.NewLine+Prompt.Text;
        Prompt.CaretIndex=Prompt.Text.Length;
        Prompt.Focus();
    }
    void Shortcut(object sender,KeyEventArgs e)
    {
        if(office?.IsVisible==true){office.VoiceShortcut(e);return;}
        if(session!=null)
        {
            if(e.Key==Key.Escape){FinishOrEndChat();e.Handled=true;}
            return;
        }
        if(active==null && Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift))
        {
            if(e.Key==Key.D){e.Handled=true;Dictate(sender,e);}
            if(e.Key==Key.V){e.Handled=true;VoiceChat(sender,e);}
        }
        if(e.Key==Key.OemComma && Keyboard.Modifiers==ModifierKeys.Control && active==null)
        {e.Handled=true;OpenSettings(sender,e);}
        if(e.Key==Key.N && Keyboard.Modifiers==ModifierKeys.Control && active==null)
        {e.Handled=true;NewChat(sender,e);}
        if(e.Key==Key.Escape && active!=null){active.Cancel();e.Handled=true;}
    }
    void PromptKey(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Enter && Keyboard.Modifiers==ModifierKeys.None)
        {e.Handled=true;if(active==null && Send.IsEnabled)SendClick(sender,e);}
    }
    void ModeChanged(object sender,RoutedEventArgs e)
    {
        if(!IsLoaded)return;
        Intro.Text=Model==LocalModel.Vision?"Attach a screenshot and ask about what you see.":"Ask a question, paste code or attach a screenshot.";
        UpdateControls();
    }
    void PromptChanged(object sender,TextChangedEventArgs e) { if(IsLoaded)UpdateControls(); }

    internal static BitmapImage Decode(byte[] bytes,int width)
    {
        using var file=new MemoryStream(bytes);
        var bitmap=new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption=BitmapCacheOption.OnLoad;
        bitmap.StreamSource=file;
        bitmap.DecodePixelWidth=width;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }
    void Attach(object sender,RoutedEventArgs e)
    {
        var dialog=new OpenFileDialog {Filter="PNG and JPEG files|*.png;*.jpg;*.jpeg"};
        if(dialog.ShowDialog(this)!=true)return;
        try
        {
            if(new FileInfo(dialog.FileName).Length>12*1024*1024)throw new ArgumentException("Choose a file under 12 MB.");
            using var stream=File.OpenRead(dialog.FileName);
            var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
            var frame=decoder.Frames[0];
            if(decoder is not (PngBitmapDecoder or JpegBitmapDecoder) || (long)frame.PixelWidth*frame.PixelHeight>24_000_000)
                throw new ArgumentException("Choose a PNG or JPEG up to 24 megapixels.");
            int width=Math.Max(1,(int)(frame.PixelWidth*Math.Min(1.0,1600.0/Math.Max(frame.PixelWidth,frame.PixelHeight))));
            var source=Decode(File.ReadAllBytes(dialog.FileName),width);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source,null,null,null));
            using var data=new MemoryStream();
            encoder.Save(data);
            SetImage(data.ToArray());
            Vision.IsChecked=true;
            ShowNotice("Your image will be saved with the chat on this PC.");
            Prompt.Focus();
        }
        catch(Exception ex) { ShowNotice(ex.Message,true); }
    }
    void Detach(object sender,RoutedEventArgs e) { SetImage(null);ShowNotice(); }
    void SetImage(byte[]? bytes)
    {
        attachment=bytes;
        Preview.Source=bytes==null?null:Decode(bytes,90);
        Attachment.Visibility=bytes==null?Visibility.Collapsed:Visibility.Visible;
        UpdateControls();
    }

    TextBox DisplayText(string value,bool mono=false)
    {
        var box=new TextBox
        {
            Text=value, IsReadOnly=true, Background=Brushes.Transparent, BorderThickness=new Thickness(0),
            Padding=new Thickness(0), TextWrapping=TextWrapping.Wrap, IsReadOnlyCaretVisible=true,
            FontFamily=mono?new FontFamily("Cascadia Mono, Consolas"):FontFamily,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled
        };
        box.SetResourceReference(Control.ForegroundProperty,"Ink");
        box.SetResourceReference(TextBox.CaretBrushProperty,"Ink");
        box.SetResourceReference(Control.FontSizeProperty,mono?"CodeSize":"ChatSize");
        return box;
    }
    void AddUser(string value,byte[]? image)
    {
        var inner=new StackPanel();
        if(image!=null)inner.Children.Add(new Image {Source=Decode(image,260),MaxHeight=170,MaxWidth=260,Margin=new Thickness(0,0,0,8),HorizontalAlignment=HorizontalAlignment.Left});
        inner.Children.Add(DisplayText(value));
        var bubble=new Border {CornerRadius=new CornerRadius(14,14,3,14),HorizontalAlignment=HorizontalAlignment.Right,Child=inner};
        bubble.SetResourceReference(Border.BackgroundProperty,"Tint");
        bubble.SetResourceReference(FrameworkElement.MarginProperty,"UserMargin");
        bubble.SetResourceReference(Border.PaddingProperty,"UserPadding");
        Messages.Children.Add(bubble);
    }
    void AddReply(Turn turn)
    {
        var pane=new StackPanel();
        pane.SetResourceReference(FrameworkElement.MarginProperty,"AssistantMargin");
        bool cloud=turn.Model==CodexBridge.Name;
        var heading=new StackPanel {Orientation=Orientation.Horizontal, Margin=new Thickness(0,0,0,8)};
        heading.Children.Add(new Image {Source=(ImageSource)FindResource("Mark"),Width=23,Height=23});
        heading.Children.Add(new TextBlock {Text=cloud?"Codex  ·  Cloud":turn.Model==LocalModel.Coder?"Jarvis  ·  Coder":"Jarvis  ·  Vision",
            FontWeight=FontWeights.SemiBold,Margin=new Thickness(8,0,0,0),VerticalAlignment=VerticalAlignment.Center});
        pane.Children.Add(heading);
        string[] parts=turn.Answer.Split("\x60\x60\x60");
        for(int i=0;i<parts.Length;i++)
        {
            if(string.IsNullOrWhiteSpace(parts[i]))continue;
            if(i%2==0)pane.Children.Add(DisplayText(parts[i].Trim()));
            else
            {
                string snippet=parts[i];
                int newline=snippet.IndexOf('\n');
                if(newline>=0 && newline<24 && !snippet[..newline].Contains(' '))snippet=snippet[(newline+1)..];
                var block=new Border {CornerRadius=new CornerRadius(8),Child=DisplayText(snippet.TrimEnd(),true),
                    Padding=new Thickness(12),Margin=new Thickness(0,7,0,7)};
                block.SetResourceReference(Border.BackgroundProperty,"Inset");
                pane.Children.Add(block);
            }
        }
        var actions=new WrapPanel {Margin=new Thickness(0,8,0,0)};
        var copy=new Button {Content="Copy"};
        copy.Click+=(_,_)=>{try {Clipboard.SetText(turn.Answer);ShowNotice("Reply copied.");}catch(Exception ex){ShowNotice(ex.Message,true);}};
        actions.Children.Add(copy);
        var read=new Button {Content="Read aloud",ToolTip="Read the reply using the selected Windows voice"};
        read.Click+=(_,_)=>ReadAloud(turn.Answer);
        actions.Children.Add(read);
        if(!cloud)
        {
            var learn=new Button {Content="Learn from this"};
            learn.SetResourceReference(Control.ForegroundProperty,"Blue");
            learn.Click+=(_,_)=>{
                if(session!=null)return;
                var pair=Dialogs.Review(this,turn.Prompt,turn.Answer);
                if(pair is not {} approved)return;
                try {ShowNotice(db.Approve(approved.Prompt,approved.Answer)?"Reviewed example saved on this PC.":"This example is already saved.");LoadChats();}
                catch(Exception ex){ShowNotice(ex.Message,true);}
            };
            actions.Children.Add(learn);
        }
        var save=new Button {Content="Save file…",ToolTip="Preview and save a PDF, text or source file"};
        save.Click+=(_,_)=>ReviewFile(turn.Answer,FileDraft.Detect(turn.Prompt)?.Name??"document.txt");
        actions.Children.Add(save);
        var metrics=turn.Stats.Split('\n',2);
        actions.Children.Add(new TextBlock {Text=metrics[0],Style=(Style)FindResource("Caption"),
            VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(9,0,0,0)});
        pane.Children.Add(actions);
        if(metrics.Length>1)pane.Children.Add(new TextBlock {Text=metrics[1],TextWrapping=TextWrapping.Wrap,
            Style=(Style)FindResource("Caption"),Margin=new Thickness(10,3,0,2)});
        Messages.Children.Add(pane);
    }
    async void SendClick(object sender,RoutedEventArgs e)
    {
        if(session!=null)return;
        if(active!=null){active.Cancel();return;}
        if(IsMemoryCommand(Prompt.Text))
        {
            if(attachment!=null){ShowNotice("Remove the image before using a memory command.",true);return;}
            string text=Prompt.Text.Trim();
            if(text.Equals("/memory",StringComparison.OrdinalIgnoreCase))
            {
                Prompt.Clear();
                Personalize(sender,e);
                return;
            }
            if(!text.StartsWith("/remember",StringComparison.OrdinalIgnoreCase))
            {
                ShowNotice("Use /memory to edit your profile or /remember followed by a fact.",true);
                return;
            }
            try
            {
                bool stored=db.Remember(text["/remember".Length..]);
                Prompt.Clear();
                UpdateMemory();
                ShowNotice(stored?"Saved for all local chats. You can edit this in Personal memory.":"That note is already saved.");
            }
            catch(Exception ex){ShowNotice(ex.Message,true);}
            Prompt.Focus();
            return;
        }
        int before=history.Count;
        await Submit(false);
        if(!lifetime.IsCancellationRequested&&options.ReadReplies&&history.Count>before)
            ReadAloud(history[^1].Answer);
    }
    async void CloudClick(object sender,RoutedEventArgs e)
    {
        if(session!=null||active!=null||attachment!=null||folder!=null||ProjectFiles.HasToken(Prompt.Text)||IsMemoryCommand(Prompt.Text)||ThreadReferences.IsLocalOnly(Prompt.Text))return;
        var pair=Dialogs.Review(this,Prompt.Text,null);
        if(pair is {} review){Prompt.Text=review.Prompt;await Submit(true);}
    }
    async Task Submit(bool cloud)
    {
        string prompt=Prompt.Text.Trim();
        if(cloud && (folder!=null||ProjectFiles.HasToken(prompt)||ThreadReferences.IsLocalOnly(prompt)||IsMemoryCommand(prompt)))
        {ShowNotice("Thread references and memory commands are only available locally.",true);return;}
        var image=attachment;
        if(prompt.Length==0 && image==null)return;
        if(prompt.Length==0)prompt="Describe the image and point out visible problems.";
        if(prompt.Length>16000){ShowNotice("Shorten this message to 16,000 characters or fewer.",true);return;}
        string model=cloud?CodexBridge.Name:Model;
        var draft=cloud?null:FileDraft.Detect(prompt);
        string? previewText=null;
        bool incomplete=false;
        int savedCount=Messages.Children.Count;
        using var job=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        active=job;
        var watch=Stopwatch.StartNew();
        try
        {
            RefreshAccess();
            if(draft!=null&&folder?.Create==false)throw new InvalidOperationException("This folder is read-only. Change access to allow new files or ask for the content in chat.");
            UpdateControls();
            AddUser(prompt,image);
            var stream=DisplayText("");
            Messages.Children.Add(stream);
            Scroll.ScrollToEnd();
            ShowNotice(cloud?"Waiting for Codex…":"Loading the local model…  Press Esc to stop.");
            string text,stats;
            if(cloud)
            {
                text=await CodexBridge.Ask(prompt,job.Token);
                stats=$"{watch.Elapsed.TotalSeconds:0.0} s  ·  ChatGPT plan";
            }
            else
            {
                var source=ThreadReferences.Resolve(prompt,db);
                if(folder!=null)ShowNotice("Reading local project files…  Press Esc to stop.");
                var scope=folder;
                var files=scope==null?ProjectFiles.Collect(null,prompt,job.Token):await Task.Run(()=>ProjectFiles.Collect(scope,prompt,job.Token),job.Token);
                job.Token.ThrowIfCancellationRequested();
                var messages=ContextBuilder.Build(history,model,prompt,image,db.ReadMemory(),source,files,draft,
                    spoken:session!=null&&audioMode==AudioMode.Conversation);
                ShowNotice(files==null?"Loading the local model…  Press Esc to stop.":"Reading  ·  "+files.Caption);
                var result=await local.Chat(model,messages,part=>{
                    if(job.IsCancellationRequested)return;
                    bool follow=Scroll.ScrollableHeight-Scroll.VerticalOffset<55;
                    if(stream.Text.Length==0)ShowNotice("Generating locally…  Press Esc to stop.");
                    stream.AppendText(part);
                    if(follow)Scroll.ScrollToEnd();
                },job.Token,coderLayers:options.MaxGpu?-1:31);
                text=result.Text;
                incomplete=result.Truncated;
                stats=$"{result.OutputRate:0.0} tok/s  ·  {result.OutputTokens} tokens  ·  {result.Seconds:0.0} s"+(result.Truncated?"  ·  Limit reached":"");
                if(source!=null)stats+="\nReferenced  ·  "+source.Description;
                if(files!=null)stats+="\nFiles  ·  "+files.Caption;
                else if(scope?.Automatic==true)stats+="\nNo matching files selected. Use + File for a specific document.";
            }
            job.Token.ThrowIfCancellationRequested();
            long id=db.Append(current,model,prompt,text,image,stats,folder);
            current=id;
            var turn=new Turn(0,model,prompt,text,image,stats);
            history.Add(turn);
            Messages.Children.Remove(stream);
            AddReply(turn);
            Prompt.Clear();
            SetImage(null);
            LoadChats();
            ShowNotice(incomplete?"The model reached its limit. Check the ending before saving this reply.":null,incomplete);
            Scroll.ScrollToEnd();
            if(draft!=null&&!incomplete)previewText=text;
        }
        catch(Exception ex)
        {
            if(lifetime.IsCancellationRequested)return;
            while(Messages.Children.Count>savedCount)Messages.Children.RemoveAt(savedCount);
            ShowNotice(job.IsCancellationRequested?"Stopped. Your draft was kept.":
                ex is OperationCanceledException?"Timed out. Your draft was kept.":
                ex is HttpRequestException?"Couldn’t reach Ollama. Check the connection at the bottom left.":ex.Message,!job.IsCancellationRequested);
            if(ex is HttpRequestException)await CheckServer();
        }
        finally
        {
            active=null;
            if(!lifetime.IsCancellationRequested){ UpdateControls();Prompt.Focus(); }
        }
        if(previewText!=null && draft!=null && !lifetime.IsCancellationRequested)ReviewFile(previewText,draft.Name);
    }
}
