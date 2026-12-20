using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Linq;
using System.IO;
using System.Threading;
using Microsoft.UI.Xaml;
using Microsoft.UI.Windowing;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;

namespace D2X;
internal static class Program
{
    [STAThread]
    static int Main(string[] args){
        if(args.Length>0 && args[0]==GameBarMonitor.Switch){
#if D2X_CHECKS
            if(args.Length==2)return GameBarMonitor.Run(()=>App.GameBarFixture(args[1]));
#endif
            return args.Length==1?GameBarMonitor.Run():87;
        }
        // The recovery process never displays windows or reads the user's profiles.
        if(args.Length>0 && args[0]=="--filter-guard"){
            if(args.Length!=2 || !int.TryParse(args[1],out int pid) || pid<=0)return 87;
            try{Takeover.Watch(pid);return 0;}
            catch(Exception e){Log.Write("手柄恢复失败："+e.Message);return 1;}
        }
#if !D2X_CHECKS
        // Obsolete test commands must never fall through to live controller startup.
        if(args.Any(arg=>arg is "--smoke" or "--test" or "--device" or "--loopback" or "--gamebar-test" or "--direct-panel-test" or "--gallery-check"))return 87;
#endif
        StartUi();
        return Environment.ExitCode;
    }
    static void StartUi(){
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(_=>{
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            new App();
        });
    }
}

