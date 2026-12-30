using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Jarvis.Core;

namespace Jarvis.Desktop;

// Original room drawn in a fixed pixel grid. Cache the scenery, animate just the sprites and messages.
public sealed partial class PixelOffice:FrameworkElement
{
    const int W=352,H=210;
    static readonly (int X,int Y)[] Seats=[(77,84),(275,84),(77,161),(275,161)];
    static readonly Dictionary<string,Brush> Palette=[];
    readonly DispatcherTimer clock=new(){Interval=TimeSpan.FromMilliseconds(125)};
    readonly DrawingGroup backdrop=new();
    DrawingContext pen=null!;
    int frame;
    int petted=-100;
    readonly List<(int Who,string Words,int Start)> quotes=[];
    public void Bubble(int index,string text)
    {
        if(!clock.IsEnabled)return;
        var words=string.Join(" ",text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));
        if(words.Length>26)words=words[..(char.IsHighSurrogate(words[25])?25:26)]+"…";
        quotes.RemoveAll(q=>q.Who==index);
        quotes.Add((index,words,frame));
    }
    public string[] States {get;}=["Idle","Idle","Idle","Idle"];
    public int Selected {get;set;}=15;
    public event Action<int>? Pick;
    readonly List<(int From,int To,int Tick)> mail=[];
    public PixelOffice()
    {
        RenderOptions.SetEdgeMode(this,EdgeMode.Aliased);
        using(var drawing=backdrop.Open()){pen=drawing;Room();}
        backdrop.Freeze();
        clock.Tick+=(_,_)=>{frame++;InvalidateVisual();};
        IsVisibleChanged+=(_,_)=>clock.IsEnabled=IsVisible&&SystemParameters.ClientAreaAnimation;
        Unloaded+=(_,_)=>clock.Stop();
        MouseMove+=(_,e)=>Cursor=Hit(e.GetPosition(this))!=-1?Cursors.Hand:Cursors.Arrow;
        MouseLeftButtonDown+=(_,e)=>{int i=Hit(e.GetPosition(this));if(i>=0)Pick?.Invoke(i);else if(i==-2){petted=frame;InvalidateVisual();}};
    }
    int Hit(Point p)
    {
        var (s,left,top)=Placement();
        if(Math.Abs(p.X-left-s*176)<s*18&&Math.Abs(p.Y-top-s*155)<s*12)return -2;
        return Array.FindIndex(Seats,d=>Math.Abs(p.X-left-s*d.X)<s*43&&Math.Abs(p.Y-top-s*d.Y)<s*34);
    }
    (double Scale,double X,double Y) Placement()
    {
        double s=Math.Min(ActualWidth/W,ActualHeight/H);
        return (s,(ActualWidth-s*W)/2,(ActualHeight-s*H)/2);
    }
    public void Fly(int from,int to)
    {
        if(from>=0&&to>=0&&from<4&&to<4&&from!=to)mail.Add((from,to,frame));
    }
    public void ClearMail(){mail.Clear();quotes.Clear();}
    static Brush Ink(string hex)
    {
        if(!Palette.TryGetValue(hex,out var b))Palette[hex]=b=Theme.Brush(hex.TrimStart('#'));
        return b;
    }
    void R(int x,int y,int w,int h,string c)=>pen.DrawRectangle(Ink(c),null,new Rect(x,y,w,h));
    void Label(int x,int y,string value,string c,double size=6.4)
    {
        var text=new FormattedText(value,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Consolas"),FontStyles.Normal,FontWeights.Bold,FontStretches.Normal),size,Ink(c),1);
        pen.DrawText(text,new Point(x-text.Width/2,y));
    }
    void Box(int x,int y,int w,int h,string c,string edge="241C37")
    {
        R(x+1,y,w-2,h,edge);R(x,y+1,w,h-2,edge);R(x+1,y+1,w-2,h-2,c);
    }
    void Room()
    {
        var rng=new Random(44);
        R(0,0,W,H,"201E35");
        // Wide wood planks with staggered joints, bevels and grain.
        for(int row=0;row<18;row++)
        {
            int y=46+row*9;
            for(int x=-(row%3)*14;x<W;x+=42)
            {
                string[] wood=["AE6955","B47157","B6755B","B37059","B9745C","C17E60"];
                R(x,y,42,9,"925550");R(x,y,41,8,wood[rng.Next(wood.Length)]);
                R(x+1,y,39,1,"D08B66");
                R(x+rng.Next(2,20),y+rng.Next(2,5),rng.Next(5,20),1,"AA6553");
                R(x+rng.Next(1,29),y+6,7,1,"CE8563");
                R(x+2,y+3,1,1,"935347");
            }
        }
        R(0,0,W,50,"373051");R(0,2,W,42,"554869");
        for(int i=0;i<18;i++){R(i*20,2,1,42,"473C60");R(i*20+1,2,1,42,"685677");}
        R(0,0,W,4,"27233F");R(0,4,W,2,"826481");R(0,43,W,1,"AA736D");R(0,48,W,4,"774652");
        R(0,52,W,3,"995451");
        foreach(int x in new[]{56,204})
        {
            Box(x-3,6,98,38,"996868");
            R(x,8,92,32,"27284C");
            for(int i=0;i<6;i++)R(x+1,9+i*5,90,5,new[]{"303768","44427C","635290","965F9A","CD7898","FFB284"}[i]);
            for(int i=0;i<27;i++)R(x+2+rng.Next(87),10+rng.Next(15),1,1,"FCD9A6");
            if(x==204){R(265,12,7,9,"FFF1BD");R(264,13,9,7,"FFF1BD");R(268,11,6,7,"46427A");}
            for(int i=1;i<90;)
            {
                int h=rng.Next(7,21),w=Math.Min(91-i,rng.Next(5,13));
                R(x+i,39-h,w,h,"393564");
                if(h>15)R(x+i+2,35-h,1,5,"393564");
                for(int f=1;f<w-1;f+=3)for(int k=0;k<h-3;k+=4)
                    R(x+i+f,41-h+k,2,2,rng.Next(3)==0?"FFBE78":"615996");
                i+=w+1;
            }
            for(int i=0;i<4;i++){R(x+30*i,8,2,32,"2A294A");R(x+30*i,8,1,32,"746084");}
            R(x,19,92,2,"363055");R(x-4,40,100,3,"DE9169");R(x-4,43,100,2,"58374D");
        }
        // Clock, framed print and looping fairy lights.
        Box(166,12,20,20,"30283D");R(168,14,16,16,"E4AD7B");R(169,15,14,14,"FFE2A1");
        R(175,16,2,7,"473850");R(176,21,5,2,"473850");R(175,21,2,2,"D96154");
        Box(162,35,28,9,"312B49");Label(176,35,"HQ","FBC383",7);
        foreach(int start in new[]{1,302})
        {
            for(int i=0;i<49;i++)
            {
                int y=5+(int)(7*Math.Sin(i*Math.PI/48));
                R(start+i,y,1,1,"282742");
                if(i%8==3){R(start+i-1,y+1,3,4,"DA8866");R(start+i,y+1,2,3,"FFEA9C");}
            }
        }
        Shelf(7,19);Shelf(313,19);
        for(int col=0;col<2;col++)for(int row=0;row<2;row++)Plant(42+col*268,49+row*146,1);
        Plant(124,48,0);Plant(229,48,0);
        // Lounge and patterned carpet.
        R(132,88,89,96,"864E51");Box(131,85,89,96,"DFA16D","66394B");
        R(133,87,85,92,"304760");R(135,89,81,88,"55817B");R(136,90,79,86,"2C4D60");
        for(int i=138;i<214;i+=5){R(i,91,2,2,"E99968");R(i,173,2,2,"E99968");}
        for(int y=94;y<173;y+=5){R(137,y,2,2,"E99968");R(213,y,2,2,"E99968");}
        for(int i=0;i<5;i++)
        {
            int a=16-i*3;
            for(int n=-a;n<=a;n++)R(176+n,135-Math.Abs(n)+a,1,1,"538880");
            for(int n=-a;n<=a;n++)R(176+n,135+Math.Abs(n)-a,1,1,"538880");
        }
        R(142,85,68,19,"68404D");
        Box(143,64,66,35,"294459");Box(145,62,62,23,"2D797E");
        for(int x=147;x<204;x+=20)
        {
            Box(x,65,19,14,"55AE9B","286279");R(x+2,66,15,2,"89D1AC");
            Box(x,79,19,13,"44988C","286279");R(x+2,80,15,2,"6EC2A6");
        }
        foreach(int x in new[]{141,204}){Box(x,73,8,23,"42968F");R(x+1,74,6,10,"72C8AB");}
        Box(151,72,10,10,"FFB351","A65A51");R(153,73,6,1,"FFE09B");
        Box(190,73,10,10,"CF6481","A04667");R(191,74,8,1,"FF9B8A");
        Box(154,113,44,20,"573349");Box(154,109,44,19,"CC7A52");R(156,110,40,14,"F4B775");
        R(158,112,36,1,"FFE09E");Mug(162,115,"F47B68");Mug(187,117,"55BDAB");
        Box(171,113,11,9,"D9615B");R(172,114,9,5,"FFD097");R(174,115,5,1,"8E534F");
        Plant(148,165,0);
        for(int x=0;x<2;x++)
        {
            int a=x*328;
            if(a==0){R(a,0,4,H,"221F37");R(a+1,55,3,H-55,"6B424B");}
            Box(a+5,85,17,38,"503F5F");R(a+6,86,15,12,"897893");
            for(int n=0;n<3;n++){Box(a+7,99+n*7,13,7,"776783");R(a+11,101+n*7,5,1,"FFCB83");}
            Plant(a+13,95,0);
        }
        R(347,0,5,H,"332641");R(0,201,W,9,"593747");R(0,202,W,2,"9D645A");R(0,207,W,3,"251F36");
        // A little sleeping rug beside the cat.
        Box(160,155,35,14,"B85161");R(163,157,29,10,"E88766");R(166,158,22,6,"FFB775");
        foreach(var seat in Seats)
        {
            var (x,y)=seat;
            R(x-36,y+6,75,14,"905451");
            Box(x-13,y-19,26,27,"343653");R(x-10,y-17,20,23,"535B7D");
            Box(x-36,y,72,17,"7F4246");R(x-33,y+11,5,8,"513244");R(x+28,y+11,5,8,"513244");
            Box(x-38,y-2,76,14,"E4945F");R(x-36,y-1,72,9,"FFC781");R(x-35,y-1,70,1,"FFE4A1");
            R(x-33,y+5,64,1,"EBAB69");R(x-37,y+10,74,1,"AD5945");
            Box(x-11,y+1,21,7,"4C435A");R(x-9,y+2,17,3,"B79994");
            for(int j=0;j<8;j++)R(x-8+j*2,y+3,1,1,"655572");
            Box(x+12,y+1,4,6,"746380");
            Mug(x-23,y+1,"F88364");
        }
        for(int i=0;i<2;i++){Plant(17+i*317,187,1);Plant(115+i*122,190,0);}
    }
    void Shelf(int x,int y)
    {
        Box(x,y,32,33,"85494C");R(x+2,y+2,28,28,"392B45");
        for(int j=0;j<2;j++)
        {
            for(int k=0;k<7;k++)
            {
                var h=6+(j*3+k*2)%6;
                R(x+3+k*4,y+14+j*14-h,3,h,new[]{"E57666","70B0A0","996CBA","E6B064","82AEC8"}[(j+k)%5]);
                R(x+3+k*4,y+11+j*14,3,1,"FFD199");
            }
            R(x+1,y+14+j*14,30,2,"D98B65");
        }
        R(x+1,y+1,30,1,"EFBA7C");
    }
    void Mug(int x,int y,string c)
    {
        R(x-4,y-3,8,6,"713E4B");R(x-3,y-2,6,5,c);R(x-2,y-3,4,2,"562D42");R(x+4,y-2,1,4,c);
    }
    void Plant(int x,int y,int big)
    {
        R(x-7,y-1,16,3,"673B4A");Box(x-6,y-9,13,10,"BC5D4B");R(x-6,y-8,11,2,"FFB16A");R(x-4,y-5,2,4,"E77C55");
        R(x-1,y-17-big*6,2,10+big*6,"31524C");
        for(int n=0;n<3+big*2;n++)
        {
            int dx=x+(n%2==0?-8:0),dy=y-13-n*3;
            R(dx,dy-2,8,6,"235457");R(dx+1,dy-3,6,5,n%2==0?"56B477":"388779");
            R(dx+2,dy-3,4,2,"94D478");
        }
    }
}
