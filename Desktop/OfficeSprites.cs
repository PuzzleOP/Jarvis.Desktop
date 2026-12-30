using System.Windows;
using System.Windows.Media;
using Jarvis.Core;

namespace Jarvis.Desktop;

public sealed partial class PixelOffice
{
    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        if(ActualWidth==0||ActualHeight==0)return;
        pen=drawing;
        var (s,left,top)=Placement();
        pen.PushTransform(new TranslateTransform(left,top));
        pen.PushTransform(new ScaleTransform(s,s));
        pen.PushClip(new RectangleGeometry(new Rect(0,0,W,H)));
        pen.DrawDrawing(backdrop);
        for(int i=0;i<Seats.Length;i++)Sprite(i);
        int pet=frame-petted;
        Cat(124,134-(pet<6?(int)(Math.Sin(pet*Math.PI/6)*6):0));
        if(pet<19)
        {
            int y=114-pet/2;
            R(120,y,4,3,"FF6896");R(125,y,4,3,"FF6896");
            for(int p=0;p<5;p++)R(120+p,y+3+p,9-2*p,1,"FF6896");
        }
        quotes.RemoveAll(q=>frame-q.Start>22);
        foreach(var quote in quotes)
        {
            var (x,y)=Seats[quote.Who];
            Box(x-53,y-42,106,13,"FFF5D7");
            R(x-1,y-30,4,3,"FFF5D7");
            Label(x,y-40,quote.Words,"312842",6.2);
        }
        foreach(int x in new[]{46,154,262})
        {
            int y=77-(frame+x)%7;
            R(x,y,1,3,"FFE5BD");R(x+1,y-1,1,2,"FFE5BD");
        }
        for(int i=0;i<6;i++)
        {
            int x=63+i*12+((frame/4+i)%2)*146;
            if((frame+i*3)%18<5)R(x,11+i%4,2,1,"FFF7BD");
        }
        mail.RemoveAll(m=>frame-m.Tick>15);
        foreach(var flight in mail)
        {
            double t=(frame-flight.Tick)/15d;
            var a=Seats[flight.From];var b=Seats[flight.To];
            int x=(int)(a.X+(b.X-a.X)*t),y=(int)(a.Y+(b.Y-a.Y)*t-12*Math.Sin(Math.PI*t))-12;
            Box(x-8,y-6,16,12,"FFEEB8");
            for(int i=0;i<6;i++){R(x-6+i,y-4+i,2,1,"C77457");R(x+5-i,y-4+i,2,1,"C77457");}
        }
        pen.Pop();pen.Pop();pen.Pop();
    }
    void Sprite(int i)
    {
        var (x,y)=Seats[i];
        var agent=OfficeTeam.Members[i];
        var status=States[i];
        bool active=status is "Working" or "Typing" or "Testing";
        string accent=agent.Color;
        var skin=new[]{"FFC08E","C57D58","F5A875","FFCEA2","E59867","F5B680"}[i];
        var hair=new[]{"344150","412B55","854237","52315C","343B79","633B35"}[i];
        int dy=y-14+(active?frame%4/2:(frame/10+i)%2);
        // Colored sweater, hands and individual hair silhouettes.
        Box(x-10,dy+5,20,9,accent);
        Box(x-9,dy-9,18,17,skin);
        R(x-7,dy-10,14,4,hair);R(x-9,dy-7,18,4,hair);
        R(x-9,dy-4,3,6,hair);R(x+6,dy-4,3,5,hair);
        for(int j=0;j<3;j++)R(x-6+j*4,dy-4,3,1+(j+i)%3,hair);
        if(i==0){Box(x-9,dy-11,17,6,"247466");R(x-7,dy-10,14,3,accent);R(x-1,dy-6,12,2,"164954");}
        if(i==1){R(x-7,dy-12,14,2,accent);R(x-10,dy-10,3,8,accent);R(x+7,dy-10,3,8,accent);}
        if(i==2){R(x-7,dy-11,6,4,hair);R(x-3,dy-13,4,5,hair);R(x+3,dy-11,4,5,hair);}
        if(i==3){Box(x+6,dy-14,8,8,hair);R(x+5,dy-9,4,3,accent);R(x-10,dy-3,4,10,hair);R(x+6,dy-3,4,10,hair);}
        if(i==4)
        {
            Box(x-13,dy-10,6,9,hair);Box(x+7,dy-10,6,9,hair);
            R(x-9,dy-9,18,2,accent);R(x-10,dy-11,4,4,"F2B6DC");
        }
        if(i==5)
        {
            R(x-6,dy-12,12,4,hair);R(x-8,dy-10,7,4,"825448");R(x+5,dy-12,3,3,"FFD479");
            R(x-6,dy+5,12,3,hair);R(x-3,dy+7,6,2,hair);
            R(x-2,dy+9,4,2,"FFF6C3");R(x-1,dy+11,2,3,"AA4F45");
        }
        foreach(int side in new[]{-1,1})
        {
            int cx=x+side*4;
            if(i is 2 or 5){Box(cx-3,dy-2,7,6,"FFD6A3");R(x-1,dy,3,1,hair);}
            R(cx-1,dy,2,(frame+7*i)%39<2?1:3,"26223D");
            R(cx-2,dy+4,3,1,"E8876F");
            if(i==1)Box(x+side*10-2,dy-4,5,8,"8464DA");
            R(x+side*8-2,y-4,5,6,accent);
            Box(x+side*7-2,y-1+(active?(frame+i+side+1)%4/2:0),5,4,skin);
        }
        R(x-1,dy+5,2,1,"A75645");
        // Status lights and animated code lines.
        R(x+23,y-4,4,8,"443950");R(x+19,y+3,12,2,"473D53");
        Box(x+14,y-13,22,15,"58536C");R(x+16,y-11,18,10,"1B293F");
        for(int n=0;n<3;n++)R(x+18,y-10+n*3,active?4+((frame*3+n*4)%10):10-n*3,1,active?accent:"536381");
        R(x+31,y,2,1,active?"ABFF84":"B58375");
        if(active)
        {
            Box(x-37,y-26,21,13,"FFF3C9");
            R(x-22,y-14,4,3,"FFF3C9");
            for(int k=0;k<3;k++)R(x-33+k*5,y-20-((k+frame/2)%3==0?2:0),3,3,"47385E");
        }
        else if(status=="Idle"&&(frame/14+i)%3==0)Label(x-19,y-25-frame%14/5,"z","FFE8CB",8);
        bool chosen=(Selected&(1<<i))!=0;
        Box(x-34,y+19,68,14,active?"2F2850":"251F38",chosen?accent:"65506A");
        R(x-30,y+24,4,4,active?"A3FC90":chosen?accent:"756983");
        Label(x+3,y+21,agent.Name+" / "+status,chosen?"FFF1D6":"C8B3BD",6.8);
    }
    void Cat(int x,int y)
    {
        int flick=frame/5%3;
        R(x+6,y-4,10,4,"312537");R(x+14,y-8+flick,3,7-flick,"312537");R(x+14,y-8+flick,3,2,"FFE3AC");
        Box(x-8,y-10,19,12,"493852");R(x-6,y-6,13,6,"FDE7BE");
        R(x-10,y-15,3,6,"2F2638");R(x-2,y-15,3,6,"2F2638");
        Box(x-11,y-12,13,10,"3B3046");R(x-6,y-7,3,2,"F69991");
        foreach(int a in new[]{-9,-3})R(x+a,y-9,2,(frame/20)%3==0?2:1,"FFE89C");
    }
}
