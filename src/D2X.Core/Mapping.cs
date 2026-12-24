using System;
using System.Buffers.Binary;

namespace D2X;

readonly record struct Frame(byte LX,byte LY,byte RX,byte RY,byte LT,byte RT,int Bits,short Pitch,short Yaw,int Battery,bool Charging,bool Full,bool BT,int TouchX=-1,int TouchY=-1,int Finger=-1,int TouchX2=-1,int TouchY2=-1,int Finger2=-1)
{
    public int Contacts=>(Finger>=0?1:0)+(Finger2>=0?1:0);
    static (int id,int x,int y) Contact(ReadOnlySpan<byte> data){
        if((data[0]&128)!=0)return (-1,-1,-1);
        return (data[0],data[1]+((data[2]&15)<<8),(data[2]>>4)+(data[3]<<4));
    }
    public bool Held(int i) => (Bits & (1<<i))!=0;
    public static bool Parse(ReadOnlySpan<byte> b,out Frame frame)
    {
        frame=default;
        if(b.Length<10 || b[0] is not (1 or 0x31)) return false;
        if(b[0]==1 && b.Length is not (10 or 64 or 78))return false;
        bool bt=b[0]==0x31 || b.Length!=64;
        bool full=b[0]==0x31 || b.Length==64;
        if(b[0]==0x31 && (b.Length!=78 || BinaryPrimitives.ReadUInt32LittleEndian(b[74..])!=Reports.Crc(0xa1,b[..74])))return false;
        b=b[(b[0]==0x31?2:1)..];
        byte f=b[full?7:4], s=b[full?8:5], t=b[full?9:6];
        int bits=(f>>4) | ((f&15) switch {0=>16,1=>144,2=>128,3=>160,4=>32,5=>96,6=>64,7=>80,_=>0});
        bits |= ((s&0x30)<<4) | ((s&3)<<10) | ((s&0xc0)<<6) | ((t&7)<<16) | ((t&0xf0)<<15);
        byte l=b[full?4:7],r=b[full?5:8];
        if(l>0) bits|=1<<14;
        if(r>0) bits|=1<<15;
        // Both slots have an independent activity bit and 7-bit tracking ID.
        var (id,x,y)=full?Contact(b[32..]):(-1,-1,-1);
        var (id2,x2,y2)=full?Contact(b[36..]):(-1,-1,-1);
        if((t&2)!=0){
            if(id>=0)bits|=1<<(x<960?23:24);
            if(id2>=0)bits|=1<<(x2<960?23:24);
        }
        int power=full?b[52]:255;
        frame=new(b[0],b[1],b[2],b[3],l,r,bits,
            full?BinaryPrimitives.ReadInt16LittleEndian(b[15..]):(short)0,
            full?BinaryPrimitives.ReadInt16LittleEndian(b[17..]):(short)0,
            (power>>4) switch {0 or 1=>Math.Min(100,(power&15)*10+5),2=>100,_=>-1},(power>>4)==1,full,bt,x,y,id,x2,y2,id2);
        return true;
    }
}

