using System;
using System.Buffers.Binary;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices;
using HidSharp;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using NAudio.CoreAudioApi;

namespace D2X;

// The lamp is a separate HID update. Never enable rumble, mic or trigger flags here.
sealed class ModeLamp
{
    internal static int Color(OutputMode mode,bool edge)=>mode switch{
        OutputMode.XInput=>0x16AF57,
        OutputMode.DS4=>0xF47F82,
        OutputMode.DS5=>0x2882ED,
        OutputMode.Direct or OutputMode.DSE=>0x9750ED,
        OutputMode.Keyboard=>0xEF9211,
        _=>edge?0x9750ED:0x2882ED
    };
    // Send consumes the packet synchronously; no array is shared across devices.
    byte[]? packet;
    OutputMode? current;
    int step;
    long due;
    internal bool Pending(OutputMode mode,long now)=>mode!=current || now>=due;
    internal void Reset(){current=null;due=0;}
    internal void RetrySteady(OutputMode mode,long now){
        current=mode;step=4;due=now+1500;
    }
    internal void Update(OutputMode mode,bool edge,bool bt,long now,Action<byte[]> send,ref int seq){
        if(!Pending(mode,now))return;
        if(mode!=current){
            step=current==null?4:0;
            current=mode;
        }
        int rgb=step%2==0?Color(mode,edge):0;
        try{
            if(packet?.Length!=(bt?78:48))packet=new byte[bt?78:48];
            send(Reports.Lamp(bt,seq++,rgb,packet));
            due=step<4?now+105:long.MaxValue;
            if(step<4)step++;
        }catch(Exception ex){
            RetrySteady(mode,now);
            Log.Write("灯条写入失败："+ex.Message);
        }
    }
    internal static void Release(bool bt,Action<byte[]> send,ref int seq){
        try{send(Reports.Lamp(bt,seq++,null));}
        catch(Exception e){Log.Write("灯条释放失败："+e.Message);}
    }
}

