using System;
using System.IO;
using System.Text;
using System.Linq;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace D2X;

// HidHide's control handle serializes each list read / update with the configuration client.
// https://docs.nefarius.at/projects/HidHide/API-Documentation/
sealed class HideDriver : IDisposable
{
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFileW(string path,uint access,uint share,nint attr,uint mode,uint flags,nint template);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool DeviceIoControl(SafeFileHandle h,uint code,byte[]? input,int length,[Out] byte[]? output,int capacity,out int written,nint async);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool QueryFullProcessImageNameW(nint process,uint flags,StringBuilder name,ref int count);
    readonly SafeFileHandle handle;
    public HideDriver(){
        handle=CreateFileW(@"\\.\HidHide",0x80000000,7,0,3,128,0);
        if(handle.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error());
    }
    public void Dispose()=>handle.Dispose();
    public static string Image(){
        using var process=Process.GetCurrentProcess();
        int count=32768;
        var name=new StringBuilder(count);
        if(!QueryFullProcessImageNameW(process.Handle,1,name,ref count))throw new Win32Exception();
        return name.ToString();
    }
    int Io(uint offset,byte[]? input,byte[]? output){
        if(!DeviceIoControl(handle,0x80016000u+offset*4,input,input?.Length??0,output,output?.Length??0,out int n,0))
            throw new Win32Exception();
        return n;
    }
    string[] List(uint offset)=>ReadList(buffer=>Io(offset,null,buffer));
    internal static string[] ReadList(Func<byte[]?,int> read){
        for(int attempt=0;;attempt++){
            int size=read(null);
            if(size<0 || size>4_000_000 || size%2!=0)throw new InvalidDataException("HidHide 列表大小异常");
            if(size==0)return [];
            var data=new byte[size];
            int actual;
            try{actual=read(data);}
            catch(Win32Exception e) when(attempt<3 && e.NativeErrorCode is 122 or 234){continue;}
            if(actual>size && attempt<3)continue;
            if(actual<0 || actual>size || actual%2!=0)throw new InvalidDataException("HidHide 列表长度异常");
            return Encoding.Unicode.GetString(data,0,actual).Split('\0',StringSplitOptions.RemoveEmptyEntries);
        }
    }
    static byte[] Pack(string[] list)=>Encoding.Unicode.GetBytes(string.Join('\0',list)+"\0\0");
    bool Flag(uint offset){
        var one=new byte[1];
        if(Io(offset,null,one)!=1)throw new InvalidDataException("无法读取 HidHide 状态");
        return one[0]!=0;
    }
    public string[] Apps {get=>List(0);set=>Io(1,Pack(value),null);}
    public string[] Devices {get=>List(2);set=>Io(3,Pack(value),null);}
    public bool Active {get=>Flag(4);set=>Io(5,[value?(byte)1:(byte)0],null);}
    public bool Inverse=>Flag(6);
}

sealed record HideChange(string Device,string Image,bool AddApp,bool Activate,int Owner)
{
    static readonly StringComparer Names=StringComparer.OrdinalIgnoreCase;
    public static HideChange Plan(string id,string image,string[] apps,string[] devices,bool active,bool inverse){
        if(inverse)throw new IOException("HidHide 正在使用反向名单，请先检查设置。");
        if(!active && devices.Length>0)throw new IOException("HidHide 有停用的设备规则，请先手动检查。");
        if(devices.Any(x=>Names.Equals(id,x.Split('!')[0])))throw new IOException("此手柄已有 HidHide 规则，请先手动检查。");
        return new(id,image,!apps.Contains(image,Names),!active,Environment.ProcessId);
    }
    public string[] Remove(string[] list,string entry)=>list.Where(x=>!Names.Equals(x,entry)).ToArray();
    public bool Ready(HideDriver h)=>h.Active && !h.Inverse && h.Devices.Contains(Device,Names) && h.Apps.Contains(Image,Names);
    public void Restore(HideDriver h){
        var devices=h.Devices;
        var remaining=Remove(devices,Device);
        if(remaining.Length!=devices.Length)h.Devices=remaining;
        if(Activate && remaining.Length==0 && h.Active)h.Active=false;
        if(AddApp && !h.Inverse){
            var apps=h.Apps;
            var keep=Remove(apps,Image);
            if(keep.Length!=apps.Length)h.Apps=keep;
        }
        if(h.Devices.Contains(Device,Names) || AddApp && !h.Inverse && h.Apps.Contains(Image,Names) ||
            Activate && remaining.Length==0 && h.Active)
            throw new IOException("HidHide 恢复未完成，已保留恢复记录");
    }
}

