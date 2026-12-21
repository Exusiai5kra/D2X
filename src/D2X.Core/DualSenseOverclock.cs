using System;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace D2X;

internal enum OverclockWheelOutcome { None, Tick, Enable, Disable }

internal struct OverclockWheelGesture
{
    int direction,count;
    long last;
    internal void Reset()=>this=default;
    internal OverclockWheelOutcome Feed(int delta,bool active,long nowMs){
        if(delta==0)return OverclockWheelOutcome.None;
        int sign=Math.Sign(delta);
        if(sign!=direction || nowMs<last || nowMs-last>1200)count=0;
        last=nowMs;
        direction=sign;
        if(++count<3)return OverclockWheelOutcome.Tick;
        count=0;
        if(sign>0 && !active)return OverclockWheelOutcome.Enable;
        if(sign<0 && active)return OverclockWheelOutcome.Disable;
        return OverclockWheelOutcome.Tick;
    }
}

internal enum BoostPending { None, PendingEnable, PendingDisable }

// Scrolling can only arm a proposal. A click consumes it once, even if rendering or the timer stalls.
internal struct BoostConfirmation
{
    internal const int TimeoutMs=4000;
    internal BoostPending Pending {get;private set;}
    OverclockWheelGesture gesture;
    long armedAt;

    internal void LeaveFace()=>gesture.Reset();
    internal void Cancel()=>this=default;
    internal bool Expire(long now){
        if(Pending==BoostPending.None || now>=armedAt && now-armedAt<TimeoutMs)return false;
        Cancel();
        return true;
    }
    internal void Scroll(int delta,bool active,long now){
        if(delta==0)return;
        Expire(now);
        if(Pending!=BoostPending.None){
            bool enable=Pending==BoostPending.PendingEnable;
            if(enable!=(delta>0) || enable==active)Cancel();
            return;
        }
        var result=gesture.Feed(delta,active,now);
        if(result is not (OverclockWheelOutcome.Enable or OverclockWheelOutcome.Disable))return;
        Pending=result==OverclockWheelOutcome.Enable?BoostPending.PendingEnable:BoostPending.PendingDisable;
        armedAt=now;
    }
    internal bool? Confirm(bool active,long now){
        if(Expire(now) || Pending==BoostPending.None)return null;
        bool enable=Pending==BoostPending.PendingEnable;
        Cancel();
        return enable!=active?enable:null;
    }
}

internal sealed record OverclockResult(bool Success,bool Active,string Message,bool NeedsAdmin=false,
    bool DriverMissing=false,bool BluetoothOnly=false,bool Hvci=false,int TargetHz=0,string? DeviceId=null,
    bool Configured=false,bool Changed=false,bool IsEdge=false)
{
    // A USB filter can remain attached while the live input is Bluetooth or another controller.
    internal int PollingTarget(Status input)=>Active && TargetHz>0 && input.Raw is {BT:false} &&
        ProtocolColors.Family(input.Model)==(IsEdge?InputFamily.Edge:InputFamily.DualSense)?TargetHz:0;
}