readonly record struct Output(ushort Buttons,byte LT,byte RT,short LX,short LY,short RX,short RY,int DX=0,int DY=0,byte MouseButtons=0);
sealed class Mapper
{
    static readonly int[] Masks=[0,4096,8192,16384,32768,1,2,4,8,32,16,256,512,64,128,0,0,1024];
    double gx,gy,mx,my;
    readonly double[] heldFor=new double[Profile.Sources.Length];
    readonly double[] tapFor=new double[Profile.Sources.Length];
    readonly TouchpadMouse pad=new();
    internal TouchDelta Pointer {get;private set;}
    int mouseBlocked;
    bool blockedContacts;
    internal void ResetMouse(Frame f){
        pad.Reset();Pointer=default;
        mouseBlocked=f.Bits;
        // A deferred tap may already be in its 45 ms output window on a focus change.
        for(int i=0;i<tapFor.Length;i++)if(tapFor[i]>0)mouseBlocked|=1<<i;
        blockedContacts=f.Contacts>0;
    }
    internal static bool ZoneMapped(Profile p,Frame f){
        for(int i=23;i<=24;i++)
            if(f.Held(i) && (p.Keys[i]!=0 || p.Hold[i]>=0 ||
                (p.Shift>0 && f.Held(p.Shift-1) && p.Alternate[i]>=0)))return true;
        return false;
    }
    public double PitchBias,YawBias;
    // Links a deferred hold action to its source on the threshold frame.
    public int HoldStarted {get;private set;}
    internal static double Response(double radius,int dead,int curve){
        double z=dead*.01;
        return radius<=z?0:Math.Pow((Math.Min(1,radius)-z)/(1-z),curve*.01);
    }
    internal static int TriggerValue(int value,int dead)=>Math.Max(0,(value*100-255*dead)/(100-dead));
    internal static (double x,double y) Stick(byte x,byte y,int dead,int curve)
    {
        double a=(x-127.5)/127.5,b=(127.5-y)/127.5,d=Math.Sqrt(a*a+b*b);
        if(d==0)return (0,0);
        var scale=Response(d,dead,curve)/d;
        return (a*scale,b*scale);
    }
    static short Axis(double v)=>(short)Math.Round(Math.Clamp(v,-1,1)*32767);
    public Output Apply(Frame f,Profile p,double dt,bool mouseAllowed=true)
    {
        HoldStarted=0;
        var pointerDt=dt;
        if(!mouseAllowed && (p.TouchMouse || mouseBlocked!=0))ResetMouse(f);
        if(f.Contacts==0)blockedContacts=false;
        int pendingMouse=0;
        byte mouse=0;
        bool zones=ZoneMapped(p,f);
        bool defaultClick=!zones && p.Keys[17]==9 && p.Hold[17]<0 &&
            !(p.Shift>0 && f.Held(p.Shift-1) && p.Alternate[17]>=0);
        var l=Stick(f.LX,f.LY,p.Left,p.Curve);
        var r=Stick(f.RX,f.RY,p.Right,p.Curve);
        if(p.Swap) (l,r)=(r,l);
        if(p.Flip) r.y=-r.y;
        int btn=0,lt=0,rt=0,dx=0,dy=0;
        for(int i=0;i<p.Keys.Length;i++)
        {
            bool down=f.Held(i);
            int target=p.Shift>0 && f.Held(p.Shift-1) && p.Alternate[i]>=0?p.Alternate[i]:p.Keys[i];
            // In Sony modes the default touch click is its own button, not Share.
            if(i==17 && (zones || (defaultClick && (!p.Xbox || p.TouchMouse))))continue;
            int v=i==14?f.LT:i==15?f.RT:255;
            if(p.Hold[i]>=0){
                if(down && v>=128){
                    bool pending=heldFor[i]<p.HoldMs;
                    heldFor[i]+=dt*1000;tapFor[i]=0;
                    if(heldFor[i]<p.HoldMs)continue;
                    if(pending && p.Hold[i]>0)HoldStarted|=1<<i;
                    target=p.Hold[i];
                }else{
                    if(heldFor[i]>0 && heldFor[i]<p.HoldMs)tapFor[i]=.045;
                    heldFor[i]=0;
                    if(tapFor[i]<=0)continue;
                    tapFor[i]-=dt;v=255;
                }
            }else if(!down)continue;
            v=TriggerValue(v,p.Trigger);
            if(target==15)lt=Math.Max(lt,v);
            else if(target==16)rt=Math.Max(rt,v);
            else if(target>=Profile.MouseStart){
                if(mouseAllowed && v>=128 && (mouseBlocked&(1<<i))==0)
                    mouse|=(byte)(1<<(target-Profile.MouseStart));
            }else if(v>=128)btn|=Masks[target];
            if(tapFor[i]>0 && (mouseBlocked&(1<<i))!=0)pendingMouse|=1<<i;
        }
        if(f.Full && p.Gyro>0 && (p.Gyro%2==0 || f.LT>60))
        {
            double Clean(double n)=>Math.Abs(n)<12?0:n/16.4*p.Gain*.01;
            dt=Math.Clamp(dt,.0001,.03);
            double k=p.Smooth==0?1:1-Math.Pow(p.Smooth*.01,dt/.004);
            gx+=(-Clean(f.Yaw-YawBias)-gx)*k;
            gy+=(Clean(f.Pitch-PitchBias)*(p.InvertGyro?-1:1)-gy)*k;
            if(p.Gyro<=2){r.x+=gx/180;r.y+=gy/180;}
            else {mx+=gx*dt*12; my-=gy*dt*12; dx=(int)mx;dy=(int)my;mx-=dx;my-=dy;}
        }
        else gx=gy=mx=my=0;
        bool buttonAvailable=(mouseBlocked&(1<<17))==0;
        mouseBlocked&=f.Bits|pendingMouse;
        Pointer=mouseAllowed && !blockedContacts && p.TouchMouse?
            pad.Apply(f,p,pointerDt,(mouse&1)!=0,defaultClick && buttonAvailable):default;
        if(!p.TouchMouse)pad.Reset();
        return new((ushort)btn,(byte)lt,(byte)rt,Axis(l.x),Axis(l.y),Axis(r.x),Axis(r.y),
            dx+Pointer.X,dy+Pointer.Y,(byte)(mouse|Pointer.Buttons));
    }
}
