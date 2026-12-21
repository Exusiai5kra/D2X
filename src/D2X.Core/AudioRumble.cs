using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wasapi.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace D2X;

// All filter history belongs to one capture stream. No native calls or block-size
// assumptions here: both WASAPI paths supply interleaved, normalized float samples.
internal sealed class AudioRumbleDsp
{
    struct Biquad(double b0,double b1,double b2,double a1,double a2)
    {
        double z1,z2;
        internal double Step(double x){
            double y=b0*x+z1;
            z1=b1*x-a1*y+z2;
            z2=b2*x-a2*y;
            return y;
        }
        internal void Reset()=>z1=z2=0;

        internal static Biquad Butterworth(double k,bool high){
            double d=1/(1+Math.Sqrt(2)*k+k*k);
            double b=high?d:k*k*d;
            return new(b,high?-2*b:2*b,b,2*(k*k-1)*d,(1-Math.Sqrt(2)*k+k*k)*d);
        }
        // Prewarp both -3 dB edges before the bilinear transform.
        internal static Biquad Band(double lo,double hi){
            double width=hi-lo,center2=lo*hi,d=1/(1+width+center2);
            return new(width*d,0,-width*d,2*(center2-1)*d,(1-width+center2)*d);
        }
    }

    Biquad subsonic,low,band;
    readonly double attackL,releaseL,attackR,releaseR,transientRate;
    readonly double gainL,gainR,gate;
    double energyL,energyR,baseline;

    internal AudioRumbleDsp(int rate,AudioRumbleSettings settings){
        if(rate<1)throw new ArgumentOutOfRangeException(nameof(rate));
        double Warp(double hz)=>Math.Tan(Math.PI*Math.Min(hz/rate,0.49));
        double Time(double ms)=>1-Math.Exp(-1000/(ms*rate));
        subsonic=Biquad.Butterworth(Warp(20),true);
        low=Biquad.Butterworth(Warp(140),false);
        band=Biquad.Band(Warp(140),Warp(1200));
        attackL=Time(12);releaseL=Time(90);
        attackR=Time(6);releaseR=Time(55);
        transientRate=Time(45);
        double gain=settings.Gain/20d;
        (gainL,gainR)=settings.Preset switch{
            AudioRumblePreset.Bass=>(1.6*gain,0.55*gain),
            AudioRumblePreset.Crisp=>(0.65*gain,1.5*gain),
            _=>(gain,gain)
        };
        gate=Math.Pow(settings.Threshold/100d,2);
    }

    internal void Reset(){
        subsonic.Reset();low.Reset();band.Reset();
        energyL=energyR=baseline=0;
    }

    int Motor(double rms,double gain,double onset=0){
        if(rms<=gate || gain==0)return 0;
        double x=(rms-gate+onset)*gain;
        return (int)Math.Round(255*x/Math.Sqrt(1+x*x));
    }

    internal int Process(ReadOnlySpan<float> samples,int channels){
        if(channels<1 || samples.Length<channels || gainL==0)return 0;
        for(int i=0;i<=samples.Length-channels;i+=channels){
            double mono=0;
            for(int j=0;j<channels;j++){
                float sample=samples[i+j];
                if(float.IsFinite(sample))mono+=sample;
            }
            mono=Math.Clamp(mono/channels,-1,1);
            double l=low.Step(subsonic.Step(mono)),r=band.Step(mono);
            double dl=l*l-energyL,dr=r*r-energyR;
            energyL+=dl*(dl>0?attackL:releaseL);
            energyR+=dr*(dr>0?attackR:releaseR);
            baseline+=(energyR-baseline)*transientRate;
        }
        double right=Math.Sqrt(energyR);
        double onset=Math.Max(0,right-Math.Sqrt(baseline));
        return Motor(Math.Sqrt(energyL),gainL)<<8 | Motor(right,gainR,onset);
    }
}

// Publish the tick and both motors atomically. A stopped stream loses its entire
// mailbox, so even a late callback cannot publish into its replacement.
internal sealed class AudioRumbleSignal
{
    long packet;
    internal void Publish(int motors,long now)=>Volatile.Write(ref packet,(now<<16)|(uint)(motors&0xffff));
    internal int Read(long now){
        long value=Volatile.Read(ref packet);
        return (ulong)(now-(value>>16))<=150?(ushort)value:0;
    }
}

internal readonly record struct AudioTarget(int Pid,string Path)
{
    internal static AudioTarget Resolve(Profile profile,string focused,
        System.Collections.Generic.Dictionary<string,int> running){
        if(profile.AudioRumble.Source==AudioRumbleSource.System)return default;
        AudioTarget Lookup(string path)=>path.Length>0 && running.TryGetValue(path,out int pid) && pid>0
            ?new(pid,path):default;
        var primary=Lookup(profile.Exe);
        if(primary.Pid!=0 && profile.Exe.Equals(focused,StringComparison.OrdinalIgnoreCase))return primary;
        foreach(string path in profile.AdditionalApps){
            var item=Lookup(path);
            if(item.Pid==0)continue;
            if(path.Equals(focused,StringComparison.OrdinalIgnoreCase))return item;
            if(primary.Pid==0)primary=item;
        }
        return primary;
    }
}

