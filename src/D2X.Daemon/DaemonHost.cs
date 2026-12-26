using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace D2X;

internal sealed class DaemonHost : IDisposable
{
    readonly Mutex mutex,legacyGuard;
    readonly EventWaitHandle updateRequest;
    readonly Engine engine;
    readonly DaemonShell shell;
    NativeToastWindow? nativeToast;
    NativeTrayMenuWindow? nativeTrayMenu;
    GameBarMonitor? gameBar;

    readonly bool installed,trayLaunch;
    bool startAtLogin;
    Settings config=new();
    GeneralOptions general=new(){PadBindings=Shortcut.Defaults()};
    Appearance look=new();
    TriggerPair triggers=TriggerPair.Default;
    bool dark,paused,manage;
    bool? alwaysAdmin;
    bool permissionPending,adminTaskReady;
    readonly bool protectedInstall=ElevatedTask.ProtectedPath(Environment.ProcessPath);
    Profile? active;
    int editedIndex;
    Profile? manualProfile;
    bool manualRunning;
    bool Manual=>manualProfile!=null;

    // Updates state
    UpdateOptions updates=new();
    bool updating,pendingAuto,autoHandoff;
    string updateStatus="尚未检查";
    Release? available;
    CancellationTokenSource? updateJob;
    UpdateRound? round;
    long checkDue=long.MaxValue,quietSince;

    // Runtime diagnostics & input logging (only populated when UI is open)
    readonly InputEvents events=new();
    ButtonPairs? buttonPairs;
    bool logging;
    string focused="",conflict="",audio="",fullscreenPath="",saveError="",saveStatus="自动保存",hideSetupError="";
    Dictionary<string,int> runningPaths=new(StringComparer.OrdinalIgnoreCase);
    AudioRumbleEngine? audioRumble;
    string audioRumbleStatus="";
    long nextFocus,nextSnapshot,nextInfo,nextFullscreen,saveAt,themeDue;
    bool dirty,scanning,infoQuerying,quitting,quitPending,uiClosing;
    int disposed;
    long quitDeadline,lastUiLaunchAt;
    string? pendingOpenArgs;
    Task<string>? fullscreenScan;
    (string Model,bool? Bluetooth,bool Released,OutputMode Mode,bool Managed,bool Paused,OutputMode? Requested,bool Warn)? lastReport;
    (string Model,bool Released,bool Connected,OutputMode Mode,bool Paused,string Note)? lastIcon;
    long nextIconCheck;

    // Tray scroll state
    int trayRemainder;
    long trayTime;

    // IPC & UI process tracking
    readonly CancellationTokenSource shutdownCts=new();
    readonly object pipeWriteLock=new();
    readonly HashSet<long> retiredSessions=new();
    TaskCompletionSource<bool>? slotReleasedTcs;
    NamedPipeServerStream? activePipe;
    long nextPipeSessionId,activePipeSessionId;
    int activePipePid,latestUiPid,idleTrimQueued;
    UiPresentationState uiState=new(false,false,false,false,false,null);
    Process? uiProcess;
    readonly List<Process> liveUiProcesses=new();
    long launchingUiUntil,lastPanelHiddenAt;
    PadRoute? activePadRoute;
    object? lastRouteKey;
    readonly Dictionary<Guid,OutputMode> rememberedModes=new();

    DaemonHost(Mutex m,Mutex legacy,bool isInstalled,bool isTray,GeneralOptions gen,bool login,bool isPaused,
        bool? adminPref,bool permPending,bool isManage,Settings cfg,TriggerPair trig,Appearance appLook,bool isDark){
        mutex=m;legacyGuard=legacy;
        installed=isInstalled;trayLaunch=isTray;
        general=gen;startAtLogin=login;paused=isPaused;
        alwaysAdmin=adminPref;permissionPending=permPending;
        manage=isManage;config=cfg;triggers=trig;look=appLook;dark=isDark;
        StartUpdates();
        engine=new Engine();
        shell=new DaemonShell(OnShellCommand,Tick);
        shell.Scrolled=(delta,x,y)=>OnTrayScroll(delta,x,y);
        shell.MenuRequested=OpenTrayMenu;
        RegisterShortcuts();
        updateRequest=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\D2X.Update."+Environment.ProcessId);
        Apply(true);
        UpdatePadRouting();
    }

