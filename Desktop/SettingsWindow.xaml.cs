using Jarvis.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Jarvis.Desktop;

public partial class SettingsWindow : Window
{
    readonly Library db;
    readonly Appearance original;
    Appearance current;
    bool committed;
    bool loading;
    readonly IDesktopSpeech speech;
    DesktopOptions options;
    CancellationTokenSource? sample;
    bool devicesLoaded;
    CancellationTokenSource? finishTest;
    public SettingsWindow(Library storage,IDesktopSpeech? audio=null,DesktopOptions? initial=null)
    {
        db=storage;
        speech=audio??new WindowsSpeech();
        options=initial??db.ReadOptions();
        original=current=db.ReadAppearance();
        InitializeComponent();
        foreach(var mode in Enum.GetValues<ColorMode>())
        {
            var label=mode==ColorMode.System?"Follow Windows":mode.ToString();
            Add(Modes,mode,label,Miniature(mode,label),()=>current=current with {Mode=mode});
        }
        foreach(var accent in Enum.GetValues<Accent>())
        {
            var panel=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
            panel.Children.Add(new Ellipse{Width=17,Height=17,Fill=Theme.Swatch(accent),Margin=new Thickness(0,0,6,0)});
            panel.Children.Add(new TextBlock{Text=accent.ToString(),VerticalAlignment=VerticalAlignment.Center});
            Add(Swatches,accent,accent.ToString(),panel,()=>current=current with {Accent=accent});
        }
        foreach(int size in new[]{14,16,18,20})
            Add(Sizes,size,size.ToString(),LabelText(size.ToString()),()=>current=current with {TextSize=size});
        Add(Spacing,false,"Roomy",LabelText("Roomy"),()=>current=current with {Compact=false});
        Add(Spacing,true,"Compact",LabelText("Compact"),()=>current=current with {Compact=true});
        foreach(var (rate,label) in new[]{(-4,"Slowest"),(-2,"Slower"),(0,"Normal"),(2,"Faster"),(4,"Fastest")})
            Add(Speeds,rate,label,LabelText(label),()=>options=options with {Rate=rate});
        UpdateSelection();
        Deactivated+=(_,_)=>sample?.Cancel();
        Closed+=(_,_)=>{sample?.Cancel();if(!committed)Theme.Apply(original);};
    }
    static TextBlock LabelText(string text)=>new(){Text=text,TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
    void Add(Panel group,object tag,string label,FrameworkElement content,Action select)
    {
        var choice=new RadioButton{Content=content,Style=(Style)FindResource("Choice"),Tag=tag,GroupName=group.Name};
        System.Windows.Automation.AutomationProperties.SetName(choice,label);
        choice.Checked+=(_,_)=>{
            if(loading)return;
            select();
            Theme.Apply(current);
        };
        group.Children.Add(choice);
    }
    void UpdateSelection()
    {
        loading=true;
        void Mark(Panel group,object tag)
        {
            foreach(RadioButton option in group.Children)option.IsChecked=Equals(option.Tag,tag);
        }
        Mark(Modes,current.Mode);
        Mark(Swatches,current.Accent);
        Mark(Sizes,current.TextSize);
        Mark(Spacing,current.Compact);
        Mark(Speeds,options.Rate);
        MaxGpu.IsChecked=options.MaxGpu;
        ReadReplies.IsChecked=options.ReadReplies;
        if(devicesLoaded)SelectDevices();
        loading=false;
        Theme.Apply(current);
    }
    static StackPanel Miniature(ColorMode mode,string label)
    {
        var panel=new StackPanel();
        bool light=mode==ColorMode.Light;
        bool split=mode==ColorMode.System;
        bool navy=mode==ColorMode.Midnight;
        var bg=Theme.Brush(light?"FAFCFF":navy?"0D1423":"191A21");
        var side=Theme.Brush(light||split?"E2E8F3":navy?"25344F":"313341");
        var ink=Theme.Brush(light?"7E8BA1":"79859F");
        var grid=new Grid{Height=65,ClipToBounds=true};
        grid.ColumnDefinitions.Add(new(){Width=new GridLength(split?0.5:0.28,GridUnitType.Star)});
        grid.ColumnDefinitions.Add(new(){Width=new GridLength(split?0.5:0.72,GridUnitType.Star)});
        grid.Children.Add(new Border{Background=side,CornerRadius=new CornerRadius(5,0,0,5)});
        var canvas=new Border{Background=bg,CornerRadius=new CornerRadius(0,5,5,0)};
        Grid.SetColumn(canvas,1);grid.Children.Add(canvas);
        var stack=new StackPanel{Margin=new Thickness(8,10,8,0)};
        var reply=new Border{Height=10,Width=42,HorizontalAlignment=HorizontalAlignment.Right,CornerRadius=new CornerRadius(4)};
        reply.SetResourceReference(Border.BackgroundProperty,"Solid");
        stack.Children.Add(reply);
        foreach(double width in new[]{48d,34d})stack.Children.Add(new Border{Width=width,Height=4,CornerRadius=new CornerRadius(2),Margin=new Thickness(0,6,0,0),Background=ink,HorizontalAlignment=HorizontalAlignment.Left});
        stack.Children.Add(new Border{Height=9,Margin=new Thickness(0,6,0,0),CornerRadius=new CornerRadius(3),BorderBrush=ink,BorderThickness=new Thickness(1)});
        Grid.SetColumn(stack,1);grid.Children.Add(stack);
        panel.Children.Add(grid);
        var caption=LabelText(label);
        caption.Margin=new Thickness(0,7,0,2);
        panel.Children.Add(caption);
        return panel;
    }
    void SwitchPage(object sender,RoutedEventArgs e)
    {
        if(LookPage==null)return;
        sample?.Cancel();
        LookPage.Visibility=sender==LookTab?Visibility.Visible:Visibility.Collapsed;
        VoicePage.Visibility=sender==VoiceTab?Visibility.Visible:Visibility.Collapsed;
        PerformancePage.Visibility=sender==PerformanceTab?Visibility.Visible:Visibility.Collapsed;
        PageScroll.ScrollToTop();
        if(sender!=VoiceTab||devicesLoaded)return;
        bool Load(ComboBox box,Func<string[]> get,string missing)
        {
            string[] items;
            try {items=get();} catch(Exception){items=[];}
            box.IsEnabled=items.Length>0;
            box.ItemsSource=items.Length>0?items:[missing];
            return box.IsEnabled;
        }
        var canListen=Load(Recognizer,speech.Recognizers,"No Windows speech language available");
        TestMic.IsEnabled=canListen;
        ListenSample.IsEnabled=ReadReplies.IsEnabled=Load(Speaker,speech.Speakers,"No Windows speaking voice available");
        if(!canListen||!ListenSample.IsEnabled)
            DeviceError("Install a speech language and voice in Windows Settings, then reopen Jarvis settings.");
        devicesLoaded=true;
        SelectDevices();
    }
    void SelectDevices()
    {
        static void Select(ComboBox box,string value)=>box.SelectedIndex=Math.Max(0,box.Items.IndexOf(value));
        Select(Recognizer,options.Recognizer);
        Select(Speaker,options.Speaker);
    }
    DesktopOptions SelectedOptions()=>options with
    {
        Recognizer=devicesLoaded&&Recognizer.IsEnabled?(string)Recognizer.SelectedItem:options.Recognizer,
        Speaker=devicesLoaded&&Speaker.IsEnabled?(string)Speaker.SelectedItem:options.Speaker,
        ReadReplies=ReadReplies.IsChecked==true,
        MaxGpu=MaxGpu.IsChecked==true
    };
    void DeviceError(string message)
    {
        DeviceNotice.Text=message;
        DeviceNotice.Visibility=Visibility.Visible;
    }
    async void TestMicrophone(object sender,RoutedEventArgs e)
    {
        if(sample!=null)
        {
            if(finishTest!=null){MicStatus.Text="Finishing…";finishTest.Cancel();}
            else sample.Cancel();
            return;
        }
        using var source=new CancellationTokenSource();
        using var finish=new CancellationTokenSource();
        sample=source;
        var selected=SelectedOptions();
        finishTest=speech.FinishOnStop(selected)?finish:null;
        TestMic.Content=finishTest==null?"Stop":"Finish";
        Heard.Text="";
        MicStatus.Text="Listening · Speak one sentence";
        ListenSample.IsEnabled=false;
        Recognizer.IsEnabled=false;
        try
        {
            var config=selected;
            var progress=new Progress<string>(s=>{if(sample==source&&!source.IsCancellationRequested)Heard.Text=s;});
            var status=new Progress<string>(s=>{if(sample==source&&!source.IsCancellationRequested)
                MicStatus.Text=s.Contains("Transcribing")?"Transcribing locally…":s.Contains("Hearing")?"Hearing speech · Pause to finish":"Listening · Speak one sentence";});
            var result=await speech.Listen(config,true,progress,finish.Token,source.Token,status);
            source.Token.ThrowIfCancellationRequested();
            Heard.Text=result.Text;
            MicStatus.Text=result.Text.Length==0?"No clear speech. Check the default microphone and try again.":"Heard locally · Nothing sent or saved";
        }
        catch(OperationCanceledException){Heard.Text="";MicStatus.Text="Test stopped.";}
        catch(Exception){Heard.Text="";MicStatus.Text="Could not transcribe. Check the microphone or try another recognizer.";}
        finally
        {
            sample=null;finishTest=null;TestMic.Content="Test microphone";Recognizer.IsEnabled=true;
            ListenSample.IsEnabled=Speaker.IsEnabled;
        }
    }
    async void TestVoice(object sender,RoutedEventArgs e)
    {
        if(sample!=null){sample.Cancel();return;}
        using var source=new CancellationTokenSource();
        sample=source;
        ListenSample.Content="Stop";TestMic.IsEnabled=false;
        try {await speech.Speak(SelectedOptions(),"Hello, I'm Jarvis. This is how I will sound.",source.Token);}
        catch(OperationCanceledException){}
        catch(Exception){DeviceError("Could not play the sample. Check your Windows output device and selected voice.");}
        finally {sample=null;ListenSample.Content="Test voice";TestMic.IsEnabled=Recognizer.IsEnabled;}
    }
    void Reset(object sender,RoutedEventArgs e)
    {
        sample?.Cancel();
        if(VoiceTab.IsChecked==true)options=new(MaxGpu:MaxGpu.IsChecked==true);
        else if(PerformanceTab.IsChecked==true){MaxGpu.IsChecked=false;return;}
        else {current=new();options=SelectedOptions();}
        UpdateSelection();
    }
    void Save(object sender,RoutedEventArgs e)
    {
        try {db.SaveSettings(current,SelectedOptions());committed=true;DialogResult=true;}
        catch(Exception ex){MessageBox.Show(this,ex.Message,"Could not save settings");}
    }
}
