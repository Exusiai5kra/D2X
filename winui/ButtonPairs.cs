using System;
using System.Collections.Generic;

namespace ControllerHelper;

// UI polling combines raw presses for the chips. Keep the two latest actual
// submissions separately so a short tap is never paired with a later frame.
internal sealed class ButtonPairs
{
    internal readonly record struct Pair(string Input,string Output,OutputMode Mode,DateTimeOffset At);
    readonly Queue<Pair> pending=new(2);
    int previousInput,previousOutput;
    OutputMode? mode;

    internal void Push(Operation op){
        if(op.Raw is not Frame frame || op.Mode==OutputMode.Direct){
            lock(pending)pending.Clear();
            mode=null;
            return;
        }
        if(mode!=op.Mode){
            lock(pending)pending.Clear();
            previousInput=previousOutput=0;
            mode=op.Mode;
        }
        int bits=frame.Bits;
        int pressed=bits & ~previousInput;
        int released=previousInput & ~bits;
        previousInput=bits;
        int sent=op.Mode==OutputMode.Keyboard?0:InputEvents.Project(frame,op).Bits;
        int added=sent & ~previousOutput;
        previousOutput=sent;
        if(op.Blocked || op.Waiting)return;
        string? output=null;
        if(added!=0)output=InputEvents.ButtonNames(added,op.Mode==OutputMode.XInput);
        if(op.Shortcut)output=output==null?"Game Bar":output+" · Game Bar";
        if(op.Mode==OutputMode.Keyboard && op.Keys!=null){
            foreach(string key in op.Keys.Split('、')){
                if(!key.EndsWith(" 按下",StringComparison.Ordinal))continue;
                output=(output==null?"":output+" · ")+key[..^3];
            }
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
        var row=new Pair(input,output,op.Mode,op.Submitted==default?DateTimeOffset.Now:op.Submitted);
        lock(pending){
            if(pending.Count==2)pending.Dequeue();
            pending.Enqueue(row);
        }
    }

    internal bool Take(out Pair row){
        lock(pending)return pending.TryDequeue(out row);
    }
}