    internal static int Run(string[] args){
        string mode=args.Length>0?args[0]:"";
        bool restart=mode=="--restart-admin";
        bool scheduled=mode==ElevatedTask.Mode;
        bool register=args.Contains(ElevatedTask.RegisterFlag);
        string path=Environment.ProcessPath!;
        bool managed=ElevatedTask.ProtectedPath(path);
        if(register && (!restart || !managed) || scheduled && (!managed || !VirtualSense.Elevated || args.Length!=1))return 87;
        bool taskPaused=false;
        bool trayLaunch=mode=="--tray" || (restart && args.Contains("--tray"));
        try{
            if(restart)PermissionsLogic.AwaitPrevious(args,path);
            bool? alwaysAdmin=PermissionsLogic.Load(out bool taskLogin);
            bool taskReady=false;
            if(scheduled){
                if(alwaysAdmin!=true || !ElevatedTask.Eligible(path) ||
                   ElevatedTask.QueryRegisteredCommand(path)!=taskLogin ||
                   !AdminStartup.Accept(taskLogin,out trayLaunch,out taskPaused))return 87;
                taskReady=true;
            }
            var mutex=new Mutex(true,@"Local\D2X.Desktop",out bool owner);
            var legacyGuard=new Mutex(false,@"Local\ControllerHelper.Desktop",out bool previousFree);
            if(!owner || !previousFree){
                legacyGuard.Dispose();mutex.Dispose();
                if(!trayLaunch)DaemonShell.MessageBox(0,"已有 D2X 或旧版在运行，请先从托盘退出。","D2X",64);
                return 32;
            }
            bool installed=GeneralStorage.IsInstalled(Environment.ProcessPath);
            if(installed && !File.Exists(Path.Combine(AppContext.BaseDirectory,"portable.flag")))
                Settings.ImportPrevious(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ControllerHelper"),Settings.Folder);
            var (gen,login)=GeneralStorage.Load(installed,Environment.ProcessPath);
            trayLaunch=GeneralStorage.StartInTray(mode,gen.Silent,trayLaunch);
            bool paused=taskPaused || (trayLaunch || restart) && args.Contains("--paused");
            if(managed && alwaysAdmin==true)login=taskLogin;
            bool oobe=OobeState.OnLaunch(mode,File.Exists(Settings.FileName),Settings.Folder);
            bool setup=oobe || trayLaunch && args.Contains("--setup-start");
            bool elevated=VirtualSense.Elevated;
            bool permPending=setup && alwaysAdmin==true && !elevated;
            if(managed && elevated && !scheduled){
                try{
                    if(register){
                        AdminStartup.Enable(path,login,alwaysAdmin==true,login);
                        alwaysAdmin=true;
                        taskReady=true;
                    }else if(alwaysAdmin==false)ElevatedTask.Unregister(path);
                    else if(alwaysAdmin==true)taskReady=ElevatedTask.QueryRegisteredCommand(path)==login;
                }catch(Exception error){
                    Log.Write("管理员启动设置："+error.Message);
                    if(register)DaemonShell.MessageBox(0,error.Message+" 本次仅使用管理员权限。","D2X",48);
                }
            }
            if(PermissionsLogic.AutoRequest(alwaysAdmin,elevated,setup)){
                if(AdminStartup.Relaunch(managed,()=>AdminStartup.TryHandoff(trayLaunch,paused),
                   ()=>TryRelaunchAdmin(trayLaunch,false,paused,0,managed && ElevatedTask.Eligible(path)))){
                    legacyGuard.Dispose();mutex.Dispose();
                    return 0;
                }
            }
            if(!Takeover.Recover())throw new IOException("无法恢复手柄，请关闭 HidHide 配置器后重试。");
            bool manage=Takeover.LoadPreference(Takeover.Available());
            var cfg=Settings.Load(Settings.FileName);
            var trig=AppearanceStorage.LoadTriggers();
            var look=AppearanceStorage.LoadLook();
            bool dark=AppearanceStorage.LoadDark(IsSystemDark());

            using var host=new DaemonHost(mutex,legacyGuard,installed,trayLaunch,gen,login,paused,alwaysAdmin,permPending,manage,cfg,trig,look,dark);
            host.adminTaskReady=taskReady;
            Log.Write("D2X 守护进程 "+ProjectLinks.AppVersion+" 启动，管理员="+VirtualSense.Elevated);
            host.StartIpcServer();
            if(oobe)host.LaunchUi("--panel=oobe");
            else if(restart && args.Contains("--permissions"))host.LaunchUi("--panel=full --tab=7");
            else if(!trayLaunch || !host.shell.HasTray)host.LaunchUi("--panel=quick");
            host.Tick();
            host.shell.RunLoop();
            return 0;
        }catch(Exception ex){
            Log.Write(ex.ToString());
            if(!trayLaunch)DaemonShell.MessageBox(0,ex.Message,"D2X",16);
            return 1;
        }
    }

    static bool IsSystemDark(){
        try{
            using var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if(key?.GetValue("AppsUseLightTheme") is int v)return v==0;
        }catch{}
        return false;
    }

    static bool TryRelaunchAdmin(bool tray,bool settings,bool paused,nint owner,bool register=false){
        if(VirtualSense.Elevated)return false;
        try{
            var ticket=Guid.NewGuid();
            using var ready=new EventWaitHandle(false,EventResetMode.ManualReset,PermissionsLogic.ReadyName(ticket));
            using var user=System.Security.Principal.WindowsIdentity.GetCurrent();
            var start=new ProcessStartInfo(Environment.ProcessPath!,
                $"--restart-admin {ticket:N} {Environment.ProcessId} {user.User?.Value}"+PermissionsLogic.ResumeFlags(tray,settings,paused)+(register?" "+ElevatedTask.RegisterFlag:"")){
                UseShellExecute=true,Verb="runas",WorkingDirectory=AppContext.BaseDirectory,
                ErrorDialogParentHandle=owner
            };
            using var child=Process.Start(start)??throw new IOException("无法启动管理员实例。");
            if(!ready.WaitOne(30000) || child.HasExited)throw new IOException("管理员实例未能启动，当前实例继续运行。");
            return true;
        }catch(Win32Exception ex) when(ex.NativeErrorCode==1223){
            return false;
        }catch(Exception ex){
            Log.Write("申请权限："+ex.Message);
            if(!tray)DaemonShell.MessageBox(owner,ex.Message,"D2X",48);
            return false;
        }
    }

    void RegisterShortcuts(){
        foreach(int i in Shortcut.Global)
            if(general.Bindings[i]!=default && !shell.Assign(i,general.Bindings[i],()=>{}))
                Log.Write("快捷键不可用："+Shortcut.Labels[i]);
    }

    void OnShellCommand(int id){
        if(quitting || quitPending)return;
        if(id>=100){
            int slot=id-100;
            AllowUiForeground();
            if(activePipe!=null && !uiClosing && uiState.PanelActive){
                SendUiAction(IpcProtocol.UiActionKind.RunShortcut,slot,false);
                return;
            }
            RunBackgroundShortcut(slot);
            return;
        }
        switch(id){
            case 0:
                AllowUiForeground();
                if(activePipe!=null && !uiClosing)LaunchUi("--toggle-quick");
                else if(Environment.TickCount64-lastPanelHiddenAt>350)LaunchUi("--panel=quick");
                break;
            case 1:
                AllowUiForeground();
                LaunchUi("--panel=quick");
                break;
            case 2:
                AllowUiForeground();
                LaunchUi("--panel=full");
                break;
            case 3:
                TogglePause();
                break;
            case 4:
                Quit();
                break;
        }
    }

    void RunBackgroundShortcut(int slot){
        if(!Shortcut.IsGlobal(slot))return;
        switch(slot){
            case Shortcut.Pause:TogglePause();break;
            case Shortcut.Mini:
                LaunchUi("--toggle-quick");
                break;
            case Shortcut.Full:
                LaunchUi("--panel=full");
                break;
            case Shortcut.Wheel:
                LaunchUi("--panel=wheel");
                break;
        }
    }

    void OnTrayScroll(int delta,int cursorX,int cursorY){
        if(quitting || delta==0 || uiState.WheelOpen)return;
        long now=Environment.TickCount64;
        if(now-trayTime>400 || Math.Sign(delta)!=Math.Sign(trayRemainder))trayRemainder=0;
        trayTime=now;
        trayRemainder+=delta;
        int step=trayRemainder/120;
        trayRemainder%=120;
        if(step==0)return;
        var profile=active??config.Profiles[0];
        var modes=ProtocolColors.OverviewModes;
        int idx=Array.IndexOf(modes,profile.Mode);
        var mode=modes[(idx-step%modes.Length+modes.Length)%modes.Length];
        if(profile.Mode==mode)return;
        RememberMode(profile,mode);
        profile.Mode=mode;
        QueueSave();
        Apply(true);
        PushSnapshot();
        string caption=(paused?"已暂停 · ":"输出 · ")+ProtocolColors.OutputName(mode);
        try{
            nativeToast??=new NativeToastWindow();
            nativeToast.Show(cursorX,cursorY,caption,mode,dark,look.Font);
        }catch(Exception ex){
            Log.Write("托盘提示："+ex.Message);
        }
    }

    void RememberMode(Profile p,OutputMode next){
        if(next!=OutputMode.Direct)rememberedModes[p.LayoutId]=next;
        else if(p.Mode!=OutputMode.Direct)rememberedModes[p.LayoutId]=p.Mode;
    }

    void PruneRememberedModes(){
        if(rememberedModes.Count==0)return;
        var valid=new HashSet<Guid>(config.Profiles.Select(p=>p.LayoutId));
        foreach(var id in rememberedModes.Keys.Where(id=>!valid.Contains(id)).ToArray())rememberedModes.Remove(id);
    }

    void AllowUiForeground(){
        int pid=uiProcess is {HasExited:false} p?p.Id:-1;
        DaemonShell.AllowSetForegroundWindow(pid);
    }

    void OpenTrayMenu(int x,int y){
        if(quitting || quitPending)return;
        if(nativeTrayMenu is {Visible:true}){
            nativeTrayMenu.Hide();
            return;
        }
        if(nativeTrayMenu!=null &&
           Environment.TickCount64-nativeTrayMenu.LastDeactivatedAt<350 &&
           Math.Abs(x-nativeTrayMenu.LastDeactivateX)<=48 &&
           Math.Abs(y-nativeTrayMenu.LastDeactivateY)<=48){
            return;
        }
        try{
            nativeTrayMenu??=new NativeTrayMenuWindow(OnShellCommand,OnNativeTrayMenuHidden);
            var profile=active??config.Profiles[0];
            nativeTrayMenu.Show(x,y,profile.Title,profile.Mode,paused,dark,look.Font);
        }catch(Exception ex){
            Log.Write("原生托盘菜单失败："+ex.Message);
            nativeTrayMenu?.Hide();
            shell.NativeMenu(x,y);
        }
    }

    void OnNativeTrayMenuHidden(){
        if(!quitting && activePipe==null && liveUiProcesses.Count==0)ScheduleIdleHeapTrim();
    }

    void RefreshNativeTrayMenu(){
        if(nativeTrayMenu is not {Visible:true})return;
        var profile=active??config.Profiles[0];
        nativeTrayMenu.Refresh(profile.Title,profile.Mode,paused,dark,look.Font);
    }

    void DispatchUiOpenAction(string panelArgs){
        AllowUiForeground();
        lastUiLaunchAt=Environment.TickCount64;
        if(panelArgs.Contains("--toggle-quick"))SendUiAction(IpcProtocol.UiActionKind.ToggleQuick);
        else if(panelArgs.Contains("wheel"))SendUiAction(IpcProtocol.UiActionKind.OpenWheel);
        else if(panelArgs.Contains("full"))SendUiAction(IpcProtocol.UiActionKind.ShowFull);
        else SendUiAction(IpcProtocol.UiActionKind.ShowQuick);
    }

    void SignalSlotReleasedLocked(){
        var tcs=slotReleasedTcs;
        slotReleasedTcs=null;
        tcs?.TrySetResult(true);
    }

    void MarkSessionRetired(long sessionId){
        if(sessionId<=0)return;
        lock(pipeWriteLock){
            retiredSessions.Add(sessionId);
            SignalSlotReleasedLocked();
        }
    }

    void RetireCurrentUi(){
        uiClosing=false;
        pendingOpenArgs=null;
        uiProcess=null;
        uiState=new(false,false,false,false,false,null);
        lock(pipeWriteLock){
            long prev=Volatile.Read(ref activePipeSessionId);
            if(prev>0)retiredSessions.Add(prev);
            long marker=Interlocked.Increment(ref nextPipeSessionId);
            Volatile.Write(ref activePipeSessionId,marker);
            activePipe=null;
            activePipePid=0;
            SignalSlotReleasedLocked();
        }
    }

    void LaunchUi(string panelArgs){
        if(quitting || quitPending)return;
        if(nativeTrayMenu is {Visible:true})nativeTrayMenu.Hide();
        long now=Environment.TickCount64;
        if(activePipe!=null && !uiClosing){
            DispatchUiOpenAction(panelArgs);
            return;
        }
        if(uiClosing){
            RetireCurrentUi();
            SpawnUi(panelArgs);
            return;
        }
        if(uiProcess is {HasExited:false} && now<launchingUiUntil){
            pendingOpenArgs=panelArgs;
            return;
        }
        if(uiProcess is {HasExited:false}){
            RetireCurrentUi();
        }
        SpawnUi(panelArgs);
    }

    void SpawnUi(string panelArgs){
        pendingOpenArgs=null;
        uiClosing=false;
        string launchArgs=panelArgs=="--toggle-quick"?"--panel=quick":panelArgs;
        string uiExe=Path.Combine(AppContext.BaseDirectory,"D2X.UI.exe");
        if(!File.Exists(uiExe)){Log.Write("缺少 D2X.UI.exe");return;}
        try{
            var proc=new Process{
                StartInfo=new ProcessStartInfo(uiExe,$"--daemon-pid {Environment.ProcessId} {launchArgs}"){
                    UseShellExecute=false,WorkingDirectory=AppContext.BaseDirectory
                },
                EnableRaisingEvents=true
            };
            proc.Exited+=(_,_)=>shell.Post(()=>OnUiProcessExited(proc));
            if(!proc.Start()){proc.Dispose();return;}
            liveUiProcesses.Add(proc);
            uiProcess=proc;
            Volatile.Write(ref latestUiPid,proc.Id);
            DaemonShell.AllowSetForegroundWindow(proc.Id);
            launchingUiUntil=Environment.TickCount64+4000;
            lastUiLaunchAt=Environment.TickCount64;
        }catch(Exception ex){
            Log.Write("启动界面失败："+ex.Message);
        }
    }

    void OnUiProcessExited(Process proc){
        liveUiProcesses.Remove(proc);
        bool isCurrent=ReferenceEquals(uiProcess,proc);
        if(isCurrent){
            uiProcess=null;
            uiClosing=false;
        }
        proc.Dispose();
        if(quitPending){
            if(!liveUiProcesses.Any(p=>!p.HasExited))CompleteQuit();
            return;
        }
        if(isCurrent && !quitting && pendingOpenArgs is {} args){
            SpawnUi(args);
            return;
        }
        if(activePipe==null && liveUiProcesses.Count==0)ScheduleIdleHeapTrim();
    }

    // ---- Profile resolution & Engine control ----

    Profile ResolveProfile(Func<string,bool> running){
        if(manualProfile is {} pinned){
            if(!config.Profiles.Any(p=>ReferenceEquals(p,pinned)))ClearManual();
            else if(pinned.Global)return pinned;
            else if(pinned.Includes(focused) || pinned.Apps.Any(running)){
                manualRunning=true;
                return pinned;
            }else if(!manualRunning)return pinned;
            else ClearManual();
        }
        return config.Resolve(focused,active,running);
    }

    void ClearManual(){manualProfile=null;manualRunning=false;}

    void Apply(bool force=false){
        bool wasManual=Manual;
        var p=ResolveProfile(runningPaths.ContainsKey);
        if(wasManual!=Manual)force=true;
        if(!force && p==active)return;
        var desired=p.Effective(manage,paused,triggers) with{ModeLighting=!paused,NativePs=!paused && general.BluetoothNativePs};
        engine.Desired=desired;
        var previous=active;
        active=p;
        UpdateAudioRumble(engine.Current);
        if(previous!=null && !ReferenceEquals(p,previous) && activePipe!=null && uiState.PanelActive){
            int direction=config.Profiles.FindIndex(item=>ReferenceEquals(item,p))-
                config.Profiles.FindIndex(item=>ReferenceEquals(item,previous));
            SendUiAction(IpcProtocol.UiActionKind.SchemeFeedback,direction,previous.Mode==p.Mode);
        }
        if(wasManual!=Manual || uiState.TrayMenuOpen && !ReferenceEquals(p,previous))PushSnapshot();
        RefreshNativeTrayMenu();
    }

    void UpdateAudioRumble(Status status){
        if(active is not {AudioRumble.Enabled:true} p || quitting || quitPending){
            audioRumbleStatus="";
            audioRumble?.Dispose();
            if(audioRumble?.Completion.IsCompleted==true)audioRumble=null;
            return;
        }
        var target=AudioTarget.Resolve(p,focused,runningPaths);
        if(audioRumble==null && AudioRumbleEngine.InactiveReason(p,paused,status,target.Pid) is {} reason){
            audioRumbleStatus=reason;
            return;
        }
        audioRumble??=new(engine.Rumble);
        audioRumble.Update(p,engine.Desired,paused,status,target);
        audioRumbleStatus=audioRumble.AudioRumbleStatus;
        if(audioRumble.IsIdle)audioRumble=null;
    }

    void TogglePause(){
        paused=!paused;
        Apply(true);
        UpdatePadRouting();
        PushSnapshot();
    }

    void UpdatePadRouting(){
        if(quitting)return;
        if(activePipe!=null && uiState.Route is {} spec){
            var key=(spec,paused,general.Buttons,general.FnPanel,general.SteamInputGuard);
            if(Equals(key,lastRouteKey) && engine.Pad.Route!=null)return;
            lastRouteKey=key;
            PadRoute? route=null;
            Action<int>? capture=spec.CaptureChord?bits=>{
                if(ReferenceEquals(engine.Pad.Route,route))SendFrame(IpcProtocol.Kind.ChordCaptured,IpcProtocol.EncodeInt32(bits));
            }:null;
            route=new PadRoute(spec.Panel,spec.Listen,spec.Fn,button=>{
                long sampledAt=Environment.TickCount64;
                if(ReferenceEquals(engine.Pad.Route,route))SendFrame(IpcProtocol.Kind.PadCommand,IpcProtocol.EncodePadCommand(button,sampledAt));
            },spec.Preview,spec.TestSticks,spec.PreviewOnly,spec.Shortcut,spec.Wheel,spec.Cursor,spec.FullPanel,
                spec.QuickMask,spec.KeyTest,spec.SteamGuard,spec.Bindings,capture);
            activePadRoute=route;
            engine.Pad.Route=route;
            return;
        }
        if(paused){
            var key=("paused",general.Buttons[Shortcut.Pause]);
            if(Equals(key,lastRouteKey) && engine.Pad.Route!=null)return;
            lastRouteKey=key;
            if(general.Buttons[Shortcut.Pause]==0){engine.Pad.Route=null;activePadRoute=null;return;}
            var keys=new int[Shortcut.Count];
            keys[Shortcut.Pause]=general.Buttons[Shortcut.Pause];
            PadRoute? resume=null;
            resume=new(false,false,false,_=>shell.Post(()=>{
                if(paused && !quitting && ReferenceEquals(engine.Pad.Route,resume))TogglePause();
            }),Bindings:keys);
            activePadRoute=resume;
            engine.Pad.Route=resume;
            return;
        }
        {
            var key=("bg",general.FnPanel,general.Wheel,general.SteamInputGuard,general.Buttons);
            if(Equals(key,lastRouteKey) && engine.Pad.Route!=null)return;
            lastRouteKey=key;
            PadRoute? bg=null;
            bg=new(false,false,general.FnPanel,button=>shell.Post(()=>{
                if(quitting || !ReferenceEquals(engine.Pad.Route,bg) || engine.GameBarFocused)return;
                if(button==WheelGesture.Open){LaunchUi("--panel=wheel");return;}
                if(button==PadInput.Quick){LaunchUi("--panel=quick --pad");return;}
                if(button>=PadShortcuts.Command && button<PadShortcuts.Command+Shortcut.Count){
                    int slot=button-PadShortcuts.Command;
                    if(slot==Shortcut.Pause)TogglePause();
                    else if(slot==Shortcut.Mini)LaunchUi("--panel=quick --pad");
                    else if(slot==Shortcut.Full)LaunchUi("--panel=full --pad");
                    else if(slot==Shortcut.Wheel)LaunchUi("--panel=wheel");
                }
            }),Shortcut:general.Wheel,SteamGuard:general.SteamInputGuard,Bindings:general.Buttons);
            activePadRoute=bg;
            engine.Pad.Route=bg;
        }
    }

    void UpdateObserving(){
        bool log=activePipe!=null && uiState.ObserveLog && !paused;
        bool hero=activePipe!=null && uiState.ObserveHero && !paused;
        if(hero)buttonPairs??=new(events);
        else buttonPairs=null;
        engine.Pad.Pairs=buttonPairs;
        engine.ObserveInput=log?events.Push:null;
        if(logging!=log){
            logging=log;
            if(!log)events.Clear(true);
        }
    }

    void UpdateGameBarGating(Status s){
        bool need=!quitting && GameBarMonitor.ShouldMonitor(paused,s);
        if(need && gameBar==null){
            Log.Write("Xbox 输出激活，后台启动 Game Bar 监听");
            gameBar=new GameBarMonitor(BarChanged,Log.Write);
        }else if(!need && gameBar!=null){
            Log.Write("已离开 Xbox 输出，停止 Game Bar 监听");
            gameBar.Dispose();
            gameBar=null;
            engine.InputRedirected=false;
        }
    }

    void BarChanged(bool redirected){
        engine.InputRedirected=redirected;
        Interlocked.Exchange(ref nextFocus,0);
    }

    void Observe(string path){
        if(path.Length==0 || Settings.IsOverlay(path))return;
        string name=Path.GetFileName(path);
        if(name.Equals("explorer.exe",StringComparison.OrdinalIgnoreCase) ||
           name.Equals("ShellExperienceHost.exe",StringComparison.OrdinalIgnoreCase) ||
           name.Equals("StartMenuExperienceHost.exe",StringComparison.OrdinalIgnoreCase) ||
           name.Equals("D2X.exe",StringComparison.OrdinalIgnoreCase) ||
           name.Equals("D2X.UI.exe",StringComparison.OrdinalIgnoreCase))return;
        focused=path;
    }

    static Dictionary<string,int> Snapshot(string[] paths,int preferredPid){
        var live=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        if(paths.Length==0)return live;
        var wanted=new HashSet<string>(paths,StringComparer.OrdinalIgnoreCase);
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var path in paths)names.Add(Path.GetFileName(path));
        var lookup=names.GetAlternateLookup<ReadOnlySpan<char>>();
        ProcessCatalog.Any((pid,name)=>{
            if(!lookup.Contains(name))return false;
            var image=Native.ImagePath(pid);
            if(wanted.Contains(image)){
                if(pid==preferredPid)live[image]=pid;
                else live.TryAdd(image,pid);
            }
            return live.Count==wanted.Count && (preferredPid==0 || pid==preferredPid);
        });
        return live;
    }

