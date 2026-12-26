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
#if D2X_CHECKS
        if(args.Length>0 && args[0]==GameBarMonitor.Switch){
            if(args.Length==2)return GameBarMonitor.Run(()=>App.GameBarFixture(args[1]));
            return args.Length==1?GameBarMonitor.Run():87;
        }
        // The recovery process never displays windows or reads the user's profiles.
        if(args.Length>0 && args[0]=="--filter-guard"){
            if(args.Length!=2 || !int.TryParse(args[1],out int pid) || pid<=0)return 87;
            try{Takeover.Watch(pid);return 0;}
            catch(Exception e){Log.Write("手柄恢复失败："+e.Message);return 1;}
        }
#else
        // Obsolete test commands and daemon-only child switches must never fall through in Release.
        if(args.Any(arg=>arg is "--gamebar-monitor" or "--filter-guard" or "--smoke" or "--test" or "--device" or "--loopback" or "--gamebar-test" or "--direct-panel-test" or "--gallery-check"))return 87;
#endif
        Task<PipeDaemonClient>? preconnect=null;
        string first=args.Length>0?args[0]:"";
        if(!App.Testing && first is not "--install-sony" and not "--test" and not "--device" and not "--loopback" and not "--gamebar-test" and not "--direct-panel-test"){
            for(int i=0;i<args.Length;i++){
                if(args[i]=="--daemon-pid"){
                    if(i+1<args.Length && int.TryParse(args[i+1],out int daemonPid) && daemonPid>0)
                        preconnect=PipeDaemonClient.BeginPreconnect(daemonPid);
                    break;
                }
            }
        }
        StartUi(preconnect);
        return Environment.ExitCode;
    }
    static void StartUi(Task<PipeDaemonClient>? preconnect=null){
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(_=>{
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            new App(preconnect);
        });
    }
}