// Owned by the daemon shell. No audio apartment, wait handles, buffers or worker
// are created until the gate opens. Never block the shell on WASAPI activation.
internal sealed class AudioRumbleEngine(RumbleFeedback feedback) : IDisposable
{
    Session? session;
    // Do not overlap audio clients during rapid profile/slider changes.
    internal Task Completion {get;private set;}=Task.CompletedTask;
    internal bool IsIdle=>session==null && Completion.IsCompleted;
    internal string AudioRumbleStatus {get;private set;}="";

    internal static string? InactiveReason(Profile profile,bool paused,Status status,int pid){
        if(!profile.AudioRumble.Enabled)return "";
        if(paused)return "已暂停";
        if(profile.Mode==OutputMode.Direct)return "直连模式下暂不生效";
        if(profile.Rumble<=0)return "震动强度为零";
        if(status.Raw==null || status.Released)return "等待手柄连接";
        if(status.Mode==OutputMode.Direct)return "等待映射输出";
        if(profile.AudioRumble.Source==AudioRumbleSource.App && pid<=0)
            return profile.Global?"全局默认无绑定应用，可切换为全部系统音频":"等待目标应用运行";
        return null;
    }

    internal void Update(Profile profile,Profile desired,bool paused,Status status,AudioTarget target){
        string? reason=InactiveReason(profile,paused,status,target.Pid);
        if(reason!=null){
            Stop();
            AudioRumbleStatus=reason;
            return;
        }
        if(session!=null && (session.Target!=target || session.Settings!=profile.AudioRumble ||
            session.ProfileId!=profile.LayoutId || session.RetryDue))Stop();
        if(session==null){
            if(!Completion.IsCompleted){
                AudioRumbleStatus="正在切换音频";
                return;
            }
            session=new(profile,target);
            Completion=session.Start();
        }
        feedback.AttachAudio(desired,session.Signal);
        AudioRumbleStatus=session.Status;
    }

    void Stop(){
        if(session==null)return;
        feedback.AttachAudio(null,null);
        session.Stop();
        session=null;
    }
    public void Dispose()=>Stop();

    sealed class Session(Profile profile,AudioTarget target)
    {
        internal readonly AudioRumbleSettings Settings=profile.AudioRumble;
        internal readonly Guid ProfileId=profile.LayoutId;
        internal readonly AudioTarget Target=target;
        internal readonly AudioRumbleSignal Signal=new();
        internal volatile string Status="正在连接音频";
        readonly CancellationTokenSource stop=new();
        long retryAt=long.MaxValue;
        internal bool RetryDue=>Environment.TickCount64>=Volatile.Read(ref retryAt);
        bool done;

        internal Task Start()=>Task.Factory.StartNew(Run,CancellationToken.None,
            TaskCreationOptions.LongRunning,TaskScheduler.Default);
        internal void Stop(){
            lock(stop){if(!done)stop.Cancel();}
        }

        void Run(){
            try{
                if(Settings.Source==AudioRumbleSource.System)CaptureSystem(stop.Token);
                else CaptureProcess(stop.Token);
                Volatile.Write(ref retryAt,Environment.TickCount64);
            }catch(OperationCanceledException) when(stop.IsCancellationRequested){}
            catch(Exception ex){
                Status=$"音频捕获不可用 · 0x{ex.HResult:X8}";
                Volatile.Write(ref retryAt,Environment.TickCount64+5000);
            }finally{
                Signal.Publish(0,Environment.TickCount64);
                lock(stop){done=true;stop.Dispose();}
            }
        }

        AudioRumbleDsp dsp=null!;
        int channels;
        long lastPacket;
        void Consume(ReadOnlySpan<float> samples){
            long now=Environment.TickCount64;
            if(now-lastPacket>150)dsp.Reset();
            lastPacket=now;
            Signal.Publish(dsp.Process(samples,channels),now);
        }
        void OnAudio(object? sender,WaveInEventArgs e)=>
            Consume(MemoryMarshal.Cast<byte,float>(e.Buffer.AsSpan(0,e.BytesRecorded)));

