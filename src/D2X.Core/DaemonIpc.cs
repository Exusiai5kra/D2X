using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace D2X;

[JsonSerializable(typeof(DaemonSnapshot))]
[JsonSerializable(typeof(Settings))]
[JsonSerializable(typeof(Profile))]
[JsonSerializable(typeof(GeneralOptions))]
[JsonSerializable(typeof(Appearance))]
[JsonSerializable(typeof(BranchPosition))]
[JsonSerializable(typeof(TriggerPair))]
[JsonSerializable(typeof(TriggerSetting))]
[JsonSerializable(typeof(AudioRumbleSettings))]
[JsonSerializable(typeof(UpdateOptions))]
[JsonSerializable(typeof(DaemonCommand))]
[JsonSerializable(typeof(IpcRpcCall))]
[JsonSerializable(typeof(IpcRpcReply))]
[JsonSerializable(typeof(InputEntry))]
[JsonSerializable(typeof(InputEntry[]))]
[JsonSerializable(typeof(TrayMenuRequest))]
[JsonSerializable(typeof(TrayMenuResult))]
[JsonSerializable(typeof(UiPresentationState))]
[JsonSerializable(typeof(PadRouteSpec))]
[JsonSerializable(typeof(Shortcut))]
[JsonSerializable(typeof(Shortcut[]))]
[JsonSerializable(typeof(Dictionary<Guid,OutputMode>))]
[JsonSerializable(typeof(Dictionary<string,bool>))]
[JsonSerializable(typeof(Dictionary<string,BranchPosition>))]
[JsonSerializable(typeof(List<Profile>))]
[JsonSerializable(typeof(OutputMode))]
[JsonSerializable(typeof(GuideMethod))]
[JsonSerializable(typeof(AudioRumbleSource))]
[JsonSerializable(typeof(AudioRumblePreset))]
[JsonSerializable(typeof(TriggerStyle))]
[JsonSerializable(typeof(WheelShortcut))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(int[]))]
[JsonSerializable(typeof(bool[]))]
internal sealed partial class IpcJsonContext : JsonSerializerContext
{
}

internal static class IpcProtocol
{
    internal const string PipePrefix="D2X.IPC.";
    internal static string PipeName(int daemonPid)=>PipePrefix+daemonPid;
    internal const int MaxFrameBytes=4*1024*1024;
    internal static readonly JsonSerializerOptions Json=new(Settings.Format){WriteIndented=false,IgnoreReadOnlyProperties=false};
    internal static readonly IpcJsonContext JsonContext=new(Json);

