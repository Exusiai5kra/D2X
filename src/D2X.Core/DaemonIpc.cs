using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace D2X;

internal static class IpcProtocol
{
    internal const string PipePrefix="D2X.IPC.";
    internal static string PipeName(int daemonPid)=>PipePrefix+daemonPid;
    internal const int MaxFrameBytes=4*1024*1024;
    internal static readonly JsonSerializerOptions Json=new(Settings.Format){WriteIndented=false,IgnoreReadOnlyProperties=false};

    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe,out int pid);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe,out int pid);
    [DllImport("advapi32.dll",SetLastError=true)]
    static extern bool GetTokenInformation(nint tokenHandle,int tokenInformationClass,out int tokenInformation,int tokenInformationLength,out int returnLength);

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

    internal static bool VerifyClient(NamedPipeServerStream server,string expectedExeName){
        if(!GetNamedPipeClientProcessId(server.SafePipeHandle,out int pid) || pid<=0)return false;
        try{
            using var client=Process.GetProcessById(pid);
            using var current=Process.GetCurrentProcess();
            if(client.SessionId!=current.SessionId)return false;
            string expectedPath=Path.Combine(AppContext.BaseDirectory,expectedExeName);
            return string.Equals(client.MainModule?.FileName,expectedPath,StringComparison.OrdinalIgnoreCase);
        }catch{return false;}
    }

    internal static bool VerifyServer(NamedPipeClientStream client,int expectedDaemonPid){
        if(!GetNamedPipeServerProcessId(client.SafePipeHandle,out int pid) || pid!=expectedDaemonPid)return false;
        try{
            using var server=Process.GetProcessById(pid);
            using var current=Process.GetCurrentProcess();
            if(server.SessionId!=current.SessionId)return false;
            string expectedPath=Path.Combine(AppContext.BaseDirectory,"D2X.exe");
            return string.Equals(server.MainModule?.FileName,expectedPath,StringComparison.OrdinalIgnoreCase);
        }catch{return false;}
    }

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
        byte[] json=JsonSerializer.SerializeToUtf8Bytes(value,Json);
        WriteFrame(stream,kind,json);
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
