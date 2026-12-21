using System;
using System.IO;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace D2X;

internal static class OobeState
{
    internal static bool ShouldShow(bool forceOobe,bool hasExistingProfiles,bool isTesting)=>
        ShouldShow(forceOobe,hasExistingProfiles,isTesting,Settings.Folder);

    internal static bool ShouldShow(bool forceOobe,bool hasExistingProfiles,bool isTesting,string folder)=>
        forceOobe || !isTesting && !hasExistingProfiles && !File.Exists(Path.Combine(folder,"oobe.done"));

    // Background entry points (updates, login, IPC checks, permission handoff) must stay headless.
    internal static bool OnLaunch(string mode,bool profiles,string folder)=>
        mode is "" or "--oobe" && ShouldShow(mode=="--oobe",profiles,false,folder);

    internal static void MarkDone()=>MarkDone(Settings.Folder);
    internal static void MarkDone(string folder){
        Directory.CreateDirectory(folder);
        using var marker=File.Open(Path.Combine(folder,"oobe.done"),FileMode.OpenOrCreate,FileAccess.Write,FileShare.Read);
    }
}

internal enum DriverAction { ViGEmBus,HidHide,HidMaestro,UsbFilter }

internal sealed record DriverStatus(DriverAction ActionKind,string Name,string Purpose,bool Installed,bool Unknown=false)
{
    internal string? SetupName=>ActionKind switch{
        DriverAction.ViGEmBus=>"ViGEmBus", DriverAction.HidHide=>"HidHide",_=>null};
    internal string? SetupPath=>SetupName==null?null:Path.Combine(AppContext.BaseDirectory,"drivers",SetupName+".exe");
    internal string? ReleasePage=>SetupName==null?null:"https://github.com/nefarius/"+SetupName+"/releases/latest";

    // Only allow the exact packages pinned by Verify-Drivers.ps1, never an arbitrary executable.
    internal bool Matches(Stream file){
        string expected=ActionKind switch{
            DriverAction.ViGEmBus=>"89220A7865076B342892F98865F3499FB7C4CFD673159E89D352C360FD014C6A",
            DriverAction.HidHide=>"F4BBBCB82E6258641B887C74BC81C4C5F66E4AA811808DFC304347687B7605F6",
            _=>""
        };
        return expected.Length!=0 && Convert.ToHexString(SHA256.HashData(file))==expected;
    }
}

internal static class DriverProbe
{
    internal static DriverStatus[] Inspect()=>Inspect(Installed);
    internal static DriverStatus[] Inspect(Func<DriverAction,bool> read){
        DriverStatus Check(DriverAction action,string name,string purpose){
            try{return new(action,name,purpose,read(action));}
            catch(Exception){return new(action,name,purpose,false,true);}
        }
        return [
            Check(DriverAction.ViGEmBus,"ViGEmBus","虚拟 Xbox 360 / DS4 输出必需"),
            Check(DriverAction.HidHide,"HidHide","隐藏实体手柄，避免双重输入"),
            Check(DriverAction.HidMaestro,"HIDMaestro","虚拟 DualSense / DSE 输出必需"),
            Check(DriverAction.UsbFilter,"hidusbf · 微软签名","有线超频：DS5 至 1000 Hz，DSE 至 8000 Hz")
        ];
    }
    static bool Installed(DriverAction action){
        switch(action){
            case DriverAction.ViGEmBus:
                using(var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\ViGEmBus"))
                    return key!=null;
            case DriverAction.HidHide:
                if(Takeover.Available())return true;
                using(var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\HidHide")){
                    if(key!=null)throw new IOException("HidHide 已安装但不可用");
                    return false;
                }
            case DriverAction.HidMaestro:
                using(var ctx=new HIDMaestro.HMContext())return ctx.IsDriverInstalled;
            case DriverAction.UsbFilter:return HidUsbFilter.Installed;
            default:throw new ArgumentOutOfRangeException(nameof(action));
        }
    }
}
