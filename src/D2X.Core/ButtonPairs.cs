using System;

namespace D2X;

// Preview only: committed operations enter the same history through InputEvents.Record.
internal sealed class ButtonPairs(InputEvents events)
{
    // Run a private mapper on the input thread while the panel consumes reports.
    // This path never touches the output target, keyboard writer or diagnostic log.
    Mapper? simulation;
    Profile? profile;
    long lastTime;
    int lastKeys;
    internal void Simulate(Frame frame,Profile p,long now){
        if(!ReferenceEquals(p,profile)){
            profile=p;simulation=new();lastTime=now;lastKeys=0;
            previousInput=previousOutput=previousMouse=0;
        }
        double dt=Math.Clamp(now-lastTime,0,100)/1000d;
        lastTime=now;
        if(p.Mode is OutputMode.Keyboard or OutputMode.Direct){
            int bits=frame.Bits;
            if(p.Mode==OutputMode.Keyboard){
                if(!KeyboardOutput.PastThreshold(frame.LT,p.Trigger))bits&=~(1<<14);
                if(!KeyboardOutput.PastThreshold(frame.RT,p.Trigger))bits&=~(1<<15);
            }
            int down=bits&~lastKeys;
            lastKeys=bits;
            if(down==0)return;
            string input=InputEvents.ButtonNames(down,false),output=input;
            if(p.Mode==OutputMode.Keyboard){
                output="";
                for(int i=0;i<p.KeyboardKeys.Length;i++)
                    if((down&(1<<i))!=0 && p.KeyboardKeys[i]>0 && KeyboardOutput.Labels.TryGetValue(p.KeyboardKeys[i],out var key))
                        output+=(output.Length==0?"键盘 ":" · ")+key;
                if(output=="")output="未映射";
            }
            events.Preview(input,output,p.Mode);
            return;
        }
        var mapped=simulation!.Apply(frame,p,dt);
        bool touch=!p.Xbox && !p.TouchMouse && !Mapper.ZoneMapped(p,frame) && frame.Held(17) && p.Keys[17]==9 && p.Hold[17]<0 &&
            !(p.Shift>0 && frame.Held(p.Shift-1) && p.Alternate[17]>=0);
        bool shortcut=p.Xbox && (mapped.Buttons&0x400)!=0 && p.Guide==GuideMethod.GameBar && (lastKeys&0x400)==0;
        lastKeys=mapped.Buttons;
        var sent=p.Xbox?GuideSwitch.Report(mapped,p.Guide):mapped;
        Record(frame,new(frame,p.Mode,sent,touch,shortcut,HoldStarted:simulation.HoldStarted),p);
    }
    internal void EndSimulation(){
        profile=null;simulation=null;
    }
    int previousInput,previousOutput,previousMouse;
    void Record(Frame frame,Operation op,Profile plan){
        int bits=frame.Bits;
        int pressed=bits & ~previousInput;
        int released=previousInput & ~bits;
        previousInput=bits;
        int sent=InputEvents.Project(frame,op).Bits;
        int added=sent & ~previousOutput;
        previousOutput=sent;

        string? output=null;
        if(added!=0)output=InputEvents.ButtonNames(added,op.Mode==OutputMode.XInput);
        int mouse=op.Sent.MouseButtons;
        for(int i=0;i<Profile.MouseNames.Length;i++)
            if((mouse&~previousMouse&(1<<i))!=0)output=(output==null?"":output+" · ")+Profile.MouseNames[i];
        previousMouse=mouse;
        if(op.Shortcut)output=output==null?"Game Bar":output+" · Game Bar";
        if(output==null && pressed!=0){
            bool pendingHold=false;
            for(int i=0;i<plan.Hold.Length;i++)if((pressed&(1<<i))!=0 && plan.Hold[i]>=0)pendingHold=true;
            if(!pendingHold)output="未映射";
        }
        if(output==null || output=="—")return;
        // A tap on a dual-function key is emitted on release. A hold starts
        // on the mapper's threshold frame, even if no physical bit changed.
        int source=pressed|op.HoldStarted;
        bool tap=source==0 && released!=0;
        if(tap)source=released;
        if(source==0)return;
        string input=InputEvents.ButtonNames(source,false);
        if(input=="—")return;
        if(op.HoldStarted!=0)input+=" 长按";
        else if(tap)input+=" 短按";
        events.Preview(input,output,op.Mode);
    }
}