    const uint ProcessQueryLimitedInformation=0x1000;
    static readonly int CurrentSessionId=ResolveCurrentSessionId();

    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe,out int pid);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe,out int pid);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern SafeProcessHandle OpenProcess(uint access,bool inherit,int pid);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool QueryFullProcessImageNameW(SafeProcessHandle process,uint flags,ref char buffer,ref int length);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool ProcessIdToSessionId(int pid,out int sessionId);
    [DllImport("advapi32.dll",SetLastError=true)]
    static extern bool GetTokenInformation(nint tokenHandle,int tokenInformationClass,out int tokenInformation,int tokenInformationLength,out int returnLength);

    static int ResolveCurrentSessionId()=>ProcessIdToSessionId(Environment.ProcessId,out int sid)?sid:-1;

    // AppContainer sandboxes require the package SID in the pipe DACL for CreateFile;
    // outside AppContainer use PipeOptions.CurrentUserOnly directly on both ends.
    static readonly bool isAppContainer=DetectAppContainer();
    static bool DetectAppContainer(){
        try{
            using var id=WindowsIdentity.GetCurrent();
            return GetTokenInformation(id.Token,29,out int flag,sizeof(int),out _) && flag!=0;
        }catch{return false;}
    }
    internal static PipeOptions ServerPipeOptions()=>isAppContainer?PipeOptions.Asynchronous:PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;

    internal static bool VerifyProcessPath(int pid,string expectedExeName){
        if(pid<=0 || CurrentSessionId<0)return false;
        if(!ProcessIdToSessionId(pid,out int peerSession) || peerSession!=CurrentSessionId)return false;
        using var handle=OpenProcess(ProcessQueryLimitedInformation,false,pid);
        if(handle.IsInvalid)return false;
        string? imagePath=QueryProcessImagePath(handle);
        if(string.IsNullOrEmpty(imagePath))return false;
        string expectedPath=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,expectedExeName));
        string actualPath;
        try{actualPath=Path.GetFullPath(imagePath);}
        catch{return false;}
        return string.Equals(actualPath,expectedPath,StringComparison.OrdinalIgnoreCase);
    }

    static string? QueryProcessImagePath(SafeProcessHandle handle){
        Span<char> local=stackalloc char[512];
        int len=local.Length;
        if(QueryFullProcessImageNameW(handle,0,ref local[0],ref len))return new string(local[..len]);
        if(Marshal.GetLastPInvokeError()!=122)return null; // ERROR_INSUFFICIENT_BUFFER
        var large=new char[32768];
        len=large.Length;
        return QueryFullProcessImageNameW(handle,0,ref large[0],ref len)?new string(large,0,len):null;
    }

    internal static bool VerifyClient(NamedPipeServerStream server,string expectedExeName)=>
        VerifyClient(server,expectedExeName,out _);

    internal static bool VerifyClient(NamedPipeServerStream server,string expectedExeName,out int pid){
        pid=0;
        return GetNamedPipeClientProcessId(server.SafePipeHandle,out pid) && VerifyProcessPath(pid,expectedExeName);
    }

    internal static bool VerifyServer(NamedPipeClientStream client,int expectedDaemonPid)=>
        GetNamedPipeServerProcessId(client.SafePipeHandle,out int pid) && pid==expectedDaemonPid && VerifyProcessPath(pid,"D2X.exe");

    internal enum Kind : byte
    {
        Snapshot=1,
        StatusUpdate=2,
        OperationEntries=3,
        PadCommand=4,
        ChordCaptured=5,
        UiAction=6,
        RpcReply=7,
        TrayMenu=8,

        UiPresentation=10,
        Command=11,
        RpcCall=12,
        UiHidden=13,
        Ping=14,
        UiClosing=15,
    }

    internal enum UiActionKind : byte
    {
        ShowQuick=1,
        ShowFull=2,
        ToggleQuick=3,
        OpenWheel=4,
        RunShortcut=5,
        SchemeFeedback=6,
        PrepareQuit=7,
        RefreshUpdate=8,
    }

    internal static void WriteFrame(Stream stream,Kind kind,ReadOnlySpan<byte> payload){
        int total=1+payload.Length;
        byte[] header=new byte[5];
        BinaryPrimitives.WriteInt32LittleEndian(header,total);
        header[4]=(byte)kind;
        stream.Write(header,0,5);
        if(payload.Length>0)stream.Write(payload);
        stream.Flush();
    }

    internal static void WriteJson<T>(Stream stream,Kind kind,T value){
        var info=(JsonTypeInfo<T>)(JsonContext.GetTypeInfo(typeof(T))
            ??throw new NotSupportedException($"Missing IPC JsonTypeInfo for {typeof(T).Name}"));
        byte[] json=JsonSerializer.SerializeToUtf8Bytes(value,info);
        WriteFrame(stream,kind,json);
    }

    internal static T? ReadJson<T>(ReadOnlySpan<byte> payload){
        var info=(JsonTypeInfo<T>)(JsonContext.GetTypeInfo(typeof(T))
            ??throw new NotSupportedException($"Missing IPC JsonTypeInfo for {typeof(T).Name}"));
        return JsonSerializer.Deserialize(payload,info);
    }

    internal static async Task<(Kind Kind,byte[] Payload)?> ReadFrameAsync(Stream stream,CancellationToken token){
        byte[] lenBuf=new byte[4];
        int read=0;
        while(read<4){
            int n=await stream.ReadAsync(lenBuf.AsMemory(read,4-read),token).ConfigureAwait(false);
            if(n==0)return null;
            read+=n;
        }
        int total=BinaryPrimitives.ReadInt32LittleEndian(lenBuf);
        if(total is <1 or >MaxFrameBytes)throw new InvalidDataException("Invalid IPC frame length");
        byte[] buf=new byte[total];
        int off=0;
        while(off<total){
            int n=await stream.ReadAsync(buf.AsMemory(off,total-off),token).ConfigureAwait(false);
            if(n==0)return null;
            off+=n;
        }
        var kind=(Kind)buf[0];
        var payload=buf.Length==1?Array.Empty<byte>():buf[1..];
        return (kind,payload);
    }

    internal static byte[] EncodeStatusUpdate(Status s,int presses,int[] order,bool gameBarFocused,
        string saveStatus,string saveError,string conflict,string audio,string fullscreenPath,
        bool paused,bool manage,int activeIndex,bool manual,string audioRumbleStatus=""){
        using var ms=new MemoryStream(256);
        using var w=new BinaryWriter(ms,Encoding.UTF8,leaveOpen:true);
        w.Write(s.Model);
        w.Write(s.Note);
        w.Write(s.Raw.HasValue);
        if(s.Raw is Frame f){
            w.Write(f.LX);w.Write(f.LY);w.Write(f.RX);w.Write(f.RY);
            w.Write(f.LT);w.Write(f.RT);w.Write(f.Bits);
            w.Write(f.Pitch);w.Write(f.Yaw);w.Write(f.Battery);
            w.Write(f.Charging);w.Write(f.Full);w.Write(f.BT);
            w.Write(f.TouchX);w.Write(f.TouchY);w.Write(f.Finger);
            w.Write(f.TouchX2);w.Write(f.TouchY2);w.Write(f.Finger2);
        }
        w.Write(s.Mapped.Buttons);w.Write(s.Mapped.LT);w.Write(s.Mapped.RT);
        w.Write(s.Mapped.LX);w.Write(s.Mapped.LY);w.Write(s.Mapped.RX);w.Write(s.Mapped.RY);
        w.Write(s.Mapped.DX);w.Write(s.Mapped.DY);
        w.Write(s.Rate);w.Write(s.Xbox);w.Write(s.Name);w.Write(s.Warning);
        w.Write((byte)s.Mode);w.Write(s.Managed);w.Write(s.TouchClick);
        w.Write(s.Released);w.Write(s.HideFailure);w.Write(s.OverlayInput);
        w.Write(s.AdminMode.HasValue?(sbyte)s.AdminMode.Value:(sbyte)-1);
        w.Write(s.PanelInput);
        w.Write(s.DirectAxes.HasValue);
        if(s.DirectAxes is AxisSample ax){
            w.Write(ax.LX);w.Write(ax.LY);w.Write(ax.RX);w.Write(ax.RY);w.Write(ax.LT);w.Write(ax.RT);
        }
        w.Write(s.DirectButtons);
        w.Write(presses);
        w.Write(order.Length);
        for(int i=0;i<order.Length;i++)w.Write(order[i]);
        w.Write(gameBarFocused);
        w.Write(saveStatus);
        w.Write(saveError);
        w.Write(conflict);
        w.Write(audio);
        w.Write(fullscreenPath);
        w.Write(paused);
        w.Write(manage);
        w.Write(activeIndex);
        w.Write(manual);
        // Preserve the optional audio status prefix for older preview readers.
        bool hasMouse=s.Mapped.MouseButtons!=0;
        if(audioRumbleStatus.Length!=0 || s.Haptics!=BluetoothFeedback.Idle || hasMouse)w.Write(audioRumbleStatus);
        if(s.Haptics!=BluetoothFeedback.Idle || hasMouse)w.Write((byte)s.Haptics);
        if(hasMouse)w.Write(s.Mapped.MouseButtons);
        w.Flush();
        return ms.ToArray();
    }

    internal static StatusUpdatePacket DecodeStatusUpdate(byte[] payload){
        using var ms=new MemoryStream(payload,writable:false);
        using var r=new BinaryReader(ms,Encoding.UTF8,leaveOpen:true);
        string model=r.ReadString(),note=r.ReadString();
        Frame? raw=null;
        if(r.ReadBoolean()){
            raw=new Frame(r.ReadByte(),r.ReadByte(),r.ReadByte(),r.ReadByte(),
                r.ReadByte(),r.ReadByte(),r.ReadInt32(),
                r.ReadInt16(),r.ReadInt16(),r.ReadInt32(),
                r.ReadBoolean(),r.ReadBoolean(),r.ReadBoolean(),
                r.ReadInt32(),r.ReadInt32(),r.ReadInt32(),
                r.ReadInt32(),r.ReadInt32(),r.ReadInt32());
        }
        var mapped=new Output(r.ReadUInt16(),r.ReadByte(),r.ReadByte(),
            r.ReadInt16(),r.ReadInt16(),r.ReadInt16(),r.ReadInt16(),
            r.ReadInt32(),r.ReadInt32());
        int rate=r.ReadInt32();bool xbox=r.ReadBoolean();string name=r.ReadString(),warning=r.ReadString();
        var mode=(OutputMode)r.ReadByte();bool managed=r.ReadBoolean(),touchClick=r.ReadBoolean();
        bool released=r.ReadBoolean();string hideFailure=r.ReadString();bool overlay=r.ReadBoolean();
        sbyte admin=r.ReadSByte();bool panelInput=r.ReadBoolean();
        AxisSample? directAxes=null;
        if(r.ReadBoolean())directAxes=new AxisSample(r.ReadByte(),r.ReadByte(),r.ReadByte(),r.ReadByte(),r.ReadByte(),r.ReadByte());
        int directButtons=r.ReadInt32();
        var status=new Status(model,note,raw,mapped,rate,xbox,name,warning,mode,managed,touchClick){
            Released=released,HideFailure=hideFailure,OverlayInput=overlay,
            AdminMode=admin<0?null:(OutputMode)admin,PanelInput=panelInput,DirectAxes=directAxes,DirectButtons=directButtons
        };
        int presses=r.ReadInt32();
        int count=r.ReadInt32();
        var order=count==0?Array.Empty<int>():new int[count];
        for(int i=0;i<count;i++)order[i]=r.ReadInt32();
        var packet=new StatusUpdatePacket(status,presses,order,r.ReadBoolean(),r.ReadString(),r.ReadString(),r.ReadString(),r.ReadString(),r.ReadString(),
            r.ReadBoolean(),r.ReadBoolean(),r.ReadInt32(),r.ReadBoolean(),
            ms.Position<ms.Length?r.ReadString():"");
        if(ms.Position<ms.Length)packet=packet with{Status=status with{Haptics=(BluetoothFeedback)r.ReadByte()}};
        if(ms.Position<ms.Length)packet=packet with{Status=packet.Status with{Mapped=mapped with{MouseButtons=r.ReadByte()}}};
        return packet;
    }

    internal static byte[] EncodePadCommand(int button,long sampledAt){
        byte[] b=new byte[12];
        BinaryPrimitives.WriteInt32LittleEndian(b,button);
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(4),sampledAt);
        return b;
    }

    internal static (int Button,long SampledAt) DecodePadCommand(byte[] payload)=>
        (BinaryPrimitives.ReadInt32LittleEndian(payload),BinaryPrimitives.ReadInt64LittleEndian(payload.AsSpan(4)));

    internal static byte[] EncodeInt32(int value){
        byte[] b=new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(b,value);
        return b;
    }

    internal static int DecodeInt32(byte[] payload)=>BinaryPrimitives.ReadInt32LittleEndian(payload);

    internal static byte[] EncodeUiAction(UiActionKind action,int arg1=0,bool arg2=false){
        byte[] b=new byte[6];
        b[0]=(byte)action;
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(1),arg1);
        b[5]=arg2?(byte)1:(byte)0;
        return b;
    }

    internal static (UiActionKind Action,int Arg1,bool Arg2) DecodeUiAction(byte[] payload)=>
        ((UiActionKind)payload[0],BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(1)),payload[5]!=0);
}

