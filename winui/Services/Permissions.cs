using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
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

    internal void SetPermission(bool value){
        if(DaemonConnected){
            daemon!.SetPermission(value);
            AlwaysAdmin=value;
            permissionPending=false;
            return;
        }
        if(!Testing)PermissionsLogic.Save(value);
        AlwaysAdmin=value;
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
                Shell.MessageBox(Handle(panelWindow),e.Message,"启动权限",48);
            }finally{
                Busy=false;
                if(!quitting && other!=null)other.IsEnabled=true;
            }
        });
    }
}

public sealed partial class Dashboard
{
    void PermissionPage(){
        bool elevated=app.Elevated;
        Header(Page,"运行权限");
        var row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,Margin=new(0,2,0,2)};
        row.Children.Add(new FontIcon{Glyph="\uEA18",FontSize=18});
        row.Children.Add(new TextBlock{Text=elevated?"已使用管理员权限运行":"正在使用标准权限",VerticalAlignment=VerticalAlignment.Center});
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
        AdminToggle=GeneralSwitch("每次启动申请管理员权限",app.AlwaysAdmin==true,app.SetPermission);
        Hint(Page,"下次启动生效；关闭后恢复标准权限运行。");
    }
}
