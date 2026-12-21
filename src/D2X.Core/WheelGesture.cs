using System;

namespace D2X;

internal enum WheelShortcut { Off,PsOptions,PsCreate,TouchOptions,ShouldersOptions,MuteHold }

// Runs on the input thread. Only discrete changes cross to the UI dispatcher.
internal sealed class WheelGesture
{
    internal static readonly string[] Labels=["关闭","PS + Options","PS + Create","触板 + Options","L1 + R1 + Options","长按静音键"];
    internal static readonly OutputMode[] Modes=[OutputMode.XInput,OutputMode.DS4,OutputMode.DS5,
        OutputMode.Direct,OutputMode.DSE,OutputMode.Keyboard];
    internal const int Open=40,Confirm=41,Cancel=42,Next=43,Prev=44,Louder=45,Quieter=46,Test=47,Select=50;
    internal const int TestLeft=48,TestRight=49,OpenMini=56,OpenFull=57,QuickAdd=58;
    internal const int Aim=1<<18,HoldMask=1<<19;
    internal static int ActionFor(int button)=>button switch{
        0=>OpenMini,1=>QuickAdd,2=>Cancel,3=>OpenFull,
        4=>Louder,5=>Quieter,6=>TestLeft,7=>TestRight,_=>0
    };
    internal static int Level(int level,int action)=>Math.Clamp(level+(action==Louder?10:action==Quieter?-10:0),0,100);
    internal static int Motors(int action)=>action switch{TestLeft=>0xe000,TestRight=>0x00e0,Test=>0x6565,_=>0};
    long since=-1,nextLevel,nextAngle;
    int lastAngle=-1;
    int previous,sector=-1;
    bool ready,fired,cancelled,finished;
    internal void Reset(){
        ready=fired=cancelled=finished=false;since=-1;previous=0;sector=-1;nextLevel=nextAngle=0;lastAngle=-1;
    }
    internal static int Mask(WheelShortcut shortcut)=>shortcut switch{
        WheelShortcut.PsOptions=>1<<16 | 1<<9, WheelShortcut.PsCreate=>1<<16 | 1<<8,
        WheelShortcut.TouchOptions=>1<<17 | 1<<9, WheelShortcut.ShouldersOptions=>1<<10 | 1<<11 | 1<<9,
        WheelShortcut.MuteHold=>1<<18,_=>0
    };
    internal bool Trigger(Frame f,WheelShortcut shortcut,long now,Action<int> send){
        int mask=Mask(shortcut);
        bool match=mask!=0 && (f.Bits&mask)==mask;
        if(!match){since=-1;fired=false;return false;}
        if(since<0)since=now;
        if(!fired && now-since>=(shortcut==WheelShortcut.MuteHold?450:120)){
            fired=true;send(Open);
        }
        return true;
    }
    internal void Navigate(Frame f,int bits,long now,Action<int> send,int testMask=1<<11){
        // Ignore trailing frames while the UI processes a terminal command.
        if(finished)return;
        int x=f.LX-128,y=f.LY-128;
        int magnitude=x*x+y*y;
        if(!ready){
            ready=bits==0 && magnitude<32*32 && Math.Abs(f.RY-128)<45;
            return;
        }
        int down=bits & ~previous, released=previous & ~bits & 255;
        previous=bits;
        if((bits&4)!=0)cancelled=true;
        if(((down|released)&255)!=0)send(HoldMask | (bits&255));
        if(cancelled){
            if((released&4)!=0){finished=true;send(Cancel);}
            return;
        }
        // Apply simultaneous level changes before a pulse or committing the wheel.
        for(int i=4;i<8;i++)if((released&(1<<i))!=0)send(ActionFor(i));
        if((released&11)!=0){
            finished=true;
            send(ActionFor(System.Numerics.BitOperations.TrailingZeroCount((uint)released)));
            return;
        }
        // Reserved side buttons take priority over older custom test bindings.
        if(testMask!=0 && (testMask&255)==0 && (bits&testMask)==testMask && (down&testMask)!=0){send(Test);return;}
        if(magnitude>58*58){
            double angle=(Math.Atan2(x,-y)*180/Math.PI+360)%360;
            int index=((int)Math.Round(angle/60))%6;
            int sample=(int)Math.Round(angle*10)%3600;
            bool changed=index!=sector;
            if(changed){sector=index;send(Select+index);}
            if(changed || now>=nextAngle && lastAngle!=sample){
                lastAngle=sample;nextAngle=now+12;
                send(Aim|sample);
            }
        }else if(sector>=0 && magnitude<32*32 && (bits&11)==0){
            finished=true;send(Confirm);return;
        }

        if(Math.Abs(f.RY-128)>50 && now>=nextLevel){
            send(f.RY<128?Louder:Quieter);
            nextLevel=now+100;
        }
    }
}