public partial class App : Application
{
    internal static string FileInApp(string name)=>Path.Combine(AppContext.BaseDirectory,name);
    internal static bool GalleryMode {get;}=Environment.GetCommandLineArgs().ElementAtOrDefault(1)=="--gallery";
    static readonly Status Demo=new("DualSense Edge","直连",new Frame(128,128,128,128,0,0,0,0,0,100,false,true,false),Rate:1000);
#if D2X_CHECKS
    internal static bool Testing {get;}=GalleryMode || Environment.GetCommandLineArgs().Contains("--smoke");
#else
    internal static bool Testing=>GalleryMode;
#endif
    Mutex? mutex,legacyGuard;
    EventWaitHandle? updateRequest;
    GameBarMonitor? gameBar;
    bool trayLaunch;
    internal Settings Config=new();
    internal Engine? engine;
    internal Profile Edited=>Config.Profiles[index];
    internal Profile? active;
    // Keep identity independent of the first bound path and list order.
    Profile? manualProfile;
    bool manualRunning;
    internal bool Manual=>manualProfile!=null;
    internal void ClearManual(){manualProfile=null;manualRunning=false;}
    internal void AttachApplication(string path){
        var pinned=manualProfile;
        bool movingLast=pinned!=null && pinned!=Edited && pinned.Includes(path) && !pinned.Global;
        Config.Attach(index,path);
        if(movingLast && pinned!.Detached)ClearManual();
        Reload(index);Change();
    }
    internal void ResetEdited(){
        var original=Edited;
        var replacement=new Profile{LayoutId=original.LayoutId,Exe=original.Exe,AdditionalApps=original.AdditionalApps,Detached=original.Detached,
            Name=original.Name,Mode=original.Mode,WhileRunning=original.WhileRunning,AppTiming=new(original.AppTiming,StringComparer.OrdinalIgnoreCase)};
        Config.Profiles[index]=replacement;
        if(ReferenceEquals(manualProfile,original))manualProfile=replacement;
        Reload(index);Change();
    }
    internal bool AutomaticProfiles=>!Manual && Config.Auto;
    internal void UseProfile(Profile? profile){
        if(profile!=null && !Config.Profiles.Any(p=>ReferenceEquals(p,profile)))return;
        manualProfile=profile;
        manualRunning=false;
        Apply(true);RefreshViews();
        ShowAutoState();
    }
    void ShowAutoState(){
        if(FullVisible)full.heroOrb?.ShowAuto(AutomaticProfiles);
        if(QuickVisible)compact.heroOrb?.ShowAuto(AutomaticProfiles);
    }
    internal void SetAutomaticProfiles(bool enabled){
        ClearManual();
        Config.Auto=enabled;
        Change();ShowAutoState();
    }
    internal bool Paused,Busy,Manage;
    static void SaveManagementPreference(bool value){
        Directory.CreateDirectory(Settings.Folder);
        if(value)File.WriteAllText(Takeover.Preference,"1");
        else File.Delete(Takeover.Preference);
    }
    internal void SetManage(bool value){
        if(!Testing)SaveManagementPreference(value);
        Manage=value;
        Apply(true);RefreshViews();
        if(full.Tab==4)full.BuildEditor();
    }
    internal int index;
    internal Dashboard compact=null!,full=null!;
    internal Window panelWindow=null!;
    readonly Microsoft.UI.Xaml.Controls.Grid panelHost=new(),panelScene=new();
    readonly Microsoft.UI.Xaml.Controls.Canvas panelContent=new();
    internal readonly ThemeSurface SharedSurface=new(){IsHitTestVisible=false};
    bool smallLayout=true;
    Dashboard CurrentPanel=>smallLayout?compact:full;
    internal bool PanelActive=>panelWindow!=null && panelWindow.AppWindow.IsVisible &&
        panelWindow.AppWindow.Presenter is not OverlappedPresenter {State:OverlappedPresenterState.Minimized};
    internal bool QuickVisible=>smallLayout && PanelActive;
    internal bool FullVisible=>!smallLayout && PanelActive;
    void SyncPresentation(){
        bool active=PanelActive;
        compact.SetActivePresentation(active && smallLayout);
        full.SetActivePresentation(active && !smallLayout);
        SharedSurface.SetMotionActive(active);
        if(!active){
            CancelThemeReveal();
            DropPanelRequest();
            fnOrigin=default;
            padPanel=null;
            UpdateLog(false);
        }
        UpdatePadRouting();
        SetTickRate(active);
    }
    void SetTickRate(bool visible){
        if(timer==null)return;
        int ms=visible || WheelOpen || Busy || Expanding?40:250;
        if(timer.Interval.TotalMilliseconds!=ms)timer.Interval=TimeSpan.FromMilliseconds(ms);
    }
    Shell? shell;
    DispatcherQueueTimer? timer;
    bool quitting,dirty,dark,placed;
    internal bool Dark=>dark;
    long nextFocus,nextInfo,saveAt,dismissed=-1000;
    string focused="",conflict="",saveError="";
    internal string Audio="";
    internal string FullscreenPath {get;private set;}="";
    long nextFullscreen;
    Task<string>? fullscreenScan;
    internal async Task<string> RefreshFullscreen(){
        if(Testing)return FullscreenPath;
        var query=fullscreenScan??=Task.Run(FullscreenApp.Find);
        try{
            var path=await query;
            if(!quitting && ReferenceEquals(query,fullscreenScan))FullscreenPath=path;
            return path;
        }catch(Exception ex){
            if(ReferenceEquals(query,fullscreenScan)){FullscreenPath="";Log.Write("全屏检测："+ex.Message);}
            return "";
        }finally{
            if(ReferenceEquals(query,fullscreenScan)){
                fullscreenScan=null;
                nextFullscreen=Environment.TickCount64+800;
            }
        }
    }
    void Observe(string path){
        // Native.Foreground returns an empty path for our own windows.
        if(padPanel!=null && path.Length==0 && focused!="" && (Testing || runningPaths.Contains(focused)))return;
        focused=path;
        if(Settings.IsOverlay(path))return;

        if(path.Length==0)return;
        string name=Path.GetFileName(path);
        if(name.Equals("explorer.exe",StringComparison.OrdinalIgnoreCase) ||
           name.Equals("ShellExperienceHost.exe",StringComparison.OrdinalIgnoreCase) ||
           name.Equals("StartMenuExperienceHost.exe",StringComparison.OrdinalIgnoreCase) ||
           name.Equals("D2X.exe",StringComparison.OrdinalIgnoreCase))return;

        if(!Testing && padPanel==null)RememberForeground();
    }
    string ThemeFile=>Path.Combine(Settings.Folder,"appearance.txt");
    public App(){
        InitializeComponent();
        UnhandledException+=(_,e)=>{Report(e.Exception);};
    }
    static void Report(Exception ex){
        if(GalleryMode && !Environment.GetCommandLineArgs().Contains("--gallery-check"))return;
        if(Testing)File.WriteAllText(FileInApp(GalleryMode?"gallery-error.txt":"smoke-error.txt"),ex.ToString());
        else Log.Write(ex.ToString());
    }
    protected override async void OnLaunched(LaunchActivatedEventArgs args){
        var command=Environment.GetCommandLineArgs();
        string mode=command.Skip(1).FirstOrDefault()??"";
        if(mode=="--gallery"){
            try{await OpenGallery(command.Contains("--gallery-check"));}
            catch(Exception ex){
                if(command.Contains("--gallery-check"))File.WriteAllText(FileInApp("gallery-error.txt"),ex.ToString());
                else Shell.MessageBox(0,ex.Message,"D2X Gallery",16);
                Environment.ExitCode=1;Exit();
            }
            return;
        }
        bool restart=mode=="--restart-admin";
        trayLaunch=mode=="--tray" || restart && command.Contains("--tray");
        try{
            if(mode=="--install-sony"){
                if(!VirtualSense.Elevated){Shell.MessageBox(0,"安装驱动需要管理员权限。","D2X",48);Exit();return;}
                if(Shell.MessageBox(0,"安装 HIDMaestro 2.4.2 的虚拟手柄驱动和本机受信任签名证书？此操作会更改 Windows 驱动和证书存储，仅 DSE / DS5 需要。","确认安装驱动",0x134)==6){
                    using var ctx=new HIDMaestro.HMContext();
                    ctx.InstallDriver();
                    Shell.MessageBox(0,"驱动已安装。使用 DSE 或 DS5 时，请在软件设置 → 通用中申请管理员权限。","D2X",64);
                }
                Exit();return;
            }
#if D2X_CHECKS
            if(mode is "--test" or "--device" or "--loopback" or "--gamebar-test" or "--direct-panel-test"){
                Environment.ExitCode=Tests.Run(mode);Exit();return;
            }
#endif
            if(!Testing){
                if(restart)AwaitPrevious(command);
                mutex=new Mutex(true,@"Local\D2X.Desktop",out bool owner);
                // The 0.x program must not acquire the same hardware during migration or mapping.
                legacyGuard=new Mutex(false,@"Local\ControllerHelper.Desktop",out bool previousFree);
                if(!owner || !previousFree){
                    if(!trayLaunch)Shell.MessageBox(0,"已有 D2X 或旧版在运行，请先从托盘退出。","D2X",64);
                    Environment.ExitCode=32;Exit();return;
                }
                if(Installed && !File.Exists(FileInApp("portable.flag")))
                    Settings.ImportPrevious(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ControllerHelper"),Settings.Folder);
                LoadGeneral();
                trayLaunch=StartInTray(mode,General.Silent,trayLaunch);
                Paused=(trayLaunch || restart) && command.Contains("--paused");
                try{if(File.Exists(PermissionFile))AlwaysAdmin=ParsePermission(File.ReadAllText(PermissionFile));}
                catch(IOException e){Log.Write(e.Message);}
                bool setup=trayLaunch && command.Contains("--setup-start");
                bool elevated=VirtualSense.Elevated;
                permissionPending=setup && AlwaysAdmin==true && !elevated;
                if(AutoRequest(AlwaysAdmin,elevated,setup) && RequestAdmin(trayLaunch))return;
                if(!Takeover.Recover())throw new IOException("无法恢复手柄，请关闭 HidHide 配置器后重试。");
                Manage=File.Exists(Takeover.Preference);
                Config=Settings.Load(Settings.FileName);
                LoadTriggers();
                StartUpdates();
                engine=new();
            }
            CreatePanelWindow();
            dark=RequestedTheme==ApplicationTheme.Dark;
            if(!Testing && File.Exists(ThemeFile))dark=File.ReadAllText(ThemeFile)=="dark";
            LoadAppearance();
            SetTheme(dark,false);
            Reload(0);
            UpdatePadRouting();
#if D2X_CHECKS
            if(Testing){
                if(command.Contains("--perf-check")){await MeasureResources();Quit();return;}
                shell=new(Handle(panelWindow),_=>{});
                RegisterShortcuts();
                await Smoke();Quit();return;
            }
#endif
            Log.Write("D2X "+DebugReport.Version+" 启动，管理员="+VirtualSense.Elevated);
            shell=new(Handle(panelWindow),id=>panelWindow.DispatcherQueue.TryEnqueue(()=>TrayAction(id)));
            shell.Scrolled=(delta,position)=>panelWindow.DispatcherQueue.TryEnqueue(()=>OnTrayScroll(delta,position));
            RegisterShortcuts();
            timer=panelWindow.DispatcherQueue.CreateTimer();
            timer.Interval=TimeSpan.FromMilliseconds(40);
            timer.Tick+=(_,_)=>Tick();
            timer.Start();
            Observe(Native.Foreground());
            if(restart && command.Contains("--permissions")){full.Navigate(7);ShowFull();}
            else if(!trayLaunch || !shell.HasTray)ShowQuick();
            Tick();
            updateRequest=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\D2X.Update."+Environment.ProcessId);
            Log.Write("面板初始化完成，后台启动 Game Bar 监听");
            gameBar=new GameBarMonitor(BarChanged,Log.Write);
        }catch(Exception ex){
            Report(ex);
            if(!Testing && !trayLaunch)Shell.MessageBox(0,ex.Message,"D2X",16);
            Quit();Environment.ExitCode=1;
        }
    }
    internal static nint Handle(Window w)=>WinRT.Interop.WindowNative.GetWindowHandle(w);
    void CreatePanelWindow(){
        var host=panelWindow=new Window{Title="D2X",Content=panelHost};
        compact=new Dashboard(this,host,false);
        full=new Dashboard(this,host,true){Visibility=Visibility.Collapsed};
        host.SystemBackdrop=panelBackdrop;
        SharedSurface.Photo.Connect(host);
        panelHost.Children.Add(panelScene);
        panelScene.Children.Add(SharedSurface);
        panelScene.Children.Add(panelContent);
        panelContent.Children.Add(compact);
        panelContent.Children.Add(full);
        panelHost.SizeChanged+=(_,_)=>{CancelThemeReveal();LayoutPanels();};
        var app=host.AppWindow;
        if(Offscreen)app.IsShownInSwitchers=false;
        app.SetIcon(Shell.Icon);
        var presenter=(OverlappedPresenter)app.Presenter;
        presenter.SetBorderAndTitleBar(true,false);
        full.ConnectCaption(presenter);
        TrackPanel(host);
        host.Activated+=(_,e)=>{
            if(!Testing && !quitting && smallLayout && e.WindowActivationState==WindowActivationState.Deactivated &&
               !Busy && requestedPanel!=compact && !returningFocus && !capturingQuick && !Expanding &&
               !presenter.IsAlwaysOnTop && app.IsVisible && !compact.Profiles.IsDropDownOpen){
                dismissed=Environment.TickCount64;
                HideQuick();
            }
        };
        app.Closing+=(_,e)=>{
            if(quitting)return;
            e.Cancel=true;
            host.DispatcherQueue.TryEnqueue(()=>{
                if(quitting || Busy || !app.IsVisible)return;
                if(smallLayout)HideQuick();else DismissFull();
            });
        };
    }
    void TrayAction(int id){
        if(id>=100){
            // RegisterHotKey consumes these combinations before XAML sees KeyDown.
            int slot=id-100;
            if(CurrentPanel.ShortcutEditor is Dashboard.ChordDialog {Recording:true,ReceiveKeyboard:{} receive}){
                if(Shell.FocusTarget.Capture().Window==Handle(panelWindow) && Shortcut.IsGlobal(slot))
                    receive(General.Bindings[slot]);
                return;
            }
            RunShortcut(slot,false);return;
        }
        if(Busy && id!=3)return;
        switch(id){
            case 0:
                if(QuickVisible)HideQuick();
                else if(Environment.TickCount64-dismissed>300)ShowQuick();
                break;
            case 1:ShowQuick();break;
            case 2:ShowFull();break;
            case 3:TogglePause();break;
            case 4:Quit();break;


        }
    }


    internal void ShowQuick(){
        if(Busy)return;
        RememberForeground();

        ShowLayout(true);
        OfferPermission(compact);
    }
    internal void HideQuick(){
        if(!smallLayout)return;
        CancelThemeReveal();FinishExpansion();
        fnOrigin=default;
        compact.ResetShade();
        if(shell is {HasTray:false})ShowFull();
        else{compact.CloseBindings();panelWindow.AppWindow.Hide();SyncPresentation();}
    }
    internal void DismissFull(){
        if(Busy || quitting)return;
        CancelThemeReveal();FinishExpansion();
        full.ResetWorkspace();
        if(shell is {HasTray:true})panelWindow.AppWindow.Hide();
        else if(panelWindow.AppWindow.Presenter is OverlappedPresenter presenter)presenter.Minimize();
        SyncPresentation();
    }
    internal void ShowFull(){
        if(Busy)return;
        RememberForeground();
        ShowLayout(false);
        OfferPermission(full);
    }
    internal readonly InputEvents Events=new();
    bool logging;
    internal ButtonPairs? buttonPairs;
    void ObservePanels(bool log,bool hero){
        if(log==logging && hero==(buttonPairs!=null))return;
        if(hero)buttonPairs??=new(Events);
        else buttonPairs=null;
        if(engine!=null){
            engine.Pad.Pairs=buttonPairs;
            engine.ObserveInput=log?Events.Push:null;
        }
    }
    void UpdateLog(bool visible){
        bool hero=!Paused && visible && full.LiveCard.Visibility==Visibility.Visible;
        ObservePanels(visible,hero);
        if(logging!=visible){
            logging=visible;
            if(!visible){
                Events.Clear(true);
                if(full.Journal is {Displayed:>0} journal)journal.ResetView();
            }
        }
        if(visible){
            if(full.Tab==Dashboard.JournalPage)full.Journal?.Drain();
            else Events.Drain();
        }
    }

    internal void Quit(){
        if(quitting)return;
        CancelThemeReveal();FinishExpansion();
        quitting=true;
        morph?.Dispose();morph=null;
        compact?.SetActivePresentation(false);full?.SetActivePresentation(false);SharedSurface.SetMotionActive(false);
        pendingBlur?.Cancel();
        updateJob?.Cancel();
        updateRequest?.Dispose();updateRequest=null;
        SaveAppearance();
        gameBar?.Dispose();
        timer?.Stop();shell?.Dispose();engine?.Dispose();
        if(dirty)Save();
        toastTimer?.Stop();toastMotion?.Stop();routeToast?.Dispose();routeToast=null;
        wheelWindow?.Close();panelWindow?.Close();
        if(!Testing && mutex!=null)Log.Write("D2X 退出");
        legacyGuard?.Dispose();mutex?.Dispose();Exit();
    }
    internal void SetTheme(bool value,bool save=true){
        dark=value;
        var color=value?Windows.UI.Color.FromArgb(255,32,32,32):Windows.UI.Color.FromArgb(255,243,243,243);
        panelBackdrop.Update(color);
        panelScene.Background=panelHost.Background=new SolidColorBrush(color);
        foreach(var view in new[]{compact,full}){
            view.RequestedTheme=value?ElementTheme.Dark:ElementTheme.Light;

            view.ThemeGlyph.Glyph=value?"\uE706":"\uE708";

        }
        wheelView?.ApplyTheme(value);
        ApplyAppearance(save);
        if(save && full.Tab==5)full.BuildEditor();
        if(save && !Testing)try{
            Directory.CreateDirectory(Settings.Folder);
            File.WriteAllText(ThemeFile+".tmp",value?"dark":"light");
            File.Move(ThemeFile+".tmp",ThemeFile,true);
        }catch(Exception e){Log.Write(e.Message);Shell.MessageBox(Handle(panelWindow),"无法保存主题。"+e.Message,"D2X",48);}
    }
    internal void Reload(int i){
        index=i;
        RefreshLabels();
        Select(i);
    }
    void RefreshLabels(){
        var labels=Config.Profiles.Select(p=>p.Title).ToArray();
        compact.LoadProfiles(labels);full.LoadProfiles(labels);
    }
    internal void RenameProfile(string name,Profile? target=null){
        target??=Edited;
        name=name.Trim();
        if(target.Name==name || !Config.Profiles.Exists(p=>ReferenceEquals(p,target)))return;
        if(name.Length>Profile.MaxNameLength || name.Any(char.IsControl))throw new ArgumentException("方案名称无效");
        target.Name=name;
        RefreshLabels();
        RefreshViews();
        // A display-only edit must not restart the output or rebuild the editor.
        QueueSave();
    }
    internal void Select(int i){
        if(i<0 || i>=Config.Profiles.Count)return;
        index=i;
        RefreshViews();
        if(!FullVisible || full.Tab!=Dashboard.OverviewPage || full.EditorPending)full.BuildEditor();
    }
    internal void TogglePause(){
        Paused=!Paused;Apply(true);RefreshViews();
    }
    internal void Mode(OutputMode mode,Profile? owner=null){
        var profile=owner??Edited;
        RememberMode(profile,mode);
        profile.Mode=mode;Change();
        if(!ReferenceEquals(profile,Edited))return;
        if(mode==OutputMode.Keyboard && full.Tab!=Dashboard.OverviewPage)full.Navigate(0);
        else if(full.Tab is 0 or 1 or Dashboard.OutputPage)full.BuildEditor();
    }
    internal void RefreshViews(){compact.Sync();full.Sync();}
    internal string SaveStatus {get;private set;}="自动保存";
    void QueueSave(){
        dirty=true;saveAt=Environment.TickCount64+350;SaveStatus="正在保存…";
    }
    internal void Change(){
        if(GalleryMode)return;
        QueueSave();Apply(true);RefreshViews();
    }
    void Save(){
        try{
            if(!Testing)Config.Save(Settings.FileName);
            dirty=false;saveError="";SaveStatus="已保存";
        }catch(Exception e){SaveStatus="未保存";saveError="保存失败 · "+e.Message;saveAt=Environment.TickCount64+3000;}
    }
    void BarChanged(bool redirected){
        if(engine!=null)engine.InputRedirected=redirected;
        Interlocked.Exchange(ref nextFocus,0);
    }
    Profile ResolveProfile(Func<string,bool> running){
        if(manualProfile is {} pinned){
            if(!Config.Profiles.Any(p=>ReferenceEquals(p,pinned)))ClearManual();
            else if(pinned.Global)return pinned;
            else if(pinned.Includes(focused) || pinned.Apps.Any(running)){
                manualRunning=true;
                return pinned;
            }else if(!manualRunning)return pinned;
            else ClearManual();
        }
        return Config.Resolve(focused,active,running);
    }
    void Apply(bool force=false){
        bool manual=Manual;
        var p=ResolveProfile(runningPaths.Contains);
        if(manual!=Manual)force=true;
        if(!force && p==active)return;
        if(engine!=null){
            UpdatePadRouting();
            var desired=p.Effective(Manage,Paused,Triggers) with{ModeLighting=!Paused};
            if(!Paused && ReferenceEquals(p,wheelTarget))engine.Rumble.SetPreview(desired,wheelLevel);
            engine.Desired=desired;
        }
        var previous=active;
        active=p;
        if(Paused || dismissedAdmin!=p.Mode)dismissedAdmin=null;
        if(previous!=null && !ReferenceEquals(p,previous)){
            int direction=Config.Profiles.FindIndex(item=>ReferenceEquals(item,p))-
                Config.Profiles.FindIndex(item=>ReferenceEquals(item,previous));
            if(FullVisible && full.Tab==Dashboard.OverviewPage)full.SchemeFeedback(direction,previous.Mode==p.Mode);
            if(QuickVisible)compact.SchemeFeedback(direction,previous.Mode==p.Mode);
        }
        if(manual!=Manual)RefreshViews();
    }
    HashSet<string> runningPaths=new(StringComparer.OrdinalIgnoreCase);
    long nextSnapshot;
    bool scanning;
    internal static HashSet<string> Snapshot(string[] paths){
        var live=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if(paths.Length==0)return live;
        var wanted=new HashSet<string>(paths,StringComparer.OrdinalIgnoreCase);
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var path in paths)names.Add(Path.GetFileName(path));
        var lookup=names.GetAlternateLookup<ReadOnlySpan<char>>();
        ProcessCatalog.Any((pid,name)=>{
            if(!lookup.Contains(name))return false;
            var image=Native.ImagePath(pid);
            if(wanted.Contains(image))live.Add(image);
            return live.Count==wanted.Count;
        });
        return live;
    }
    async Task RefreshRunning(){
        if(Testing || scanning || quitting)return;
        scanning=true;
        try{
            if(!Config.Profiles.Exists(static p=>p.Exe.Length!=0 || p.AdditionalApps.Length!=0)){
                if(runningPaths.Count!=0){runningPaths.Clear();Apply();}
                return;
            }
            var paths=Config.Profiles.SelectMany(p=>p.Apps).ToArray();
            var snapshot=await Task.Run(()=>Snapshot(paths));
            if(quitting)return;
            runningPaths=snapshot;
            Apply();
        }catch(Exception ex){Log.Write("应用状态检测："+ex.Message);}
        finally{scanning=false;nextSnapshot=Environment.TickCount64+1200;}
    }
    static bool MappingToolRunning()=>ProcessCatalog.Any(static (_,name)=>
        name.Equals("DSX.exe",StringComparison.OrdinalIgnoreCase) ||
        name.Equals("DS4Windows.exe",StringComparison.OrdinalIgnoreCase));
    bool infoQuerying;
    async void RefreshDiagnosticsAsync(bool xbox,bool needAudio){
        if(infoQuerying)return;
        infoQuerying=true;
        try{
            var (nextConflict,nextAudio)=await System.Threading.Tasks.Task.Run(()=>{
                int count=Native.Count();
                string c=count>(xbox?1:0)?"有其他 XInput 手柄，请留意玩家顺序。":
                    MappingToolRunning()?"其他映射软件正在运行，可能出现重复输入。":"";
                string? a=null;
                if(needAudio){
                    try{a=$"XInput 在线设备    {count} / 4\n手柄音频    {AudioScope.Describe()}";}
                    catch{a="无法读取音频设备";}
                }
                return (c,a);
            });
            conflict=nextConflict;
            if(nextAudio!=null)Audio=nextAudio;
        }catch(Exception e){if(!Testing)Log.Write(e.Message);}
        finally{infoQuerying=false;}
    }
    internal void RefreshInfo()=>nextInfo=0;
    (string Model,bool? Bluetooth,bool Released,OutputMode Mode,bool Managed,bool Paused,OutputMode? Requested,bool Warn)? lastReport;
    string? taskbarState;
    long taskbarRetryAt;
    internal static string IconState(Status s,bool paused)=>ProtocolTheme.TrayIconName(s,paused);
    (string Model,bool Released,bool Connected,OutputMode Mode,bool Paused,string Note)? lastIcon;
    long nextIconCheck;
    void RefreshIcons(Status s){
        var key=(s.Model,s.Released,s.Raw!=null,s.Mode,Paused,s.Note);
        long now=Environment.TickCount64;
        if(key==lastIcon && now<nextIconCheck)return;
        lastIcon=key;nextIconCheck=now+2000;
        string trayState=IconState(s,Paused);
        shell?.SetTrayIcon(trayState);
        shell?.Tip("D2X · "+(Paused?"已暂停":s.Note));
        if(shell?.TrayState!=trayState || taskbarState==trayState || Environment.TickCount64<taskbarRetryAt)return;
        try{
            panelWindow.AppWindow.SetIcon(Shell.TrayPath(trayState));
            taskbarState=trayState;
        }catch(Exception e){
            taskbarRetryAt=Environment.TickCount64+5000;
            if(!Testing)Log.Write("任务栏图标加载失败 "+e.Message);
        }
    }
    string PanelAlert(Status status)=>saveError!=""?saveError:status.Warning!=""?status.Warning:status.Released?"":conflict;
    internal void Tick(){
        if(!Busy && updateRequest?.WaitOne(0)==true){
            updateRequest.Reset();
            if(autoHandoff){
                Observe(Native.Foreground());Apply();
                if(!Automatic || !Idle()){Log.Write("操作已恢复，取消自动更新");return;}
            }
            if(dirty)Save();
            if(dirty){Log.Write("未能保存配置，取消更新");return;}
            if(Paused && EventWaitHandle.TryOpenExisting(@"Local\D2X.Paused."+Environment.ProcessId,out var ack))
                using(ack)ack.Set();
            Quit();
            return;
        }
        long now=Environment.TickCount64;
        bool visible=PanelActive;
        if(visible!=CurrentPanel.Presenting)SyncPresentation();else SetTickRate(visible);
        if(themeDue>0 && now>=themeDue)SaveAppearance();
        if(dirty && now>=saveAt)Save();
        bool opening=engine!=null && engine.GuideUntil>now;
        if(now>=Interlocked.Read(ref nextFocus) || opening || engine?.GameBarFocused==true){
            bool due=now>=Interlocked.Read(ref nextFocus);
            if(due)Interlocked.Exchange(ref nextFocus,now+220);
            string before=focused;
            if(!Testing){
                string path=Native.Foreground();
                bool overlay=Settings.IsOverlay(path);
                if(engine!=null)engine.OverlayForeground=overlay;
                bool bar=overlay || engine?.InputRedirected==true;
                // The shell can briefly take foreground while the overlay opens.
                Observe(bar || (opening && (path=="" || Path.GetFileName(path).Equals("ShellExperienceHost.exe",StringComparison.OrdinalIgnoreCase)))?"GameBar.exe":path);
            }
            if(!Testing && before!=focused && focused!="")runningPaths.Add(focused);
            if(now>=nextSnapshot || before!=focused)_=RefreshRunning();
            if(due || before!=focused)Apply();
        }
        var s=engine?.Current??(Testing?Demo:new Status());
        if(dismissedAdmin!=null)AdminNotice(s);
        CheckPanelRequest();
        CheckWheel(now,s);
        visible=CurrentPanel.Presenting;
        bool quick=visible && smallLayout,advanced=visible && !smallLayout;
        if(visible && !Expanding && fullscreenScan==null && now>=nextFullscreen && (quick || full.Tab is Dashboard.OutputPage or Dashboard.OverviewPage))_=RefreshFullscreen();
        if(visible && !Expanding && now>=nextInfo){
            if(!Testing)_=RefreshPalette();
            nextInfo=now+3000;
            if(!Testing){
                if(engine!=null)engine.UseGameBarShortcut=GuideSwitch.SystemEnabled()==false;
                if(visible){
                    bool diagTab=advanced && full.Tab==4;
                    if(diagTab)full.RefreshComponents();
                    RefreshDiagnosticsAsync(s.Xbox,diagTab);
                }
            }
        }
        if(!Testing){
            var current=(s.Model,s.Raw?.BT,s.Released,s.Mode,s.Managed,Paused,active?.Mode,s.Warning.Length>0);
            if(current!=lastReport){
                lastReport=current;
                Log.Write($"设备={s.Model} 连接={(s.Raw==null?"无":s.Raw.Value.BT?"蓝牙":"USB")} 方案={active?.Mode} 输出={(s.Released?"直连":s.Mode==OutputMode.Direct?"未就绪":s.Mode.ToString())} 接管={s.Managed} 暂停={Paused} {s.Warning}");
            }
        }
        RefreshIcons(s);
        if(!Expanding)UpdateLog(advanced && full.Tab is Dashboard.OverviewPage or Dashboard.JournalPage);
        if(!Testing)ScheduleUpdates(now);
        if(!visible)return;
        // Leave input buffered until the first tick after the transition.
        if(Expanding){if(Testing)skippedPanelTicks++;return;}
        string alert=PanelAlert(s);
        int[] order=Array.Empty<int>();
        int presses=engine?.Pad.TakePresses(out order)??0;
        if(quick)compact.Render(s,alert,presses,order);
        if(advanced)full.Render(s,alert,presses,order);

    }
}