sealed class Takeover : IDisposable
{
    static string Preference=>Path.Combine(Settings.Folder,"takeover.enabled");
    internal static bool LoadPreference(bool hidHideAvailable)=>LoadPreference(Preference,hidHideAvailable);
    internal static bool LoadPreference(string file,bool hidHideAvailable){
        // Older releases used an empty marker for enabled. Only absence means automatic.
        try{
            string value=File.ReadAllText(file).Trim();
            return value!="0" && !value.Equals("false",StringComparison.OrdinalIgnoreCase);
        }catch(FileNotFoundException){return hidHideAvailable;}
        catch(DirectoryNotFoundException){return hidHideAvailable;}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
            Log.Write("无法读取 HidHide 偏好，已暂停接管："+ex.GetType().Name);
            return false;
        }
    }
    internal static void SavePreference(bool enabled)=>SavePreference(Preference,enabled);
    internal static void SavePreference(string file,bool enabled){
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        // Never truncate the marker in place: an interrupted "off" write would look enabled.
        string temp=file+".tmp";
        File.WriteAllText(temp,enabled?"1":"0");
        File.Move(temp,file,true);
    }
    static string Journal=>Path.Combine(Settings.Folder,"hidhide-session.json");
    static string Signal(int pid)=>@"Local\D2X.FilterReady."+pid;
    Process? watcher;
    HideChange? lease;
    public bool Active=>lease!=null;
    public static string DeviceId(string path){
        var parts=path.Split('#');
        if(parts.Length<4 || !parts[0].EndsWith(@"\hid",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("无效的手柄路径");
        return (@"HID\"+parts[1]+@"\"+parts[2]).ToUpperInvariant();
    }
    public static bool Available()=>UnavailableReason()=="";
    internal static string UnavailableReason(){
        try{using var h=new HideDriver();return h.Inverse?"HidHide 使用反向名单 · 请关闭反向模式":"";}
        catch(Win32Exception e) when(e.NativeErrorCode is 2 or 3){return "未找到 HidHide · 请在设备诊断安装后重连";}
        catch(Win32Exception e) when(e.NativeErrorCode==32){return "HidHide 正忙 · 关闭配置器后重试";}
        catch(Win32Exception e) when(e.NativeErrorCode==5){return "HidHide 拒绝访问 · 请检查驱动权限";}
        catch{return "HidHide 不可用 · 请检查驱动后重连";}
    }
    // A separate instance opens a process handle before we change persistent rules.
    public static void Watch(int pid){
        using var parent=Process.GetProcessById(pid);
        _=parent.Handle;
        using(var ready=EventWaitHandle.OpenExisting(Signal(pid)))ready.Set();
        parent.WaitForExit();
        Recover(pid);
    }
    void Protect(){
        if(watcher is {HasExited:false})return;
        watcher?.Dispose();
        watcher=null;
        using var ready=new EventWaitHandle(false,EventResetMode.ManualReset,Signal(Environment.ProcessId));
        watcher=Process.Start(new ProcessStartInfo(Environment.ProcessPath!,"--filter-guard "+Environment.ProcessId){UseShellExecute=false});
        try{
            if(watcher==null || !ready.WaitOne(5000) || watcher.HasExited)throw new IOException("无法启动手柄恢复进程");
        }catch{
            var failed=watcher;watcher=null;
            if(failed!=null){
                try{if(!failed.HasExited)failed.Kill();}
                catch(Exception ex){Log.Write("恢复进程退出："+ex.Message);}
                finally{failed.Dispose();}
            }
            throw;
        }
    }
    internal static bool Obsolete(int code,bool installed,int owner,int recorded)=>
        code is 2 or 3 && !installed && (owner==0 || recorded==owner);
    static bool RemoveObsolete(int owner,int code){
        if(!File.Exists(Journal))return true;
        try{
            using var service=Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\HidHide");
            var change=JsonSerializer.Deserialize<HideChange>(File.ReadAllText(Journal));
            if(change==null || !Obsolete(code,service!=null,owner,change.Owner))return false;
            File.Delete(Journal);
            Log.Write("HidHide 已卸载，已清除失效的接管记录");
            return true;
        }catch(Exception){return false;}
    }
    public static bool Recover(int owner=0){
        if(!File.Exists(Journal))return true;
        for(int attempt=0;attempt<12;attempt++){
            try{
                using var h=new HideDriver();
                if(!File.Exists(Journal))return true;
                var change=JsonSerializer.Deserialize<HideChange>(File.ReadAllText(Journal))??throw new InvalidDataException();
                if(owner!=0 && change.Owner!=owner)return true;
                change.Restore(h);
                File.Delete(Journal);
                Log.Write("HidHide 已撤销本次接管规则");
                return true;
            }catch(Exception e){
                if(e is Win32Exception {NativeErrorCode:2 or 3} missing && RemoveObsolete(owner,missing.NativeErrorCode))return true;
                if(attempt==11)Log.Write("HidHide 恢复失败："+e.Message);
                else Thread.Sleep(100);
            }
        }
        return false;
    }
    internal static void EnsureRecovered(string journal,Func<bool> recover){
        if(!recover() || File.Exists(journal))throw new IOException("请先在 HidHide 中恢复手柄");
    }
    public void Start(string path){
        if(Active)return;
        string id=DeviceId(path);
        if(!Reports.IsPhysical(path) || !Reports.FilterAttached(id))throw new IOException("HidHide 未加载，请安装后重新插拔手柄。");
        Protect();
        EnsureRecovered(Journal,()=>Recover());
        Directory.CreateDirectory(Settings.Folder);
        using var h=new HideDriver();
        var apps=h.Apps;
        var devices=h.Devices;
        var plan=HideChange.Plan(id,HideDriver.Image(),apps,devices,h.Active,h.Inverse);
        string tmp=Journal+".new";
        using(var file=new FileStream(tmp,FileMode.Create,FileAccess.Write,FileShare.None)){
            JsonSerializer.Serialize(file,plan);
            file.Flush(true);
        }
        File.Move(tmp,Journal);
        try{
            if(plan.AddApp)h.Apps=[..apps,plan.Image];
            h.Devices=[..devices,id];
            if(plan.Activate)h.Active=true;
            if(!plan.Ready(h))throw new IOException("HidHide 规则校验失败");
            lease=plan;
            Log.Write("HidHide 接管已验证 "+id);
        }catch{
            plan.Restore(h);
            File.Delete(Journal);
            throw;
        }
    }
    public bool Valid(){
        if(lease==null || watcher?.HasExited!=false)return false;
        using var h=new HideDriver();
        return lease.Ready(h);
    }
    public void Release(){
        if(lease==null)return;
        if(Recover(Environment.ProcessId))lease=null;
        else throw new IOException("恢复失败，请关闭 HidHide 配置器后重连");
    }
    public void Dispose(){
        try{Release();}finally{watcher?.Dispose();}
    }
}