// Physical desktop coordinates can be negative and exceed a signed 16-bit word.
internal readonly record struct TrayMenuResult(TrayMenuRequest Request,bool Shown);
internal readonly record struct TrayMenuRequest(int X,int Y,long Deadline){
    internal string Arguments=>$"--panel=tray-menu --x={X} --y={Y} --menu-until={Deadline}";
    internal static bool TryParse(string[] args,out TrayMenuRequest request){
        bool menu=false,hasX=false,hasY=false;
        int x=0,y=0;
        long deadline=0;
        foreach(string arg in args){
            if(arg=="--panel=tray-menu")menu=true;
            else if(arg.StartsWith("--x=",StringComparison.Ordinal))hasX=int.TryParse(arg.AsSpan(4),out x);
            else if(arg.StartsWith("--y=",StringComparison.Ordinal))hasY=int.TryParse(arg.AsSpan(4),out y);
            else if(arg.StartsWith("--menu-until=",StringComparison.Ordinal))long.TryParse(arg.AsSpan(13),out deadline);
        }
        request=new(x,y,deadline);
        return menu && hasX && hasY;
    }
}

internal readonly record struct StatusUpdatePacket(
    Status Status,int Presses,int[] Order,bool GameBarFocused,
    string SaveStatus,string SaveError,string Conflict,string Audio,string FullscreenPath,
    bool Paused,bool Manage,int ActiveIndex,bool Manual,string AudioRumbleStatus="");

