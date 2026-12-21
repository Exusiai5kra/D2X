using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace D2X;

public partial class App
{
    static string OptionsFile=>UpdateLogic.OptionsFile;
    internal UpdateOptions Updates {get;private set;}=new();
    internal bool Automatic=>Updates.Automatic;
    internal bool Updating {get;private set;}
    internal string UpdateStatus {get;private set;}="尚未检查";
    internal Release? Available {get;private set;}
    internal string? AvailableVersionText {get;private set;}
    CancellationTokenSource? updateJob;
    UpdateRound? round;
    long checkDue=long.MaxValue,quietSince;
    const long Interval=UpdateLogic.Interval;
    bool pendingAuto,autoHandoff;
    static string DaemonExecutablePath=>Path.Combine(AppContext.BaseDirectory,"D2X.exe");
    static bool Installed=>GeneralStorage.IsInstalled(DaemonExecutablePath);
    void StartUpdates(){
        if(DaemonConnected || !Installed)return;
        Release.Cleanup();
        try{if(File.Exists(OptionsFile))Updates=UpdateOptions.Parse(File.ReadAllText(OptionsFile));}
        catch(Exception e){Updates=new(false);Log.Write("更新偏好："+e.GetType().Name);}
        checkDue=NextCheck(Environment.TickCount64,Updates,true);
    }
    internal static long NextCheck(long now,UpdateOptions prefs,bool start)=>
        UpdateLogic.NextCheck(now,prefs,start);
    internal static long RetryCheck(long now,UpdateOptions prefs,Exception error)=>
        UpdateLogic.RetryCheck(now,prefs,error);
    internal void SetUpdates(UpdateOptions value){
        if(DaemonConnected){
            daemon!.SetUpdates(value);
            Updates=value;
            return;
        }
        if(!Testing){
            if(!Installed)throw new InvalidOperationException();
            Directory.CreateDirectory(Settings.Folder);
            File.WriteAllText(OptionsFile+".tmp",JsonSerializer.Serialize(value));
            File.Move(OptionsFile+".tmp",OptionsFile,true);
        }
        bool channel=value.Preview!=Updates.Preview;
        Updates=value;
        pendingAuto=false;
        checkDue=NextCheck(Environment.TickCount64,value,false);
        if(channel){
            Available=null;AvailableVersionText=null;round=null;
            UpdateStatus="渠道已切换，点「检查更新」获取版本";
        }else if(Available!=null)UpdateStatus="发现 "+Available.Version;
        var previous=updateJob;
        updateJob=null; // Ignore completion of a request from the previous settings.
        previous?.Cancel();
    }
    internal static bool SafeToRestart(bool visible,bool busy,bool hasApp,bool connected,bool paused,bool direct)=>
        UpdateLogic.SafeToRestart(visible,busy,hasApp,connected,paused,direct);
    bool Idle()=>SafeToRestart(QuickVisible || FullVisible,
        Busy || dirty || quitting || permissionPending,
        active?.Global!=true,engine?.Current.Raw!=null,Paused,engine?.Current.Released==true);
    void ScheduleUpdates(long now){
        if(DaemonConnected || Updating || quitting)return;
        if(now>=checkDue){_=RunUpdate(false,true);return;}
        if(!Automatic || !pendingAuto)return;
        if(!Idle()){quietSince=0;return;}
        if(quietSince==0)quietSince=now;
        if(now-quietSince>=30000)_=RunUpdate(true,true);
    }
    internal async Task RunUpdate(bool install,bool background=false){
        if(DaemonConnected){
            await daemon!.RunUpdateAsync(install);
            return;
        }
        if(Testing || Updating || quitting || (background && install && !Automatic))return;
        Updating=true;pendingAuto=false;quietSince=0;
        using var job=updateJob=new CancellationTokenSource(install?TimeSpan.FromMinutes(5):TimeSpan.FromSeconds(15));
        checkDue=NextCheck(Environment.TickCount64,Updates,false);
        string? path=null;
        try{
            if(!install){
                UpdateStatus="正在检查…";full?.RefreshUpdate();
                Available=null;AvailableVersionText=null;
                round=new(Release.Client);
                var latest=await Release.Check(round,Updates.Preview,job.Token);
                job.Token.ThrowIfCancellationRequested();
                Available=latest;
                AvailableVersionText=latest?.Version.ToString();
                if(Available==null){UpdateStatus="已是最新版本";return;}
                pendingAuto=background && Automatic;
                UpdateStatus="发现 "+Available.Version+(pendingAuto?"，等待空闲":"");
                if(background)shell?.Notify(UpdateStatus+"。打开「关于」查看。");
                return;
            }
            if(Available is not Release release || !Installed){UpdateStatus="请从发布页下载安装包";return;}
            UpdateStatus="正在下载并校验…";full?.RefreshUpdate();
            var download=round??throw new InvalidOperationException();
            path=await release.Download(download,job.Token);
            using var guard=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            var digest=await SHA256.HashDataAsync(guard,job.Token);
            if(!Convert.ToHexString(digest).Equals(release.Hash,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
            job.Token.ThrowIfCancellationRequested();
            if(quitting)return;
            if(background && (!Automatic || !Idle())){
                Available=null;AvailableVersionText=null;
                UpdateStatus="已恢复使用，暂停安装。下次检查时再试。";return;
            }
            if(!background && Busy){Available=null;AvailableVersionText=null;UpdateStatus="请先关闭对话框，再重新检查";return;}
            Available=null;AvailableVersionText=null;autoHandoff=background;
            UpdateStatus="正在安装…";full?.RefreshUpdate();
            using var setup=Process.Start(Release.SetupStart(path,ProtectedInstall))!;
            guard.Dispose();
            await setup.WaitForExitAsync();
            UpdateStatus="本次安装未完成，请查看安装日志";
        }catch(Exception e){
            if(quitting || !ReferenceEquals(job,updateJob))return;
            Available=null;AvailableVersionText=null;round=null;
            checkDue=RetryCheck(Environment.TickCount64,Updates,e);
            UpdateStatus=e switch{
                InvalidDataException=>"更新包校验失败，未安装",
                OperationCanceledException=>Automatic?"更新请求超时，6 小时后重新检查。":"更新请求超时，请手动重新检查。",
                InvalidOperationException when e.Message=="request limit"=>"已达到 3 次请求上限，已停止。",
                _=>"更新失败，请稍后重试或查看发布页"};
            if(!quitting)Log.Write("更新："+e.GetType().Name);
            if(!quitting && (background || e is OperationCanceledException))shell?.Notify(UpdateStatus);
        }finally{
            if(path!=null)try{File.Delete(path);}catch(Exception){}
            updateJob=null;Updating=false;autoHandoff=false;
            if(!quitting)full?.RefreshUpdate();
        }
    }
}

public sealed partial class Dashboard
{
    internal Button? CheckUpdate,InstallUpdate;
    internal ToggleSwitch? AutoUpdate;
    internal PageComboBox? UpdateChannel;
    TextBlock? updateText;
    internal void RefreshUpdate(){
        if(CheckUpdate==null || updateText==null || InstallUpdate==null)return;
        CheckUpdate.IsEnabled=!app.Updating;
        InstallUpdate.Visibility=app.Available!=null || !string.IsNullOrEmpty(app.AvailableVersionText)?Visibility.Visible:Visibility.Collapsed;
        InstallUpdate.IsEnabled=!app.Updating;
        updateText.Text=app.UpdateStatus;
    }
    void AddChannelSelector(Panel host,int expectedTab,int labelWidth,bool alignRight,Action? onChanged=null){
        var channel=UpdateChannel=new PageComboBox{ItemsSource=new[]{"正式版","预览版（含正式版）"},SelectedIndex=app.Updates.Preview?1:0,MinWidth=175,
            HorizontalAlignment=alignRight?HorizontalAlignment.Right:HorizontalAlignment.Left};
        Row(host,"更新渠道",labelWidth,channel);
        var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap,Opacity=.8,Visibility=Visibility.Collapsed};
        host.Children.Add(feedback);
        bool restoring=false;
        channel.SelectionChanged+=(_,_)=>{
            if(restoring || channel.SelectedIndex<0 || Tab!=expectedTab)return;
            bool preview=channel.SelectedIndex==1;
            if(preview==app.Updates.Preview)return;
            try{app.SetUpdates(app.Updates with{Preview=preview});feedback.Visibility=Visibility.Collapsed;onChanged?.Invoke();}
            catch{
                restoring=true;channel.SelectedIndex=app.Updates.Preview?1:0;restoring=false;
                feedback.Text="无法保存，请使用已安装的版本。";feedback.Visibility=Visibility.Visible;
            }
        };
    }
    void UpdateControls(){
        var group=SupportGroup("版本与更新 · "+DebugReport.Version,"\uE895");
        CheckUpdate=ControlMetrics.Command("检查更新");
        bool protectedSetup=app.ProtectedInstall && !App.Testing;
        InstallUpdate=ControlMetrics.Command(protectedSetup?"安装受保护更新":"更新并重启");
        CheckUpdate.Click+=async (_,_)=>await app.RunUpdate(false);
        InstallUpdate.Click+=async (_,_)=>{
            bool install=false;
            await Guard(async ()=>{install=protectedSetup?
                await Confirm("安装受保护更新","更新需要管理员权限。安装时会退出 D2X，完成后请从开始菜单重新打开。现在更新？"):
                await Confirm("更新并重启","安装时会短暂断开手柄并重启到托盘。现在更新？");});
            if(install && !App.Testing)await app.RunUpdate(true);
        };
        updateText=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=13,Opacity=.8};
        group.Children.Add(updateText);
        group.Children.Add(new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,Children={
            CheckUpdate,InstallUpdate,ProjectLink("发布记录",Release.Latest)}});
        GeneralSwitch("启动时检查更新",app.Updates.Startup,v=>app.SetUpdates(app.Updates with{Startup=v}),group,140);
        AutoUpdate=GeneralSwitch(protectedSetup?"定期检查更新":"自动更新",app.Automatic,v=>app.SetUpdates(app.Updates with{Automatic=v}),group,140);
        AddChannelSelector(group,6,140,true,RefreshUpdate);
        Hint(group,app.ProtectedInstall && !App.Testing?
            "受保护安装版可自动检查更新。请手动确认安装，新版本仍安装到 Program Files。":
            "自动更新每 12 小时检查一次，仅在面板收起且未运行游戏方案时静默安装。");
        RefreshUpdate();
    }
}
