using System;
using System.Numerics;

namespace ControllerHelper;

// Runs on the HID thread. A new destination starts disarmed until the pad is neutral.
internal sealed record PadRoute(bool Panel,bool Listen,bool Fn,Action<int> Send,bool Preview=false,bool TestSticks=false,bool PreviewOnly=false);

internal sealed class PadInput
{
    internal volatile PadRoute? Route;
    PadRoute? last;
    int previous,repeat=-1;
    long next;
    bool armed,drain;
    internal const int Quick=32,Ambiguous=33;

    internal static bool Reserved(Profile p,int i)=>i is 19 or 20 && p.Keys[i]==0 &&
        p.Hold[i]<0 && p.Alternate[i]<0 && p.Shift!=i+1 &&
        (p.Mode!=OutputMode.Keyboard || p.KeyboardKeys[i]==0);

    internal static int Buttons(Frame f){
        int bits=f.Bits & ~(3<<14);
        if(f.LT>=128)bits|=1<<14;
        if(f.RT>=128)bits|=1<<15;
        // A touchpad zone and the physical click arrive in the same report.
        if((bits&(3<<23))!=0)bits&=~(1<<17);
        return bits;
    }

    internal void Reset(){last=null;armed=false;previous=0;repeat=-1;drain=false;}
    internal bool Read(Frame f,Profile p,bool edge,bool overlay,long now){
        var route=overlay?null:Route;
        int bits=Buttons(f);
        int stick=f.LX<58?6:f.LX>198?7:f.LY<58?4:f.LY>198?5:-1;
        bool released=bits==0 && stick<0 && Math.Abs(f.RX-128)<70 && Math.Abs(f.RY-128)<70;
        // A stick under test must not scroll the chart out of view.
        if(route?.TestSticks==true)stick=-1;
        if(!ReferenceEquals(route,last)){
            last=route;armed=false;repeat=-1;
        }
        bool block=route?.Panel==true;
        if(block)drain=true;
        else if(released)drain=false;
        if(route==null)return drain;
        if(route.PreviewOnly){
            // The return button must work even at full trigger travel or with a stick held.
            if(armed && (bits&4)!=0 && (previous&4)==0)route.Send(2);
            previous=bits;armed=true;
            return true;
        }
        if(!armed){
            armed=bits==0 && (!block || route.Listen || stick<0);
            previous=bits;
            return block || drain;
        }
        if(block && !route.Listen && stick>=0 && (bits&240)==0)bits|=1<<stick;
        int pressed=bits&~previous;
        previous=bits;
        if(route.Listen){
            if(pressed!=0){
                armed=false;
                route.Send(BitOperations.IsPow2((uint)bits)?BitOperations.TrailingZeroCount((uint)bits):Ambiguous);
            }
        }else if(edge && route.Fn && ((pressed&(1<<19))!=0 && Reserved(p,19) || (pressed&(1<<20))!=0 && Reserved(p,20))){
            drain=true;armed=false;route.Send(Quick);
        }else if(block){
            const int actions=0xff | (3<<8) | (3<<10);
            int down=pressed&actions;
            if(down!=0){
                int key=BitOperations.TrailingZeroCount((uint)down);
                repeat=key is >=4 and <=7?key:-1;
                next=now+380;
                route.Send(key);
            }else if(repeat>=0){
                if((bits&(1<<repeat))==0)repeat=-1;
                else if(now>=next){next=now+105;route.Send(repeat);}
            }
        }
        return block || drain;
    }
}