        void CaptureSystem(CancellationToken token){
            token.ThrowIfCancellationRequested();
            using var devices=new MMDeviceEnumerator();
            using var endpoint=devices.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia);
            using var capture=new WasapiLoopbackCapture(endpoint);
            var format=capture.WaveFormat;
            channels=format.Channels;
            dsp=new(format.SampleRate,Settings);
            capture.WaveFormat=WaveFormat.CreateIeeeFloatWaveFormat(format.SampleRate,channels);
            capture.DataAvailable+=OnAudio;
            try{
                token.ThrowIfCancellationRequested();
                capture.StartRecording();
                Status="系统音频运行中";
                string id=endpoint.ID;
                while(!token.WaitHandle.WaitOne(1000)){
                    if(capture.CaptureState==CaptureState.Stopped)throw new IOException("Loopback stopped");
                    using var current=devices.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia);
                    if(current.ID!=id)break;
                }
            }finally{
                capture.DataAvailable-=OnAudio;
                capture.StopRecording();
            }
        }

        void CaptureProcess(CancellationToken token){
            token.ThrowIfCancellationRequested();
            using var process=new ProcessExit(Target.Pid);
            // Revalidate after acquiring a waitable process handle: never fall
            // back to desktop audio when a target exits or a PID is recycled.
            if(!Target.Path.Equals(Native.ImagePath(Target.Pid),StringComparison.OrdinalIgnoreCase) ||
                process.WaitOne(0))throw new IOException("Target exited");
            using var ready=new AutoResetEvent(false);
            using var client=ProcessLoopback.Open(Target.Pid,token);
            channels=2;
            const int rate=48000;
            dsp=new(rate,Settings);
            client.Initialize(AudioClientShareMode.Shared,AudioClientStreamFlags.Loopback |
                AudioClientStreamFlags.EventCallback | AudioClientStreamFlags.AutoConvertPcm,
                200000,0,WaveFormat.CreateIeeeFloatWaveFormat(rate,channels),Guid.Empty);
            client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle());
            var reader=client.AudioCaptureClient; // disposed by AudioClient on this same MTA
            var scratch=new float[4096];
            WaitHandle[] waits=[token.WaitHandle,process,ready];
            token.ThrowIfCancellationRequested();
            if(process.WaitOne(0))throw new IOException("Target exited");
            client.Start();
            try{
                Status="已锁定 "+Path.GetFileNameWithoutExtension(Target.Path)+" 音频";
                while(WaitHandle.WaitAny(waits)==2){
                    while(!token.IsCancellationRequested && reader.GetNextPacketSize()>0){
                        nint data=reader.GetBuffer(out int frames,out var flags);
                        try{
                            if(frames==0)break;
                            if((flags&AudioClientBufferFlags.DataDiscontinuity)!=0)dsp.Reset();
                            int total=checked(frames*channels);
                            for(int offset=0;offset<total;offset+=scratch.Length){
                                int count=Math.Min(scratch.Length,total-offset);
                                if((flags&AudioClientBufferFlags.Silent)!=0)Array.Clear(scratch,0,count);
                                else Marshal.Copy(data+offset*sizeof(float),scratch,0,count);
                                Consume(scratch.AsSpan(0,count));
                            }
                        }finally{reader.ReleaseBuffer(frames);}
                    }
                }
                if(!token.IsCancellationRequested)throw new IOException("Target exited");
            }finally{client.Stop();}
        }
    }

    sealed class ProcessExit : WaitHandle
    {
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern SafeWaitHandle OpenProcess(uint access,bool inherit,int pid);
        internal ProcessExit(int pid){
            var handle=OpenProcess(0x100000,false,pid); // SYNCHRONIZE
            if(handle.IsInvalid){
                int error=Marshal.GetLastPInvokeError();
                handle.Dispose();
                throw new System.ComponentModel.Win32Exception(error);
            }
            SafeWaitHandle=handle;
        }
    }
}

internal static class ProcessLoopback
{
    // VT_BLOB in a PROPVARIANT: 8-byte header, then a naturally aligned BLOB.
    [StructLayout(LayoutKind.Sequential)]
    struct Variant { public ushort Type,Reserved1,Reserved2,Reserved3; public uint Size; public nint Data; }
    [StructLayout(LayoutKind.Sequential)]
    struct Activation { public int Type,TargetPid,LoopbackMode; }

    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    sealed class Completion : IActivateAudioInterfaceCompletionHandler
    {
        internal readonly TaskCompletionSource Ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation)=>Ready.TrySetResult();
    }

    [DllImport("mmdevapi.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
    static extern int ActivateAudioInterfaceAsync(string device,in Guid iid,in Variant options,
        IActivateAudioInterfaceCompletionHandler handler,out IActivateAudioInterfaceAsyncOperation operation);

    internal static AudioClient Open(int pid,CancellationToken token){
        if(pid<=0)throw new ArgumentOutOfRangeException(nameof(pid));
        var handler=new Completion();
        var iid=typeof(IAudioClient).GUID;
        // AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK, INCLUDE_TARGET_PROCESS_TREE.
        var activation=new Activation{Type=1,TargetPid=pid,LoopbackMode=0};
        int size=Marshal.SizeOf<Activation>();
        var options=new Variant{Type=65,Size=(uint)size,Data=Marshal.AllocCoTaskMem(size)};
        try{
            Marshal.StructureToPtr(activation,options.Data,false);
            Marshal.ThrowExceptionForHR(ActivateAudioInterfaceAsync(@"VAD\Process_Loopback",iid,options,handler,out var op));
            try{
                if(!handler.Ready.Task.Wait(3000,token))throw new TimeoutException();
                op.GetActivateResult(out int hr,out object result);
                try{
                    Marshal.ThrowExceptionForHR(hr);
                    return new AudioClient((IAudioClient)result);
                }catch{
                    if(result!=null && Marshal.IsComObject(result))Marshal.ReleaseComObject(result);
                    throw;
                }
            }finally{Marshal.ReleaseComObject(op);}
        }finally{Marshal.FreeCoTaskMem(options.Data);}
    }
}
