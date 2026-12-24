using System;
using System.Threading;
using System.Diagnostics;
using System.IO;
using HidSharp;

namespace D2X;

// A direct preview carries no buttons, touches or motion history.
readonly record struct AxisSample(byte LX,byte LY,byte RX,byte RY,byte LT,byte RT){
    internal static AxisSample From(Frame f)=>new(f.LX,f.LY,f.RX,f.RY,f.LT,f.RT);
}

sealed record Status(string Model="",string Note="正在扫描 USB 与蓝牙…",Frame? Raw=null,Output Mapped=default,
                     int Rate=0,bool Xbox=false,string Name="",string Warning="",OutputMode Mode=OutputMode.Direct,bool Managed=false,bool TouchClick=false)
{
    public bool Virtual=>Mode is not (OutputMode.Direct or OutputMode.Keyboard);
    public bool Released {get;init;}
    internal BluetoothFeedback Haptics {get;init;}
    public string HideFailure {get;init;}="";
    public bool OverlayInput {get;init;}
    // Direct without Released means no target. Never claim the requested Sony output is live.
    public OutputMode? AdminMode {get;init;}
    public bool NeedsAdmin=>AdminMode is OutputMode.DS5 or OutputMode.DSE && Raw!=null && !Released;
    internal OutputMode DisplayMode=>Released?OutputMode.Direct:NeedsAdmin?AdminMode!.Value:Mode;
    internal static OutputMode? AdminFailure(Profile requested,Exception error,OutputMode actual)=>
        error is VirtualSense.ElevationRequired && requested.Mode is OutputMode.DSE or OutputMode.DS5 &&
        actual==OutputMode.Direct?requested.Mode:null;
    public bool PanelInput {get;init;}
    public AxisSample? DirectAxes {get;init;}
    public int DirectButtons {get;init;}
}

// Captured after submission. A missing target must never look like a successful remap.
readonly record struct Operation(Frame? Raw,OutputMode Mode=OutputMode.Direct,Output Sent=default,
    bool Touch=false,bool Shortcut=false,string? Keys=null,bool Waiting=false,
    DateTimeOffset Received=default,DateTimeOffset Submitted=default,int HoldStarted=0,bool Blocked=false);

// UI publishes temporary wheel changes. Bind them to the desired snapshot so
// foreground changes cannot lend a preview or a test pulse to another game.
sealed class RumbleFeedback
{
    sealed record Preview(Profile Owner,int Level);
    sealed record Pulse(Profile Owner,int Motors,long Until);
    volatile Preview? preview;
    volatile Pulse? pulse;
    sealed record AudioInput(Profile Owner,AudioRumbleSignal Signal);
    volatile AudioInput? audio;
    internal void AttachAudio(Profile? owner,AudioRumbleSignal? signal){
        if(owner==null || signal==null){audio=null;return;}
        if(audio is {} old && ReferenceEquals(old.Owner,owner) && ReferenceEquals(old.Signal,signal))return;
        audio=new(owner,signal);
    }
    internal void SetPreview(Profile owner,int level)=>preview=new(owner,Math.Clamp(level,0,100));
    internal void Test(Profile owner,int motors,long now)=>pulse=new(owner,motors & 0xffff,now+350);
    internal void StopTest()=>pulse=null;
    internal void ClosePreview(){StopTest();preview=null;}
    internal int Level(Profile owner)=>preview is {} item && ReferenceEquals(item.Owner,owner)?item.Level:owner.Rumble;
    internal bool Testing(Profile owner,long now)=>pulse is {} item && ReferenceEquals(item.Owner,owner) && now<item.Until;
    internal int Output(Profile owner,int gameMotors,long now){
        if(pulse is {} item && ReferenceEquals(item.Owner,owner) && now<item.Until)
            return Reports.ScaleMotors(item.Motors,Level(owner));
        if(audio is {} input && ReferenceEquals(input.Owner,owner)){
            int motors=input.Signal.Read(now);
            gameMotors=Math.Max(gameMotors&0xff00,motors&0xff00) | Math.Max(gameMotors&255,motors&255);
        }
        return Reports.ScaleMotors(gameMotors,Level(owner));
    }
}