internal static class DualSenseOverclock
{
    // HID filter and interval belong to the USB interface, not usbccgp or a HID collection.
    static bool InterfaceId(string? id,string prefix)=>id!=null && id.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) &&
        id.Length>prefix.Length && id.IndexOf('\\',prefix.Length)<0;
    internal static bool IsEdge(string? id)=>InterfaceId(id,@"USB\VID_054C&PID_0DF2&MI_03\");
    internal static bool SonyUsb(string? id)=>IsEdge(id) || InterfaceId(id,@"USB\VID_054C&PID_0CE6&MI_03\");
    internal static ReadOnlySpan<int> SupportedRates(bool edge)=>edge?[2000,4000,8000]:[500,1000];
    internal static int Normalize(int hz,bool edge)=>SupportedRates(edge).Contains(hz)?hz:edge?8000:1000;
    // Full-Speed counts millisecond frames. High-Speed counts 2^(bInterval-1) microframes.
    internal static int Interval(int hz,bool edge)=>Normalize(hz,edge) switch{
        500 or 4000=>2,2000=>3,_=>1
    };
    // bInterval 4 is native on both models, not an overclock preset.
    internal static int Rate(int interval,bool edge)=>edge?
        interval switch{1=>8000,2=>4000,3=>2000,4=>1000,_=>0}:
        interval switch{1=>1000,2=>500,4=>250,_=>0};
    internal static bool IsFilter(string value)=>value.Equals("hidusbf",StringComparison.OrdinalIgnoreCase);
    internal static string[] Filters(string[] original,bool enable)=>enable
        ?original.Any(IsFilter)?original:[..original,"hidusbf"]
        :original.Where(f=>!IsFilter(f)).ToArray();

    internal interface IDevice
    {
        bool IsEdge {get;}
        string[] Lower {get;set;}
        int? PollInterval {get;set;}
        void Restart();
        bool Verified(bool enable,int? interval);
    }

    // Commit only after PnP reports a started device and the actual filter stack matches.
    internal static void Configure(IDevice device,bool enable,int hz){
        var before=device.Lower;
        int? interval=device.PollInterval,next=enable?Interval(hz,device.IsEdge):null;
        var filters=Filters(before,enable);
        bool lowerWritten=false,rateWritten=false;
        try{
            if(interval!=next){device.PollInterval=next;rateWritten=true;}
            if(!before.SequenceEqual(filters)){device.Lower=filters;lowerWritten=true;}
            device.Restart();
            if(!device.Verified(enable,next))throw new IOException("重连后未能确认驱动状态");
        }catch(Exception error){
            if(!lowerWritten && !rateWritten)throw;
            bool restored=true;
            if(lowerWritten)try{device.Lower=before;}catch{restored=false;}
            if(rateWritten)try{device.PollInterval=interval;}catch{restored=false;}
            try{device.Restart();restored&=device.Verified(before.Any(IsFilter),interval);}catch{restored=false;}
            throw new IOException(error.Message+(restored?"，已恢复原设置":"，恢复未确认，请检查设备并重新插拔"),error);
        }
    }

    static readonly object gate=new();
    internal static OverclockResult Probe(){
        lock(gate){
            try{
                bool missing=!HidUsbFilter.Installed;
                bool hvci=Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity","Enabled",0) is 1;
                var ids=UsbOverclockDevice.Connected().Take(2).ToArray();
                bool bt=ids.Length==0 && UsbOverclockDevice.BluetoothConnected();
                var result=new OverclockResult(true,false,"未开启",DriverMissing:missing,BluetoothOnly:bt,Hvci:hvci);
                if(ids.Length!=1)return result with{Message=bt?"超频仅支持 USB 有线连接":
                    ids.Length==0?"未连接 USB DualSense":"请只连接一只 USB DualSense 再操作"};
                var device=new UsbOverclockDevice(ids[0]);
                bool configured=device.Lower.Any(IsFilter);
                bool active=device.Attached;
                int hz=Rate(device.PollInterval??0,device.IsEdge);
                return result with{DeviceId=ids[0],IsEdge=device.IsEdge,Configured=configured,Active=active,TargetHz=hz,
                    Message=active?"已开启":configured?"已配置，驱动未生效":missing?"未安装 hidusbf 驱动":"未开启"};
            }catch(Exception e){return new(false,false,"检测失败："+e.Message);}
        }
    }

    // The one-shot UAC helper accepts no path, URL, service name or driver argument.
    internal const string Helper="--usb-clock";
    internal static string DeviceKey(string id)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes(id.ToUpperInvariant())));
    internal static bool ValidRequest(string[] args,out int rate){
        rate=0;
        return args.Length==4 && args[0]==Helper && args[1] is "enable" or "install" or "disable" &&
            int.TryParse(args[2],System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out rate) &&
            (SupportedRates(false).Contains(rate) || SupportedRates(true).Contains(rate)) && args[3].Length==64 && args[3].All(Uri.IsHexDigit);
    }
    internal static string DriverError(Exception error)=>error.GetBaseException() is
        System.ComponentModel.Win32Exception {NativeErrorCode:577 or 1275}?
        "Windows 已阻止驱动加载，请检查系统的代码完整性策略和驱动签名。":error.Message;

    internal static OverclockResult Apply(bool enable,int targetHz,string expectedId,bool allowInstall){
        lock(gate){
            var state=Probe();
            OverclockResult Fail(string message)=>state with{Success=false,Message=message};
            if(!state.Success || state.DeviceId==null)return Fail(state.Message);
            if(enable && state.DriverMissing && !allowInstall)return Fail("驱动状态已变化，请重新确认安装。");
            if(!string.Equals(state.DeviceId,expectedId,StringComparison.OrdinalIgnoreCase))return Fail("手柄已更换，请重新操作");
            if(!VirtualSense.Elevated)return Fail("请以管理员身份重启 D2X") with{NeedsAdmin=true};
            if(!SupportedRates(state.IsEdge).Contains(targetHz))return Fail("当前手柄不支持此频率");
            try{
                if(enable){
                    HidUsbFilter.EnsureInstalled(allowInstall:allowInstall);
                    // The download or UAC prompt can outlive the original USB connection.
                    if(Probe().DeviceId!=expectedId)return Fail("手柄已更换，请重新操作");
                }
                if(state.Active==enable && state.Configured==enable && (!enable || targetHz==state.TargetHz))return state;
                var device=new UsbOverclockDevice(state.DeviceId);
                Configure(device,enable,targetHz);
                var actual=Probe();
                if(!actual.Success || actual.DeviceId!=state.DeviceId || actual.Active!=enable || actual.Configured!=enable ||
                   enable && actual.TargetHz!=targetHz)return actual with{Success=false,Message="状态已变化，请刷新设备诊断"};
                return actual with{Changed=state.Active!=actual.Active};
            }catch(Exception e){return Probe() with{Success=false,Message=DriverError(e)};}
        }
    }

    internal static OverclockResult Import(string path){
        lock(gate){
            if(!VirtualSense.Elevated)return Probe() with{Success=false,NeedsAdmin=true,Message="请以管理员身份重启 D2X"};
            try{
                HidUsbFilter.EnsureInstalled(path,allowInstall:true);
                return Probe() with{Message="驱动已注册，请手动开启超频"};
            }catch(Exception e){return Probe() with{Success=false,Message=DriverError(e)};}
        }
    }
}