static class Reports
{
    public static uint Crc(byte prefix,ReadOnlySpan<byte> bytes)
    {
        uint c=uint.MaxValue;
        void Add(byte b){
            c^=b;
            for(int i=0;i<8;i++) c=(c>>1)^((c&1)==1?0xedb88320u:0u);
        }
        Add(prefix);
        foreach(byte b in bytes)Add(b);
        return ~c;
    }
    internal static int ScaleMotors(int motors,int percent){
        int gain=Math.Clamp(percent,0,100);
        return ((motors&255)*gain/100) | ((((motors>>8)&255)*gain/100)<<8);
    }
    static byte[] Prepare(bool bt,byte[]? buffer){
        int length=bt?78:48;
        if(buffer==null)return new byte[length];
        if(buffer.Length!=length)throw new ArgumentException("HID report length",nameof(buffer));
        Array.Clear(buffer);
        return buffer;
    }
    internal static byte[] Lamp(bool bt,int seq,int? rgb,byte[]? buffer=null){
        var data=Prepare(bt,buffer);
        data[0]=(byte)(bt?0x31:2);
        if(bt){data[1]=(byte)(seq<<4);data[2]=0x10;}
        var b=data.AsSpan(bt?3:1);
        if(rgb is int value){
            b[1]=4;
            b[44]=(byte)(value>>16);b[45]=(byte)(value>>8);b[46]=(byte)value;
            if(bt){b[38]=2;b[41]=2;}
        }else b[1]=8;
        if(bt)BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(74),Crc(0xa2,data.AsSpan(0,74)));
        return data;
    }
    public static byte[] Make(bool bt,int seq,Profile p,int motors,bool light,bool triggers,bool vibration,byte[]? buffer=null)
        =>MakeScaled(bt,seq,p,ScaleMotors(motors,p.Rumble),light,triggers,vibration,buffer);

    internal static byte[] MakeScaled(bool bt,int seq,Profile p,int motors,bool light,bool triggers,bool vibration,byte[]? buffer=null,bool hd=false,bool releaseNative=false)
    {
        var data=Prepare(bt,buffer);
        data[0]=(byte)(bt?0x31:2);
        if(bt){data[1]=(byte)(seq<<4);data[2]=0x10;}
        var b=data.AsSpan(bt?3:1);
        if(vibration){
            b[0]|=3;
            b[2]=(byte)(motors&255);
            b[3]=(byte)((motors>>8)&255);
        }
        if(triggers){
            b[0]|=12;
            if(p.Adaptive is {Enabled:true} pair){
                pair.Right.Encode(b.Slice(10,11));
                pair.Left.Encode(b.Slice(21,11));
            }else{
                b[10]=b[21]=(byte)(p.Resistance==0?5:1);
                b[11]=b[22]=48;
                b[12]=b[23]=(byte)(p.Resistance*60);
            }
        }
        if(light){
            if(p.Light==0)b[1]|=8;
            else {
                b[1]|=4;
                (int r,int g,int blue)=p.Light switch {1=>(26,110,255),2=>(8,190,130),3=>(152,55,235),4=>(255,65,12),_=>(0,0,0)};
                b[44]=(byte)r;b[45]=(byte)g;b[46]=(byte)blue;
            }
        }
        if(bt && p.NativePs)BluetoothNativePs.Enhance(b,p,hd);
        else if(bt && releaseNative)b[1]|=0x71; // reset player, mic, filter and motor attenuation
        if(bt)BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(74),Crc(0xa2,data.AsSpan(0,74)));
        return data;
    }
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)]
    static extern int CM_Locate_DevNodeW(out uint node,string id,int flags);
    [DllImport("cfgmgr32.dll")]
    static extern int CM_Get_Parent(out uint parent,uint node,int flags);
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)]
    static extern int CM_Get_Device_IDW(uint node,System.Text.StringBuilder id,int length,int flags);
    // Follow the HID collection to its bus. The virtual personas use the same VID/PID as Sony.
    public static bool IsPhysical(string path){
        var parts=path.Split('#');
        if(parts.Length<4)return false;
        if(CM_Locate_DevNodeW(out var node,@"HID\"+parts[1]+@"\"+parts[2],0)!=0)return false;
        var id=new System.Text.StringBuilder(512);
        for(int i=0;i<12 && CM_Get_Parent(out var parent,node,0)==0;i++){
            node=parent;
            if(CM_Get_Device_IDW(node,id,id.Capacity,0)!=0)return false;
            string key=id.ToString().ToUpperInvariant();
            if(key.Contains("HIDMAESTRO") || key.Contains("VIGEM") || key.Contains("VIRTUALPAD"))return false;
            if(key.StartsWith(@"USB\") || key.StartsWith(@"BTHENUM\") || key.StartsWith(@"BTHLEDEVICE\"))return true;
        }
        return false;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct PropertyKey {public Guid Format;public uint Key;}
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)]
    static extern int CM_Get_DevNode_PropertyW(uint node,ref PropertyKey key,out uint type,byte[] bytes,ref uint size,uint flags);
    public static bool FilterAttached(string id,string driver=@"\Driver\HidHide"){
        var key=new PropertyKey{Format=new Guid("540B947E-8B40-45BC-A8A2-6A0B894CBDA2"),Key=14};
        var data=new byte[8192];
        uint size=(uint)data.Length;
        return CM_Locate_DevNodeW(out var node,id,0)==0 &&
            CM_Get_DevNode_PropertyW(node,ref key,out _,data,ref size,0)==0 &&
            System.Text.Encoding.Unicode.GetString(data,0,(int)size).Split('\0').Contains(driver,StringComparer.OrdinalIgnoreCase);
    }
    public static HidDevice Find() => DeviceList.Local.GetHidDevices(0x054c)
        .Where(d=>d.ProductID is 0x0ce6 or 0x0df2 && d.GetMaxInputReportLength()>=64 && IsPhysical(d.DevicePath))
        .OrderBy(d=>d.GetMaxInputReportLength()).FirstOrDefault() ?? throw new IOException("等待 DualSense 接入");
    public static HidStream Open(HidDevice d,bool enhanced=false)
    {
        var s=d.Open();
        try{
            s.ReadTimeout=450;s.WriteTimeout=120;
            if(enhanced && d.GetMaxInputReportLength()>64){
                byte[] calibration=new byte[41]; calibration[0]=5;
                try{s.GetFeature(calibration);}catch(IOException){}
            }
            return s;
        }catch{s.Dispose();throw;}
    }
}

sealed class InputStream : IDisposable
{
    readonly HidStream? shared;
    readonly FileStream? exclusive;
    public bool Locked=>exclusive!=null;
    internal InputStream(FileStream stream)=>exclusive=stream;
    public InputStream(HidDevice device,bool request,bool enhanced){
        if(request){
            try{
                exclusive=new FileStream(device.DevicePath,FileMode.Open,FileAccess.ReadWrite,FileShare.None,1,FileOptions.Asynchronous);
                if(enhanced && device.GetMaxInputReportLength()>64)EnableMotion();
                return;
            }catch(Exception e) when(e is IOException or UnauthorizedAccessException){
                exclusive?.Dispose();exclusive=null;
            }catch{exclusive?.Dispose();throw;}
        }
        shared=Reports.Open(device,enhanced);
    }
    [DllImport("hid.dll")] static extern bool HidD_GetFeature(Microsoft.Win32.SafeHandles.SafeFileHandle handle,[In,Out]byte[] buffer,int length);
    public void EnableMotion(){
        var buf=new byte[41];buf[0]=5;
        if(exclusive!=null)HidD_GetFeature(exclusive.SafeFileHandle,buf,buf.Length);
        else try{shared!.GetFeature(buf);}catch(IOException){}
    }
    System.Threading.CancellationTokenSource readTimeout=new(),writeTimeout=new();
    readonly object readGate=new();
    volatile bool interrupted;
    internal void InterruptRead(){
        lock(readGate){
            if(interrupted)return;
            interrupted=true;
            if(shared==null)readTimeout.Cancel();
            else shared.Close();
        }
    }
    internal static void Rearm(ref System.Threading.CancellationTokenSource timer){
        if(timer.TryReset())return;
        timer.Dispose();
        timer=new();
    }
    public int Read(byte[] data,int wait=450){
        if(shared!=null){
            if(shared.ReadTimeout!=wait)shared.ReadTimeout=wait;
            return shared.Read(data,0,data.Length);
        }
        readTimeout.CancelAfter(wait);
        try{return exclusive!.ReadAsync(data.AsMemory(),readTimeout.Token).AsTask().GetAwaiter().GetResult();}
        catch(OperationCanceledException) when(readTimeout.IsCancellationRequested && !interrupted){
            throw new TimeoutException("手柄读取超时");
        }finally{
            lock(readGate)if(!interrupted)Rearm(ref readTimeout);
        }
    }
    // The MTA can issue a long 0x32 while the reader handles input. Never
    // overlap exclusive WriteAsync operations (they share one timeout source).
    object? writeGate;
    internal volatile bool HdRejected;
    internal void RejectHd(string error){
        if(HdRejected)return;
        HdRejected=true;
        Log.Write(error);
    }
    internal void EnableHdWrites()=>writeGate??=new();
    internal void WriteHd(BluetoothNativePs owner,byte[] data){
        // HidSharp would split an oversized packet into unrelated reports.
        if(shared!=null && shared.Device.GetMaxOutputReportLength()<data.Length)
            throw new IOException("适配器不支持 142 字节报告");
        lock(writeGate!)if(owner.Selected)WriteCore(data);
    }
    internal bool TryWrite(byte[] data){
        if(writeGate==null){WriteCore(data);return true;}
        if(!System.Threading.Monitor.TryEnter(writeGate))return false;
        try{WriteCore(data);return true;}
        finally{System.Threading.Monitor.Exit(writeGate);}
    }
    public void Write(byte[] data){
        if(writeGate==null)WriteCore(data);
        else lock(writeGate)WriteCore(data);
    }
    void WriteCore(byte[] data){
        if(shared!=null){shared.Write(data,0,data.Length);return;}
        writeTimeout.CancelAfter(150);
        try{exclusive!.WriteAsync(data.AsMemory(),writeTimeout.Token).AsTask().GetAwaiter().GetResult();}
        catch(OperationCanceledException) when(writeTimeout.IsCancellationRequested){throw new TimeoutException("手柄写入超时");}
        finally{Rearm(ref writeTimeout);}
    }
    public void Dispose(){
        void Close(){shared?.Dispose();exclusive?.Dispose();readTimeout.Dispose();writeTimeout.Dispose();}
        if(writeGate==null)Close();
        else lock(writeGate)Close();
    }
}

interface ITarget:IDisposable
{
    int Motors {get;}
    void Submit(Output o,ReadOnlySpan<byte> raw=default,bool touch=false);
}
sealed class Xbox : ITarget
{
    readonly ViGEmClient client=new();
    readonly IXbox360Controller pad;
    volatile int motors;
    public int Motors => motors;
    public int Slot => pad.UserIndex;
    public Xbox(System.Threading.WaitHandle? stop=null)
    {
        void Wait(int ms){
            if(stop==null)System.Threading.Thread.Sleep(ms);
            else if(stop.WaitOne(ms))throw new OperationCanceledException();
        }
        try {
            pad=client.CreateXbox360Controller();
            pad.AutoSubmitReport=false;
            pad.FeedbackReceived+=(_,e)=>motors=(e.LargeMotor<<8)|e.SmallMotor;
            pad.Connect();
            // XUSB may publish its startup packet after Connect returns. Wait for the
            // slot, then force a changed report inside the dead zone and verify zero.
            bool synchronized=false;
            int slot=-1;
            for(int i=0;i<80;i++){
                if(stop?.WaitOne(0)==true)throw new OperationCanceledException();
                if(slot<0){
                    try{slot=pad.UserIndex;}
                    catch(Nefarius.ViGEm.Client.Targets.Xbox360.Exceptions.Xbox360UserIndexNotReportedException){
                        Wait(10);
                        continue;
                    }
                }
                if(Native.XInputGetState(slot,out var state)==0){
                    if(i>0 && state.Packet>1 && state.LX==0 && state.LY==0 && state.RX==0 && state.RY==0){
                        synchronized=true;
                        break;
                    }
                    Submit(new Output(0,0,0,1,0,0,0));
                    Wait(3);
                    Submit(default);
                }
                Wait(10);
            }
            if(!synchronized){
                pad.Disconnect();
                throw new IOException("Windows 未确认空闲的 XInput 槽位，请重连或检查其他映射程序。");
            }
        } catch {try{pad?.Disconnect();}catch(Exception){}client.Dispose();throw;}
    }
    public void Submit(Output o,ReadOnlySpan<byte> raw=default,bool touch=false)
    {
        pad.SetButtonsFull(o.Buttons);
        pad.LeftTrigger=o.LT;pad.RightTrigger=o.RT;
        pad.LeftThumbX=o.LX;pad.LeftThumbY=o.LY;
        pad.RightThumbX=o.RX;pad.RightThumbY=o.RY;
        pad.SubmitReport();
    }
    public void Dispose(){
        try{try{Submit(default);}finally{pad.Disconnect();}}finally{client.Dispose();}
    }
}

sealed class AudioScope : IDisposable
{
    readonly System.Collections.Generic.List<Action> restore=new();
    readonly System.Collections.Generic.List<MMDevice> devices=new();
    public static string Describe()
    {
        using var e=new MMDeviceEnumerator();
        var labels=new System.Collections.Generic.List<string>();
        foreach(var d in e.EnumerateAudioEndPoints(DataFlow.All,DeviceState.Active))
            using(d)if(IsPad(d))labels.Add(d.DataFlow==DataFlow.Render?"扬声器":"麦克风");
        return string.Join(" · ",labels);
    }
    static bool IsPad(MMDevice d)=>d.FriendlyName.Contains("DualSense",StringComparison.OrdinalIgnoreCase);
    public void Apply(Profile p)
    {
        if(p.Speaker<0 && !p.MuteMic)return;
        using var e=new MMDeviceEnumerator();
        foreach(var d in e.EnumerateAudioEndPoints(DataFlow.All,DeviceState.Active)){
            try{if(IsPad(d)){devices.Add(d);continue;}}
            catch{d.Dispose();throw;}
            d.Dispose();
        }
        if(devices.Count==0 || devices.GroupBy(d=>d.DataFlow).Any(g=>g.Count()>1)){
            Dispose();
            throw new IOException("未找到唯一的 DualSense 音频端点");
        }
        foreach(var d in devices){
            var volume=d.AudioEndpointVolume;
            if(d.DataFlow==DataFlow.Render && p.Speaker>=0){
                float old=volume.MasterVolumeLevelScalar;
                volume.MasterVolumeLevelScalar=p.Speaker/100f;
                var set=volume.MasterVolumeLevelScalar;
                restore.Add(()=>{if(Math.Abs(volume.MasterVolumeLevelScalar-set)<.001)volume.MasterVolumeLevelScalar=old;});
            }
            if(d.DataFlow==DataFlow.Capture && p.MuteMic && !volume.Mute){
                volume.Mute=true;
                restore.Add(()=>{if(volume.Mute)volume.Mute=false;});
            }
        }
    }
    public void Dispose(){
        foreach(var action in restore)try{action();}catch(Exception e){Log.Write(e.Message);}
        restore.Clear();
        foreach(var d in devices)try{d.Dispose();}catch(Exception e){Log.Write(e.Message);}
        devices.Clear();
    }
}

static class Native
{
    [DllImport("user32.dll")] internal static extern bool RegisterHotKey(IntPtr h,int id,uint modifiers,uint key);
    [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr h,int id);
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
    [StructLayout(LayoutKind.Explicit,Size=40)]
    struct MouseInput {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public int X;
        [FieldOffset(12)] public int Y;
        [FieldOffset(16)] public int Data;
        [FieldOffset(20)] public uint Flags;
        // INPUT's keyboard variant overlaps the mouse fields.
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(16)] public uint KeyFlags;
    }
    [DllImport("user32.dll")] static extern uint SendInput(uint count,ref MouseInput input,int size);
    public static void Move(int dx,int dy){
        var input=new MouseInput{X=dx,Y=dy,Flags=1};
        SendInput(1,ref input,40);
    }
    internal static (uint flags,int data) ButtonEvent(int button,bool down)=>button switch{
        1=>(down?2u:4u,0),2=>(down?8u:16u,0),4=>(down?32u:64u,0),
        5 or 6=>(down?128u:256u,button-4),_=>(0,0)
    };
    public static bool MouseButton(int button,bool down){
        var (flags,data)=ButtonEvent(button,down);
        var input=new MouseInput{Flags=flags,Data=data};
        return flags!=0 && SendInput(1,ref input,40)==1;
    }
    public static void MouseWheel(int delta,bool horizontal){
        var input=new MouseInput{Flags=horizontal?0x1000u:0x800u,Data=delta};
        if(delta!=0)SendInput(1,ref input,40);
    }
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    internal static bool ReleaseZoomCtrl(){
        var up=new MouseInput{Type=1,Key=17,KeyFlags=2};
        return SendInput(1,ref up,40)==1;
    }
    public static bool MouseZoom(int delta){
        if(delta==0)return true;
        // Never lift an existing physical or mapped Ctrl. Otherwise submit an atomic batch.
        if(GetAsyncKeyState(17)<0){MouseWheel(delta,false);return true;}
        Span<MouseInput> batch=stackalloc MouseInput[3];
        batch[0]=new(){Type=1,Key=17};
        batch[1]=new(){Flags=0x800,Data=delta};
        batch[2]=new(){Type=1,Key=17,KeyFlags=2};
        uint count=SendInput(3,ref batch[0],40);
        return count is 0 or 3 || ReleaseZoomCtrl();
    }
    [DllImport("kernel32.dll")]
    static extern Microsoft.Win32.SafeHandles.SafeProcessHandle OpenProcess(uint access,bool inherit,int id);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool QueryFullProcessImageName(Microsoft.Win32.SafeHandles.SafeProcessHandle process,uint flags,
        ref char buffer,ref int length);
    public static string ImagePath(int id){
        const uint QueryLimitedInformation=0x1000;
        if(id<=0)return "";
        using var h=OpenProcess(QueryLimitedInformation,false,id);
        if(h.IsInvalid)return "";
        Span<char> local=stackalloc char[512];
        int n=local.Length;
        if(QueryFullProcessImageName(h,0,ref local[0],ref n))return new string(local[..n]);
        if(Marshal.GetLastPInvokeError()!=122)return ""; // ERROR_INSUFFICIENT_BUFFER
        var large=new char[32768];
        n=large.Length;
        return QueryFullProcessImageName(h,0,ref large[0],ref n)?new string(large,0,n):"";
    }
    internal struct WindowOwner {
        nint window;
        int pid;
        internal int Resolve(nint hwnd,Func<nint,int> query){
            if(hwnd==0){window=0;return pid=0;}
            if(hwnd!=window || pid==0){
                pid=query(hwnd);
                window=hwnd;
            }
            return pid;
        }
        internal int Current()=>Resolve(GetForegroundWindow(),ForegroundPid);
    }
    internal static int ForegroundPid(nint hwnd){
        if(hwnd==IntPtr.Zero || GetWindowThreadProcessId(hwnd,out int id)==0 || id==Environment.ProcessId)return 0;
        return id;
    }
    public static string Foreground(){
        var hwnd=GetForegroundWindow();
        if(hwnd==IntPtr.Zero || GetWindowThreadProcessId(hwnd,out int id)==0 || id==Environment.ProcessId)return "";
        return ImagePath(id);
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct State {public uint Packet;public ushort Buttons;public byte LT,RT;public short LX,LY,RX,RY;}
    [DllImport("xinput1_4.dll")] internal static extern uint XInputGetState(int index,out State state);
    [DllImport("xinput1_4.dll")] internal static extern uint XInputSetState(int index,ref uint motors);
    public static int Count(){
        int count=0;
        for(int i=0;i<4;i++)if(XInputGetState(i,out _)==0)count++;
        return count;
    }
}
sealed class RollingLog(string path,long limit=512000) : IDisposable
{
    StreamWriter? writer;
    long bytes;
    public void Append(string line){
        if(writer!=null && bytes>limit)Dispose();
        if(writer==null){
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if(File.Exists(path) && new FileInfo(path).Length>limit)File.Move(path,path+".old",true);
            var stream=new FileStream(path,FileMode.Append,FileAccess.Write,FileShare.Read|FileShare.Delete);
            writer=new StreamWriter(stream,new System.Text.UTF8Encoding(false)){AutoFlush=true};
            bytes=stream.Position;
        }
        writer.WriteLine(line);
        bytes+=writer.Encoding.GetByteCount(line)+writer.NewLine.Length;
    }
    public void Dispose(){
        var closing=writer;
        writer=null;
        closing?.Dispose();
    }
}
static class Log
{
    static string LogName=>string.Equals(Path.GetFileName(Environment.ProcessPath),"D2X.UI.exe",StringComparison.OrdinalIgnoreCase)?"ui.log":"helper.log";
    static readonly RollingLog FileLog=new(Path.Combine(Settings.Folder,LogName));
    static Log()=>AppDomain.CurrentDomain.ProcessExit+=(_,_)=>{lock(FileLog)Close();};
    static void Close(){
        try{FileLog.Dispose();}catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
    }
    public static void Write(string msg){
        lock(FileLog)try{FileLog.Append(DateTimeOffset.Now.ToString("O")+"  "+msg);}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){Close();}
    }
}