internal sealed record PadRouteSpec(
    bool Panel,bool Listen,bool Fn,bool Preview=false,bool TestSticks=false,bool PreviewOnly=false,
    WheelShortcut Shortcut=WheelShortcut.Off,bool Wheel=false,bool Cursor=false,bool FullPanel=false,
    int QuickMask=0,bool KeyTest=false,bool SteamGuard=false,int[]? Bindings=null,bool CaptureChord=false);

internal sealed record UiPresentationState(
    bool PanelActive,bool WheelOpen,bool ObserveLog,bool ObserveHero,bool NeedDiagnostics,PadRouteSpec? Route,bool TrayMenuOpen=false,bool OobeOpen=false);

internal sealed record DaemonSnapshot(
    int DaemonPid,string Version,bool Elevated,bool Installed,bool HasTray,
    Settings Config,int ActiveIndex,bool Manual,bool Paused,bool Manage,
    GeneralOptions General,Appearance Look,bool Dark,TriggerPair Triggers,
    UpdateOptions Updates,bool Updating,string UpdateStatus,string? AvailableVersion,
    bool? AlwaysAdmin,bool StartAtLogin,string SaveStatus,string SaveError,
    string Conflict,string Audio,string FullscreenPath,string HideSetupError,bool GameBarFocused,
    bool[]? BoundShortcuts=null,Dictionary<Guid,OutputMode>? RememberedModes=null,string AudioRumbleStatus="",
    bool ProtectedInstall=false,bool AdminTaskReady=false);