    async Task RefreshRunning(){
        if(scanning || quitting)return;
        scanning=true;
        try{
            if(!config.Profiles.Exists(static p=>p.Exe.Length!=0 || p.AdditionalApps.Length!=0)){
                if(runningPaths.Count!=0){runningPaths.Clear();Apply();}
                return;
            }
            var paths=config.Profiles.SelectMany(p=>p.Apps).ToArray();
            int preferred=0;
            if(active?.AudioRumble is {Enabled:true,Source:AudioRumbleSource.App})
                runningPaths.TryGetValue(focused,out preferred);
            var snapshot=await Task.Run(()=>Snapshot(paths,preferred));
            if(quitting)return;
            shell.Post(()=>{
                if(quitting)return;
                runningPaths=snapshot;
                Apply();
            });
        }catch(Exception ex){Log.Write("应用状态检测："+ex.Message);}
        finally{scanning=false;nextSnapshot=Environment.TickCount64+1200;}
    }

    async Task RefreshFullscreen(){
        var query=fullscreenScan??=Task.Run(FullscreenApp.Find);
        try{
            var path=await query;
            if(!quitting && ReferenceEquals(query,fullscreenScan))fullscreenPath=path;
        }catch(Exception ex){
            if(ReferenceEquals(query,fullscreenScan)){fullscreenPath="";Log.Write("全屏检测："+ex.Message);}
        }finally{
            if(ReferenceEquals(query,fullscreenScan)){
                fullscreenScan=null;
                nextFullscreen=Environment.TickCount64+800;
            }
        }
    }

