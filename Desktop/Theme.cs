using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Jarvis.Core;
using Microsoft.Win32;

namespace Jarvis.Desktop;

public static class Theme
{
    public static Appearance Current {get;private set;}=new();
    public static bool IsDark {get;private set;}
    static bool attached;
    static bool SystemDark()
    {
        try {return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "AppsUseLightTheme",1) is int setting && setting==0;}
        catch(Exception e)when(e is UnauthorizedAccessException or System.Security.SecurityException){return false;}
    }
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
    static void TitleBar(Window w)
    {
        var handle=new WindowInteropHelper(w).Handle;
        int enabled=IsDark?1:0;
        if(handle!=IntPtr.Zero)DwmSetWindowAttribute(handle,20,ref enabled,sizeof(int));
    }
    public static SolidColorBrush Brush(string hex)
    {
        var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString("#"+hex));
        brush.Freeze();
        return brush;
    }
    static readonly Dictionary<Accent,(string Main,string DarkText,string Tint,string DarkTint)> Accents=new(){
        [Accent.Indigo]=("4557CF","A9B5FF","E9EEFF","293258"),
        [Accent.Ocean]=("0866B9","83C7FF","E1F1FF","163A57"),
        [Accent.Teal]=("00766E","67E1D0","DCF5F1","153E40"),
        [Accent.Plum]=("7942BF","CEAAFF","F1E9FF","3D2955"),
        [Accent.Rose]=("B53165","FF99BC","FFE6F0","50253A")
    };
    public static SolidColorBrush Swatch(Accent accent)=>Brush(Accents[accent].Main);
    public static void Apply(Appearance settings)
    {
        var app=Application.Current;
        if(!attached)
        {
            attached=true;
            EventManager.RegisterClassHandler(typeof(Window),FrameworkElement.LoadedEvent,
                new RoutedEventHandler((sender,_)=>TitleBar((Window)sender)));
            SystemEvents.UserPreferenceChanged+=WindowsChanged;
            app.Exit+=(_,_)=>SystemEvents.UserPreferenceChanged-=WindowsChanged;
        }
        Current=settings.Validated();
        var resolved=Current.Resolve(SystemDark());
        IsDark=resolved!=ColorMode.Light;
        var night=resolved==ColorMode.Midnight;
        var colors=Accents[Current.Accent];
        var r=app.Resources;
        void Set(string token,string light,string dark,string? midnight=null)=>
            r[token]=Brush(!IsDark?light:night&&midnight!=null?midnight:dark);
        Set("Canvas","FDFEFF","1A1B21","0D1423");
        Set("Sidebar","F1F4F8","131419","080F1C");
        Set("Surface","FFFFFF","24262F","162237");
        Set("Inset","EFF2F7","20222B","111D30");
        Set("Hover","E5EBF4","30333F","24324A");
        Set("Line","DDE3ED","343742","243450");
        Set("Edge","CBD4E3","494D5B","374D6A");
        Set("Ink","1B2434","F1F2F7","EDF3FF");
        Set("Muted","535F73","B2B6C8","AABBD4");
        Set("Faint","65738A","9B9FB3","93ABC8");
        Set("Danger","AC2945","FF9BAF","FF9BAF");
        Set("Blue",colors.Main,colors.DarkText);
        Set("Solid",colors.Main,colors.Main);
        Set("Tint",colors.Tint,colors.DarkTint);
        Set("HoverWash","120F1F52","18FFFFFF");
        Set("PressWash","22233266","28FFFFFF");
        Set("Online","1C845A","56DBA6");
        r["ModeLabel"]=Current.Mode.ToString();
        r["ChatSize"]=(double)Current.TextSize;
        r["CodeSize"]=(double)Current.TextSize-1;
        r["UserMargin"]=new Thickness(48,Current.Compact?6:17,0,Current.Compact?9:19);
        r["UserPadding"]=Current.Compact?new Thickness(12,7,12,7):new Thickness(14,11,14,11);
        r["AssistantMargin"]=new Thickness(0,0,0,Current.Compact?0:9);
        r["ChatItemPadding"]=new Thickness(10,Current.Compact?6:10,10,Current.Compact?6:10);
        r["ChatWidth"]=Current.Compact?950d:820d;
        r[SystemColors.WindowBrushKey]=r["Surface"];
        r[SystemColors.ControlBrushKey]=r["Surface"];
        r[SystemColors.WindowTextBrushKey]=r["Ink"];
        r[SystemColors.ControlTextBrushKey]=r["Ink"];
        r[SystemColors.HighlightBrushKey]=r["Solid"];
        r[SystemColors.HighlightTextBrushKey]=Brush("FFFFFF");
        r[SystemColors.MenuBrushKey]=r["Surface"];
        r[SystemColors.MenuTextBrushKey]=r["Ink"];
        foreach(Window w in app.Windows)TitleBar(w);
    }
    static void WindowsChanged(object sender,UserPreferenceChangedEventArgs e)
    {
        var app=Application.Current;
        if(app==null||app.Dispatcher.HasShutdownStarted)return;
        app.Dispatcher.InvokeAsync(()=>{if(Current.Mode==ColorMode.System)Apply(Current);});
    }
}