internal sealed record DaemonCommand(
    string Kind,
    int Index=0,
    int? OptionalIndex=null,
    OutputMode Mode=OutputMode.Direct,
    bool Flag=false,
    bool Flag2=false,
    int Value=0,
    Settings? Config=null,
    GeneralOptions? General=null,
    Appearance? Look=null,
    TriggerPair? Triggers=null,
    UpdateOptions? Updates=null);

internal sealed record IpcRpcCall(string RequestId,string Method,int Slot=0,Shortcut Shortcut=default,bool Flag=false,bool Flag2=false);

internal sealed record IpcRpcReply(
    string RequestId,bool Ok,string? Message=null,bool Flag=false,
    GeneralOptions? General=null,InputEntry[]? ArchiveRows=null,long Dropped=0,string[]? Components=null,
    bool[]? BoundShortcuts=null);

internal static class TrayMenuLayout
{
    internal const int MenuWidth=246,MenuHeight=230;
    internal const int Padding=7,HeaderHeight=42,ItemHeight=40,DividerHeight=11,CornerRadius=9;

    internal readonly record struct MenuRect(int X,int Y,int Width,int Height);

    internal static MenuRect ComputeBounds(int areaX,int areaY,int areaW,int areaH,int cursorX,int cursorY,double scale,int frameW=0,int frameH=0){
        scale=Math.Max(1.0,scale);
        int w=Math.Min(Math.Max(0,areaW),(int)Math.Ceiling(MenuWidth*scale)+frameW);
        int h=Math.Min(Math.Max(0,areaH),(int)Math.Ceiling(MenuHeight*scale)+frameH);
        int left=cursorX+w<=areaX+areaW?cursorX:cursorX-w;
        int top=cursorY-h>=areaY?cursorY-h:cursorY;
        return new(
            Math.Clamp(left,areaX,areaX+Math.Max(0,areaW-w)),
            Math.Clamp(top,areaY,areaY+Math.Max(0,areaH-h)),
            w,h);
    }

