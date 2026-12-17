using System;

namespace ControllerHelper;

internal enum WheelShortcut { Off,PsOptions,PsCreate,TouchOptions,ShouldersOptions,MuteHold }

// Runs on the input thread. Only discrete changes cross to the UI dispatcher.
internal sealed class WheelGesture
{
    internal static readonly string[] Labels=["关闭","PS + Options","PS + Create","触板 + Options","L1 + R1 + Options","长按静音键"];
    internal static readonly OutputMode[] Modes=[OutputMode.XInput,OutputMode.DS4,OutputMode.DS5,
        OutputMode.Direct,OutputMode.DSE,OutputMode.Keyboard];
    internal const int Open=40,Confirm=41,Cancel=42,Next=43,Prev=44,Louder=45,Quieter=46,Test=47,Select=50;
    long since=-1,nextLevel;
    int previous,sector=-1;
    bool ready,fired;
    internal void Reset(){
        ready=fired=false;since=-1;previous=0;sector=-1;nextLevel=0;
    }
    internal bool Trigger(Frame f,WheelShortcut shortcut,long now,Action<int> send){
        bool match=shortcut switch{
            WheelShortcut.PsOptions=>f.Held(16) && f.Held(9),
            WheelShortcut.PsCreate=>f.Held(16) && f.Held(8),
            WheelShortcut.TouchOptions=>f.Held(17) && f.Held(9),
            WheelShortcut.ShouldersOptions=>f.Held(10) && f.Held(11) && f.Held(9),
            WheelShortcut.MuteHold=>f.Held(18),
            _=>false
        };
        if(!match){since=-1;fired=false;return false;}
        if(since<0)since=now;
        if(!fired && now-since>=(shortcut==WheelShortcut.MuteHold?450:120)){
            fired=true;send(Open);
        }
        return true;
    }
    internal void Navigate(Frame f,int bits,long now,Action<int> send){
        int x=f.LX-128,y=f.LY-128;
        int magnitude=x*x+y*y;
        if(!ready){
            ready=bits==0 && magnitude<32*32 && Math.Abs(f.RY-128)<45;
            return;
        }
        int down=bits & ~previous;
        previous=bits;
        if((down&4)!=0){send(Cancel);return;}
        if(magnitude>58*58){
            int index=((int)Math.Round(Math.Atan2(x,-y)*3/Math.PI)+6)%6;
            if(index!=sector){sector=index;send(Select+index);}
        }else if(sector>=0 && magnitude<32*32){
            sector=-1;send(Confirm);return;
        }
        if((down&2)!=0){send(Confirm);return;}
        if((down&0xa0)!=0)send(Next);
        if((down&0x50)!=0)send(Prev);
        if((down&(1<<11))!=0)send(Test);
        if(Math.Abs(f.RY-128)>50 && now>=nextLevel){
            send(f.RY<128?Louder:Quieter);
            nextLevel=now+100;
        }
    }
}
