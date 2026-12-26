using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace D2X;

public partial class App
{
    internal bool? AlwaysAdmin {get;private set;}
    bool permissionPending;
    internal static bool? ParsePermission(string? value)=>PermissionsLogic.ParsePermission(value);
    internal static bool AutoRequest(bool? preference,bool elevated,bool setup)=>
        PermissionsLogic.AutoRequest(preference,elevated,setup);

    internal bool ProtectedInstall {get;private set;}=Testing;
    internal bool AdminTaskReady {get;private set;}
    internal async Task SetPermission(bool value){
        if(DaemonConnected)value=await daemon!.SetPermission(value);
        else if(!Testing)throw new IOException("守护进程未连接。");
        AlwaysAdmin=value;
        if(Testing || !value)AdminTaskReady=ProtectedInstall && value;
        permissionPending=false;
    }

    static void AwaitPrevious(string[] args)=>
        PermissionsLogic.AwaitPrevious(args,Environment.ProcessPath!);
    internal static string ResumeFlags(bool tray,bool settings,bool paused)=>
        PermissionsLogic.ResumeFlags(tray,settings,paused);

    internal bool RequestAdmin(bool tray=false,bool settings=false){
        if(Testing){
#if D2X_CHECKS
            SmokeAdminRequest?.Invoke(tray,settings);
#endif
            return false;
        }
        if(Elevated || quitting)return false;
        if(DaemonConnected)return daemon!.RequestAdmin(settings);
        nint owner=panelWindow==null?0:Handle(panelWindow);
        try{
            if(dirty)Save();
            if(dirty)throw new IOException("请先保存方案，再申请权限。");
            var ticket=Guid.NewGuid();
            using var ready=new EventWaitHandle(false,EventResetMode.ManualReset,PermissionsLogic.ReadyName(ticket));
            using var user=System.Security.Principal.WindowsIdentity.GetCurrent();
            var start=new ProcessStartInfo(Environment.ProcessPath!,
                $"--restart-admin {ticket:N} {Environment.ProcessId} {user.User?.Value}"+ResumeFlags(tray,settings,Paused)){
                UseShellExecute=true,Verb="runas",WorkingDirectory=AppContext.BaseDirectory,
                ErrorDialogParentHandle=owner
            };
            using var child=Process.Start(start)??throw new IOException("无法启动管理员实例。");
            if(!ready.WaitOne(30000) || child.HasExited)throw new IOException("管理员实例未能启动，当前实例继续运行。");
            Quit();
            return true;
        }catch(Win32Exception ex) when(ex.NativeErrorCode==1223){
            // Windows UAC was declined. Do not retry during this session.
        }catch(Exception ex){
            Log.Write("申请权限："+ex.Message);
            if(!tray)Shell.MessageBox(owner,ex.Message,"D2X",48);
        }
        return false;
    }

    void OfferPermission(Dashboard panel){
        if(Testing || !permissionPending || Busy)return;
        if(!panel.IsLoaded){
            void Ready(object sender,RoutedEventArgs e){
                panel.Loaded-=Ready;
                if((panel==compact?QuickVisible:FullVisible))OfferPermission(panel);
            }
            panel.Loaded+=Ready;
            return;
        }
        permissionPending=false;
        var other=panel==full?compact:full;
        Busy=true;if(other!=null)other.IsEnabled=false;
        panel.DispatcherQueue.TryEnqueue(()=>{
            try{
                if(AlwaysAdmin==true && !Elevated)RequestAdmin(settings:panel==full);
            }catch(Exception e){
                Log.Write("启动权限："+e.Message);
                Shell.MessageBox(panelWindow==null?0:Handle(panelWindow),e.Message,"启动权限",48);
            }finally{
                Busy=false;
                if(!quitting && other!=null)other.IsEnabled=true;
            }
        });
    }
}

public sealed partial class Dashboard
{
    internal const string AdminTitle="自动以管理员权限启动（仅授权一次）";
    internal const string AdminHint="通过 Windows 任务计划授权一次，后续启动与开机自启无需反复确认。关闭后清理任务，下次启动恢复标准权限。";
    internal static string AdminStatus(bool elevated,bool ready)=>elevated?
        "已使用管理员权限运行"+(ready?" · 免 UAC 启动已就绪":""):"正在使用标准权限";
    internal ToggleSwitch AdminChoice(Panel host,bool managed,bool enabled,Func<bool,Task> apply,TextBlock state){
        var toggle=GeneralSwitch(managed?AdminTitle:"每次启动申请管理员权限",enabled,_=>{},host,managed?270:180);
        Hint(host,managed?AdminHint:"仅受保护安装版支持一次授权。此版本每次启动均需确认，关闭后下次启动恢复标准权限。");
        bool sync=false;
        toggle.Toggled+=async (_,_)=>{
            if(sync)return;
            bool requested=toggle.IsOn;
            toggle.IsEnabled=false;
            try{
                await apply(requested);
                sync=true;
                if(!App.GalleryMode){
                    toggle.IsOn=app.AlwaysAdmin==true;
                    state.Text=requested && !toggle.IsOn?"未完成授权，仍使用标准权限":AdminStatus(app.Elevated,app.AdminTaskReady);
                }
            }catch(Exception e){
                sync=true;
                toggle.IsOn=!requested;
                state.Text="未完成设置："+e.Message;
            }finally{sync=false;toggle.IsEnabled=true;}
        };
        return toggle;
    }
    void PermissionPage(){
        bool elevated=app.Elevated;
        Header(Page,"运行权限");
        var row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,Margin=new(0,2,0,2)};
        row.Children.Add(new FontIcon{Glyph="\uEA18",FontSize=18});
        var state=new TextBlock{Text=AdminStatus(elevated,app.AdminTaskReady),VerticalAlignment=VerticalAlignment.Center};
        row.Children.Add(state);
        Page.Children.Add(row);
        var once=ControlMetrics.Command(elevated?"已获得管理员权限":"申请管理员权限并重启");once.IsEnabled=!elevated;
        Page.Children.Add(once);
        var note=new TextBlock{TextWrapping=TextWrapping.Wrap,Opacity=.76,FontSize=13,LineHeight=20,
            Text="DSE / DS5 模拟和 USB 超频需要管理员权限。重启会自动保存方案，手柄会短暂重连。"};
        Page.Children.Add(note);
        once.Click+=(_,_)=>{
            if(app.Busy)return;
            app.Busy=true;
            try{if(!app.RequestAdmin(settings:true))note.Text="本次未提升权限，当前连接保持不变。";}
            finally{app.Busy=false;}
        };
        AdminToggle=AdminChoice(Page,app.ProtectedInstall,app.AlwaysAdmin==true,app.SetPermission,state);
        if(app.ProtectedInstall)Hint(Page,"仅适用于本机管理员账户。任务缺失或无法启动时，会再次请求系统确认。");
    }
}
