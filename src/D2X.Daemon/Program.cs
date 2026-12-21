using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace D2X;

internal static class Program
{
    [STAThread]
    static int Main(string[] args){
        if(args.Length>0 && args[0]=="--remove-admin-task"){
            if(args.Length!=1 || !PermissionsLogic.Elevated || !ElevatedTask.ProtectedPath(Environment.ProcessPath))return 87;
            try{
                ElevatedTask.Unregister(Environment.ProcessPath!);
                PermissionsLogic.Save(false);
                return 0;
            }catch(Exception e){Log.Write("移除启动授权："+e.Message);return 1;}
        }
        if(args.Length>0 && args[0]==GameBarMonitor.Switch)
            return args.Length==1?GameBarMonitor.Run():87;

        // The recovery process never displays windows or reads the user's profiles.
        if(args.Length>0 && args[0]=="--filter-guard"){
            if(args.Length!=2 || !int.TryParse(args[1],out int pid) || pid<=0)return 87;
            try{Takeover.Watch(pid);return 0;}
            catch(Exception e){Log.Write("手柄恢复失败："+e.Message);return 1;}
        }

        // Obsolete or Checks-only test commands must never fall through to live controller startup.
        if(args.Any(arg=>arg is "--smoke" or "--test" or "--device" or "--loopback" or "--gamebar-test" or "--direct-panel-test" or "--gallery-check"))
            return 87;

        if(args.Length>0 && args[0]==DualSenseOverclock.Helper){
            if(!DualSenseOverclock.ValidRequest(args,out int hz) || !VirtualSense.Elevated)return 87;
            var state=DualSenseOverclock.Probe();
            if(!state.Success || state.DeviceId==null || DualSenseOverclock.DeviceKey(state.DeviceId)!=args[3])return 1167;
            var result=DualSenseOverclock.Apply(args[1]!="disable",hz,state.DeviceId,args[1]=="install");
            if(result.Success)return 0;
            DaemonShell.MessageBox(0,result.Message,"D2X · USB 超频",48);
            return 1;
        }

        if(args.Length>0 && args[0]=="--gallery"){
            string uiExe=Path.Combine(AppContext.BaseDirectory,"D2X.UI.exe");
            if(!File.Exists(uiExe)){
                DaemonShell.MessageBox(0,"找不到 D2X.UI.exe","D2X Gallery",16);
                return 1;
            }
            try{
                using var child=Process.Start(new ProcessStartInfo(uiExe,"--gallery"){
                    UseShellExecute=false,WorkingDirectory=AppContext.BaseDirectory
                });
                return child==null?1:0;
            }catch(Exception ex){
                DaemonShell.MessageBox(0,ex.Message,"D2X Gallery",16);
                return 1;
            }
        }

        if(args.Length>0 && args[0]=="--install-hidusbf"){
            if(args.Length!=1 || !VirtualSense.Elevated)return 87;
            if(DaemonShell.MessageBox(0,"安装微软签名的 hidusbf 驱动并注册服务？随包文件缺失时将从官方 GitHub 下载并校验。此操作不会开启超频或重连设备。","D2X · 安装有线超频驱动",0x134)!=6)return 1223;
            try{
                HidUsbFilter.EnsureInstalled(allowInstall:true);
                return HidUsbFilter.Installed?0:1;
            }catch(Exception e){
                DaemonShell.MessageBox(0,DualSenseOverclock.DriverError(e),"D2X · 驱动未安装",48);
                return 1;
            }
        }

        if(args.Length>0 && args[0]=="--install-sony"){
            if(!VirtualSense.Elevated){DaemonShell.MessageBox(0,"安装驱动需要管理员权限。","D2X",48);return 0;}
            if(DaemonShell.MessageBox(0,"安装 HIDMaestro 2.4.2 的虚拟手柄驱动和本机受信任签名证书？此操作会更改 Windows 驱动和证书存储，仅 DSE / DS5 需要。","确认安装驱动",0x134)==6){
                using var ctx=new HIDMaestro.HMContext();
                ctx.InstallDriver();
                DaemonShell.MessageBox(0,"驱动已安装。使用 DSE 或 DS5 时，请在软件设置 → 通用中申请管理员权限。","D2X",64);
            }
            return 0;
        }

        return DaemonHost.Run(args);
    }
}