public partial class App : Application
{
    internal static void TrySetShownInSwitchers(AppWindow window,bool shown){
        try{window.IsShownInSwitchers=shown;}
        catch(Exception ex) when(ex is NotImplementedException or System.Runtime.InteropServices.COMException){}
    }
    internal static string FileInApp(string name)=>Path.Combine(AppContext.BaseDirectory,name);
    internal static bool GalleryMode {get;}=Environment.GetCommandLineArgs().ElementAtOrDefault(1)=="--gallery";
    static readonly Status Demo=new("DualSense Edge","直连",new Frame(128,128,128,128,0,0,0,0,0,100,false,true,false),Rate:1000);
#if D2X_CHECKS
    internal static bool Testing {get;}=GalleryMode || Environment.GetCommandLineArgs().Contains("--smoke");
#else
    internal static bool Testing=>GalleryMode;
#endif
#pragma warning disable CS0649
    Mutex? mutex,legacyGuard;
    EventWaitHandle? updateRequest;
    GameBarMonitor? gameBar;
#pragma warning restore CS0649
    internal IDaemonClient? daemon;
    internal bool DaemonConnected=>daemon is {IsConnected:true};
    bool daemonElevated,daemonInstalled,daemonHasTray,daemonManual,daemonGameBarFocused;
    Status daemonStatus=new();
    int daemonPresses;
    int[] daemonOrder=Array.Empty<int>();
    long idleExitAt;
    bool idleClosing;
    internal bool Elevated=>DaemonConnected?daemonElevated:VirtualSense.Elevated;
    internal bool HasTray=>DaemonConnected?daemonHasTray:shell is {HasTray:true};
    internal Status CurrentStatus=>DaemonConnected?daemonStatus:LocalStatus();
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    Status LocalStatus()=>engine?.Current??(Testing?Demo:new Status());
    internal bool GameBarFocused=>DaemonConnected?daemonGameBarFocused:LocalGameBarFocused();
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    bool LocalGameBarFocused()=>engine?.GameBarFocused==true;
    internal Profile DesiredProfile=>active??Config.Profiles[0];
    internal int DesiredRumble=>DaemonConnected?DesiredProfile.Effective(Manage,Paused,Triggers).Rumble:LocalDesiredRumble();
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    int LocalDesiredRumble()=>engine?.Desired.Rumble??DesiredProfile.Rumble;
    internal bool DesiredVirtual=>DaemonConnected?DesiredProfile.Effective(Manage,Paused,Triggers).Virtual:LocalDesiredVirtual();
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    bool LocalDesiredVirtual()=>engine?.Desired.Virtual==true;
    internal void TestRumble(int mask){
        if(DaemonConnected)daemon!.TestRumble(mask);
        else LocalTestRumble(mask);
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    void LocalTestRumble(int mask)=>engine?.TestRumble(mask);
    internal void SetRumblePreview(int level){
        if(DaemonConnected)daemon!.SetRumblePreview(level);
        else LocalSetRumblePreview(level);
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    void LocalSetRumblePreview(int level){if(engine is {} device)device.Rumble.SetPreview(device.Desired,level);}
    internal void CloseRumblePreview(){
        if(DaemonConnected)daemon!.CloseRumblePreview();
        else LocalCloseRumblePreview();
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    void LocalCloseRumblePreview()=>engine?.Rumble.ClosePreview();
    internal void RestartEngine(){
        if(DaemonConnected){daemon!.RestartEngine();RefreshInfo();}
        else{LocalRestartEngine();RefreshInfo();}
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    void LocalRestartEngine(){if(engine!=null)engine.Restart=true;}
    internal void ApplySteamIsolation(bool enable){
        if(DaemonConnected){General=daemon!.ApplySteamIsolation(enable);pausedRoute=null;}
        else SteamIsolation.Apply(enable,General,SaveGeneral,testing:Testing);
    }
    internal Task<string[]> ReadComponentsAsync(bool forceSony)=>
        DaemonConnected?daemon!.ReadComponentsAsync(forceSony):Task.Run(()=>Components.Read(forceSony));
    internal (InputEntry[] Rows,long Dropped) SnapshotArchive()=>Events.Snapshot();
    internal Task<(InputEntry[] Rows,long Dropped)> SnapshotArchiveAsync()=>
        DaemonConnected?daemon!.GetArchiveSnapshotAsync():Task.FromResult(Events.Snapshot());
    internal void ImportConfig(Settings imported){
        Config=imported;Paused=true;ClearManual();Reload(0);
        if(DaemonConnected){
            daemon!.TogglePause();
            daemon!.SyncConfig(Config,index,true);
            RefreshViews();
        }else Change();
    }
    bool trayLaunch;
    internal Settings Config=new();
#pragma warning disable CS0649
    internal Engine? engine;
#pragma warning restore CS0649
    internal Profile Edited=>Config.Profiles[index];
    internal Profile? active;
    // Keep identity independent of the first bound path and list order.
    Profile? manualProfile;
    bool manualRunning;
    internal bool Manual=>DaemonConnected?daemonManual:manualProfile!=null;
    internal void ClearManual(){manualProfile=null;manualRunning=false;daemonManual=false;}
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
        if(DaemonConnected){
            int? pi=profile==null?null:Config.Profiles.IndexOf(profile);
            daemonManual=pi>=0;
            if(pi>=0 && profile!=null)active=profile;
            daemon!.UseProfile(pi>=0?pi:null);
            RefreshViews();ShowAutoState();
            return;
        }
        manualProfile=profile;
        manualRunning=false;
        Apply(true);RefreshViews();
        ShowAutoState();
    }
    void ShowAutoState(){
        if(FullVisible)full?.heroOrb?.ShowAuto(AutomaticProfiles);
        if(QuickVisible)compact?.heroOrb?.ShowAuto(AutomaticProfiles);
    }
    internal void SetAutomaticProfiles(bool enabled){
        ClearManual();
        Config.Auto=enabled;
        if(DaemonConnected){
            daemon!.SetAutomatic(enabled);
            RefreshViews();ShowAutoState();
            return;
        }
        Change();ShowAutoState();
    }
    internal bool Paused,Busy,Manage;
    internal void SetManage(bool value){
        if(DaemonConnected){
            daemon!.SetManage(value);
            Manage=value;
            RefreshViews();
            if(full?.Tab==4)full.BuildEditor();
            return;
        }
        if(!Testing)Takeover.SavePreference(value);
        Manage=value;
        Apply(true);RefreshViews();
        if(full?.Tab==4)full.BuildEditor();
    }
    internal int index;
    internal Dashboard? compact,full;
    internal Window? panelWindow;
    Microsoft.UI.Xaml.Controls.Grid? panelHost,panelScene;
    Microsoft.UI.Xaml.Controls.Canvas? panelContent;
    ThemeSurface? sharedSurface;
    internal ThemeSurface SharedSurface=>sharedSurface??=new(){IsHitTestVisible=false};
    bool smallLayout=true;
    internal Dashboard? ActivePanel=>smallLayout?compact:full;
    Dashboard CurrentPanel=>ActivePanel??(smallLayout?EnsureCompact():EnsureFull());
    internal bool PanelActive=>panelWindow!=null && panelWindow.AppWindow.IsVisible &&
        panelWindow.AppWindow.Presenter is not OverlappedPresenter {State:OverlappedPresenterState.Minimized};
    internal bool QuickVisible=>smallLayout && PanelActive;
    internal bool FullVisible=>!smallLayout && PanelActive;
    internal Window EnsurePanelWindow(){
        if(panelWindow!=null)return panelWindow;
        CreatePanelWindow(createInitialDashboard:false);
        var color=ProtocolTheme.SurfaceBase(dark);
        panelBackdrop.Update(color);
        panelHost!.Background=new SolidColorBrush(color);
        panelScene!.Background=panelHost.Background;
        ApplySurface();
        return panelWindow!;
    }
    internal Dashboard EnsureCompact(){
        if(compact!=null)return compact;
        var host=EnsurePanelWindow();
        compact=new Dashboard(this,host,false){
            RequestedTheme=dark?ElementTheme.Dark:ElementTheme.Light,
            Visibility=smallLayout?Visibility.Visible:Visibility.Collapsed
        };
        compact.ThemeGlyph.Glyph=dark?"\uE706":"\uE708";
        var family=Look.Font==""?FontFamily.XamlAutoFontFamily:new FontFamily(Look.Font);
        var brush=ThemeSurface.Panel(Look,dark,BackgroundPhoto!=null);
        compact.ApplyLook(Look,dark,BackgroundPhoto,family,brush);
        compact.LoadProfiles(Config.Profiles.Select(p=>p.Title).ToArray());
        panelContent!.Children.Add(compact);
        compact.Sync();
        return compact;
    }
    internal Dashboard EnsureFull(){
        if(full!=null)return full;
        var host=EnsurePanelWindow();
        full=new Dashboard(this,host,true){
            RequestedTheme=dark?ElementTheme.Dark:ElementTheme.Light,
            Visibility=smallLayout?Visibility.Collapsed:Visibility.Visible
        };
        full.ThemeGlyph.Glyph=dark?"\uE706":"\uE708";
        var family=Look.Font==""?FontFamily.XamlAutoFontFamily:new FontFamily(Look.Font);
        var brush=ThemeSurface.Panel(Look,dark,BackgroundPhoto!=null);
        full.ApplyLook(Look,dark,BackgroundPhoto,family,brush);
        full.LoadProfiles(Config.Profiles.Select(p=>p.Title).ToArray());
        full.ConnectCaption((OverlappedPresenter)host.AppWindow.Presenter);
        panelContent!.Children.Add(full);
        full.Sync();
        return full;
    }
    internal void ReleaseInactiveDashboard(){
        if(Testing || Expanding || quitting)return;
        if(smallLayout && full!=null){
            if(padPanel==full)padPanel=compact;
            if(requestedPanel==full)requestedPanel=compact;
            full.Teardown();
            panelContent?.Children.Remove(full);
            full=null;
        }else if(!smallLayout && compact!=null){
            if(padPanel==compact)padPanel=full;
            if(requestedPanel==compact)requestedPanel=full;
            compact.Teardown();
            panelContent?.Children.Remove(compact);
            compact=null;
        }
    }
    UiPresentationState BuildPresentationState(PadRouteSpec? route){
        bool active=PanelActive;
        bool advanced=active && !smallLayout;
        bool observeLog=!Paused && advanced && full?.Tab is Dashboard.OverviewPage or Dashboard.JournalPage;
        bool observeHero=!Paused && ((active && smallLayout) || (advanced && full?.LiveCard.Visibility==Visibility.Visible));
        bool needDiag=advanced && full?.Tab==4;
        return new UiPresentationState(active,WheelOpen,observeLog,observeHero,needDiag,route,menuVisible,welcome!=null);
    }
    void SyncPresentation(){
        bool active=PanelActive;
        compact?.SetActivePresentation(active && smallLayout);
        full?.SetActivePresentation(active && !smallLayout);
        sharedSurface?.SetMotionActive(active);
        if(!active){
            CancelThemeReveal();
            DropPanelRequest();
            fnOrigin=default;
            padPanel=null;
            UpdateLog(false);
            if(!Testing && !quitting){
                ReleaseWallpaperScratch();
                KeyVisual.ClearCaches();
            }
        }
        UpdatePadRouting();
        SetTickRate(active);
        if(!active && !WheelOpen && !menuVisible && welcome==null && !Busy && !Expanding){
            if(DaemonConnected && !Testing && !quitting && daemonHasTray && !idleClosing){
                if(dirty)Save();
                SaveAppearance();
                daemon!.NotifyUiHidden();
                if(idleExitAt==0)idleExitAt=Environment.TickCount64+3000;
            }
        }else{
            idleExitAt=0;
            idleClosing=false;
        }
    }
    void SetTickRate(bool visible){
        if(timer==null)return;
        int ms=visible || WheelOpen || Busy || Expanding?40:250;
        if(timer.Interval.TotalMilliseconds!=ms)timer.Interval=TimeSpan.FromMilliseconds(ms);
    }
#pragma warning disable CS0649
    Shell? shell;
#pragma warning restore CS0649
    DispatcherQueueTimer? timer;
    bool quitting,dirty,dark,placed;
    internal bool Dark=>dark;
    long nextFocus,nextInfo,saveAt,dismissed=-1000;
    string focused="",conflict="",saveError="";
    internal string Audio="";
    internal string AudioRumbleStatus {get;private set;}="";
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
    readonly Task<PipeDaemonClient>? preconnectTask;
    bool initialPaletteDeferred,deferredLookScheduled;
    public App():this(null){}
    internal App(Task<PipeDaemonClient>? preconnect){
        preconnectTask=preconnect;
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
        trayLaunch=command.Skip(1).Any(a=>a.Equals("--tray",StringComparison.OrdinalIgnoreCase));
        int daemonPid=0;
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
            for(int i=1;i<command.Length;i++){
                if(command[i]=="--daemon-pid"){
                    if(i+1<command.Length && int.TryParse(command[i+1],out int parsed) && parsed>0){
                        daemonPid=parsed;break;
                    }
                    Environment.ExitCode=87;Exit();return;
                }
            }
            if(!Testing && daemonPid<=0){
                string forwardArgs=string.Join(' ',command.Skip(1).Select(a=>a.Contains(' ')?"\""+a.Replace("\"","\\\"")+"\"":a));
                if(File.Exists(DaemonExecutablePath)){
                    Process.Start(new ProcessStartInfo(DaemonExecutablePath,forwardArgs){
                        UseShellExecute=false,WorkingDirectory=AppContext.BaseDirectory
                    });
                }else{
                    Shell.MessageBox(0,"未找到守护进程 D2X.exe。","D2X",16);
                }
                Exit();return;
            }
            if(!Testing){
                PipeDaemonClient client;
                DaemonSnapshot snap;
                try{
                    client=preconnectTask!=null
                        ?await preconnectTask
                        :await PipeDaemonClient.BeginPreconnect(daemonPid);
                    snap=client.WaitForInitialSnapshot();
                }catch(Exception ex){
                    Log.Write($"连接守护进程 {daemonPid} 失败：{ex}");
                    Environment.ExitCode=1;
                    Exit();
                    return;
                }
                daemon=client;
                ApplyDaemonSnapshot(snap,initial:true);
                client.SnapshotReceived+=s=>ApplyDaemonSnapshot(s,initial:false);
                client.StatusReceived+=OnDaemonStatusUpdate;
                client.OperationEntriesReceived+=OnDaemonOperationEntries;
                client.PadCommandReceived+=OnDaemonPadCommand;
                client.ChordCapturedReceived+=OnDaemonChordCaptured;
                client.UiActionReceived+=OnDaemonUiAction;
                client.TrayMenuReceived+=ShowTrayMenu;
                client.Disconnected+=()=>{if(!quitting)Quit();};
                client.AttachDispatcher(DispatcherQueue.GetForCurrentThread());

                bool wantOobe=command.Contains("--panel=oobe");
                bool wantFull=command.Any(a=>a=="--panel=full");
                bool wantWheel=command.Any(a=>a=="--panel=wheel");
                bool wantMenu=TrayMenuRequest.TryParse(command,out var request);
                bool wantPad=command.Any(a=>a=="--pad");
                int? wantTab=null;
                foreach(var a in command){
                    if(a.StartsWith("--tab=",StringComparison.Ordinal) && int.TryParse(a[6..],out int t))wantTab=t;
                }
                smallLayout=!wantFull;
                bool needPanel=!wantWheel && !wantMenu && !wantOobe;
                if(needPanel)CreatePanelWindow(createInitialDashboard:true);
                deferMenuPicture=Look.Picture.Length>0;
                SetTheme(dark,false);
                Reload(0);
                timer=DispatcherQueue.GetForCurrentThread().CreateTimer();
                timer.Interval=TimeSpan.FromMilliseconds(40);
                timer.Tick+=(_,_)=>Tick();
                timer.Start();
                if(wantOobe)ShowWelcome(first:true);
                else if(wantMenu)ShowTrayMenu(request);
                else if(wantWheel)OpenWheel();
                else if(wantFull){
                    var view=EnsureFull();
                    if(wantTab is int tab)view.Navigate(tab);
                    if(wantPad)ShowWithPad(view);else ShowFull();
                }else if(wantPad)ShowWithPad(EnsureCompact());
                else ShowQuick();
                Tick();
                return;
            }
            CreatePanelWindow(createInitialDashboard:true);
            dark=RequestedTheme==ApplicationTheme.Dark;
            LoadAppearance();
            SetTheme(dark,false);
            Reload(0);
            UpdatePadRouting();
#if D2X_CHECKS
            if(Testing){
                if(command.Contains("--perf-check")){await MeasureResources();Quit();return;}
                shell=new(Handle(panelWindow!),TrayAction);
                shell.MenuRequested=(x,y)=>ShowTrayMenu(new(x,y,0));
                RegisterShortcuts();
                await Smoke();Quit();return;
            }
#endif
        }catch(Exception ex){
            Report(ex);
            if(!Testing && !trayLaunch && daemonPid<=0)Shell.MessageBox(0,ex.Message,"D2X",16);
            Quit();Environment.ExitCode=1;
        }
    }
    void ApplyDaemonSnapshot(DaemonSnapshot snap,bool initial){
        daemonElevated=snap.Elevated;
        daemonInstalled=snap.Installed;
        daemonHasTray=snap.HasTray;
        if(initial || !dirty){
            Config=snap.Config;
            int activeIdx=Math.Clamp(snap.ActiveIndex,0,Math.Max(0,Config.Profiles.Count-1));
            if(Config.Profiles.Count>0)active=Config.Profiles[activeIdx];
            if(!initial && index>=Config.Profiles.Count)index=Math.Max(0,Config.Profiles.Count-1);
        }
        daemonManual=snap.Manual;
        Paused=snap.Paused;
        Manage=snap.Manage;
        General=snap.General;
        Triggers=snap.Triggers;
        Updates=snap.Updates;
        Updating=snap.Updating;
        UpdateStatus=snap.UpdateStatus;
        AvailableVersionText=snap.AvailableVersion;
        AlwaysAdmin=snap.AlwaysAdmin;
        ProtectedInstall=snap.ProtectedInstall;
        AdminTaskReady=snap.AdminTaskReady;
        StartAtLogin=snap.StartAtLogin;
        SaveStatus=snap.SaveStatus;
        saveError=snap.SaveError;
        conflict=snap.Conflict;
        Audio=snap.Audio;
        AudioRumbleStatus=snap.AudioRumbleStatus;
        FullscreenPath=snap.FullscreenPath;
        hideSetupError=snap.HideSetupError;
        daemonGameBarFocused=snap.GameBarFocused;
        SyncRememberedModes(snap.RememberedModes);
        if(initial){
            Look=snap.Look;
            dark=snap.Dark;
        }else if(panelWindow!=null){
            RefreshLabels();
            RefreshViews();
            full?.RefreshUpdate();
        }
    }
    void OnDaemonStatusUpdate(StatusUpdatePacket pkt){
        daemonStatus=pkt.Status;
        daemonPresses|=pkt.Presses;
        if(pkt.Order.Length>0)daemonOrder=pkt.Order;
        daemonGameBarFocused=pkt.GameBarFocused;
        SaveStatus=pkt.SaveStatus;
        saveError=pkt.SaveError;
        conflict=pkt.Conflict;
        Audio=pkt.Audio;
        AudioRumbleStatus=pkt.AudioRumbleStatus;
        FullscreenPath=pkt.FullscreenPath;
        Paused=pkt.Paused;
        Manage=pkt.Manage;
        daemonManual=pkt.Manual;
        if(!dirty && pkt.ActiveIndex>=0 && pkt.ActiveIndex<Config.Profiles.Count){
            var nextActive=Config.Profiles[pkt.ActiveIndex];
            if(!ReferenceEquals(active,nextActive)){
                active=nextActive;
                if(Paused || dismissedAdmin!=active.Mode)dismissedAdmin=null;
            }
        }
    }
    void OnDaemonOperationEntries(InputEntry[] entries){
        Events.AppendRemote(entries);
        if(full?.Tab==Dashboard.JournalPage)full.Journal?.Drain();
        else Events.Drain();
    }
    void OnDaemonUiAction(IpcProtocol.UiActionKind action,int arg1,bool arg2){
        switch(action){
            case IpcProtocol.UiActionKind.ShowQuick:idleExitAt=0;idleClosing=false;ShowQuick();break;
            case IpcProtocol.UiActionKind.ShowFull:idleExitAt=0;idleClosing=false;ShowFull();break;
            case IpcProtocol.UiActionKind.ToggleQuick:
                idleExitAt=0;idleClosing=false;
                if(FullVisible)_=CollapseFull(false);
                else if(QuickVisible){dismissed=Environment.TickCount64;HideQuick();}
                else if(Environment.TickCount64-dismissed>350)ShowQuick();
                break;
            case IpcProtocol.UiActionKind.OpenWheel:idleExitAt=0;idleClosing=false;OpenWheel();break;
            case IpcProtocol.UiActionKind.RunShortcut:idleExitAt=0;idleClosing=false;RunShortcut(arg1,arg2);break;
            case IpcProtocol.UiActionKind.SchemeFeedback:
                if(FullVisible && full?.Tab==Dashboard.OverviewPage)full.SchemeFeedback(arg1,arg2);
                if(QuickVisible)compact?.SchemeFeedback(arg1,arg2);
                break;
            case IpcProtocol.UiActionKind.PrepareQuit:Quit();break;
            case IpcProtocol.UiActionKind.RefreshUpdate:full?.RefreshUpdate();break;
        }
    }
    internal static nint Handle(Window w)=>WinRT.Interop.WindowNative.GetWindowHandle(w);
    void CreatePanelWindow(bool createInitialDashboard=true){
        var sceneHost=panelHost??=new();
        var scene=panelScene??=new();
        var content=panelContent??=new();
        var surface=SharedSurface;
        var host=panelWindow=new Window{Title="D2X",Content=sceneHost};
        host.SystemBackdrop=panelBackdrop;
        surface.Photo.Connect(host);
        sceneHost.Children.Add(scene);
        scene.Children.Add(surface);
        scene.Children.Add(content);
        if(Testing){
            compact=new Dashboard(this,host,false);
            full=new Dashboard(this,host,true){Visibility=Visibility.Collapsed};
            content.Children.Add(compact);
            content.Children.Add(full);
        }else if(createInitialDashboard){
            if(smallLayout)compact=new Dashboard(this,host,false);
            else full=new Dashboard(this,host,true);
            content.Children.Add((compact??full)!);
        }
        sceneHost.SizeChanged+=(_,_)=>{CancelThemeReveal();LayoutPanels();};
        var app=host.AppWindow;
        if(Offscreen || (!Testing && smallLayout))TrySetShownInSwitchers(app,false);
        app.SetIcon(Shell.Icon);
        var presenter=(OverlappedPresenter)app.Presenter;
        WindowChrome.ApplyRoundedBorderless(host,dark);
        if(Testing)full!.ConnectCaption(presenter);
        else if(full!=null)full.ConnectCaption(presenter);
        TrackPanel(host);
        host.Activated+=(_,e)=>{
            if(!Testing && !quitting && smallLayout && e.WindowActivationState==WindowActivationState.Deactivated &&
               !Busy && requestedPanel!=compact && !returningFocus && !capturingQuick && !Expanding &&
               !presenter.IsAlwaysOnTop && app.IsVisible && compact?.Profiles.IsDropDownOpen!=true){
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
            if(ActivePanel?.ShortcutEditor is Dashboard.ChordDialog {Recording:true,ReceiveKeyboard:{} receive}){
                if(panelWindow!=null && Shell.FocusTarget.Capture().Window==Handle(panelWindow) && Shortcut.IsGlobal(slot))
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

    void ScheduleDeferredLook(){
        if(Testing){LoadDeferredPicture();return;}
        if(deferredLookScheduled || (!deferMenuPicture && initialPaletteDeferred))return;
        bool needPicture=deferMenuPicture;
        bool needPalette=!initialPaletteDeferred;
        initialPaletteDeferred=true;
        deferredLookScheduled=true;
        DispatcherQueue.GetForCurrentThread().TryEnqueue(DispatcherQueuePriority.Low,()=>{
            deferredLookScheduled=false;
            if(quitting)return;
            if(needPicture)LoadDeferredPicture();
            if(needPalette)_=RefreshPalette();
        });
    }

    internal void ShowQuick(){
        if(Busy)return;
        idleExitAt=0;
        RememberForeground();
        EnsurePanelWindow();
        if(Testing)LoadDeferredPicture();
        EnsureCompact();
        ShowLayout(true);
        ScheduleDeferredLook();
        if(compact!=null)OfferPermission(compact);
    }
    internal void HideQuick(){
        if(!smallLayout || panelWindow==null)return;
        CancelThemeReveal();FinishExpansion();
        fnOrigin=default;
        compact?.ResetShade();
        if(!HasTray && !Testing)ShowFull();
        else{compact?.CloseBindings();panelWindow.AppWindow.Hide();SyncPresentation();}
    }
    internal void DismissFull(){
        if(Busy || quitting || panelWindow==null)return;
        CancelThemeReveal();FinishExpansion();
        full?.ResetWorkspace();
        if(HasTray || Testing)panelWindow.AppWindow.Hide();
        else if(panelWindow.AppWindow.Presenter is OverlappedPresenter presenter)presenter.Minimize();
        SyncPresentation();
    }
    internal void ShowFull(){
        if(Busy)return;
        idleExitAt=0;
        RememberForeground();
        EnsurePanelWindow();
        if(Testing)LoadDeferredPicture();
        EnsureFull();
        ShowLayout(false);
        ScheduleDeferredLook();
        if(full!=null)OfferPermission(full);
    }
    internal readonly InputEvents Events=new();
    bool logging;
    internal ButtonPairs? buttonPairs;
    void ObservePanels(bool log,bool hero){
        if(log==logging && hero==(buttonPairs!=null))return;
        if(hero)buttonPairs??=new(Events);
        else buttonPairs=null;
        if(!DaemonConnected && engine!=null)BindLocalEngine(log);
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    void BindLocalEngine(bool log){
        if(engine==null)return;
        engine.Pad.Pairs=buttonPairs;
        engine.ObserveInput=log?eventsPush:null;
        void eventsPush(Operation op)=>Events.Push(op);
    }
    void UpdateLog(bool visible){
        bool hero=!Paused && visible && full?.LiveCard.Visibility==Visibility.Visible;
        ObservePanels(visible,hero);
        if(logging!=visible){
            logging=visible;
            if(!visible){
                Events.Clear(true);
                if(full?.Journal is {Displayed:>0} journal)journal.ResetView();
            }
        }
        if(visible){
            if(full?.Tab==Dashboard.JournalPage)full.Journal?.Drain();
            else Events.Drain();
        }
    }

    internal void QuitAll(){
        if(DaemonConnected)daemon!.QuitDaemon();
        Quit();
    }
    internal void Quit(){
        if(quitting)return;
        CancelThemeReveal();FinishExpansion();
        quitting=true;
        morph?.Dispose();morph=null;
        compact?.Teardown();full?.Teardown();sharedSurface?.SetMotionActive(false);
        pendingBlur?.Cancel();
        ReleaseWallpaperScratch();
        KeyVisual.ClearCaches();
        updateJob?.Cancel();
        updateRequest?.Dispose();updateRequest=null;
        SaveAppearance();
        if(DaemonConnected && dirty){
            try{daemon!.SyncConfig(Config,index,clearManual:!Manual);dirty=false;}catch{}
        }else if(dirty)Save();
        daemon?.Dispose();daemon=null;
        if(HasLocalResources)DisposeLocal();
        timer?.Stop();
        toastTimer?.Stop();toastMotion?.Stop();routeToast?.Dispose();routeToast=null;
        welcome?.Dispose();welcome=null;
        trayMenu?.Stop();menuWindow?.Close();
        wheelWindow?.Close();panelWindow?.Close();
        if(!Testing && mutex!=null)Log.Write("D2X 退出");
        legacyGuard?.Dispose();mutex?.Dispose();Exit();
    }
    bool HasLocalResources=>gameBar!=null || shell!=null || engine!=null;
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    void DisposeLocal(){
        gameBar?.Dispose();
        shell?.Dispose();
        engine?.Dispose();
    }
    static void SetViewTheme(Dashboard view,bool value){
        view.RequestedTheme=value?ElementTheme.Dark:ElementTheme.Light;
        view.ThemeGlyph.Glyph=value?"\uE706":"\uE708";
    }
    internal void SetTheme(bool value,bool save=true,Dashboard? painted=null){
        dark=value;
        if(panelWindow!=null){
            var color=ProtocolTheme.SurfaceBase(value);
            lazyPanelBackdrop?.Update(color);
            if(panelHost!=null)panelHost.Background=new SolidColorBrush(color);
            if(painted==null && panelScene!=null && panelHost!=null)panelScene.Background=panelHost.Background;
            WindowChrome.ApplyRoundedBorderless(panelWindow,value,nativeTitle:GalleryMode);
        }
        if(compact!=null && compact!=painted)SetViewTheme(compact,value);
        if(full!=null && full!=painted)SetViewTheme(full,value);
        wheelView?.ApplyTheme(value,wheelWindow);
        RefreshTrayMenu();
        welcome?.UpdateTheme(value);
        ApplyAppearance(save,painted);
        if(save && full?.Tab==5)full.BuildEditor();
        if(save && DaemonConnected){daemon!.UpdateAppearance(Look,dark,true);themeDue=0;}
        else if(save && !Testing)try{
            AppearanceStorage.SaveDark(value);
        }catch(Exception e){Log.Write(e.Message);Shell.MessageBox(panelWindow==null?0:Handle(panelWindow),"无法保存主题。"+e.Message,"D2X",48);}
    }
    internal void Reload(int i){
        index=i;
        RefreshLabels();
        Select(i);
    }
    void RefreshLabels(){
        var labels=Config.Profiles.Select(p=>p.Title).ToArray();
        compact?.LoadProfiles(labels);full?.LoadProfiles(labels);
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
        if(DaemonConnected)daemon!.SelectProfile(i);
        RefreshViews();
        if(!FullVisible || (full!=null && (full.Tab!=Dashboard.OverviewPage || full.EditorPending)))full?.BuildEditor();
    }
    internal void TogglePause(){
        Paused=!Paused;
        if(DaemonConnected){
            daemon!.TogglePause();
            RefreshViews();
            return;
        }
        Apply(true);RefreshViews();
    }
    internal void Mode(OutputMode mode,Profile? owner=null,int? committedLevel=null){
        var profile=owner??Edited;
        RememberMode(profile,mode);
        if(committedLevel is int level)profile.Rumble=level;
        profile.Mode=mode;
        if(DaemonConnected){
            int idx=Config.Profiles.IndexOf(profile);
            if(idx>=0)daemon!.SetMode(idx,mode,committedLevel);
            RefreshViews();
        }else Change();
        if(!ReferenceEquals(profile,Edited) || full==null)return;
        if(mode==OutputMode.Keyboard && full.Tab!=Dashboard.OverviewPage)full.Navigate(0);
        else if(full.Tab is 0 or 1 or Dashboard.OutputPage)full.BuildEditor();
    }
    internal void RefreshViews(){compact?.Sync();full?.Sync();}
    internal string SaveStatus {get;private set;}="自动保存";
    void QueueSave(){
        dirty=true;saveAt=Environment.TickCount64+(DaemonConnected?80:350);SaveStatus="正在保存…";
    }
    internal void Change(bool keepLiveProfile=false){
        if(GalleryMode)return;
        QueueSave();
        // Only the daemon tracks foreground/running apps in split mode. Don't
        // fall back to global between successive quick binds and its next snapshot.
        if(!keepLiveProfile || !DaemonConnected)Apply(true);
        RefreshViews();
    }
    void Save(){
        if(DaemonConnected){
            try{daemon!.SyncConfig(Config,index,clearManual:!Manual);dirty=false;saveError="";}
            catch(Exception e){SaveStatus="未保存";saveError="保存失败 · "+e.Message;saveAt=Environment.TickCount64+3000;}
            return;
        }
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
            var desired=p.Effective(Manage,Paused,Triggers) with{ModeLighting=!Paused,NativePs=!Paused && General.BluetoothNativePs};
            if(!Paused && ReferenceEquals(p,wheelTarget))engine.Rumble.SetPreview(desired,wheelLevel);
            engine.Desired=desired;
        }
        var previous=active;
        active=p;
        if(Paused || dismissedAdmin!=p.Mode)dismissedAdmin=null;
        if(previous!=null && !ReferenceEquals(p,previous)){
            int direction=Config.Profiles.FindIndex(item=>ReferenceEquals(item,p))-
                Config.Profiles.FindIndex(item=>ReferenceEquals(item,previous));
            if(FullVisible && full?.Tab==Dashboard.OverviewPage)full.SchemeFeedback(direction,previous.Mode==p.Mode);
            if(QuickVisible)compact?.SchemeFeedback(direction,previous.Mode==p.Mode);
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
    internal void RefreshInfo(){nextInfo=0;if(DaemonConnected)daemon!.RefreshInfo();}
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
            if(panelWindow!=null)panelWindow.AppWindow.SetIcon(Shell.TrayPath(trayState));
            taskbarState=trayState;
        }catch(Exception e){
            taskbarRetryAt=Environment.TickCount64+5000;
            if(!Testing)Log.Write("任务栏图标加载失败 "+e.Message);
        }
    }
    string PanelAlert(Status status)=>saveError!=""?saveError:status.Warning!=""?status.Warning:status.Released?"":conflict;
    internal void Tick(){
        long now=Environment.TickCount64;
        if(DaemonConnected){
            bool panelVis=PanelActive;
            if(panelVis!=(ActivePanel?.Presenting==true))SyncPresentation();else SetTickRate(panelVis);
            if(!switching && themeDue>0 && now>=themeDue){
                themeDue=0;
                daemon!.UpdateAppearance(Look,dark,true);
            }
            if(dirty && now>=saveAt)Save();
            if(menuVisible)RefreshTrayMenu();
            if(idleExitAt>0 && !idleClosing && !panelVis && !WheelOpen && !menuVisible && welcome==null && !Busy && !Expanding && !dirty && now>=idleExitAt){
                idleExitAt=0;
                idleClosing=true;
                daemon!.NotifyUiClosing();
                return;
            }
            var ds=CurrentStatus;
            if(dismissedAdmin!=null)AdminNotice(ds);
            CheckPanelRequest();
            CheckWheel(now,ds);
            panelVis=ActivePanel?.Presenting==true;
            bool quickUi=panelVis && smallLayout,advancedUi=panelVis && !smallLayout;
            if(panelVis && !Expanding && !switching && now>=nextInfo){
                _=RefreshPalette();
                nextInfo=now+3000;
            }
            if(!Expanding)UpdateLog(advancedUi && full?.Tab is Dashboard.OverviewPage or Dashboard.JournalPage);
            if(!panelVis || Expanding)return;
            string uiAlert=PanelAlert(ds);
            int pbits=daemonPresses;daemonPresses=0;
            int[] porder=daemonOrder;daemonOrder=Array.Empty<int>();
            if(quickUi)compact?.Render(ds,uiAlert,pbits,porder);
            if(advancedUi)full?.Render(ds,uiAlert,pbits,porder);
            return;
        }
        TickLocal(now);
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    void TickLocal(long now){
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
        bool visible=PanelActive;
        if(visible!=CurrentPanel.Presenting)SyncPresentation();else SetTickRate(visible);
        if(!switching && themeDue>0 && now>=themeDue)SaveAppearance();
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
        if(visible && !Expanding && fullscreenScan==null && now>=nextFullscreen && (quick || full?.Tab is Dashboard.OutputPage or Dashboard.OverviewPage))_=RefreshFullscreen();
        if(visible && !Expanding && now>=nextInfo){
            if(!Testing)_=RefreshPalette();
            nextInfo=now+3000;
            if(!Testing){
                if(engine!=null)engine.UseGameBarShortcut=GuideSwitch.SystemEnabled()==false;
                if(visible){
                    bool diagTab=advanced && full?.Tab==4;
                    if(diagTab)full?.RefreshComponents();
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
        if(!Expanding)UpdateLog(advanced && full?.Tab is Dashboard.OverviewPage or Dashboard.JournalPage);
        if(!Testing)ScheduleUpdates(now);
        if(!visible)return;
        // Leave input buffered until the first tick after the transition.
        if(Expanding){if(Testing)skippedPanelTicks++;return;}
        string alert=PanelAlert(s);
        int[] order=Array.Empty<int>();
        int presses=engine?.Pad.TakePresses(out order)??0;
        if(quick)compact?.Render(s,alert,presses,order);
        if(advanced)full?.Render(s,alert,presses,order);

    }
}