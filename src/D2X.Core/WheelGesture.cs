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
    internal const int Aim=1<<18;
    long since=-1,nextLevel,nextAngle;
    int lastAngle=-1;
    int previous,sector=-1;
    bool ready,fired;
    internal void Reset(){
        ready=fired=false;since=-1;previous=0;sector=-1;nextLevel=nextAngle=0;lastAngle=-1;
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
        int x=f.LX-128,y=f.LY-128;
        int magnitude=x*x+y*y;
        if(!ready){
            ready=bits==0 && magnitude<32*32 && Math.Abs(f.RY-128)<45;
            return;
        }
        int down=bits & ~previous;
        previous=bits;
        if(testMask!=0 && (bits&testMask)==testMask && (down&testMask)!=0){send(Test);return;}
        if((down&4)!=0){send(Cancel);return;}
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
        }else if(sector>=0 && magnitude<32*32){
            sector=-1;send(Confirm);return;
        }
        if((down&2)!=0){send(Confirm);return;}
        if((down&0xa0)!=0)send(Next);
        if((down&0x50)!=0)send(Prev);

        if(Math.Abs(f.RY-128)>50 && now>=nextLevel){
            send(f.RY<128?Louder:Quieter);
            nextLevel=now+100;
        }
    }
}