    internal static string FormatHeader(string? profileTitle,OutputMode mode,bool paused){
        if(paused)return "已暂停";
        string title=string.IsNullOrWhiteSpace(profileTitle)?"全局默认":profileTitle;
        string modeName=mode switch{
            OutputMode.Direct=>"直连",
            OutputMode.Keyboard=>"键盘",
            _=>mode.ToString()
        };
        return title+" · "+modeName;
    }

    internal static string ItemLabel(int index,bool paused)=>index switch{
        0=>"快捷面板",
        1=>"完整面板",
        2=>paused?"恢复运行":"暂停转换",
        3=>"退出 D2X",
        _=>""
    };

    internal static string ItemGlyph(int index,bool paused)=>index switch{
        0=>"\uE8A7",
        1=>"\uE740",
        2=>paused?"\uE768":"\uE769",
        3=>"\uE7E8",
        _=>""
    };

    internal static int HitTestItem(int clientX,int clientY,double scale){
        scale=Math.Max(1.0,scale);
        double x=clientX/scale,y=clientY/scale;
        if(x<Padding || x>=MenuWidth-Padding)return -1;
        double top=Padding+HeaderHeight;
        if(y<top)return -1;
        for(int i=0;i<3;i++){
            double next=top+ItemHeight;
            if(y<next)return i;
            top=next;
        }
        top+=DividerHeight;
        if(y>=top && y<top+ItemHeight)return 3;
        return -1;
    }

    internal static RgbColor LabelColor(OutputMode mode,bool dark)=>mode switch{
        OutputMode.XInput=>dark?RgbColor.FromRgb(0x7E,0xE9,0xA8):RgbColor.FromRgb(0x00,0x91,0x45),
        OutputMode.DS4=>dark?RgbColor.FromRgb(0xFF,0xB9,0xBC):RgbColor.FromRgb(0xDF,0x40,0x53),
        OutputMode.DS5=>dark?RgbColor.FromRgb(0x56,0xD7,0xF5):RgbColor.FromRgb(0x0A,0x70,0xDF),
        OutputMode.Keyboard=>dark?RgbColor.FromRgb(0xFF,0xCA,0x70):RgbColor.FromRgb(0xC3,0x61,0x00),
        _=>dark?RgbColor.FromRgb(0xD1,0x99,0xFF):RgbColor.FromRgb(0x83,0x3D,0xE2)
    };

    internal static RgbColor DotColor(OutputMode mode,bool paused,bool dark)=>
        paused?RgbColor.FromRgb(0x83,0x90,0xA0):LabelColor(mode,dark);

    internal static RgbColor HeaderInk(bool dark)=>
        dark?RgbColor.FromRgb(0xFF,0xFF,0xFF):RgbColor.FromRgb(0x10,0x16,0x27);

    internal static RgbColor ExitHoverInk(bool dark)=>
        dark?RgbColor.FromRgb(0xFF,0xB9,0xBC):RgbColor.FromRgb(0xDF,0x40,0x53);

    internal static int DwmDarkModeValue(bool dark,bool highContrast)=>dark && !highContrast?1:0;

    internal static uint DwmBorderColorRef(bool dark,bool highContrast){
        if(highContrast)return 0xFFFFFFFFu; // DWMWA_COLOR_DEFAULT: preserve system HC border
        var edge=ProtocolColors.CapsuleBorder(dark);
        var color=RgbColor.Mix(ProtocolColors.CapsuleSurface(dark),edge,edge.A/255d);
        return ((uint)color.B<<16)|((uint)color.G<<8)|color.R;
    }

    internal static uint ColorRefToArgb(uint colorRef)=>
        0xFF000000u|((colorRef&0xFFu)<<16)|(colorRef&0xFF00u)|((colorRef>>16)&0xFFu);
}
