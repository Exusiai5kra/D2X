using System;

namespace D2X;

// One owner per session: mapped controls and touch gestures may hold the same button.
// Only accepted edges change our state. Failed releases are retried during teardown.
internal sealed class MouseOutput : IDisposable
{
    internal static ReadOnlySpan<byte> Keys=>[1,2,4,5,6];
    readonly Func<int,bool,bool> send;
    internal MouseOutput(Func<int,bool,bool>? writer=null)=>send=writer??Native.MouseButton;
    internal byte Held {get;private set;}
    bool pendingCtrl;
    bool Update(byte wanted){
        int changes=Held^wanted;
        for(int i=0;i<Keys.Length;i++){
            int bit=1<<i;
            if((changes&bit)!=0 && send(Keys[i],(wanted&bit)!=0))Held^=(byte)bit;
        }
        return Held==wanted;
    }
    internal bool Submit(byte mapped,TouchDelta touch,bool ctrlHeld=false){
        if(pendingCtrl && !Reset())return false;
        byte wanted=(byte)(mapped|touch.Buttons);
        if(!Update(wanted))return false;
        if(touch.Click!=0 && (touch.Click&wanted)==0 &&
            (!Update((byte)(wanted|touch.Click)) || !Update(wanted)))return false;
        if(touch.X!=0 || touch.Y!=0)Native.Move(touch.X,touch.Y);
        if(touch.Wheel!=0)Native.MouseWheel(touch.Wheel,false);
        if(touch.Horizontal!=0)Native.MouseWheel(touch.Horizontal,true);
        if(touch.Zoom!=0){
            if(ctrlHeld)Native.MouseWheel(touch.Zoom,false);
            else pendingCtrl=!Native.MouseZoom(touch.Zoom);
        }
        return !pendingCtrl;
    }
    internal bool Reset(){
        if(pendingCtrl)pendingCtrl=!Native.ReleaseZoomCtrl();
        return Update(0) && !pendingCtrl;
    }
    public void Dispose(){
        for(int i=0;i<3;i++)if(Reset())return;
        Log.Write("Windows 未接受鼠标或缩放修饰键松开事件，请检查前台窗口权限");
    }
}

// Global profiles follow focus, bound profiles never inject into another application.
// Cache the executable lookup, but treat even two windows of one process as a boundary.
internal struct MouseFocus
{
    Native.WindowOwner owner;
    nint previous;
    int pid;
    bool matched;
    internal bool Allowed(Profile p,out bool changed){
        nint window=Native.GetForegroundWindow();
        int current=owner.Resolve(window,Native.ForegroundPid);
        changed=window!=previous || pid!=current;
        if(changed){
            previous=window;pid=current;
            matched=pid!=0 && (p.Global || p.KeyboardAllowed(Native.ImagePath(pid)));
        }
        return matched;
    }
}