sealed class Engine : IDisposable
{
    readonly Thread worker;
    readonly ManualResetEvent stop=new(false);
    internal readonly PadInput Pad=new();
    volatile Profile desiredProfile=new();
    volatile BluetoothNativePs? activeHaptics;
    public Profile Desired {
        get=>desiredProfile;
        set{
            desiredProfile=value;
            // Don't wait for a blocked read/overlay timeout before stopping WASAPI.
            if(!BluetoothNativePs.Eligible(true,value.NativePs,value))activeHaptics?.Dispose();
        }
    }
    public volatile Status Current=new();
    public volatile Action<Operation>? ObserveInput;
    public volatile bool Calibrate,Restart;
    // Independent writers: a late probe result must not clear foreground detection.
    public volatile bool OverlayForeground,InputRedirected;
    public bool GameBarFocused=>OverlayForeground || InputRedirected;
    public volatile bool UseGameBarShortcut=GuideSwitch.SystemEnabled()==false;
    long guideUntil;
    public long GuideUntil=>Volatile.Read(ref guideUntil);
    internal readonly RumbleFeedback Rumble=new();
    public void TestRumble(int motors)=>Rumble.Test(Desired,motors,Environment.TickCount64);
    string error="";
    Profile? failedExclusive;
    readonly Takeover filter=new();
    readonly ModeLamp lamp=new();
    int lampSequence;
    // Keep a shared HID handle only for a burst of LED writes, never for idle pass-through.
    sealed class LampOutput : IDisposable {
        HidStream? stream;
        internal HidStream Open(HidDevice device)=>stream??=Reports.Open(device);
        public void Dispose(){var closing=stream;stream=null;closing?.Dispose();}
    }
    long nextDirectError;
    void DirectError(Exception error){
        long now=Environment.TickCount64;
        if(now<nextDirectError)return;
        nextDirectError=now+30_000;
        Log.Write("直连："+error.Message);
    }
    long lastBluetoothWrite=-100;
    internal static int BluetoothDelay(long now,long last)=>(int)Math.Clamp(6-(now-last),0,6);
    void BeforeWrite(bool bluetooth){
        if(!bluetooth)return;
        int delay=BluetoothDelay(Environment.TickCount64,lastBluetoothWrite);
        if(delay>0)Thread.Sleep(delay);
        lastBluetoothWrite=Environment.TickCount64;
    }
    void DirectLamp(HidDevice d,LampOutput output,bool release=false){
        long now=Environment.TickCount64;
        if(!release && !lamp.Pending(OutputMode.Direct,now))return;
        bool bt=d.GetMaxInputReportLength()>64;
        var stream=output.Open(d);
        void Send(byte[] data){
            try{BeforeWrite(bt);stream.Write(data,0,data.Length);}
            catch{output.Dispose();throw;}
        }
        if(release)ModeLamp.Release(bt,Send,ref lampSequence);
        else lamp.Update(OutputMode.Direct,d.ProductID==0x0df2,bt,now,Send,ref lampSequence);
        if(!lamp.Pending(OutputMode.Direct,now+200))output.Dispose();
    }
    public Engine(){
        worker=new Thread(Run){IsBackground=true,Name="DualSense input"};
        worker.Start();
    }
    readonly object lifetime=new();
    InputStream? activeStream;
    bool stopping;
    public void Dispose(){
        lock(lifetime){
            if(stopping)return;
            stopping=true;
            stop.Set();
            activeHaptics?.Dispose();
        }
        if(Thread.CurrentThread==worker)return;
        // Preserve final motor, trigger and LED writes. Shared reads normally finish
        // within 450 ms; cancellation of an exclusive read leaves writes available.
        lock(lifetime)if(activeStream is {Locked:true} stream)stream.InterruptRead();
        if(worker.Join(500))return;
        lock(lifetime){
            try{activeStream?.InterruptRead();}
            catch(Exception e){Log.Write("中断读取失败："+e.Message);}
        }
        if(!worker.Join(2000))Log.Write("手柄线程仍在退出，等待释放设备");
    }
    void Run(){
        try{RunSessions();}
        finally{
            try{filter.Dispose();}catch(Exception e){Log.Write(e.Message);}
            lock(lifetime){stopping=true;stop.Dispose();}
        }
    }
    internal static int RetryDelay(int failures)=>failures switch{0=>1000,1=>2000,_=>5000};
    int failures;
    void RunSessions()
    {
        while(!stop.WaitOne(0)){
            try{
                Pad.Reset();
                if(Restart){failedExclusive=null;failures=0;}
                Restart=false;
                if(filter.Active)filter.Release();
                var initial=Desired;
                if(initial.Mode==OutputMode.Direct){
                    failures=0;
                    DirectSession(initial);
                    continue;
                }
                var d=Reports.Find();
                if(!ReferenceEquals(initial,Desired))continue;
                bool request=initial.Virtual && initial.Exclusive && initial!=failedExclusive;
                using var s=new InputStream(d,request,true);
                lock(lifetime){
                    if(stopping)break;
                    activeStream=s;
                }
                try{
                    if(initial.Mode==OutputMode.Keyboard)KeyboardSession(d,s,initial);
                    else Session(d,s,request);
                }finally{
                    activeHaptics=null;
                    lock(lifetime)activeStream=null;
                    try{ObserveInput?.Invoke(new(null));}finally{filter.Release();}
                }
            }catch(Exception e){
                if(stop.WaitOne(0))break;
                lamp.Reset();
                if(error!=e.Message){error=e.Message;Log.Write(error);}
                Current=new(Note:e.Message);
                var failed=Desired;
                int delay=RetryDelay(failures);
                failures=Math.Min(failures+1,2);
                for(int elapsed=0;elapsed<delay && !Restart && ReferenceEquals(Desired,failed);elapsed+=50)
                    if(stop.WaitOne(50))break;
                if(!ReferenceEquals(Desired,failed))failures=0;
            }
        }
    }
    // Direct mode never maps, hides or creates an output. Keep the read-only
    // fallback scoped to the period where a panel or shortcut needs input.
    void DirectSession(Profile initial){
        var idle=new Status(Note:"直连",Name:initial.Title){Released=true};
        Current=idle;
        bool lighting=initial.ModeLighting;
        bool Active()=>!Restart && !stop.WaitOne(0) && Desired.Mode==OutputMode.Direct && Desired.ModeLighting==lighting;
        bool Needed()=>Pad.Route is {Panel:true} or {Fn:true} or {Preview:true} or {Shortcut:not WheelShortcut.Off} or {QuickMask:not 0} or {GlobalKeys:not 0};
        while(Active()){
            if(!ReferenceEquals(initial,Desired)){
                initial=Desired;
                Current=idle=idle with{Name=initial.Title};
            }
            if(!Needed() && !lighting){stop.WaitOne(120);continue;}
            try{
                var device=Reports.Find();
                bool edge=device.ProductID==0x0df2;
                using var output=new LampOutput();
                void Light(){
                    if(!lighting || !lamp.Pending(OutputMode.Direct,Environment.TickCount64))return;
                    try{DirectLamp(device,output);}
                    catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidOperationException or TimeoutException){
                        DirectError(e);
                        lamp.RetrySteady(OutputMode.Direct,Environment.TickCount64);
                    }
                }
                Light();
                if(!Needed()){
                    if(idle.Model=="")Current=idle=idle with{Model=edge?"DualSense Edge":"DualSense"};
                    // Probe again even after steady colour, so a reconnect re-arms it.
                    for(int i=0;i<25 && Active() && !Needed();i++){
                        stop.WaitOne(40);if(Active())Light();
                    }
                    continue;
                }
                bool stalled=false;
                using(var input=new DirectPanelReader(device.DevicePath)){
                    var bytes=new byte[78];
                    long last=Environment.TickCount64,nextPreview=0;
                    Current=idle=idle with{Model=edge?"DualSense Edge":"DualSense"};
                    var ready=idle with{PanelInput=true};
                    Pad.Reset();
                    while(Active() && Needed()){
                        Light();
                        int length=input.Read(bytes);
                        long now=Environment.TickCount64;
                        if(length==0){
                            if(DirectPanelReader.Stalled(last,now)){stalled=true;break;}
                            continue;
                        }
                        var profile=Desired;
                        if(!Active() || profile.Mode!=OutputMode.Direct)break;
                        if(!Frame.Parse(bytes.AsSpan(0,length),out var frame))continue;
                        last=now;
                        if(!ReferenceEquals(profile,initial)){
                            initial=profile;
                            idle=idle with{Name=profile.Title};
                            ready=ready with{Name=idle.Name};
                        }
                        if(Pad.Route?.Preview==true){
                            if(now>=nextPreview || Current.DirectAxes==null){
                                nextPreview=now+32;
                                var axes=AxisSample.From(frame);
                                int buttons=PadInput.Buttons(frame);
                                if(Current.DirectAxes!=axes || Current.DirectButtons!=buttons || Current.Name!=ready.Name)
                                    Current=ready with{DirectAxes=axes,DirectButtons=buttons};
                            }
                        }else if(!ReferenceEquals(Current,ready))Current=ready;
                        Pad.Read(frame,profile,edge,GameBarFocused,now);
                    }
                }
                // Closing the last consumer is not a disconnect. A new request
                // may already have arrived while the reader was disposing.
                if(!stalled && Active()){Current=idle;continue;}
            }catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidOperationException){
                DirectError(e); // Pass-through stays active even when preview input is unavailable.
            }
            if(!Active())break;
            if(lighting)lamp.Reset();
            Current=idle=idle with{Model=""};
            for(int i=0;i<10 && Active();i++)stop.WaitOne(40);
        }
        if(lighting && (stop.WaitOne(0) || !Desired.ModeLighting)){
            try{using var output=new LampOutput();DirectLamp(Reports.Find(),output,true);}catch(Exception e){Log.Write("灯条释放失败："+e.Message);}
            lamp.Reset();
        }
    }
    void SyncHaptics(ref BluetoothNativePs? session,InputStream stream,Profile profile){
        BluetoothNativePs.Update(ref session,stream,true,profile);
        activeHaptics=session;
        var latest=Desired;
        if(stop.WaitOne(0) || !BluetoothNativePs.Eligible(true,latest.NativePs,latest))session?.Dispose();
    }
    static BluetoothFeedback HapticState(BluetoothNativePs? session,InputStream stream,Profile profile)=>
        profile.AudioRumble.Enabled?BluetoothFeedback.ProfileAudio:
        stream.HdRejected?BluetoothFeedback.Fallback:session?.State??BluetoothFeedback.Idle;
    void KeyboardSession(HidDevice d,InputStream stream,Profile p){
        using var keys=new KeyboardOutput();
        string? changes=null;
        keys.Accepted=(key,down)=>{
            if(ObserveInput==null)return;
            var label="键盘 "+KeyboardOutput.Labels[key]+(down?" 按下":" 松开");
            changes=changes==null?label:changes+"、"+label;
        };
        void Report(Frame? input,bool waiting=false,DateTimeOffset received=default){
            if(input!=null || changes!=null)ObserveInput?.Invoke(new(input,OutputMode.Keyboard,Keys:changes,Waiting:waiting,
                Received:received,Submitted:changes==null?default:DateTimeOffset.UtcNow));
            changes=null;
        }
        var raw=new byte[d.GetMaxInputReportLength()];
        bool bt=raw.Length>64,hd=false,configured=false;
        BluetoothNativePs? haptics=null;
        bool native=bt && p.NativePs;
        var packet=new byte[bt?78:48];
        int motors=0;
        long sentAt=0,retryAt=0;
        void SendLamp(byte[] bytes){
            BeforeWrite(bt);
            if(haptics!=null && !haptics.Cancelled){
                if(!stream.TryWrite(bytes))throw new IOException("蓝牙反馈忙，稍后重试");
            }else stream.Write(bytes);
        }
        string model=d.ProductID==0x0df2?"DualSense Edge":"DualSense";
        long start=Environment.TickCount64,ui=start-40;
        int count=0,rate=0;
        var focus=new MouseFocus();
        long prior=Stopwatch.GetTimestamp();
        try{
        while(!Restart && !stop.WaitOne(0) && ReferenceEquals(Desired,p)){
            int len=stream.Read(raw);
            var received=ObserveInput==null?default:DateTimeOffset.UtcNow;
            if(len==0)throw new IOException("连接已断开");
            if(Restart || stop.WaitOne(0) || !ReferenceEquals(Desired,p))break;
            if(!Frame.Parse(raw.AsSpan(0,len),out var frame)){
                if(!keys.Reset())throw new IOException("键盘松开失败");
                Report(null);continue;
            }
            if(p.ModeLighting && lamp.Pending(p.Mode,Environment.TickCount64))
                lamp.Update(p.Mode,d.ProductID==0x0df2,bt,Environment.TickCount64,SendLamp,ref lampSequence);
            if(native && !configured)SyncHaptics(ref haptics,stream,p);
            failures=0;
            bool matched=focus.Allowed(p,out bool changed);
            if(changed && !keys.Reset())throw new IOException("键盘或鼠标松开失败");
            bool blocked=Pad.Read(frame,p,d.ProductID==0x0df2,GameBarFocused,Environment.TickCount64);
            bool allowed=matched && !GameBarFocused && !blocked;
            long ticks=Stopwatch.GetTimestamp();
            bool ok=keys.Submit(Pad.OutputFrame,p,allowed,(ticks-prior)/(double)Stopwatch.Frequency);
            prior=ticks;
            Report(Pad.OutputFrame,!allowed,received);
            if(!ok)throw new IOException("Windows 未接受键盘输入，请检查目标程序");
            long now=Environment.TickCount64;
            // One 0x31 writer for keyboard mode: tests and selected audio
            // sources use the same gain and motor mix as virtual controllers.
            haptics?.SetLevel(Rumble.Testing(p,now)?0:Rumble.Level(p));
            bool useHd=haptics?.WantsHd==true;
            int next=useHd?0:Rumble.Output(p,0,now);
            bool transition=native && (!configured || hd!=useHd || (useHd && haptics?.Selected!=true));
            if((transition || next!=motors || (next!=0 && now-sentAt>200)) && now-sentAt>=6 && now>=retryAt &&
                (!bt || BluetoothDelay(now,lastBluetoothWrite)==0)){
                if(!useHd)haptics?.Select(false);
                Reports.MakeScaled(bt,lampSequence++,p,next,false,false,true,packet,useHd);
                try{
                    if(stream.TryWrite(packet)){
                        if(bt)lastBluetoothWrite=now;
                        configured=native;hd=useHd;haptics?.Select(hd);
                        motors=next;sentAt=now;retryAt=0;
                    }
                }catch(Exception ex){
                    if(retryAt==0)Log.Write("键盘模式震动写入失败："+ex.Message);
                    retryAt=now+1000;
                }
            }
            count++;
            if(now-start>=1000){rate=(int)(count*1000L/(now-start));start=now;count=0;}
            if(now-ui>=32){
                Current=new(model,allowed?"键盘":"键盘 · 等待前台",frame,Rate:rate,Name:p.Title,Mode:OutputMode.Keyboard){Haptics=HapticState(haptics,stream,p)};
                ui=now;
            }
        }
        }finally{
            keys.Reset();
            Rumble.StopTest();
            haptics?.Dispose();
            if(configured || motors!=0)try{
                SendLamp(Reports.MakeScaled(bt,lampSequence++,new(),0,false,false,true,packet,releaseNative:configured));
            }catch(Exception e){Log.Write("键盘模式反馈复位："+e.Message);}
            if(p.ModeLighting && (stop.WaitOne(0) || !Desired.ModeLighting)){
                ModeLamp.Release(raw.Length>64,SendLamp,ref lampSequence);
                lamp.Reset();
            }
            Report(null);
        }
    }
    // Missing elevation is actionable, not a driver outage. Leave the physical pad visible.
    internal static bool CanFallback(Profile desired,Exception error)=>
        desired.Managed && !desired.Xbox && desired.Virtual && error is not VirtualSense.ElevationRequired;

    internal static ITarget? TryFallback(Func<ITarget> create,string mode,out string failure){
        failure="";
        try{return create();}
        catch(Exception e){
            failure=mode+" 与备用 XInput 均启动失败，请检查虚拟手柄驱动。";
            failure+=" "+e.Message;
            return null;
        }
    }
    void Session(HidDevice d,InputStream stream,bool request)
    {
        var model=d.ProductID==0x0df2?"DualSense Edge":"DualSense";
        int size=d.GetMaxInputReportLength();
        var raw=new byte[size];
        bool bt=size>64;
        var feedbackPacket=new byte[bt?78:48];
        Profile? last=null;
        Profile effective=new();
        long checkFilter=0;
        string filterWarning="";
        OutputMode? adminMode=null;
        ITarget? target=null;
        using var audio=new AudioScope();
        var mapper=new Mapper();
        using var mouse=new MouseOutput();
        var focus=new MouseFocus();
        bool usesMouse=false,rearmMouse=true;
        void ReleaseMouse(){
            rearmMouse=true;
            if(!mouse.Reset())throw new IOException("Windows 未接受鼠标松开事件");
        }
        var guide=new GuideSwitch();
        var navigation=GuideSwitch.Navigation();
        var barMapper=new Mapper();
        using var overlayInput=new GameBarInput(d.DevicePath);
        bool previousBar=false,rawInput=false,previousBlock=false;
        long quietSince=-1;
        int motors=0,rate=0,count=0,calN=0,invalid=0;
        double pitch=0,yaw=0;
        var clock=Stopwatch.StartNew();
        long start=0,ui=-100,feedback=-100,calEnd=0,prev=0;
        string warning="";
        BluetoothNativePs? haptics=null;
        bool lit=false,resist=false,pendingFeedback=false,native=false,hd=false;
        void SendReport(byte[] bytes){
            BeforeWrite(bt);
            if(haptics!=null && !stop.WaitOne(0) && Desired.Virtual){
                if(!stream.TryWrite(bytes))throw new IOException("蓝牙反馈忙，稍后重试");
            }else stream.Write(bytes);
        }
        void Write(Profile p,int next,bool led,bool triggers,bool vib,bool useHd=false,bool final=false)
        {
            try{
                bool enable=bt && p.NativePs;
                if(!useHd && hd)haptics?.Select(false);
                var bytes=Reports.MakeScaled(bt,lampSequence++,p,next,led,triggers,vib,feedbackPacket,useHd,native && !enable);
                if(!final && haptics!=null){
                    if(BluetoothDelay(Environment.TickCount64,lastBluetoothWrite)!=0 || !stream.TryWrite(bytes)){
                        pendingFeedback=true;return;
                    }
                    lastBluetoothWrite=Environment.TickCount64;
                }else{BeforeWrite(bt);stream.Write(bytes);}
                native=enable;hd=useHd;
                if(hd)haptics?.Select(true);
                motors=hd?0:next;lit=!p.ModeLighting && p.Light!=0;resist=p.HasResistance;
            }catch(Exception e){
                if(!warning.StartsWith("手柄反馈"))Log.Write(e.Message);
                pendingFeedback=true;
                warning="手柄反馈写入失败："+e.Message;
            }
        }
        void Reset()
        {
            haptics?.Select(false);
            if(lit || resist || motors!=0 || native)Write(new(),0,lit,resist,motors!=0 || native,final:true);
            if(target!=null){
                try{target.Dispose();}catch(Exception e){Log.Write(e.Message);}
                target=null;
            }
        }
        try{
            while(!Restart && !stop.WaitOne(0)){
                // A foreground change can interrupt a pending HID read before the UI
                // receives IsInputRedirectedChanged. Keep the virtual slot across it.
                if(!Desired.Virtual)break;
                bool xbox=target is Xbox || Desired.Xbox;
                if(rawInput && (!xbox || !GameBarFocused)){
                    overlayInput.Dispose();
                    rawInput=false;
                    Log.Write("Game Bar · 恢复 HID 输入");
                }
                int len=0;
                bool fromOverlay=rawInput;
                if(fromOverlay)len=overlayInput.Read(raw);
                if(len==0){
                    if(fromOverlay && !GameBarFocused)continue;
                    try{len=stream.Read(raw,xbox?48:450);}
                    catch(TimeoutException) when(xbox){
                        long tick=Environment.TickCount64;
                        if(quietSince<0){
                            quietSince=tick;
                            ReleaseMouse();
                            target?.Submit(default);
                        }
                        if(GameBarFocused && !rawInput && overlayInput.Start()){
                            rawInput=true;
                            Log.Write("Game Bar · 切换至 Raw Input");
                        }
                        if(tick-quietSince>=450)throw;
                        continue;
                    }
                    fromOverlay=false;
                }
                quietSince=-1;
                var received=ObserveInput==null?default:DateTimeOffset.UtcNow;
                if(!Desired.Virtual || Restart || stop.WaitOne(0))break;
                if(fromOverlay && !GameBarFocused)continue;
                if(len==0)throw new IOException("连接已断开");
                if(!Frame.Parse(raw.AsSpan(0,len),out var f)){
                    ReleaseMouse();
                    if(++invalid>=3)target?.Submit(default);
                    if(invalid>45)throw new IOException("无法解析手柄报告");
                    continue;
                }
                invalid=0;error="";failures=0;
                var now=clock.ElapsedMilliseconds;
                var desired=Desired;
                if(!desired.Virtual || request!=(desired.Exclusive && desired!=failedExclusive))break;
                bool change=desired!=last;
                if(change){
                    ReleaseMouse();focus=default;usesMouse=desired.UsesMouse;
                    warning=request && !stream.Locked?"独占失败，已使用共享读取。其他程序可能正在使用手柄。":"";
                    bool keepXbox=desired.Xbox && target is Xbox;
                    if(!keepXbox && (last?.Mode!=desired.Mode || (target is Xbox && !desired.Managed)))Reset();
                    effective=desired;
                    adminMode=null;
                    if(desired.Virtual && target==null){
                        if(bt && !f.Full)stream.EnableMotion();
                        try{
                            target=desired.Mode switch {
                                OutputMode.XInput=>new Xbox(stop),
                                OutputMode.DS4=>new DualShock(),
                                OutputMode.DSE or OutputMode.DS5=>new VirtualSense(desired.Mode==OutputMode.DSE),
                                _=>throw new InvalidOperationException()
                            };
                        }catch(Exception e){
                            if(stop.WaitOne(0))return;
                            if(CanFallback(desired,e)){
                                Log.Write(desired.ModeName+" 回退 XInput："+e.Message);
                                target=TryFallback(()=>new Xbox(stop),desired.ModeName,out warning);
                                if(stop.WaitOne(0))return;
                                if(target==null)Log.Write(warning);
                                if(target==null && stream.Locked){
                                    Current=new(Note:warning,Warning:warning);
                                    failedExclusive=desired;
                                    return;
                                }
                            }else{
                                adminMode=Status.AdminFailure(desired,e,OutputMode.Direct);
                                if(adminMode==null)warning=e is IOException?e.Message:desired.ModeName+" 启动失败，请检查 "+
                                    (desired.Mode is OutputMode.DS4 or OutputMode.XInput?"ViGEmBus":"HIDMaestro")+" · "+e.GetType().Name;
                                Log.Write(e.ToString());
                                if(stream.Locked){failedExclusive=desired;return;}
                            }
                        }
                    }
                    if(target is Xbox && !desired.Xbox){
                        effective=desired with{Mode=OutputMode.XInput};
                        warning=desired.ModeName+" 不可用，已切至 XInput。请检查虚拟手柄驱动。";
                    }
                    if(!desired.Managed || target==null){
                        filter.Release();
                        filterWarning="";
                    }
                    if(bt && target!=null)SyncHaptics(ref haptics,stream,effective);
                    else if(haptics!=null){haptics.Dispose();haptics=activeHaptics=null;}
                    if(last==null || effective.Speaker!=last.Speaker || effective.MuteMic!=last.MuteMic ||
                        (bt && last.NativePs!=desired.NativePs)){
                        audio.Dispose();
                        if(!bt || !effective.NativePs)
                            try{audio.Apply(effective);}catch(Exception e){warning+=" 音频："+e.Message;Log.Write(e.Message);}
                    }
                    mapper=new Mapper{PitchBias=mapper.PitchBias,YawBias=mapper.YawBias};
                    last=desired;
                    ui=-100;
                }
                var p=effective;
                if(target!=null && p.ModeLighting && lamp.Pending(p.Mode,Environment.TickCount64) &&
                    (!bt || BluetoothDelay(Environment.TickCount64,lastBluetoothWrite)==0)){
                    lamp.Update(p.Mode,d.ProductID==0x0df2,bt,Environment.TickCount64,SendReport,ref lampSequence);
                    if(bt)feedback=clock.ElapsedMilliseconds;
                }
                if(Calibrate){
                    Calibrate=false;calEnd=now+1500;calN=0;pitch=yaw=0;
                }
                if(calEnd>0 && f.Full){
                    pitch+=f.Pitch;yaw+=f.Yaw;calN++;
                    if(now>=calEnd){
                        mapper.PitchBias=pitch/calN;mapper.YawBias=yaw/calN;calEnd=0;
                    }
                }
                var ticks=clock.ElapsedTicks;
                bool bar=p.Xbox && (fromOverlay || GameBarFocused);
                bool blocked=Pad.Read(f,p,d.ProductID==0x0df2,GameBarFocused || fromOverlay,now);
                if(previousBar!=bar || previousBlock!=blocked){
                    previousBlock=blocked;
                    mapper=new Mapper{PitchBias=mapper.PitchBias,YawBias=mapper.YawBias};
                    barMapper=new Mapper();
                    previousBar=bar;
                }
                double elapsed=(ticks-prev)/(double)Stopwatch.Frequency;
                bool mouseAllowed=usesMouse && target!=null && !blocked && !bar && !GameBarFocused;
                if(mouseAllowed){
                    mouseAllowed=focus.Allowed(p,out bool changed);
                    if(changed || rearmMouse){
                        ReleaseMouse();mapper.ResetMouse(f);rearmMouse=false;
                    }
                }
                if(!mouseAllowed && usesMouse)ReleaseMouse();
                var mapped=blocked?default:bar?barMapper.Apply(f,navigation,elapsed):mapper.Apply(Pad.OutputFrame,p,elapsed,mouseAllowed);
                prev=ticks;
                bool touch=false;
                if(target!=null){
                    bool pressed=guide.Pressed(p.Xbox?mapped:default,p.Guide);
                    if(pressed)Interlocked.Exchange(ref guideUntil,Environment.TickCount64+1100);
                    bool open=pressed && GuideSwitch.NeedsShortcut(p.Guide,!UseGameBarShortcut);
                    touch=!blocked && !p.Xbox && !p.TouchMouse && !Mapper.ZoneMapped(p,f) && f.Held(17) && p.Keys[17]==9 && p.Hold[17]<0 &&
                        !(p.Shift>0 && f.Held(p.Shift-1) && p.Alternate[17]>=0);
                    var sent=p.Xbox?GuideSwitch.Report(mapped,p.Guide):mapped;
                    target.Submit(sent,blocked?default:raw.AsSpan(0,len),touch);
                    var submitted=ObserveInput==null?default:DateTimeOffset.UtcNow;
                    mapped=sent;
                    if(p.Managed && (change || now>=checkFilter)){
                        checkFilter=now+3000;
                        try{
                            if(!filter.Active)filter.Start(d.DevicePath);
                            if(!filter.Valid())throw new IOException("HidHide 规则发生变化，请重新连接。");
                            filterWarning="";
                        }catch(System.ComponentModel.Win32Exception e) when(filter.Active && e.NativeErrorCode==32){
                            filterWarning="HidHide 正忙，等待重新核验。";
                        }catch(Exception e){
                            filterWarning="未接管 · "+e.Message;
                            try{filter.Release();}catch(Exception ex){
                                filterWarning="恢复接管失败 · "+ex.Message;
                                Log.Write(filterWarning);
                            }
                        }
                    }
                    if(open)GuideSwitch.Open();
                    if(mouseAllowed){
                        if(!mouse.Submit(mapped.MouseButtons,mapper.Pointer with{X=mapped.DX,Y=mapped.DY}))
                            throw new IOException("Windows 未接受鼠标输入，请检查目标程序权限");
                    }else if(!usesMouse && (mapped.DX!=0 || mapped.DY!=0))Native.Move(mapped.DX,mapped.DY);
                    ObserveInput?.Invoke(new(blocked?f:Pad.OutputFrame,p.Mode,sent,touch,open,Received:received,
                        Submitted:open || mapped.DX!=0 || mapped.DY!=0?DateTimeOffset.UtcNow:submitted,
                        HoldStarted:bar || blocked?0:mapper.HoldStarted,Blocked:blocked));
                    // Compare the two final bytes so a gain-only change resends steady game feedback.
                    long tick=Environment.TickCount64;
                    int next=Rumble.Output(desired,target.Motors,tick);
                    if(haptics!=null){
                        if(haptics.Cancelled && BluetoothNativePs.Eligible(bt,p.NativePs,p) && ReferenceEquals(desired,Desired))
                            SyncHaptics(ref haptics,stream,p);
                        haptics?.SetLevel(Rumble.Testing(desired,tick)?0:Rumble.Level(desired));
                    }
                    bool useHd=haptics?.WantsHd==true;
                    if(useHd)next=0;
                    pendingFeedback|=change || hd!=useHd || native!=(bt && p.NativePs) || (useHd && haptics?.Selected!=true);
                    if((pendingFeedback && !bt) || now-feedback>=6){
                        bool led=pendingFeedback && !p.ModeLighting && (p.Light!=0 || lit),triggers=pendingFeedback && (p.HasResistance || resist || p.Adaptive!=null);
                        bool vib=motors!=next || (next!=0 && (pendingFeedback || now-feedback>200)) ||
                            (pendingFeedback && (native || (bt && p.NativePs)));
                        pendingFeedback=false;
                        if((led || triggers || vib) && (!warning.StartsWith("手柄反馈") || now-feedback>1000)){
                            Write(p,next,led,triggers,vib,useHd);
                            feedback=now;
                        }
                    }
                }else ObserveInput?.Invoke(new(f,Received:received));
                count++;
                if(now-start>=1000){rate=(int)Math.Round(count*1000d/(now-start));count=0;start=now;}
                if(now-ui>=32){
                    string note=target==null?"转换未就绪":
                        calEnd>0?"正在校准，请保持静止":p.ModeName+(bar?" · Game Bar":filter.Active?" · 全局接管":!f.Full?" · 基础报告":stream.Locked?" · 独占":" · 已连接");
                    Current=new(model,note,f,mapped,rate,target!=null && p.Xbox,p.Title,filterWarning!=""?filterWarning:warning,target==null?OutputMode.Direct:p.Mode,filter.Active,touch){OverlayInput=fromOverlay,AdminMode=adminMode,HideFailure=filterWarning,Haptics=HapticState(haptics,stream,p)};
                    ui=now;
                }
            }
        }finally{
            mouse.Reset();
            haptics?.Dispose();
            Rumble.StopTest();Reset();
            if(effective.ModeLighting && (stop.WaitOne(0) || !Desired.ModeLighting)){
                ModeLamp.Release(bt,SendReport,ref lampSequence);
                lamp.Reset();
            }
        }
    }
}
