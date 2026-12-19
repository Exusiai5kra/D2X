using System;
using System.Numerics;

namespace D2X;

// Runs on the HID thread. A new destination starts disarmed until the pad is neutral.
internal sealed record PadRoute(bool Panel,bool Listen,bool Fn,Action<int> Send,bool Preview=false,bool TestSticks=false,bool PreviewOnly=false,
    WheelShortcut Shortcut=WheelShortcut.Off,bool Wheel=false,bool Cursor=false,bool FullPanel=false,int QuickMask=0,bool KeyTest=false,bool SteamGuard=false,int[]? Bindings=null,Action<int>? CaptureChord=null){
    internal readonly int Prefixes=PrefixesFor(Bindings,FullPanel);
    internal readonly int GlobalKeys=GlobalsFor(Bindings);
    static int PrefixesFor(int[]? keys,bool full){
        int result=0;
        if(keys!=null)for(int i=0;i<keys.Length;i++)
            if(i!=D2X.Shortcut.Test && (full || i!=D2X.Shortcut.Return) && !BitOperations.IsPow2((uint)keys[i]))result|=keys[i];
        return result;
    }
    static int GlobalsFor(int[]? keys){
        int result=0;
        if(keys!=null)for(int i=0;i<keys.Length;i++)if(!D2X.Shortcut.Local(i))result|=keys[i];
        return result;
    }
}

internal sealed class PadInput
{
    internal volatile PadRoute? Route;
    internal volatile ButtonPairs? Pairs;
    PadRoute? last,lastPreviewRoute;
    long exitHeld=-1;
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
    const int NavigationButtons=0xcf6, AlignButton=1<<14;
    internal const int ReturnToGame=37,DragStart=38,DragEnd=39,DragCancel=40;
    long triggerSince=-1;
    bool dragHeld;
    void ReleaseDrag(bool commit=false){
        if(dragHeld)last?.Send(commit?DragEnd:DragCancel);
        triggerSince=-1;dragHeld=false;
    }
    int pendingFace;
    long faceSince;
    void ResetPreview(){
        pendingFace=seenButtons=0;
        TakePresses(out _);
    }
    int previous,previousRaw,repeat=-1;
    long next,nextMotion,nextScroll;
    bool moving,scrolling;
    internal const int ScrollSample=1<<17,ScrollDeadZone=26;
    internal const int StickSample=1<<16;
    internal static bool Deflected(int x,int y)=>x*x+y*y>24*24;
    bool armed,drain;
    internal const int Quick=32,Ambiguous=33,SquareDown=34,SquareUp=35,SquareCancel=36;
    bool squareHeld;
    long quickSince=-1;
    int customMask;
    // Resolve complete chords before dispatching isolated panel keys.
    bool HandleBinding(PadRoute route,int mask,long now){
        var keys=route.Bindings!;
        if(mask==0 || mask!=customMask){quickSince=-1;customMask=mask;}
        if(mask==0)return false;
        for(int i=0;i<keys.Length;i++){
            if(keys[i]!=mask || i==Shortcut.Test || i==Shortcut.Free ||
                i==Shortcut.Listen && mask==keys[Shortcut.Free])continue;
            bool local=Shortcut.Local(i);
            if(local && (!route.Cursor || i==Shortcut.Return && !route.FullPanel))continue;
            bool single=BitOperations.IsPow2((uint)mask);
            if(local && single && (route.Prefixes&mask)!=0)return false;
            if(quickSince<0)quickSince=now;
            ClearGuide();guardDrain=route.SteamGuard;drain=true;
            previous=mask;repeat=-1;pendingFace=0;CancelSquare();
            if(now-quickSince>=(local?0:single?450:QuickHoldMs)){
                armed=false;quickSince=-1;
                route.Send(PadShortcuts.Command+i);
            }
            return true;
        }
        return false;
    }
    static void Single(PadRoute route,int bit){
        if(route.Bindings is {} keys){
            for(int i=0;i<keys.Length;i++)if(keys[i]==bit && Shortcut.Local(i) && i!=Shortcut.Test && i!=Shortcut.Free){
                route.Send(PadShortcuts.Command+i);return;
            }
            if((bit&NavigationButtons)==0 && !(bit==AlignButton && route.FullPanel))return;
        }
        route.Send(BitOperations.TrailingZeroCount((uint)bit));
    }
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

