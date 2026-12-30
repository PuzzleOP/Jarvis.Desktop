using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;

namespace Jarvis.Desktop;

// WINDOWPLACEMENT stores the restore rectangle in workspace pixels even when maximized.
// Passing it back to the same API avoids converting through WPF's current display scale.
public sealed record WindowGeometry(int Left,int Top,int Right,int Bottom,bool Maximized)
{
    static readonly string PathName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "JarvisDesktop","window.json");

    [StructLayout(LayoutKind.Sequential)]
    struct Placement
    {
        public int Length,Flags,Show,MinX,MinY,MaxX,MaxY,Left,Top,Right,Bottom;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct Monitor { public int Size; public Rect Bounds,Work; public int Flags; }
    delegate bool Visit(nint monitor,nint dc,nint bounds,nint data);
    [DllImport("user32")] static extern bool EnumDisplayMonitors(nint dc,nint clip,Visit callback,nint data);
    [DllImport("user32")] static extern bool GetMonitorInfoW(nint monitor,ref Monitor info);
    [DllImport("user32")] static extern bool GetWindowPlacement(nint handle,ref Placement state);
    [DllImport("user32")] static extern bool SetWindowPlacement(nint handle,ref Placement state);

    public static WindowGeometry? Capture(Window window)
    {
        var p=new Placement{Length=Marshal.SizeOf<Placement>()};
        if(!GetWindowPlacement(new WindowInteropHelper(window).Handle,ref p))return null;
        return new(p.Left,p.Top,p.Right,p.Bottom,p.Show==3||p.Show==2&&(p.Flags&2)!=0);
    }

    public static void Remember(Window window)
    {
        try
        {
            if(Capture(window) is not {} state)return;
            File.WriteAllText(PathName+".tmp",JsonSerializer.Serialize(state));
            File.Move(PathName+".tmp",PathName,true);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
    }

    public static WindowGeometry Choose(WindowGeometry? saved,IReadOnlyList<WindowGeometry> screens)
    {
        if(saved is {} s&&(long)s.Right-s.Left is >=200 and <=65536&&(long)s.Bottom-s.Top is >=100 and <=65536&&
            screens.Any(area=>Math.Min(s.Right,area.Right)-Math.Max(s.Left,area.Left)>=100&&
                s.Top>=area.Top-24&&s.Top<area.Bottom-32))return s;
        var screen=screens.MaxBy(area=>area.Right)!;
        int w=Math.Min(1320,screen.Right-screen.Left);
        int h=Math.Min(908,screen.Bottom-screen.Top);
        int x=screen.Left+(screen.Right-screen.Left-w)/2;
        int y=screen.Top+(screen.Bottom-screen.Top-h)/2;
        return new(x,y,x+w,y+h,false);
    }

    public static void Restore(Window window)
    {
        WindowGeometry? saved=null;
        try { if(File.Exists(PathName))saved=JsonSerializer.Deserialize<WindowGeometry>(File.ReadAllText(PathName)); }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException) { }
        var screens=new List<WindowGeometry>();
        EnumDisplayMonitors(0,0,(monitor,_,_,_)=>{
            var info=new Monitor{Size=Marshal.SizeOf<Monitor>()};
            if(GetMonitorInfoW(monitor,ref info))
            {
                var b=info.Bounds;
                screens.Add(new(b.Left,b.Top,b.Left+info.Work.Right-info.Work.Left,b.Top+info.Work.Bottom-info.Work.Top,false));
            }
            return true;
        },0);
        if(screens.Count!=0)Choose(saved,screens).Apply(window);
    }
    public bool Apply(Window window)
    {
        var handle=new WindowInteropHelper(window).Handle;
        var p=new Placement{Length=Marshal.SizeOf<Placement>(),Left=Left,Top=Top,Right=Right,Bottom=Bottom,
            MinX=-1,MinY=-1,MaxX=-1,MaxY=-1,Show=1};
        if(!SetWindowPlacement(handle,ref p))return false;
        if(!Maximized)return true;
        p.Show=3;
        return SetWindowPlacement(handle,ref p);
    }
}
