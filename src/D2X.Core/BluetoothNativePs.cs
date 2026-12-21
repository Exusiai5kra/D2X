using System;
using System.Threading;

namespace D2X;

internal enum BluetoothFeedback : byte { Idle, Starting, Ready, Streaming, Fallback, ProfileAudio }

internal sealed class BluetoothNativePs : IDisposable
{
    internal static void Enhance(Span<byte> b,Profile profile,bool hd){
        if((b[1]&4)!=0){b[38]|=2;b[41]=2;}
        b[1]|=0x11;
        b[43]=0x24; // player one, no fade-in
        b[8]=(byte)(profile.MuteMic?1:0);
        if(profile.Speaker>=0){
            b[0]|=0xa0;
            b[5]=(byte)Math.Min(100,profile.Speaker);
            b[7]=0x30;
        }
        // Common block (offset 3). Never enable emulated vibration during PCM.
        // Explicitly clear filter and attenuation on the return to rumble.
        b[1]|=0x60;
        b[36]=(byte)(hd?0x10:0);
        b[39]=(byte)(hd?1:0);
        if(hd){
            b[0]&=0xfc;
            b[2]=b[3]=0;
        }else if((b[0]&3)!=0){
            b[0]=(byte)((b[0]&0xfc)|2);
            b[38]|=4;
        }
    }

    // Native feedback only owns the actuators during mapping. Direct mode
    // relinquishes them to the game; pause also uses the Direct path.
    internal static bool Eligible(bool bluetooth,bool enabled,Profile p)=>
        // A profile's explicit source (including a waiting app) must not leak
        // unrelated desktop sound into a second, higher priority PCM stream.
        bluetooth && enabled && p.Mode!=OutputMode.Direct && p.Rumble>0 && !p.AudioRumble.Enabled;

    readonly Action<BluetoothNativePs,byte[]> write;
    readonly Action<string> log;
    readonly byte[] packet=new byte[142];
    readonly object lifetime=new();
    ManualResetEvent? stop;
    volatile BluetoothFeedback state;
    volatile int level;
    volatile bool selected,cancelled;
    internal bool Cancelled=>cancelled && state!=BluetoothFeedback.Fallback;
    long audioUntil;
    int counter;
    internal BluetoothNativePs(Action<BluetoothNativePs,byte[]> write,Action<string> log){
        this.write=write;this.log=log;
    }

    internal BluetoothFeedback State=>state==BluetoothFeedback.Streaming && !WantsHd?BluetoothFeedback.Ready:state;
    internal int Level=>level;
    internal bool WantsHd=>level>0 && state is BluetoothFeedback.Ready or BluetoothFeedback.Streaming &&
        Environment.TickCount64<Volatile.Read(ref audioUntil);
    internal bool Selected=>!cancelled && selected && level>0;
    internal void Select(bool hd){
        lock(lifetime){selected=hd;if(hd)Monitor.PulseAll(lifetime);}
    }
    internal void Ready()=>state=BluetoothFeedback.Ready;
    internal bool Stopped {get{lock(lifetime)return stop==null;}}

    // Keep a failed session latched to the open device even if the profile
    // changes, so one rejected report cannot create a reconnect/log loop.
    internal static void Update(ref BluetoothNativePs? session,InputStream stream,bool bt,Profile p){
        if(!Eligible(bt,p.NativePs,p)){
            session?.Dispose();session=null;
            return;
        }
        if(stream.HdRejected)return;
        if(session!=null && !session.Cancelled){session.SetLevel(p.Rumble);return;}
        stream.EnableHdWrites();
        session=new(stream.WriteHd,stream.RejectHd);
        session.Start(p.Rumble);
    }

    internal void Start(int gain,Action<BluetoothNativePs,ManualResetEvent>? capture=null){
        level=gain;
        if(state!=BluetoothFeedback.Idle)return;
        state=BluetoothFeedback.Starting;
        var cancel=new ManualResetEvent(false);
        stop=cancel;
        void Run(){
            try{(capture??BluetoothHaptics.Capture)(this,cancel);}
            catch(Exception error){
                if(!cancel.WaitOne(0)){
                    state=BluetoothFeedback.Fallback;
                    log("蓝牙 HD 触觉已回退 0x31："+error.Message);
                }
            }finally{
                lock(lifetime){stop=null;cancel.Dispose();}
            }
        }
        try{new Thread(Run){IsBackground=true,Name="DualSense BT haptics"}.Start();}
        catch(Exception e){
            stop=null;cancel.Dispose();
            state=BluetoothFeedback.Fallback;
            log("蓝牙 HD 触觉无法启动："+e.Message);
        }
    }

    // Only the capture thread sends long reports. An adapter timeout must not
    // stall input or queue a burst of stale vibrations after a profile switch.
    internal void Send(ReadOnlySpan<byte> pcm){
        if(level==0)return;
        Volatile.Write(ref audioUntil,Environment.TickCount64+36);
        // Hold the first impact for the 0x31 switch, not the input thread.
        if(!selected){
            lock(lifetime)if(!selected && level>0)Monitor.Wait(lifetime,22);
            if(!selected)return;
        }
        BluetoothHaptics.Pack(packet,counter,counter,pcm);
        if(!selected || level==0)return;
        write(this,packet);
        counter++;
        state=BluetoothFeedback.Streaming;
    }

    internal void SetLevel(int value){
        level=cancelled?0:Math.Clamp(value,0,100);
        if(level==0){selected=false;Volatile.Write(ref audioUntil,0);}
    }
    public void Dispose(){
        cancelled=true;
        SetLevel(0);
        lock(lifetime){stop?.Set();Monitor.PulseAll(lifetime);}
    }
}