    const int Ps=1<<16;
    bool pendingPs,passPs,guardDrain;
    long psUntil;
    internal Frame OutputFrame {get;private set;}
    void ClearGuide(){
        pendingPs=passPs=false;
        psUntil=0;
    }
    // Reserve PS only for configured chords. A short tap needs to span several
    // HID reports so polling games can see it. Other axes/buttons stay live.
    void FilterGuide(Frame f,PadRoute route,long now){
        if(!route.SteamGuard || ((route.GlobalKeys|route.QuickMask|WheelGesture.Mask(route.Shortcut))&Ps)==0){
            ClearGuide();return;
        }
        if(f.Held(16)){
            psUntil=0;
            if(!passPs){
                int other=Buttons(f)&~Ps;
                if(other!=0 && (other&~(3<<23))!=0){
                    passPs=true;pendingPs=false;return;
                }
                pendingPs=true;
                OutputFrame=f with{Bits=f.Bits&~Ps};
            }
        }else{
            passPs=false;
            if(pendingPs){pendingPs=false;psUntil=now+75;}
            if(now<psUntil)OutputFrame=f with{Bits=f.Bits|Ps};
        }
    }
    internal void Reset(){ReleaseDrag();ClearGuide();guardDrain=false;Pairs?.EndSimulation();quickSince=-1;CancelSquare();wheel.Reset();ResetPreview();last=null;armed=false;previous=previousRaw=0;repeat=-1;drain=false;}
    internal bool Read(Frame f,Profile p,bool edge,bool overlay,long now){
        OutputFrame=f;
        var current=Route;
        var route=overlay?null:current;
        int bits=Buttons(f);
        int stick=f.LX<58?6:f.LX>198?7:f.LY<58?4:f.LY>198?5:-1;
        bool released=bits==0 && stick<0 && Math.Abs(f.RX-128)<70 && Math.Abs(f.RY-128)<70;
        // A stick under test must not scroll the chart out of view.
        if(route?.TestSticks==true)stick=-1;
        if(!ReferenceEquals(route,last)){
            ClearGuide();
            ReleaseDrag();CancelSquare();nextMotion=nextScroll=0;moving=scrolling=false;
            previousRaw=0;quickSince=exitHeld=-1;wheel.Reset();ResetPreview();
            last=route;armed=false;repeat=-1;
        }
        bool block=route?.Panel==true;
        if(current?.SteamGuard!=true)guardDrain=false;
        if(block){
            drain=true;guardDrain=route!.SteamGuard;
        }else if(released && (!guardDrain || f.LT<30 && f.RT<30 &&
            !Deflected(f.LX-128,f.LY-128) && !Deflected(f.RX-128,f.RY-128))){
            drain=guardDrain=false;
        }
        if(block || drain)ClearGuide();
        var pairs=Pairs;
        if(pairs!=null){
            if(route!=lastPreviewRoute){pairs.EndSimulation();lastPreviewRoute=route;}
            if(route is {Preview:true,Wheel:false} && (block || p.Mode==OutputMode.Direct))
                pairs.Simulate(f,p,now);
            else pairs.EndSimulation();
        }
        if(route==null)return drain;
        if(route.Preview)Preview(bits);
        if(route.KeyTest){
            if(bits!=4)exitHeld=-1;
            else if(exitHeld<0)exitHeld=now;
            else if(now-exitHeld>=750 && previous==4 && armed){
                route.Send(2);
                armed=false;
            }
            if(bits==0)armed=true;
            previous=bits;
            return true;
        }
        if(route.Wheel){
            wheel.Navigate(f,bits,now,route.Send,route.Bindings?[Shortcut.Test]??(1<<11));
            return true;
        }
        // The touchpad reports its zone alongside the physical click.
        int rawButtons=(bits & ~(3<<23)) | (f.Bits & (1<<17));
        int lastRaw=previousRaw;
        previousRaw=rawButtons;
        if(route.CaptureChord is {} receive){
            if(!armed)armed=rawButtons==0;
            else if(lastRaw!=rawButtons)receive(rawButtons);
            previous=bits;
            return true;
        }
        if(block && armed && route.FullPanel && route.Cursor && !route.Listen && !route.TestSticks){
            const int rt=1<<15;
            if(f.RT<80)ReleaseDrag(true);
            else if(!dragHeld && f.RT<128)triggerSince=-1;
            else if(!dragHeld && (rawButtons&~rt)!=0)triggerSince=-1;
            else if(!dragHeld && f.RT>=128 && (route.Bindings==null || Array.IndexOf(route.Bindings,rt)<0)){
                if(triggerSince<0)triggerSince=now;
                if(now-triggerSince>=300){dragHeld=true;route.Send(DragStart);}
            }
        }
        if(route.Bindings!=null && armed && !route.Listen && !route.PreviewOnly && !route.TestSticks &&
           HandleBinding(route,rawButtons,now))return true;
        if(armed && route.QuickMask!=0 && !route.Listen && !route.PreviewOnly && !route.TestSticks &&
           rawButtons==route.QuickMask){
            if(quickSince<0)quickSince=now;
            wheel.Reset();
            ClearGuide();guardDrain=route.SteamGuard;
            drain=true;previous=bits;repeat=-1;pendingFace=0;
            CancelSquare();
            if(now-quickSince>=QuickHoldMs){
                armed=false;quickSince=-1;
                route.Send(Quick);
            }
            return true;
        }
        if(route.Bindings==null)quickSince=-1;
        if(armed && !route.Listen && !route.PreviewOnly && wheel.Trigger(f,route.Shortcut,now,route.Send)){
            ClearGuide();guardDrain=route.SteamGuard;
            drain=true;previous=bits;repeat=-1;
            return true;
        }
        if(!block && !drain && !route.Listen && !route.PreviewOnly)FilterGuide(f,route,now);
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
        if(block && route.Bindings!=null && route.Cursor && !route.Listen && !route.TestSticks){
            int prefix=route.Prefixes;

            if(pendingFace!=0 && ((rawButtons&pendingFace)==0 || now-faceSince>=145)){
                Single(route,pendingFace);
                if((pendingFace&rawButtons&0xf0)!=0){
                    repeat=BitOperations.TrailingZeroCount((uint)pendingFace);
                    next=Math.Max(now+105,faceSince+380);
                }
                pendingFace=0;
            }
            if((rawButtons&prefix)!=0 && (lastRaw&rawButtons)==0 && BitOperations.IsPow2((uint)rawButtons) &&
               rawButtons!=route.Bindings[Shortcut.Free]){
                pendingFace=rawButtons;faceSince=now;repeat=-1;
            }

        }
        if(block && route.Bindings==null && route.FullPanel && route.Cursor && !route.Listen && !route.TestSticks){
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
            int free=route.Bindings?[Shortcut.Free]??1;
            bool pressedFree=free!=0 && (rawButtons&free)==free;
            if(squareHeld!=pressedFree){
                squareHeld=pressedFree;
                route.Send(squareHeld?SquareDown:SquareUp);
            }
            if(pressedFree){bits&=~free;pendingFace=0;}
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
            ClearGuide();guardDrain=route.SteamGuard;drain=true;armed=false;route.Send(Quick);
        }else if(block){
            int actions=route.Bindings==null?0xff | (3<<8) | (3<<10):NavigationButtons;
            if(route.FullPanel && route.Cursor && !route.TestSticks && (rawButtons&~(3<<14))==0)actions|=AlignButton;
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
