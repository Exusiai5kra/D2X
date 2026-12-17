using System;
using System.Numerics;

namespace ControllerHelper;

// Runs on the HID thread. A new destination starts disarmed until the pad is neutral.
internal sealed record PadRoute(bool Panel,bool Listen,bool Fn,Action<int> Send,bool Preview=false,bool TestSticks=false,bool PreviewOnly=false,
    WheelShortcut Shortcut=WheelShortcut.Off,bool Wheel=false,bool Cursor=false,bool FullPanel=false,int QuickMask=0);

internal sealed class PadInput
{
    internal volatile PadRoute? Route;
    PadRoute? last;
    readonly WheelGesture wheel=new();
    // Keep press order across the 40 ms UI ticks, including repeated taps.
    const int Capacity=32;
    readonly int[] edges=new int[Capacity];
    int presses,edgeCount,seenButtons;
    internal int TakePresses(out int[] order){
        lock(edges){
            order=edgeCount==0?Array.Empty<int>():edges[..edgeCount];
            int result=presses;
            presses=edgeCount=0;
            return result;
        }
    }
    void Preview(int bits){
        int down=bits&~seenButtons;
        seenButtons=bits;
        lock(edges){
            presses|=bits;
            if(down==0)return;
            if(edgeCount==Capacity){
                Array.Copy(edges,1,edges,0,--edgeCount);
            }
            edges[edgeCount++]=down;
        }
    }
    internal const int ReturnToGame=37;
    int pendingFace;
    long faceSince;
    void ResetPreview(){
        pendingFace=seenButtons=0;
        TakePresses(out _);
    }
    int previous,repeat=-1;
    long next,nextMotion,nextScroll;
    bool moving,scrolling;
    internal const int ScrollSample=1<<17,ScrollDeadZone=26;
    internal const int StickSample=1<<16;
    internal static bool Deflected(int x,int y)=>x*x+y*y>24*24;
    bool armed,drain;
    internal const int Quick=32,Ambiguous=33,SquareDown=34,SquareUp=35,SquareCancel=36;
    bool squareHeld;
    long quickSince=-1;
    internal const int QuickHoldMs=160;
    internal static int QuickBits(int modifier,int key,WheelShortcut wheel){
        if(modifier is not (12 or 13 or 16 or 17 or 18) || key is <0 or >18 || modifier==key)return 0;
        int shortcut=1<<modifier | 1<<key, other=WheelGesture.Mask(wheel);
        int overlap=shortcut & other;
        return overlap!=0 && (overlap==shortcut || overlap==other)?0:shortcut;
    }
    void CancelSquare(){
        if(squareHeld)last?.Send(SquareCancel);
        squareHeld=false;
    }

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

    internal void Reset(){quickSince=-1;CancelSquare();wheel.Reset();ResetPreview();last=null;armed=false;previous=0;repeat=-1;drain=false;}
    internal bool Read(Frame f,Profile p,bool edge,bool overlay,long now){
        var route=overlay?null:Route;
        int bits=Buttons(f);
        int stick=f.LX<58?6:f.LX>198?7:f.LY<58?4:f.LY>198?5:-1;
        bool released=bits==0 && stick<0 && Math.Abs(f.RX-128)<70 && Math.Abs(f.RY-128)<70;
        // A stick under test must not scroll the chart out of view.
        if(route?.TestSticks==true)stick=-1;
        if(!ReferenceEquals(route,last)){
            CancelSquare();nextMotion=nextScroll=0;moving=scrolling=false;
            quickSince=-1;wheel.Reset();ResetPreview();
            last=route;armed=false;repeat=-1;
        }
        bool block=route?.Panel==true;
        if(block)drain=true;
        else if(released)drain=false;
        if(route==null)return drain;
        if(route.Preview)Preview(bits);
        if(route.Wheel){
            wheel.Navigate(f,bits,now,route.Send);
            return true;
        }
        // The touchpad reports its zone alongside the physical click.
        int rawButtons=(bits & ~(3<<23)) | (f.Bits & (1<<17));
        if(armed && route.QuickMask!=0 && !route.Listen && !route.PreviewOnly && !route.TestSticks &&
           rawButtons==route.QuickMask){
            if(quickSince<0)quickSince=now;
            wheel.Reset();
            drain=true;previous=bits;repeat=-1;pendingFace=0;
            CancelSquare();
            if(now-quickSince>=QuickHoldMs){
                armed=false;quickSince=-1;
                route.Send(Quick);
            }
            return true;
        }
        quickSince=-1;
        if(armed && !route.Listen && !route.PreviewOnly && wheel.Trigger(f,route.Shortcut,now,route.Send)){
            drain=true;previous=bits;repeat=-1;
            return true;
        }
        if(route.PreviewOnly){
            // The return button must work even at full trigger travel or with a stick held.
            if(armed && (bits&4)!=0 && (previous&4)==0)route.Send(2);
            previous=bits;armed=true;
            return true;
        }
        if(!armed){
            armed=bits==0 && (!block || route.Listen || route.TestSticks ||
                (route.Cursor?!Deflected(f.LX-128,f.LY-128) && Math.Abs(f.RY-128)<=ScrollDeadZone:stick<0));
            previous=bits;
            return block || drain;
        }
        if(block && route.FullPanel && route.Cursor && !route.Listen && !route.TestSticks){
            // Let either face button lead. A tap is delivered on release, a hold
            // after the short chord window, without issuing both single actions.
            int face=bits&12;
            if(face==12 && ((previous&12)==0 || pendingFace!=0)){
                pendingFace=0;
                armed=false;previous=bits;repeat=-1;
                route.Send(ReturnToGame);
                return true;
            }
            if(pendingFace!=0 && ((face&pendingFace)==0 || now-faceSince>=130)){
                route.Send(pendingFace==4?2:3);
                pendingFace=0;
            }
            if(face is 4 or 8 && (previous&face)==0){
                pendingFace=face;
                faceSince=now;
                repeat=-1;
            }
        }
        if(block && !route.Listen && route.Cursor && !route.TestSticks){
            if(squareHeld!=f.Held(0)){
                squareHeld=f.Held(0);
                route.Send(squareHeld?SquareDown:SquareUp);
            }
            bits&=~1;
            bool scroll=Math.Abs(f.RY-128)>ScrollDeadZone;
            if(scroll && now>=nextScroll || !scroll && scrolling){
                nextScroll=now+8;
                route.Send(ScrollSample | (scroll?f.RY:128));
                scrolling=scroll;
            }
            bool motion=(bits&240)==0 && Deflected(f.LX-128,f.LY-128);
            if(motion && now>=nextMotion || !motion && moving){
                nextMotion=now+8;
                route.Send(StickSample | (motion?f.LX | (f.LY<<8):0x8080));
                moving=motion;
            }
        }else if(block && !route.Listen && stick>=0 && (bits&240)==0)bits|=1<<stick;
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
            int down=pressed&actions&~pendingFace;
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