    static bool MappingToolRunning()=>ProcessCatalog.Any(static (_,name)=>
        name.Equals("DSX.exe",StringComparison.OrdinalIgnoreCase) ||
        name.Equals("DS4Windows.exe",StringComparison.OrdinalIgnoreCase));

    async void RefreshDiagnosticsAsync(bool xbox,bool needAudio){
        if(infoQuerying)return;
        infoQuerying=true;
        try{
            var (nextConflict,nextAudio)=await Task.Run(()=>{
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
            if(nextAudio!=null)audio=nextAudio;
        }catch(Exception e){Log.Write(e.Message);}
        finally{infoQuerying=false;}
    }

    void RefreshIcons(Status s){
        var key=(s.Model,s.Released,s.Raw!=null,s.Mode,paused,s.Note);
        long now=Environment.TickCount64;
        if(key==lastIcon && now<nextIconCheck)return;
        lastIcon=key;nextIconCheck=now+2000;
        string trayState=ProtocolColors.TrayIconName(s,paused);
        shell.SetTrayIcon(trayState);
        shell.Tip("D2X · "+(paused?"已暂停":s.Note));
    }

    void QueueSave(){dirty=true;saveAt=Environment.TickCount64+350;saveStatus="正在保存…";}
    void Save(){
        try{
            config.Save(Settings.FileName);
            dirty=false;saveError="";saveStatus="已保存";
        }catch(Exception e){saveStatus="未保存";saveError="保存失败 · "+e.Message;saveAt=Environment.TickCount64+3000;}
    }
    void SaveAppearance(){
        if(themeDue==0)return;
        themeDue=0;
        try{AppearanceStorage.SaveLook(look);}
        catch(Exception e){Log.Write("主题保存失败："+e.Message);}
    }

    void Tick(){
        if(quitting)return;
        if(quitPending){
            shell.SetTickRate(20);
            if(!liveUiProcesses.Any(p=>!p.HasExited) || Environment.TickCount64>=quitDeadline)CompleteQuit();
            return;
        }
        if(pendingOpenArgs is {} openArgs && uiProcess is null or {HasExited:true}){
            SpawnUi(openArgs);
        }
        if(updateRequest.WaitOne(0)){
            updateRequest.Reset();
            if(autoHandoff){
                Observe(Native.Foreground());Apply();
                if(!updates.Automatic || !Idle()){Log.Write("操作已恢复，取消自动更新");return;}
            }
            if(dirty)Save();
            if(dirty){Log.Write("未能保存配置，取消更新");return;}
            if(paused && EventWaitHandle.TryOpenExisting(@"Local\D2X.Paused."+Environment.ProcessId,out var ack))
                using(ack)ack.Set();
            Quit();
            return;
        }

        long now=Environment.TickCount64;
        bool uiActive=activePipe!=null && (uiState.PanelActive || uiState.WheelOpen);
        shell.SetTickRate(uiActive || pendingOpenArgs!=null?40:250);
        if(themeDue>0 && now>=themeDue)SaveAppearance();
        if(dirty && now>=saveAt)Save();

        bool opening=engine.GuideUntil>now;
        if(now>=Interlocked.Read(ref nextFocus) || opening || engine.GameBarFocused){
            bool due=now>=Interlocked.Read(ref nextFocus);
            if(due)Interlocked.Exchange(ref nextFocus,now+220);
            string before=focused;
            Native.GetWindowThreadProcessId(Native.GetForegroundWindow(),out int pid);
            string path=pid==Environment.ProcessId?"":Native.ImagePath(pid);
            bool overlay=Settings.IsOverlay(path);
            engine.OverlayForeground=overlay;
            bool bar=overlay || engine.InputRedirected;
            Observe(bar || (opening && (path=="" || Path.GetFileName(path).Equals("ShellExperienceHost.exe",StringComparison.OrdinalIgnoreCase)))?"GameBar.exe":path);
            if(path==focused && focused.Length!=0 && (before!=focused || active?.AudioRumble.Enabled==true))
                runningPaths[focused]=pid;
            if(now>=nextSnapshot || before!=focused)_=RefreshRunning();
            if(due || before!=focused)Apply();
        }

        var s=engine.Current;
        UpdateGameBarGating(s);
        UpdateAudioRumble(s);

        if(uiActive && fullscreenScan==null && now>=nextFullscreen)_=RefreshFullscreen();
        if(uiActive && now>=nextInfo){
            nextInfo=now+3000;
            engine.UseGameBarShortcut=GuideSwitch.SystemEnabled()==false;
            RefreshDiagnosticsAsync(s.Xbox,uiState.NeedDiagnostics);
        }

        var current=(s.Model,s.Raw?.BT,s.Released,s.Mode,s.Managed,paused,active?.Mode,s.Warning.Length>0);
        if(current!=lastReport){
            lastReport=current;
            Log.Write($"设备={s.Model} 连接={(s.Raw==null?"无":s.Raw.Value.BT?"蓝牙":"USB")} 方案={active?.Mode} 输出={(s.Released?"直连":s.Mode==OutputMode.Direct?"未就绪":s.Mode.ToString())} 接管={s.Managed} 暂停={paused} {s.Warning}");
        }
        RefreshIcons(s);
        ScheduleUpdates(now);

        if(activePipe!=null && uiActive){
            int presses=engine.Pad.TakePresses(out int[] order);
            int activeIdx=Math.Max(0,config.Profiles.IndexOf(active??config.Profiles[0]));
            SendFrame(IpcProtocol.Kind.StatusUpdate,IpcProtocol.EncodeStatusUpdate(
                s,presses,order,engine.GameBarFocused,saveStatus,saveError,conflict,audio,fullscreenPath,
                paused,manage,activeIdx,Manual,audioRumbleStatus));
            if(logging){
                events.Drain();
                if(events.Entries.Count>0){
                    var batch=events.Entries.ToArray();
                    events.Entries.Clear();
                    SendJson(IpcProtocol.Kind.OperationEntries,batch);
                }
            }
        }
    }

    // ---- Updates ----

    void StartUpdates(){
        if(!installed)return;
        Release.Cleanup();
        try{if(File.Exists(UpdateLogic.OptionsFile))updates=UpdateOptions.Parse(File.ReadAllText(UpdateLogic.OptionsFile));}
        catch(Exception e){updates=new(false);Log.Write("更新偏好："+e.GetType().Name);}
        checkDue=UpdateLogic.NextCheck(Environment.TickCount64,updates,true);
    }

    bool Idle()=>UpdateLogic.SafeToRestart(
        nativeTrayMenu?.Visible==true || activePipe!=null && (uiState.PanelActive || uiState.WheelOpen || uiState.TrayMenuOpen || uiState.OobeOpen),
        dirty || quitting || permissionPending,
        active?.Global!=true,engine.Current.Raw!=null,paused,engine.Current.Released);

    void ScheduleUpdates(long now){
        if(updating || quitting)return;
        if(now>=checkDue){_=RunUpdate(false,true);return;}
        if(!updates.Automatic || !pendingAuto)return;
        if(!Idle()){quietSince=0;return;}
        if(quietSince==0)quietSince=now;
        if(now-quietSince>=30000)_=RunUpdate(true,true);
    }

    void SetUpdates(UpdateOptions value){
        if(!installed)throw new InvalidOperationException();
        Directory.CreateDirectory(Settings.Folder);
        File.WriteAllText(UpdateLogic.OptionsFile+".tmp",JsonSerializer.Serialize(value,IpcProtocol.JsonContext.UpdateOptions));
        File.Move(UpdateLogic.OptionsFile+".tmp",UpdateLogic.OptionsFile,true);
        bool channel=value.Preview!=updates.Preview;
        updates=value;
        pendingAuto=false;
        checkDue=UpdateLogic.NextCheck(Environment.TickCount64,value,false);
        if(channel){
            available=null;round=null;
            updateStatus="渠道已切换，点「检查更新」获取版本";
        }else if(available!=null)updateStatus="发现 "+available.Version;
        var previous=updateJob;
        updateJob=null;
        previous?.Cancel();
        PushSnapshot();
    }

    async Task RunUpdate(bool install,bool background=false){
        if(updating || quitting || (background && install && !updates.Automatic))return;
        updating=true;pendingAuto=false;quietSince=0;
        using var job=updateJob=new CancellationTokenSource(install?TimeSpan.FromMinutes(5):TimeSpan.FromSeconds(15));
        checkDue=UpdateLogic.NextCheck(Environment.TickCount64,updates,false);
        string? path=null;
        try{
            if(!install){
                updateStatus="正在检查…";PushSnapshot();
                available=null;
                round=new(Release.Client);
                var latest=await Release.Check(round,updates.Preview,job.Token);
                job.Token.ThrowIfCancellationRequested();
                available=latest;
                if(available==null){updateStatus="已是最新版本";return;}
                pendingAuto=background && updates.Automatic && !protectedInstall;
                updateStatus="发现 "+available.Version+(pendingAuto?"，等待空闲":"");
                if(background)shell.Notify(updateStatus+"。打开「关于」查看。");
                return;
            }
            if(available is not Release release || !installed){updateStatus="请从发布页下载安装包";return;}
            if(protectedInstall && background)return;
            updateStatus="正在下载并校验…";PushSnapshot();
            var download=round??throw new InvalidOperationException();
            path=await release.Download(download,job.Token);
            using var guard=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            var digest=await SHA256.HashDataAsync(guard,job.Token);
            if(!Convert.ToHexString(digest).Equals(release.Hash,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
            job.Token.ThrowIfCancellationRequested();
            if(quitting)return;
            if(background && (!updates.Automatic || !Idle())){
                available=null;
                updateStatus="已恢复使用，暂停安装。下次检查时再试。";return;
            }
            available=null;autoHandoff=background;
            updateStatus="正在安装…";PushSnapshot();
            using var setup=Process.Start(Release.SetupStart(path,protectedInstall))!;
            guard.Dispose();
            await setup.WaitForExitAsync();
            updateStatus="本次安装未完成，请查看安装日志";
        }catch(Exception e){
            if(quitting || !ReferenceEquals(job,updateJob))return;
            available=null;round=null;
            checkDue=UpdateLogic.RetryCheck(Environment.TickCount64,updates,e);
            updateStatus=e switch{
                InvalidDataException=>"更新包校验失败，未安装",
                OperationCanceledException=>updates.Automatic?"更新请求超时，6 小时后重新检查。":"更新请求超时，请手动重新检查。",
                InvalidOperationException when e.Message=="request limit"=>"已达到 3 次请求上限，已停止。",
                _=>"更新失败，请稍后重试或查看发布页"};
            if(!quitting)Log.Write("更新："+e.GetType().Name);
            if(!quitting && (background || e is OperationCanceledException))shell.Notify(updateStatus);
        }finally{
            if(path!=null)try{File.Delete(path);}catch(Exception){}
            updateJob=null;updating=false;autoHandoff=false;
            if(!quitting){
                shell.Post(()=>{PushSnapshot();SendUiAction(IpcProtocol.UiActionKind.RefreshUpdate);});
                ScheduleIdleHeapTrim();
            }
        }
    }

    void ScheduleIdleHeapTrim(){
        if(quitting || Interlocked.CompareExchange(ref idleTrimQueued,1,0)!=0)return;
        ThreadPool.QueueUserWorkItem(static host=>{
            try{
                if(!host.quitting)GC.Collect(2,GCCollectionMode.Optimized,false,true);
            }finally{
                Interlocked.Exchange(ref host.idleTrimQueued,0);
            }
        },this,preferLocal:false);
    }

    // ---- Named Pipe Server ----

    void StartIpcServer(){
        _=Task.Run(()=>AcceptLoopAsync(shutdownCts.Token));
    }

    async Task AcceptLoopAsync(CancellationToken token){
        string pipeName=IpcProtocol.PipeName(Environment.ProcessId);
        while(!token.IsCancellationRequested){
            NamedPipeServerStream? server=null;
            bool handedOff=false;
            try{
                server=new NamedPipeServerStream(pipeName,PipeDirection.InOut,4,PipeTransmissionMode.Byte,
                    IpcProtocol.ServerPipeOptions());
                await server.WaitForConnectionAsync(token).ConfigureAwait(false);
                if(!IpcProtocol.VerifyClient(server,"D2X.UI.exe",out int clientPid)){
                    Log.Write("IPC 拒绝未验证客户端连接");
                    server.Disconnect();
                    continue;
                }
                long sessionId=Interlocked.Increment(ref nextPipeSessionId);
                handedOff=true;
                var accepted=server;
                _=Task.Run(()=>ServePipeSessionAsync(accepted,sessionId,clientPid,token),CancellationToken.None);
            }catch(OperationCanceledException){
                break;
            }catch(Exception ex){
                if(!token.IsCancellationRequested)Log.Write("IPC 接收："+ex.Message);
            }finally{
                if(!handedOff)server?.Dispose();
            }
        }
    }

    async Task<bool> TryPromoteActivePipeAsync(NamedPipeServerStream server,long sessionId,int clientPid,CancellationToken token){
        while(!token.IsCancellationRequested){
            TaskCompletionSource<bool> waitSlot;
            lock(pipeWriteLock){
                long currentId=Volatile.Read(ref activePipeSessionId);
                if(activePipe==null || retiredSessions.Contains(currentId)){
                    int expectedPid=Volatile.Read(ref latestUiPid);
                    if(activePipe!=null && expectedPid!=0 && activePipePid==expectedPid && clientPid!=expectedPid)
                        return false;
                    activePipe=server;
                    activePipePid=clientPid;
                    Volatile.Write(ref activePipeSessionId,sessionId);
                    return true;
                }
                waitSlot=slotReleasedTcs??=new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            await waitSlot.Task.WaitAsync(token).ConfigureAwait(false);
        }
        return false;
    }

    async Task ServePipeSessionAsync(NamedPipeServerStream server,long sessionId,int clientPid,CancellationToken token){
        try{
            if(!await TryPromoteActivePipeAsync(server,sessionId,clientPid,token).ConfigureAwait(false)){
                try{server.Disconnect();}catch{}
                return;
            }
            shell.Post(()=>{
                if(sessionId!=Volatile.Read(ref activePipeSessionId))return;
                PushSnapshot();
                if(pendingOpenArgs is {} args && !uiClosing){
                    pendingOpenArgs=null;
                    DispatchUiOpenAction(args);
                }
            });
            while(server.IsConnected && !token.IsCancellationRequested){
                var frame=await IpcProtocol.ReadFrameAsync(server,token).ConfigureAwait(false);
                if(frame==null)break;
                HandleIpcFrame(frame.Value.Kind,frame.Value.Payload,sessionId);
            }
        }catch(OperationCanceledException){
        }catch(Exception ex){
            if(!token.IsCancellationRequested)Log.Write("IPC 会话："+ex.Message);
        }finally{
            bool clearedActive=false;
            lock(pipeWriteLock){
                retiredSessions.Remove(sessionId);
                if(ReferenceEquals(activePipe,server)){
                    activePipe=null;
                    activePipePid=0;
                    clearedActive=true;
                    SignalSlotReleasedLocked();
                }
            }
            server.Dispose();
            if(clearedActive && !token.IsCancellationRequested){
                shell.Post(()=>OnUiDisconnected(sessionId));
            }
        }
    }

    void OnUiDisconnected(long sessionId){
        if(sessionId!=Volatile.Read(ref activePipeSessionId))return;
        uiState=new(false,false,false,false,false,null);
        engine.Rumble.ClosePreview();
        UpdateObserving();
        UpdatePadRouting();
        if(quitPending && !liveUiProcesses.Any(p=>!p.HasExited))CompleteQuit();
        else if(!quitPending && !quitting && pendingOpenArgs is {} args && uiProcess is null or {HasExited:true})SpawnUi(args);
        else if(activePipe==null)ScheduleIdleHeapTrim();
    }

    void HandleIpcFrame(IpcProtocol.Kind kind,byte[] payload,long sessionId){
        switch(kind){
            case IpcProtocol.Kind.TrayMenu:{
                _=IpcProtocol.ReadJson<TrayMenuResult>(payload);
                break;
            }
            case IpcProtocol.Kind.UiPresentation:{
                var next=IpcProtocol.ReadJson<UiPresentationState>(payload);
                if(next!=null)shell.Post(()=>{
                    if(sessionId!=Volatile.Read(ref activePipeSessionId))return;
                    if(uiState.PanelActive && !next.PanelActive)lastPanelHiddenAt=Environment.TickCount64;
                    uiState=next;
                    if(next.PanelActive || next.WheelOpen || next.TrayMenuOpen || next.OobeOpen)uiClosing=false;
                    UpdateObserving();
                    UpdatePadRouting();
                    if(next.PanelActive)nextInfo=nextFullscreen=0;
                });
                break;
            }
            case IpcProtocol.Kind.UiHidden:
                shell.Post(()=>OnUiDisconnected(sessionId));
                break;
            case IpcProtocol.Kind.UiClosing:
                shell.Post(()=>{
                    if(quitting || quitPending || sessionId!=Volatile.Read(ref activePipeSessionId))return;
                    if(uiState.TrayMenuOpen || uiState.OobeOpen)return;
                    if(pendingOpenArgs!=null || Environment.TickCount64-lastUiLaunchAt<500){
                        string args=pendingOpenArgs??"--panel=quick";
                        pendingOpenArgs=null;
                        uiClosing=false;
                        DispatchUiOpenAction(args);
                    }else{
                        uiClosing=true;
                        MarkSessionRetired(sessionId);
                        SendUiAction(IpcProtocol.UiActionKind.PrepareQuit);
                    }
                });
                break;
            case IpcProtocol.Kind.Command:{
                var cmd=IpcProtocol.ReadJson<DaemonCommand>(payload);
                if(cmd!=null)shell.Post(()=>ExecuteCommand(cmd));
                break;
            }
            case IpcProtocol.Kind.RpcCall:{
                var call=IpcProtocol.ReadJson<IpcRpcCall>(payload);
                if(call!=null)shell.Post(()=>ExecuteRpc(call));
                break;
            }
        }
    }

    void ExecuteCommand(DaemonCommand cmd){
        if(quitting)return;
        switch(cmd.Kind){
            case "SelectProfile":
                editedIndex=Math.Clamp(cmd.Index,0,config.Profiles.Count-1);
                break;
            case "UseProfile":
                if(cmd.OptionalIndex is int pi && pi>=0 && pi<config.Profiles.Count)manualProfile=config.Profiles[pi];
                else ClearManual();
                manualRunning=false;
                Apply(true);
                PushSnapshot();
                break;
            case "SetAutomatic":
                ClearManual();
                config.Auto=cmd.Flag;
                QueueSave();Apply(true);PushSnapshot();
                break;
            case "SetMode":
                if(cmd.Index>=0 && cmd.Index<config.Profiles.Count){
                    var target=config.Profiles[cmd.Index];
                    RememberMode(target,cmd.Mode);
                    target.Mode=cmd.Mode;
                    // Wheel commits include the preview level, even when it is zero.
                    if(cmd.Flag)target.Rumble=Math.Clamp(cmd.Value,0,100);
                    QueueSave();Apply(true);PushSnapshot();
                }
                break;
            case "TogglePause":
                TogglePause();
                break;
            case "SetManage":
                try{
                    Takeover.SavePreference(cmd.Flag);
                    manage=cmd.Flag;hideSetupError="";
                    Apply(true);
                }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
                    hideSetupError="无法保存 HidHide 设置 · 请检查目录写入权限";
                }
                PushSnapshot();
                break;
            case "SyncConfig":
                if(cmd.Config is {Profiles.Count:>0} nextCfg){
                    int activeIdx=active!=null?config.Profiles.IndexOf(active):0;
                    var manualLayout=manualProfile?.LayoutId;
                    config=nextCfg;
                    editedIndex=Math.Clamp(cmd.Index,0,config.Profiles.Count-1);
                    if(cmd.Flag2)ClearManual();
                    else if(manualLayout is Guid gid)manualProfile=config.Profiles.FirstOrDefault(p=>p.LayoutId==gid);
                    if(activeIdx>=0 && activeIdx<config.Profiles.Count)active=config.Profiles[activeIdx];
                    QueueSave();Apply(true);PushSnapshot();
                }
                break;
            case "SaveGeneral":
                if(cmd.General!=null){
                    GeneralStorage.Save(cmd.General);
                    bool feedbackChanged=general.BluetoothNativePs!=cmd.General.BluetoothNativePs;
                    general=cmd.General;
                    if(feedbackChanged)Apply(true);
                    UpdatePadRouting();
                    PushSnapshot();
                }
                break;
            case "UpdateAppearance":
                if(cmd.Look!=null)look=cmd.Look;
                if(dark!=cmd.Flag){
                    dark=cmd.Flag;
                    if(cmd.Flag2)try{AppearanceStorage.SaveDark(dark);}catch(Exception e){Log.Write(e.Message);}
                }
                if(cmd.Flag2)themeDue=Environment.TickCount64+350;
                RefreshNativeTrayMenu();
                break;
            case "SetTriggers":
                if(cmd.Triggers is {Valid:true} pair){
                    AppearanceStorage.SaveTriggers(pair);
                    triggers=pair;
                    Apply(true);
                    PushSnapshot();
                }
                break;
            case "SetUpdates":
                if(cmd.Updates!=null)try{SetUpdates(cmd.Updates);}catch(Exception e){Log.Write(e.Message);}
                break;
            case "TestRumble":
                engine.TestRumble(cmd.Value);
                break;
            case "SetRumblePreview":
                engine.Rumble.SetPreview(engine.Desired,cmd.Value);
                break;
            case "CloseRumblePreview":
                engine.Rumble.ClosePreview();
                break;
            case "Calibrate":
                engine.Calibrate=true;
                break;
            case "RestartEngine":
                engine.Restart=true;nextInfo=0;
                break;
            case "RefreshInfo":
                nextInfo=0;
                break;
            case "RefreshFullscreen":
                _=RefreshFullscreen();
                break;
            case "QuitDaemon":
                Quit();
                break;
        }
    }

    void ExecuteRpc(IpcRpcCall call){
        IpcRpcReply reply;
        try{
            switch(call.Method){
                case "ChangeShortcut":{
                    string err=ChangeShortcut(call.Slot,call.Shortcut);
                    reply=new(call.RequestId,true,Message:err,General:general,BoundShortcuts:SnapshotBoundShortcuts());
                    break;
                }
                case "SetPermission":{
                    string path=Environment.ProcessPath!;
                    if(protectedInstall && call.Flag){
                        if(!ElevatedTask.Eligible(path))throw new IOException("程序目录不受保护，请用受保护安装包修复。");
                        if(!VirtualSense.Elevated){
                            if(dirty)Save();
                            if(dirty)throw new IOException("请先保存方案。");
                            bool started=TryRelaunchAdmin(false,true,paused,0,true);
                            reply=new(call.RequestId,true,Flag:started);
                            if(started)shell.Post(Quit);
                            break;
                        }
                        AdminStartup.Enable(path,startAtLogin,alwaysAdmin==true,startAtLogin);
                        adminTaskReady=true;
                    }else if(protectedInstall){
                        startAtLogin=AdminStartup.Disable(path,startAtLogin);
                        adminTaskReady=false;
                    }else PermissionsLogic.Save(call.Flag);
                    alwaysAdmin=call.Flag;
                    permissionPending=false;
                    reply=new(call.RequestId,true,Flag:call.Flag);
                    PushSnapshot();
                    break;
                }
                case "SetSilent":{
                    var next=general with{Silent=call.Flag};
                    GeneralStorage.Save(next);
                    general=next;
                    reply=new(call.RequestId,true,General:general);
                    PushSnapshot();
                    break;
                }
                case "SetLogin":
                    if(protectedInstall && alwaysAdmin==true){
                        if(!VirtualSense.Elevated)throw new IOException("请先以管理员权限重启，或关闭自动管理员启动。");
                        AdminStartup.Enable(Environment.ProcessPath!,call.Flag,true,startAtLogin);
                        adminTaskReady=true;
                    }else GeneralStorage.SetLogin(call.Flag,installed,Environment.ProcessPath);
                    startAtLogin=call.Flag;
                    reply=new(call.RequestId,true,Flag:startAtLogin);
                    PushSnapshot();
                    break;
                case "SteamApply":
                    SteamIsolation.Apply(call.Flag,general,g=>{GeneralStorage.Save(g);general=g;});
                    UpdatePadRouting();
                    reply=new(call.RequestId,true,General:general);
                    PushSnapshot();
                    break;
                case "RequestAdmin":{
                    if(dirty)Save();
                    if(dirty)throw new IOException("请先保存方案，再申请权限。");
                    bool ok=TryRelaunchAdmin(call.Flag,call.Flag2,paused,0);
                    reply=new(call.RequestId,true,Flag:ok);
                    if(ok)shell.Post(Quit);
                    break;
                }
                case "RunUpdate":
                    _=RunUpdate(call.Flag);
                    reply=new(call.RequestId,true);
                    break;
                case "GetArchiveSnapshot":{
                    var (rows,dropped)=events.Snapshot();
                    reply=new(call.RequestId,true,ArchiveRows:rows,Dropped:dropped);
                    break;
                }
                case "ReadComponents":{
                    var result=ComponentsInfo.Read(call.Flag);
                    reply=new(call.RequestId,true,Components:result);
                    break;
                }
                default:
                    reply=new(call.RequestId,false,Message:"Unknown RPC");
                    break;
            }
        }catch(Exception ex){
            reply=new(call.RequestId,false,Message:ex.Message);
        }
        SendJson(IpcProtocol.Kind.RpcReply,reply);
    }

    string ChangeShortcut(int slot,Shortcut key){
        if(!Shortcut.IsGlobal(slot))return "此操作不注册全局快捷键。";
        if(!key.Valid)return "请选择其他组合，避免影响正常输入或关闭窗口。";
        var bindings=(Shortcut[])general.Bindings.Clone();
        if(key==bindings[slot] && (key==default || shell.Bound(slot)))return "";
        int duplicate=Array.IndexOf(bindings,key);
        if(key!=default && duplicate>=0 && duplicate!=slot)return "该组合已用于「"+Shortcut.Labels[duplicate]+"」。";
        bindings[slot]=key;
        try{
            if(!shell.Assign(slot,key,()=>{
                var next=general with{Bindings=bindings};
                GeneralStorage.Save(next);
                general=next;
            }))return "该快捷键已被占用或由系统保留，请换一组。";
            PushSnapshot();
        }catch(Exception){return "保存失败，原快捷键未更改。";}
        return "";
    }

    bool[] SnapshotBoundShortcuts(){
        bool[] bound=new bool[Shortcut.Count];
        foreach(int i in Shortcut.Global)bound[i]=shell.Bound(i);
        return bound;
    }

    DaemonSnapshot CreateSnapshot(){
        PruneRememberedModes();
        int activeIdx=Math.Max(0,config.Profiles.IndexOf(active??config.Profiles[0]));
        return new(Environment.ProcessId,ProjectLinks.AppVersion,VirtualSense.Elevated,installed,shell.HasTray,
            config,activeIdx,Manual,paused,manage,general,look,dark,triggers,
            updates,updating,updateStatus,available?.Version.ToString(),
            alwaysAdmin,startAtLogin,saveStatus,saveError,conflict,audio,fullscreenPath,hideSetupError,engine.GameBarFocused,
            SnapshotBoundShortcuts(),new Dictionary<Guid,OutputMode>(rememberedModes),audioRumbleStatus,protectedInstall,adminTaskReady);
    }

    void PushSnapshot(){
        if(activePipe==null)return;
        SendJson(IpcProtocol.Kind.Snapshot,CreateSnapshot());
    }

    void SendUiAction(IpcProtocol.UiActionKind action,int arg1=0,bool arg2=false)=>
        SendFrame(IpcProtocol.Kind.UiAction,IpcProtocol.EncodeUiAction(action,arg1,arg2));

    void SendFrame(IpcProtocol.Kind kind,ReadOnlySpan<byte> payload){
        lock(pipeWriteLock){
            if(activePipe is not {IsConnected:true} pipe)return;
            try{IpcProtocol.WriteFrame(pipe,kind,payload);}
            catch{}
        }
    }

    void SendJson<T>(IpcProtocol.Kind kind,T value){
        lock(pipeWriteLock){
            if(activePipe is not {IsConnected:true} pipe)return;
            try{IpcProtocol.WriteJson(pipe,kind,value);}
            catch{}
        }
    }

    void Quit(){
        if(quitting || quitPending)return;
        nativeTrayMenu?.Hide();
        audioRumble?.Dispose();
        bool hasOwnedUi;
        lock(pipeWriteLock){
            hasOwnedUi=liveUiProcesses.Any(p=>!p.HasExited && (activePipe==null || p.Id==activePipePid));
        }
        if(hasOwnedUi){
            quitPending=true;
            quitDeadline=Environment.TickCount64+2000;
            shell.SetTickRate(20);
            SendUiAction(IpcProtocol.UiActionKind.PrepareQuit);
            return;
        }
        CompleteQuit();
    }

    void CompleteQuit(){
        if(quitting)return;
        quitPending=false;
        quitting=true;
        foreach(var child in liveUiProcesses.ToArray()){
            try{
                if(!child.HasExited && !child.WaitForExit(100)){
                    try{child.Kill();}catch{}
                    child.WaitForExit(500);
                }
            }catch{}
            child.Dispose();
        }
        liveUiProcesses.Clear();
        uiProcess=null;
        SaveAppearance();
        if(dirty)Save();
        shell.PostQuit();
    }

    public void Dispose(){
        if(Interlocked.Exchange(ref disposed,1)!=0)return;
        quitting=true;
        shutdownCts.Cancel();
        lock(pipeWriteLock){activePipe?.Dispose();activePipe=null;}
        foreach(var child in liveUiProcesses)child.Dispose();
        liveUiProcesses.Clear();
        uiProcess=null;
        updateJob?.Cancel();
        updateRequest.Dispose();
        SaveAppearance();
        gameBar?.Dispose();gameBar=null;
        audioRumble?.Dispose();
        nativeTrayMenu?.Dispose();nativeTrayMenu=null;
        nativeToast?.Dispose();nativeToast=null;
        shell.Dispose();
        engine.Dispose();
        if(audioRumble!=null && !audioRumble.Completion.Wait(500))Log.Write("等待音频捕获关闭超时");
        if(dirty)Save();
        Log.Write("D2X 守护进程退出");
        legacyGuard.Dispose();
        mutex.Dispose();
        shutdownCts.Dispose();
    }
}
