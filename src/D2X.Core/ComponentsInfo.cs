using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace D2X;

internal static class ComponentsInfo
{
    [StructLayout(LayoutKind.Sequential)]
    struct ServiceStatus { public uint Type,State,Controls,Exit,Specific,Check,Wait; }
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern nint OpenSCManager(string? machine,string? database,uint access);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern nint OpenService(nint manager,string name,uint access);
    [DllImport("advapi32.dll",SetLastError=true)] static extern bool QueryServiceStatus(nint service,out ServiceStatus status);
    [DllImport("advapi32.dll")] static extern bool CloseServiceHandle(nint handle);
    internal static string State(uint state)=>state switch{
        4=>"运行中",1=>"已安装 · 未运行",2=>"正在启动",3=>"正在停止",7=>"已暂停",_=>"状态变化中"};
    internal static string Driver(string name){
        var manager=OpenSCManager(null,null,1);
        if(manager==0)return "无法查询";
        try{
            var driver=OpenService(manager,name,4);
            if(driver==0)return Marshal.GetLastWin32Error()==1060?"未安装":"无法查询";
            try{return QueryServiceStatus(driver,out var status)?State(status.State):"已安装 · 状态未知";}
            finally{CloseServiceHandle(driver);}
        }finally{CloseServiceHandle(manager);}
    }
    static volatile string? cachedSony;
    internal static string Sony(bool force=false){
        if(!force && cachedSony is {Length:>0} cached)return cached;
        try{
            using var ctx=new HIDMaestro.HMContext();
            string status=!ctx.IsDriverInstalled?"未检测到驱动":
                VirtualSense.Elevated?"已安装":"已安装 · 需管理员权限";
            cachedSony=status;
            return status;
        }catch{return "无法查询";}
    }
    internal static string FileVersion(string name){
        string path=Path.Combine(AppContext.BaseDirectory,name);
        if(!File.Exists(path))return "缺失";
        try{return FileVersionInfo.GetVersionInfo(path).FileVersion??"已包含";}catch{return "已包含";}
    }
    static readonly Lazy<string[]> StaticVersions=new(()=>[
        FileVersion("HIDMaestro.Core.dll"),FileVersion("Nefarius.ViGEm.Client.dll"),
        FileVersion("HidSharp.dll"),FileVersion("NAudio.Wasapi.dll"),Environment.Version.ToString(),FileVersion("Microsoft.WinUI.dll")]);
    internal static readonly (string Name,string Feature)[] Names=[
        ("ViGEmBus","XInput / DS4"),("HidHide","隐藏实体手柄"),("HIDMaestro","DSE / DS5 · 可选"),
        ("HIDMaestro.Core","虚拟手柄组件"),("ViGEm Client","Xbox / DS4 组件"),
        ("HidSharp","手柄读取"),("NAudio","音频控制"),(".NET","运行时"),("WinUI 3","界面运行库")];
    internal static string[] Read(bool forceSony=false){
        var versions=StaticVersions.Value;
        return [Driver("ViGEmBus"),Driver("HidHide"),Sony(forceSony),
            versions[0],versions[1],versions[2],versions[3],versions[4],versions[5]];
    }
}
