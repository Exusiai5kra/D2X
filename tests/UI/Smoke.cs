using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using System.Runtime.InteropServices.WindowsRuntime;
namespace D2X;
public partial class App
{
    sealed class UpdateFixture(bool timeout=false) : System.Net.Http.HttpMessageHandler
    {
        internal int Calls;
        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request,System.Threading.CancellationToken token){
            Calls++;
            if(timeout)throw new TaskCanceledException();
            return Task.FromResult(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.Redirect){
                Headers={Location=new Uri("https://release-assets.githubusercontent.com/redirect")}
            });
        }
    }
    async Task Capture(UIElement view,string name,int delay=310,Action<byte[],int,int>? inspect=null){
        await Task.Delay(delay);
        if(view==CurrentPanel)view=panelScene;
        var bitmap=new RenderTargetBitmap();
        // Render showcase frames at source resolution rather than rescaling a saved PNG.
        if(name.StartsWith("oobe-") && view is FrameworkElement wizard){
            // Round DIP extents to whole device pixels for fractional display scales.
            double scale=wizard.XamlRoot.RasterizationScale;
            int Aligned(double dip)=>(int)Math.Round(3*dip*scale/4)*4;
            await bitmap.RenderAsync(view,Aligned(wizard.ActualWidth),Aligned(wizard.ActualHeight));
        }
        else if(view is FrameworkElement element && (name.StartsWith("clock-") || name.StartsWith("audio-rumble") ||
            name.StartsWith("bt-native") || name=="quick-merge-offer" || ReferenceEquals(view,wheelView)) && element.ActualWidth>0)
            await bitmap.RenderAsync(view,1920,(int)Math.Round(1920*element.ActualHeight/element.ActualWidth));
        else await bitmap.RenderAsync(view);
        var data=await bitmap.GetPixelsAsync();
        using var stream=new InMemoryRandomAccessStream();
        var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,stream);
        var pixels=data.ToArray();
        encoder.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Premultiplied,(uint)bitmap.PixelWidth,(uint)bitmap.PixelHeight,96,96,pixels);
        await encoder.FlushAsync();
        stream.Seek(0);
        using var reader=new DataReader(stream.GetInputStreamAt(0));
        await reader.LoadAsync((uint)stream.Size);
        var bytes=new byte[(int)stream.Size];reader.ReadBytes(bytes);
        File.WriteAllBytes(FileInApp(name+".png"),bytes);
        inspect?.Invoke(pixels,bitmap.PixelWidth,bitmap.PixelHeight);
    }
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="GetWindowLongW")]
    static extern uint ToastWindowStyle(nint hwnd,int index);
    async Task CheckToast(Action<bool,string> check){
        var toast=routeToast!;
        uint style=ToastWindowStyle(toast.Handle,-16),ex=ToastWindowStyle(toast.Handle,-20);
        check((style&0x80c40000)==0x80000000 && (ex&0x082000a0)==0x082000a0,
            $"toast borderless non-redirected popup style={style:x} ex={ex:x}");
        await Capture(toast.Content,"tray-output",370,(pixels,w,h)=>{
            int outside=0,ink=0;
            for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                byte a=pixels[4*(y*w+x)+3];
                if(a==0)continue;
                if(x<w/12 || x>=w-w/12 || y<h/5 || y>=h-h/5)outside++;
                if(a==255)ink++;
            }
            check(w>0 && h>0 && outside==0 && ink>w*h/5,$"tray transparent margins {w}x{h} outside={outside} opaque={ink}");
        });
        check(toast.Visible && toastFace.Opacity==1 && toastDot.Fill is Microsoft.UI.Xaml.Media.SolidColorBrush dot &&
            dot.Color==ProtocolTheme.Symbol(ProtocolVisual.Tone((active??Config.Profiles[0]).Mode),dark),"tray capsule protocol dot and settled opacity");
    }
    // Only compiled into Checks. Reproduce a blocked activation, a blocked
    // getter, and an event stream without touching Windows Game Bar or HID.
    internal static int GameBarFixture(string mode){
        if(mode=="fail")return 1;
        if(mode=="updates"){
            Console.WriteLine("0");
            Console.WriteLine("1");
            Console.WriteLine("1");
            Console.WriteLine("0");
        }else if(mode=="stale")Console.WriteLine("1");
        else if(mode!="blocked")return 87;
        System.Threading.Thread.Sleep(System.Threading.Timeout.Infinite);
        return 0;
    }
    static async Task CheckGameBar(Action<bool,string> check){
        var states=new System.Collections.Concurrent.ConcurrentQueue<bool>();
        var messages=new System.Collections.Concurrent.ConcurrentQueue<string>();
        var limit=TimeSpan.FromSeconds(8);
        using(var monitor=new GameBarMonitor(states.Enqueue,messages.Enqueue," stale",1500)){
            await monitor.Completion.WaitAsync(limit);
            check(states.SequenceEqual(new[]{true,false}) && messages.Any(s=>s.Contains("状态读取超时")),
                "stalled Game Bar read clears stale redirection");
        }
        states.Clear();messages.Clear();
        using(var monitor=new GameBarMonitor(states.Enqueue,messages.Enqueue," fail")){
            await monitor.Completion.WaitAsync(limit);
            check(states.IsEmpty && messages.Any(s=>s.Contains("初始化失败")),"failed Game Bar probe falls back");
        }
        messages.Clear();
        using(var monitor=new GameBarMonitor(states.Enqueue,messages.Enqueue," updates",30000)){
            var start=Environment.TickCount64;
            while(states.Count<2 && Environment.TickCount64-start<5000)await Task.Delay(20);
            check(states.SequenceEqual(new[]{true,false}) && !monitor.Completion.IsCompleted,"Game Bar transitions ignore duplicate reports");
            monitor.Dispose();
            await monitor.Completion.WaitAsync(limit);
            check(messages.Count==1,"shutdown cancels blocked probe without failure");
        }
    }
    async Task CheckDaemonIpc(Action<bool,string> check){
        string daemonExe=FileInApp("D2X.exe");
        check(File.Exists(daemonExe),"daemon executable present beside D2X.UI.exe");
        using var daemon=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(daemonExe,"--tray"){
            UseShellExecute=false,WorkingDirectory=AppContext.BaseDirectory
        })??throw new Exception("failed to launch D2X.exe");
        PipeDaemonClient? client=null;
        try{
            var deadline=Environment.TickCount64+8000;
            while(client==null){
                if(daemon.HasExited)throw new Exception($"D2X.exe exited early with {daemon.ExitCode}");
                try{
                    client=new PipeDaemonClient(daemon.Id,panelWindow.DispatcherQueue);
                }catch(Exception) when(Environment.TickCount64<deadline){
                    await Task.Delay(25);
                }
            }
            var initial=client.WaitForInitialSnapshot(5000);
            check(initial.DaemonPid==daemon.Id && initial.Config.Profiles.Count>=1 &&
                initial.Version==BuildId.Current.ToString(),
                $"daemon IPC initial snapshot pid={initial.DaemonPid} profiles={initial.Config.Profiles.Count}");
            var statusTcs=new TaskCompletionSource<StatusUpdatePacket>(TaskCreationOptions.RunContinuationsAsynchronously);
            var snapQueue=new System.Collections.Concurrent.ConcurrentQueue<DaemonSnapshot>();
            var disconnected=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            client.StatusReceived+=pkt=>statusTcs.TrySetResult(pkt);
            client.SnapshotReceived+=s=>snapQueue.Enqueue(s);
            client.Disconnected+=()=>disconnected.TrySetResult(true);
            client.SendPresentation(new UiPresentationState(true,false,false,false,false,null),force:true);
            var statusPacket=await statusTcs.Task.WaitAsync(TimeSpan.FromSeconds(4));
            check(statusPacket.ActiveIndex>=0 && statusPacket.SaveStatus.Length>0,"daemon streams StatusUpdate while UI presenting");

            OutputMode originalMode=initial.Config.Profiles[0].Mode;
            OutputMode nextMode=originalMode==OutputMode.DS4?OutputMode.XInput:OutputMode.DS4;
            bool originalPaused=initial.Paused;
            client.TogglePause();
            int originalLevel=initial.Config.Profiles[0].Rumble;
            client.SetMode(0,nextMode,0);
            async Task<DaemonSnapshot> WaitSnap(Func<DaemonSnapshot,bool> match){
                var waitUntil=Environment.TickCount64+4000;
                while(Environment.TickCount64<waitUntil){
                    while(snapQueue.TryDequeue(out var s))if(match(s))return s;
                    await Task.Delay(20);
                }
                throw new TimeoutException("Timed out waiting for daemon snapshot update");
            }
            var mutated=await WaitSnap(s=>s.Paused==!originalPaused && s.Config.Profiles[0].Mode==nextMode);
            check(mutated.Paused==!originalPaused && mutated.Config.Profiles[0].Mode==nextMode,
                "daemon IPC commands mutate pause and output mode");
            check(mutated.Config.Profiles[0].Rumble==0,"wheel mode and zero rumble commit in one packet");
            client.SetMode(0,originalMode,originalLevel);
            client.TogglePause();
            var restored=await WaitSnap(s=>s.Paused==originalPaused && s.Config.Profiles[0].Mode==originalMode);
            check(restored.Paused==originalPaused && restored.Config.Profiles[0].Mode==originalMode,
                "daemon IPC restores original state");

            var archive=await client.GetArchiveSnapshotAsync().WaitAsync(TimeSpan.FromSeconds(4));
            var components=await client.ReadComponentsAsync(false).WaitAsync(TimeSpan.FromSeconds(4));
            check(archive.Rows!=null && components.Length>0,"daemon IPC RPC calls succeed");
            check(initial.BoundShortcuts is {Length:Shortcut.Count} &&
                client.IsShortcutBound(Shortcut.Pause)==initial.BoundShortcuts[Shortcut.Pause] &&
                !client.IsShortcutBound(Shortcut.Mini),
                "daemon IPC propagates real BoundShortcuts rather than hardcoded true");

            client.QuitDaemon();
            await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(5));
            check(daemon.WaitForExit(10000) && daemon.ExitCode==0,$"daemon IPC QuitDaemon exits cleanly code={(daemon.HasExited?daemon.ExitCode:-1)}");
        }finally{
            client?.Dispose();
            if(!daemon.HasExited){
                try{daemon.Kill(entireProcessTree:true);}catch{}
                daemon.WaitForExit(3000);
            }
        }
        foreach(string badArgs in new[]{"--daemon-pid 999999","--daemon-pid 999999 --tray"}){
            using var badDaemonUi=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                Environment.ProcessPath!,badArgs){
                UseShellExecute=false,WorkingDirectory=AppContext.BaseDirectory
            })??throw new Exception("failed to launch D2X.UI.exe");
            try{
                bool exitedCleanly=badDaemonUi.WaitForExit(8000);
                int badCode=exitedCleanly?badDaemonUi.ExitCode:-1;
                check(exitedCleanly && badCode is 1 or 87,$"D2X.UI.exe {badArgs} exits cleanly without blocking dialog exited={exitedCleanly} code={badCode}");
            }finally{
                if(!badDaemonUi.HasExited){
                    try{badDaemonUi.Kill(entireProcessTree:true);}catch{}
                    badDaemonUi.WaitForExit(3000);
                }
            }
        }
    }
    static void Click(Button button){
        var peer=new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(button);
        ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer).Invoke();
    }
    static void InvokeAppRow(ListViewItem row){
        var item=Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(row);
        var invoke=item.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke);
        ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)invoke).Invoke();
    }
    static void CheckChrome(Window host,bool night,string name,Action<bool,string> check){
        check(host.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter {HasBorder:true,HasTitleBar:false},
            name+" native frame without title bar");
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,22000))return;
        check(DwmGetWindowAttribute(Handle(host),WindowChrome.DWMWA_WINDOW_CORNER_PREFERENCE,out int round,4)==0 &&
            round==WindowChrome.DWMWCP_ROUND && DwmGetWindowAttribute(Handle(host),WindowChrome.DWMWA_USE_IMMERSIVE_DARK_MODE,out int mode,4)==0 &&
            (mode!=0)==night,name+" DWM round and dark="+night);
    }
    async Task CheckOfferConversion(int count,Action<bool,string> check){
        FullscreenPath="";
        Config.Profiles.RemoveRange(1,Config.Profiles.Count-1);
        for(int i=1;i<count;i++)Config.Bind($@"D:\QuickBind\Existing{i}.exe");
        Reload(0);UseProfile(Config.Profiles[0]);
        full!.ResetBranches();
        FullscreenPath=$@"D:\QuickBind\Convert{count}.exe";
        full.Render(Demo,"");full.UpdateLayout();
        var dashed=full.FullscreenRoute??throw new Exception("missing dashed offer");
        for(int i=0;i<100 && (!dashed.Placed || dashed.Current!=dashed.Target);i++)await Task.Delay(12);
        var pos=dashed.Current;
        int unloads=0;
        dashed.Unloaded+=(_,_)=>unloads++;
        check(!dashed.Right && dashed.Current==dashed.Target && dashed.QuickPath==FullscreenPath,"stable dashed offer "+count);
        full.SmokeSignalTime=140;
        Click(dashed);
        for(int i=0;i<100 && dashed.QuickPath!=null;i++)await Task.Delay(10);
        await Task.Delay(110);
        check(Config.Profiles.Count==count+1 && ReferenceEquals(dashed.Tag,Edited) && dashed.IsLoaded && unloads==0 &&
            full.RouteLinks.Children.Contains(dashed) && full.RouteArt.Children.Contains(dashed.Art) &&
            Look.Branches.TryGetValue(dashed.Key,out var saved) && !saved.Right,"promoted owner and saved anchor "+count);
        check(!dashed.Right && dashed.Current==pos && dashed.Target==pos &&
            (!ProtocolVisual.Motion || full.Signal==dashed && dashed.HasSignal),
            $"offer stays in place ({count} profiles): {pos} -> {dashed.Current}, target={dashed.Target}");
        await Capture(full,"quick-promoted-"+count,0);
        full.SmokeSignalTime=null;
    }
    async Task CheckOobe(bool night,Action<bool,string> check){
        string suffix=night?"-dark":"";
        bool saved=false,closed=false;
        using var view=new OobeWindow(this,(login,silent)=>{saved=true;return Task.CompletedTask;},()=>closed=true);
        view.Open(true);
        await Capture(view.Root,"oobe-welcome"+suffix);
        check(view.Step==0 && !saved,"welcome only on explicit smoke request "+suffix);
        Click(view.Next);
        await Capture(view.Root,"oobe-drivers"+suffix);
        check(view.Step==1 && view.Drivers.Inventory.Length==4 && view.Drivers.Inventory.Count(d=>d.Installed)==1 &&
            view.Drivers.ActualWidth>500 && view.Drivers.ActualHeight>280,"four onboarding drivers visible "+suffix);
        Click(view.Drivers.Refresh);
        check(view.Drivers.Inventory[0].Installed && !view.Drivers.Inventory[1].Installed,"simulated refresh never probes hardware");
        foreach(string action in new[]{"安装驱动…","一键安装驱动…","一键自动安装"}){
            var install=Dashboard.PadControls(view.Drivers).OfType<Button>().Single(b=>b.Content as string==action);
            Click(install);
            view.Root.UpdateLayout();
        }
        check(view.Drivers.Inventory.All(d=>d.Installed),"all three simulated install actions refresh readiness");
        Click(view.Next);
        var host=view.Host;
        CheckChrome(host,night,"OOBE",check);
        var input=Microsoft.UI.Input.InputNonClientPointerSource.GetForWindowId(host.AppWindow.Id);
        var caption=input.GetRegionRects(Microsoft.UI.Input.NonClientRegionKind.Caption).Single();
        var dpi=Shell.WindowScale(host);
        var skipLeft=view.Skip.TransformToVisual(view.Root).TransformPoint(new(0,0)).X*dpi;
        check(caption.Width>400*dpi && caption.Width<=skipLeft+1 && caption.Height>30*dpi,"native draggable header excludes skip");
        check(view.Root.Margin==new Thickness(0) && view.Root.CornerRadius==new CornerRadius(0) &&
            Math.Abs(view.Root.ActualWidth*dpi-host.AppWindow.ClientSize.Width)<=1 &&
            Math.Abs(view.Root.ActualHeight*dpi-host.AppWindow.ClientSize.Height)<=1,"onboarding fills client");
        await Capture(view.Root,"oobe-guide"+suffix);
        // Inspect native client pixels, not the resampled marketing bitmap.
        await Capture(view.Root,"client-guide"+suffix,0,(pixels,w,h)=>{
            check(w==host.AppWindow.ClientSize.Width && h==host.AppWindow.ClientSize.Height,
                $"native client capture {w} x {h}");
            var c=((Microsoft.UI.Xaml.Media.SolidColorBrush)view.Root.Background).Color;
            bool matches=true;
            for(int y=0;y<h;y++)for(int x=0;x<w;x+=y==0 || y==h-1?1:w-1){
                int n=(y*w+x)*4;
                matches&=pixels[n]==c.B && pixels[n+1]==c.G && pixels[n+2]==c.R && pixels[n+3]==255;
            }
            check(matches,"onboarding four edges opaque "+suffix);
        });
        check(view.Step==2 && view.Next.Content is "开始使用 D2X","onboarding gesture guide "+suffix);
        Click(view.Next);
        for(int i=0;i<80 && !closed;i++)await Task.Delay(20);
        check(saved && closed,"onboarding completion");
        ShowWelcome();
        var skip=welcome!;
        await Task.Delay(240);
        Click(skip.Skip);
        for(int i=0;i<80 && welcome!=null;i++)await Task.Delay(20);
        check(welcome==null,"skip dismisses wizard without writing user settings");
    }
    async Task Smoke(){
        using var log=new StreamWriter(FileInApp("smoke-results.txt")){AutoFlush=true};
        void Check(bool ok,string label){
            if(!ok)throw new Exception(label);
            log.WriteLine("PASS "+label);
        }
        if(Environment.GetCommandLineArgs().Contains("--oobe-check")){
            foreach(bool night in new[]{false,true}){
                SetTheme(night,false);
                await CheckOobe(night,Check);
            }
            Check(true,"oobe complete");
            return;
        }
        if(Environment.GetCommandLineArgs().Contains("--tray-menu-check")){
            foreach(bool night in new[]{true,false}){
                SetTheme(night,false);
                Mode(OutputMode.XInput);
                await CheckTrayMenu(night,Check);
            }
            return;
        }
        if(Environment.GetCommandLineArgs().Contains("--toast-check")){
            foreach(bool night in new[]{true,false}){
                SetTheme(night,false);
                (active??Config.Profiles[0]).Mode=OutputMode.XInput;
                OnTrayScroll(-120,default);
                Check(toastLabel.Text=="输出 · DualShock 4","tray DS4 output label");
                await CheckToast(Check);
                File.Copy(FileInApp("tray-output.png"),FileInApp(night?"tray-dark.png":"tray-light.png"),true);
                var first=routeToast;
                AnimateToast(false);
                await Task.Delay(60);
                OnTrayScroll(120,default);
                Check(first==routeToast && routeToast!.Visible && !toastClosing,"tray reuses window during dismissal");
                await CheckToast(Check);
                AnimateToast(false);
                await Task.Delay(360);
                Check(!routeToast!.Visible,"tray hidden");
            }
            return;
        }
        if(Environment.GetCommandLineArgs().Contains("--startup-target")){
            var uiInfo=System.Diagnostics.FileVersionInfo.GetVersionInfo(Environment.ProcessPath!);
            var daemonInfo=System.Diagnostics.FileVersionInfo.GetVersionInfo(FileInApp("D2X.exe"));
            Check(typeof(App).Assembly.GetName().Name=="D2X.UI" && uiInfo.ProductName=="D2X" && daemonInfo.ProductName=="D2X" &&
                uiInfo.ProductVersion?.Split('+')[0]==daemonInfo.ProductVersion?.Split('+')[0] &&
                Dashboard.Repository=="https://github.com/Exusiai5kra/D2X" &&
                Release.Api=="https://api.github.com/repos/Exusiai5kra/D2X/releases","D2X.UI assembly, daemon identity and update endpoints");
            // The fullscreen scan can complete before Button has attached its content.
            var startupDirect=new Status(Note:"直连"){Released=true};
            compact.Render(startupDirect,"");
            var initial=compact.Bind.Content;
            Check(!compact.IsLoaded && compact.AddProcess.Visibility==Visibility.Collapsed,"quick add before first layout");
            FullscreenPath=@"D:\Games\Sample\Sample.exe";
            compact.Render(startupDirect with{Model="DualSense Edge"},"");
            Check(ReferenceEquals(initial,compact.Bind.Content) && compact.AddProcess.Text=="Sample" &&
                compact.AddProcess.Visibility==Visibility.Visible,"fullscreen discovery reuses the unloaded caption");
            FullscreenPath="";compact.Render(startupDirect,"");
            Check(ReferenceEquals(initial,compact.Bind.Content) && compact.AddProcess.Text=="" &&
                compact.QuickSchemeAdd.ContextFlyout==null,"early fullscreen exit clears caption and menu");
            // A cold, occluded window need not finish its first layout in 180 ms.
            // Subscribe before ShowQuick so a synchronous Loaded cannot be missed.
            var firstLayout=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnFirstLayout(object sender,RoutedEventArgs args)=>firstLayout.TrySetResult(true);
            compact.Loaded+=OnFirstLayout;
            var notices=new System.Collections.Concurrent.ConcurrentQueue<string>();
            using var blockedBar=new GameBarMonitor(_=>notices.Enqueue("unexpected result"),notices.Enqueue," blocked",3000);
            try{
                ShowQuick();Tick();
                await firstLayout.Task.WaitAsync(TimeSpan.FromSeconds(3));
            }finally{compact.Loaded-=OnFirstLayout;}
            Check(QuickVisible && compact.IsLoaded && ReferenceEquals(compact.AddProcess.Parent,initial),"same caption attached after first layout");
            Check(!blockedBar.Completion.IsCompleted,"panel ready without waiting for Game Bar");
            await blockedBar.Completion.WaitAsync(TimeSpan.FromSeconds(8));
            Check(notices.Count==1 && notices.Single().Contains("初始化超时") && QuickVisible,
                "blocked Game Bar activation falls back without hiding panel: "+string.Join(", ",notices));
            await CheckGameBar(Check);
            await CheckDaemonIpc(Check);
            const string appPath=@"E:\Library\Orbit\Game.exe";
            Check(compact.Page==null,"compact defers Editor/Page while ExpandCommand uses non-null host");
            var bindPicker=new GamePicker(Config,appPath);
            var binding=compact.ExpandCommand(bindPicker,compact.Bind);
            await Task.Delay(260);
            bindPicker.Populate([new(appPath,"Orbit",true,false),new(@"D:\Games\Game.exe","Other",true,true)]);
            Check(bindPicker.Rows.IsItemClickEnabled && bindPicker.SelectedPath==appPath && !bindPicker.Accepted,
                "fullscreen preselection does not bind");
            bindPicker.Query.Text="Orbit";
            // TextChanged and selection can arrive on different dispatcher turns on CI.
            long searchDeadline=Environment.TickCount64+2500;
            while(!binding.IsCompleted && !bindPicker.Accepted && Environment.TickCount64<searchDeadline &&
                (bindPicker.Rows.Items.Count!=1 || bindPicker.SelectedPath!=appPath))await Task.Delay(16);
            await Task.Delay(180); // Still observe the settled result for accidental auto-confirmation.
            bindPicker.UpdateLayout();
            Check(bindPicker.Rows.Items.Count==1 && bindPicker.SelectedPath==appPath && !binding.IsCompleted && !bindPicker.Accepted,
                $"single search result does not bind automatically: count={bindPicker.Rows.Items.Count}, selected={bindPicker.SelectedPath==appPath}, accepted={bindPicker.Accepted}, closed={binding.IsCompleted}");
            InvokeAppRow((ListViewItem)bindPicker.Rows.Items[0]);
            await binding.WaitAsync(TimeSpan.FromSeconds(3));
            Check(bindPicker.Accepted && bindPicker.SelectedPath==appPath,"click confirms preselected app");
            if(Environment.GetCommandLineArgs().Contains("--orb-motion") && ProtocolVisual.Motion &&
                new Windows.UI.ViewManagement.UISettings().AnimationsEnabled &&
                !new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast){
                SetTheme(true,false);
                var mini=compact.heroOrb!;
                compact.Render(new Status(Model:"DualSense Edge"){Released=true,PanelInput=true},"");
                async Task WaitGlow(Func<bool> ready){
                    long deadline=Environment.TickCount64+2000;
                    while(!ready() && Environment.TickCount64<deadline)await Task.Delay(16);
                }
                await WaitGlow(()=>mini.Exchange==1);
                await Capture(compact,"mini-glow-direct",80);
                var centre=mini.TransformToVisual(compact).TransformPoint(mini.OutputCenter);
                Check(mini.Exchange==1 && mini.HasGlow,"compact direct glow centred "+centre);
                mini.MoveAt(mini.OutputCenter);
                await WaitGlow(()=>mini.OutputScale>1.53);
                await Capture(compact,"mini-glow-hover",80,(pixels,w,h)=>{
                    // Geometry alone misses clipping by the card inside the scroller.
                    // The upper third of the purple falloff must not jump to black.
                    int x=(int)Math.Round(centre.X*w/compact.ActualWidth);
                    int y=(int)Math.Round(centre.Y*h/compact.ActualHeight);
                    int radius=(int)Math.Round(62*mini.OutputScale*compact.MiniOrb.ActualHeight/146*h/compact.ActualHeight);
                    int peak=0,contrast=0;
                    int Blue(int row)=>pixels[(row*w+x)*4];
                    for(int row=y-radius;row<y-radius*2/3;row++){
                        peak=Math.Max(peak,Math.Abs(Blue(row)-Blue(row-1)));
                        contrast=Math.Max(contrast,Blue(row)-Blue(y-radius));
                    }
                    Check(contrast>12 && peak<16,$"compact upper glow fades continuously: contrast={contrast} step={peak}");
                });
                var glow=(FrameworkElement)mini.GlowPlane.Children.Last();
                var glowBounds=glow.TransformToVisual(compact).TransformBounds(new(0,0,glow.ActualWidth,glow.ActualHeight));
                double clipTop=compact.DeviceScroll.TransformToVisual(compact).TransformPoint(default).Y;
                Check(mini.OutputScale>1.51 && glowBounds.Top>=clipTop && compact.DeviceScroll.ScrollableHeight<1,
                    $"compact hovered halo fits scroll viewport: glow={glowBounds} clipTop={clipTop}");
                CheckInput(compact.Pin,"compact pin above glow");
                CheckInput((Control)compact.FindName("Hide"),"compact hide above glow");
                CheckInput(compact.QuickSchemeToggle,"compact scheme above glow");
                mini.MoveAt(default);
                compact.Render(Demo with{Mode=OutputMode.XInput,Xbox=true},"");
                await WaitGlow(()=>mini.Exchange==0);
                await Capture(compact,"mini-glow-dual",80);
                Check(mini.Exchange==0 && mini.HasGlow,"compact split restores both glows");
            }
            for(int i=0;i<12;i++){
                FullscreenPath=i%2==0?@"D:\Games\Sample\Sample.exe":"";
                compact.Render(Demo with{Mode=OutputMode.XInput,Xbox=true},"");
                Check(ReferenceEquals(initial,compact.Bind.Content) && (compact.AddProcess.Visibility==Visibility.Visible)==(i%2==0)
                    && (compact.QuickSchemeAdd.ContextFlyout!=null)==(i%2==0),"quick add change "+i);
            }
            return;
        }
        const string vdf="\"InstallConfigStore\"\r\n{\r\n\t\"Other\"\t\"保留\"\r\n}\r\n";
        var testList=vdf.Replace("}\r\n","\t\"controller_blacklist\" \"054C/0DF2,123/abc\"\r\n}\r\n");
        var isolation=SteamIsolation.Edit(testList,true,[]);
        Check(isolation.added.Length==SteamIsolation.Models.Length-1 && !isolation.added.Contains("54c/df2") &&
            SteamIsolation.Edit(isolation.text,false,isolation.added).text==testList,"Steam preserves pre-existing ids, casing and unrelated values");
        Check(SteamIsolation.Edit(isolation.text,true,[]).added.Length==0,"Steam ignore list is idempotent");
        var testVdf=FileInApp("steam-testVdf/config.vdf");
        Directory.CreateDirectory(Path.GetDirectoryName(testVdf)!);
        File.WriteAllText(testVdf,vdf);
        bool blocked=false;
        try{SteamIsolation.Commit(testVdf,true,[],_=>{},()=>throw new IOException("running"));}catch(IOException){blocked=true;}
        Check(blocked && File.ReadAllText(testVdf)==vdf,"running Steam blocks writes");
        try{SteamIsolation.Commit(testVdf,true,[],_=>throw new IOException("save failed"),()=>{});}catch(IOException){}
        Check(File.ReadAllText(testVdf)==vdf,"Steam rollback on preference failure");
        string[] inserted=[];
        SteamIsolation.Commit(testVdf,true,[],ids=>inserted=ids,()=>{});
        Check(inserted.Length==SteamIsolation.Models.Length && inserted.All(File.ReadAllText(testVdf).Contains) &&
            Directory.GetFiles(Path.GetDirectoryName(testVdf)!,"config.vdf",SearchOption.AllDirectories).Length>=2,"Steam testVdf backed up and verified");
        SteamIsolation.Commit(testVdf,false,inserted,_=>{},()=>{});
        Check(!inserted.Any(File.ReadAllText(testVdf).Contains),"Steam testVdf restored");
        Check(ToastPoint(new(-1920,0,1920,1040),240,44,14)==new Windows.Graphics.PointInt32(-1080,982),"tray toast centered above secondary taskbar");
        bool HasFocus(Control c)=>ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(c.XamlRoot),c);
        Windows.Foundation.Rect BoundsOf(FrameworkElement item)=>item.TransformToVisual(full)
            .TransformBounds(new Windows.Foundation.Rect(0,0,item.ActualWidth,item.ActualHeight));
        void CheckInput(Control element,string name){
            var tree=element.XamlRoot.Content;
            var pt=element.TransformToVisual(tree).TransformPoint(new(element.ActualWidth/2,element.ActualHeight/2));
            var hits=Microsoft.UI.Xaml.Media.VisualTreeHelper.FindElementsInHostCoordinates(pt,tree).ToArray();
            DependencyObject? hit=hits.FirstOrDefault();
            while(hit!=null && hit!=element)hit=Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(hit);
            Check(hit==element && element.IsEnabled && element.IsHitTestVisible,
                $"hit {name} at {pt.X:F0},{pt.Y:F0} top={hits.FirstOrDefault()?.GetType().Name}");
        }
        var panelHandle=Handle(panelWindow);
        async Task WaitSheet(int toolId){
            long deadline=Environment.TickCount64+900;
            while(full.SheetMoving && Environment.TickCount64<deadline)await Task.Delay(12);
            if(full.SheetMoving)throw new TimeoutException($"Tool {toolId} stopped at {full.SheetProgress}, frames={full.SheetFrames}");
        }
        async Task WaitRing(Dashboard panel){
            // Ring geometry is committed by CompositionTarget.Rendering, not by a timer.
            long deadline=Environment.TickCount64+750;
            while(panel.RingMoving && Environment.TickCount64<deadline)await Task.Delay(10);
            if(panel.RingMoving)throw new TimeoutException($"Focus ring did not settle: width={panel.PadRing.Width}, target={panel.Magnet?.Name}");
        }
        async Task WaitPanel(bool small){
            var start=Environment.TickCount64;
            var background=SharedSurface;
            if(Expanding)Tick();
            while(Environment.TickCount64-start<1800 &&
                (capturingQuick || Expanding || QuickVisible!=small || FullVisible==small))
                await Task.Delay(8);
            Check(panelBackdrop.Connected && panelScene.Children[0]==background && background.Opacity==1 &&
                background.ActualWidth==panelHost.ActualWidth && background.ActualHeight==panelHost.ActualHeight,
                "shared backdrop covers target small="+small);
            Check(QuickVisible==small && FullVisible!=small,
                $"panel visibility small={small} quick={QuickVisible} full={FullVisible} expanding={Expanding} busy={Busy} id={transitionId} sequence={panelOrder} fades={completedFades} elapsed={Environment.TickCount64-start}ms");
            Check(Handle(panelWindow)==panelHandle && CurrentPanel.IsLoaded && CurrentPanel.Visibility==Visibility.Visible && (small?full:compact).Visibility==Visibility.Collapsed,"same HWND, one active layout small="+small);
            Check(!capturingQuick && !Expanding,$"motion completed small={small} elapsed={Environment.TickCount64-start}ms fadeOut={outTime} layout={layoutTime}");
            Check(NativeResizes==1 && stageCount==1 && stagedAtSize && HostSized() &&
                (!ProtocolVisual.Motion || completedFades==2 && panelOrder=="outStoryboard>move(0)>stage>inStoryboard" && skippedPanelTicks>0),
                $"single resize small={small} moves={NativeResizes} stages={stageCount} sized={stagedAtSize} fades={completedFades} order={panelOrder} suppressed={skippedPanelTicks}");
            var client=panelWindow.AppWindow.ClientSize;
            Check(CurrentPanel.ActualWidth==panelHost.ActualWidth && CurrentPanel.ActualHeight==panelHost.ActualHeight,
                $"panel size small={small} target={endBounds.Width}x{endBounds.Height} client={client.Width}x{client.Height} host={panelHost.ActualWidth}x{panelHost.ActualHeight} scale={Shell.WindowScale(panelWindow)}");
            var visual=Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(panelContent);
            Check(cancelPanelFade==null && panelContent.Opacity==1 && visual.Opacity==1 && visual.Scale==System.Numerics.Vector3.One &&
                visual.CenterPoint==System.Numerics.Vector3.Zero,"restored composition layer "+small);
            Check(!CurrentPanel.RingMoving,"initial pad highlight has no flight small="+small);
            Check(full.Root.Opacity==1 && panelHost.IsHitTestVisible && full.Opacity==1,
                $"layout released small={small} opacity={full.Opacity}");
            if(!small){
                var tools=BoundsOf(full.DockPill);
                var toggle=BoundsOf(full.QuickButton);
                var card=BoundsOf(full.SummaryCard);
                Check(Math.Abs(tools.Left-card.Left)<1.1 && Math.Abs(toggle.Right-card.Right)<1.1 &&
                    tools.Right<toggle.Left && Math.Abs(tools.Top+tools.Height/2-toggle.Top-toggle.Height/2)<1.1 &&
                    Math.Abs(toggle.Height-40)<1.1 && full.Dock.Children.Count==1,
                    $"footer aligned on release y={tools.Top:F1}/{toggle.Top:F1} gap={toggle.Left-tools.Right:F1}");
            }
        }
        async Task AuditPanel(Dashboard panel,string name){
            panel.UsePad();panel.UpdateLayout();
            var controls=Dashboard.PadControls(panel.PanelLayers).Where(c=>c.IsLoaded && c.ActualWidth>0 && c.ActualHeight>0).ToArray();
            panel.FocusHome();
            var found=new System.Collections.Generic.HashSet<Control>();
            var queue=new System.Collections.Generic.Queue<Control>();
            void Record(){
                if(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(panel.XamlRoot) is Control next && found.Add(next))queue.Enqueue(next);
            }
            var repaint=new RenderTargetBitmap();
            Record();
            while(queue.TryDequeue(out var current)){
                foreach(int direction in new[]{4,5,6,7}){
                    panel.FocusItem(current);
                    panel.PadPress(direction);
                    Record();
                }
                // Drain the focus and visual-state changes for this control before
                // queuing the next four directions on the occluded XAML thread.
                await repaint.RenderAsync(panelScene,16,16).AsTask().WaitAsync(TimeSpan.FromMilliseconds(650));
            }
            var missing=controls.Where(c=>!found.Contains(c)).Select(c=>c.Name+"/"+Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(c));
            var expected=panel==compact?new Control[]{panel.Bind,panel.QuickMap,panel.HomeRumble,panel.QuickSchemeToggle,
                panel.Theme,panel.Preferences,panel.MoreActions,panel.Full,panel.Pin,(Control)panel.FindName("Hide")}:[];
            Check((panel==compact?expected.All(controls.Contains) && !controls.Any(c=>c.Name=="OrbOutput"):controls.Length>10) && !missing.Any(),name+" D-pad connected "+controls.Length+" missing "+string.Join(",",missing));
            panel.ExitPad();
        }
        async Task CheckIsland(Dashboard panel,bool mini,bool darkTheme,Status connected){
            string name=(mini?"mini":"full")+(darkTheme?"-dark":"");
            var output=mini?OutputMode.DS5:OutputMode.DSE;
            var oldMode=Edited.Mode;
            Mode(output);Save();
            // The engine released HidHide and created no virtual target. Use opposite
            // physical and requested models to detect copying one glyph to both faces.
            var missing=connected with{Model=mini?"DualSense Edge":"DualSense",Mode=OutputMode.Direct,Xbox=false,
                Note="转换未就绪",AdminMode=output,Managed=false,Released=false,Warning=""};
            void Paint(Status s)=>panel.Render(s,PanelAlert(s));
            async Task WaitForExitMotion(){
                // A UI timer can run before the compositor delivers Completed under load.
                for(int i=0;i<40 && panel.IslandMoving;i++)await Task.Delay(15);
                Check(!panel.IslandMoving && panel.AdminIsland.Visibility==Visibility.Collapsed,"island exit completed "+name);
            }
            Windows.Foundation.Rect Box(FrameworkElement el)=>el.TransformToVisual(panel).TransformBounds(new(0,0,el.ActualWidth,el.ActualHeight));
            var reference=mini?(FrameworkElement)panel.MiniOrb:panel.SummaryCard;
            Paint(missing with{AdminMode=null});await Task.Delay(100);
            var before=Box(reference);
            var caption=Box(panel.CaptionRow);
            panel.UsePad();panel.FocusHome();
            var focus=Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(panel.XamlRoot);
            Paint(missing);
            Check(panel.AdminIsland.Visibility==Visibility.Visible && (!ProtocolVisual.Motion || panel.IslandMoving),
                "island enters without layout row "+name);
            await Task.Delay(360);
            var orb=panel.heroOrb!;
            void CheckPending(Status sample){
                var title=mini?panel.MiniOutputModel:panel.OutputModel;
                var detail=mini?panel.MiniOutputDetails:panel.OutputDetails;
                Check(!panel.OutputReady && title.Text=="未就绪" && detail.Text=="需要管理员权限" &&
                    IconState(sample,false)=="Waiting","pending Sony output and waiting tray "+name);
                Check(orb.SolidPair && orb.InputMatches(sample.Model) && orb.PendingGlyph(output) &&
                    orb.OutputAccent==ProtocolTheme.MutedGray && !orb.HasGlow && orb.CurrentLight==0,
                    "physical input and muted "+output+" glyph, no Xbox or direct ring "+name);
            }
            CheckPending(missing);
            var island=Box(panel.AdminIsland);
            var restart=Box(panel.AdminRestart);
            Check(restart.Top-island.Top>=5 && island.Bottom-restart.Bottom>=5,"admin button clears both edges "+name);
            Check(!panel.IslandMoving && !panel.WarningOpen && panel.AdminText.Text.StartsWith(output.ToString()) &&
                panel.IslandInk==ProtocolTheme.Label(output,darkTheme) && panel.AdminShield.Glyph=="\uE7BA" && island.Top>=22 &&
                ReferenceEquals(focus,Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(panel.XamlRoot)),
                "protocol warning triangle, no duplicate notice or focus steal "+name);
            Check(Box(reference)==before && Box(panel.CaptionRow)==caption && island.Left>0 && island.Right<panel.ActualWidth &&
                Math.Abs(island.Left+island.Right-panel.ActualWidth)<3 && !panel.AdminText.IsTextTrimmed &&
                (mini?island.Top>=Box(panel.Pin).Bottom+10 && panel.DeviceScroll.ScrollableHeight<1:
                    island.Left>Box(panel.Wordmark).Right && island.Right<Box(panel.MinimizePanel).Left),
                $"island fits {name} at {island} ref={Box(reference)} before={before} scroll={panel.DeviceScroll.ScrollableHeight}");
            panel.ExitPad();
            await Capture(panel,"admin-"+name,290);
            Check(panel.AdminRestart.IsTabStop && panel.AdminDismiss.IsTabStop,"island keyboard targets "+name);
            if(mini){
                panel.SetQuickSchemeOpen(true);Paint(missing);await Task.Delay(270);
                Check(panel.AdminIsland.Visibility==Visibility.Collapsed && panel.QuickSchemeOpen,"shade shields title from permission notice "+name);
                panel.SetQuickSchemeOpen(false);await Task.Delay(250);
                Check(panel.AdminIsland.Visibility==Visibility.Visible && dismissedAdmin==null,"closing shade restores pending permission notice "+name);
            }
            panel.UsePad();panel.FocusHome();
            for(int i=0;i<4 && !HasFocus(panel.AdminRestart);i++)panel.PadPress(4);
            Check(HasFocus(panel.AdminRestart),"pad reaches admin action "+name);
            int requests=0;
            SmokeAdminRequest=(tray,settings)=>{if(!tray && !settings && Busy)requests++;};
            try{
                Busy=true;Click(panel.AdminRestart);await Task.Delay(60);Busy=false;
                Check(requests==0,"busy ignores elevation "+name);
                panel.PadPress(1);await Task.Delay(100);
                Check(requests==1 && !Busy && !quitting && panel.AdminIsland.Visibility==Visibility.Visible &&
                    HasFocus(panel.AdminRestart),"declined admin request keeps current instance "+name);
            }finally{Busy=false;SmokeAdminRequest=null;}
            panel.PadPress(7);Check(HasFocus(panel.AdminDismiss),"pad reaches dismiss "+name);
            panel.PadPress(1);await Task.Delay(310);
            Paint(missing);
            CheckPending(missing);
            Check(panel.AdminIsland.Visibility==Visibility.Collapsed && dismissedAdmin==output && !panel.IslandMoving,
                "dismiss persists through next report "+name);
            Mode(OutputMode.XInput);Paint(connected);
            Mode(output);Paint(missing);
            Check(panel.AdminIsland.Visibility==Visibility.Visible,"returning to Sony rearms "+name);
            Paint(missing with{Warning="HidHide 正忙"});
            Check(panel.WarningOpen,"unrelated warning preserved "+name);
            Paint(missing with{AdminMode=null,Warning="请安装 HIDMaestro 驱动。"});await WaitForExitMotion();
            Check(panel.AdminIsland.Visibility==Visibility.Collapsed && panel.WarningOpen,"driver failure is not elevation "+name);
            Paint(missing);Paused=true;Paint(missing);Paused=false;
            await WaitForExitMotion();
            Check(panel.AdminIsland.Visibility==Visibility.Collapsed && !panel.IslandMoving,"pause cancels island "+name);
            Paint(missing);
            Paint(missing with{Mode=output,AdminMode=null,Note=output+" · 已连接"});
            await WaitForExitMotion();
            Check(panel.OutputReady && orb.MorphMode==output && orb.SolidPair && orb.HasGlow &&
                orb.OriginalBoostFaces() && (mini?panel.MiniOutputModel:panel.OutputModel).Text==Dashboard.OutputName(output),
                "ready Sony output restores active glyph and light "+name);
            Paint(missing);Paint(missing with{Raw=null});await WaitForExitMotion();
            Check(panel.AdminIsland.Visibility==Visibility.Collapsed,"disconnect clears island "+name);
            Mode(oldMode);Save();Paint(connected);panel.ExitPad();await Task.Delay(360);
        }
        async Task TrayCycles(int count){
            var original=Handle(panelWindow);
            for(int i=0;i<count;i++){
                TrayAction(2);
                Tick();
                await Task.Delay(180);
                Check(FullVisible && full.Presenting && !compact.Presenting && full.IsLoaded && Handle(panelWindow)==original,"restored resident window "+i);
                full.Render(Demo with{Mode=OutputMode.XInput},"");
                full.Render(Demo with{Released=true,Mode=OutputMode.Direct},"");
                await Task.Delay(75);
                log.WriteLine("closing via caption "+i);
                Click(full.ClosePanel);
                await Task.Delay(160);
                Check(panelWindow.AppWindow!=null && Handle(panelWindow)==original,"caption preserves window "+i);
                Tick();
                Check(!FullVisible && shell!.HasTray && !logging && !quitting,"caption hides to tray "+i);
                Check(!full.Presenting && !compact.Presenting && !full.FlowVisible && full.RadarPhase==0 && !full.AlignmentPending && !full.UsingPad,"hidden motion stopped "+i);
                TrayAction(1);
                for(int frame=0;frame<60 && (!QuickVisible || !compact.IsLoaded);frame++)await Task.Delay(16);
                Check(QuickVisible && compact.IsLoaded,"quick panel after close "+i);
                HideQuick();Tick();
                await Task.Delay(120);
            }
            await Task.Delay(1500);
            TrayAction(2);Tick();await Task.Delay(200);
            Check(Handle(panelWindow)==original && FullVisible && logging,"tray cycles complete");
        }
        async Task CheckDockFocus(){
            var entry=BoundsOf(full.SectionLink(Dashboard.OutputPage));
            var openingRing=BoundsOf(full.PadRing);
            Check(HasFocus(full.SectionLink(Dashboard.OutputPage)) && full.PadRing.Visibility==Visibility.Visible &&
                Math.Abs(openingRing.Left-entry.Left)<1.1 && Math.Abs(openingRing.Width-entry.Width)<1.1,
                $"first icon follows expanding dock ring={openingRing} target={entry}");
            full.FocusItem(full.SectionLink(Dashboard.OverviewPage));
            full.PadPress(7);await Task.Delay(410);
            var ring=BoundsOf(full.PadRing);
            var more=BoundsOf(full.ToolStandby);
            Check(!full.ToolsExpanded && HasFocus(full.ToolStandby) && full.PadRing.Visibility==Visibility.Visible &&
                Math.Abs(ring.Left-more.Left)<1.1,
                $"arrow focus follows retracting dock open={full.ToolsExpanded} focus={HasFocus(full.ToolStandby)} ring={ring} target={more}");
        }
        async Task CheckShadeFocus(){
            Windows.Foundation.Rect ShadeBounds(FrameworkElement el)=>el.TransformToVisual(compact)
                .TransformBounds(new Windows.Foundation.Rect(0,0,el.ActualWidth,el.ActualHeight));
            int existingPlans=Config.Profiles.Count;
            for(int n=0;n<9;n++)Config.Profiles.Add(new Profile{Detached=true,Name="Shade "+n});
            RefreshLabels();compact.RebuildQuickSchemeList();await Task.Delay(100);
            var firstRow=(Button)compact.QuickSchemeList.Children[0];
            compact.FocusItem(firstRow);await Task.Delay(180);
            compact.SquareCursor(true,100);compact.SquareCursor(false,450);
            Check(compact.Magnet==firstRow,"shade captures free cursor rather than underlying orb");
            compact.FocusItem(compact.QuickAuto);compact.FocusItem(firstRow);
            for(int n=0;n<24;n++)compact.PadScroll(127,1000+n*10);
            compact.PadScroll(0,1250);await Task.Delay(280);
            var visibleFocus=Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(compact.XamlRoot) as Button;
            Check(compact.ShadeScroll.VerticalOffset>100 && visibleFocus!=null && visibleFocus!=firstRow &&
                compact.QuickSchemeList.Children.Contains(visibleFocus) &&
                ShadeBounds(visibleFocus).Top>=ShadeBounds(compact.ShadeScroll).Top-1 &&
                ShadeBounds(visibleFocus).Bottom<=ShadeBounds(compact.ShadeScroll).Bottom+1,
                $"shade scroll keeps focus visible offset={compact.ShadeScroll.VerticalOffset} row={visibleFocus?.Tag is Profile shadeProfile && shadeProfile.Detached}");
            UseProfile(Config.Profiles[^1]);
            Check(((FontIcon)((Grid)((Button)compact.QuickSchemeList.Children[^1]).Content).Children[0]).Glyph=="\uE73E" &&
                ((FontIcon)((Grid)firstRow.Content).Children[0]).Glyph!="\uE73E" &&
                ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(compact.XamlRoot),visibleFocus),"open shade updates active checkmark in place");
            UseProfile(null);Config.Profiles.RemoveRange(existingPlans,9);RefreshLabels();compact.RebuildQuickSchemeList();
            compact.FocusItem(compact.QuickSchemeCollapse);
        }
        void CheckMovedBinding(string boundPath){
            Observe(@"C:\Windows\explorer.exe");UseProfile(Edited);
            var originalOwner=Edited;
            Config.Profiles.Add(new Profile{Detached=true,Name="Move fixture"});
            Reload(2);AttachApplication(boundPath);
            Observe(boundPath);Apply(true);
            Check(!Manual && originalOwner.Detached && Config.Owner(boundPath)==2 && active==Edited,"moving last binding clears manual lock on source");
            Select(1);AttachApplication(boundPath);
            Check(ReferenceEquals(Config.Resolve(boundPath,null,_=>false),Edited),"moved binding resolves to new owner");
            Config.Profiles.RemoveAt(2);Observe(@"C:\Windows\explorer.exe");Reload(1);Change();
        }
        async Task CheckManagerMenu(){
            var managerRow=(Button)full.ProfileRows.Children[1];
            full.UsePad();full.FocusItem(managerRow);full.PadPress(7);await Task.Delay(260);
            Check(full.PlanToolsMenu.IsOpen && HasFocus(full.Import) && index==1 && !Manual,$"pad right opens selected plan tools without applying open={full.PlanToolsMenu.IsOpen} index={index} manual={Manual} focused={HasFocus(full.Import)}");
            full.PadPress(5);await Task.Delay(80);
            Check(HasFocus((Control)full.PlanToolsMenu.Items[1]),"pad moves through plan menu");
            full.PadPress(2);await Task.Delay(260);
            Check(!full.PlanToolsMenu.IsOpen && HasFocus(managerRow),"plan menu returns focus to row");
            Select(0);
        }
        Check(General is {Silent:true,FloatingApps:false,PadNavigation:false,FnPanel:false,SteamInputGuard:true,SteamAdded:null}
            && !Manage && Edited.Mode==OutputMode.Direct,"fresh UI defaults without applying device or Steam changes");
        // Navigation and Fn scenarios deliberately opt in after checking the real defaults.
        SaveGeneral(General with{PadNavigation=true,FnPanel=true});
        if(Environment.GetCommandLineArgs().Contains("--arc-input")){
            ShowQuick();Tick();await Task.Delay(260);
            compact.UsePad();compact.SetQuickSchemeOpen(true);await Task.Delay(310);
            await CheckShadeFocus();compact.PadPress(2);await Task.Delay(280);
            Config.Bind(@"D:\Games\InputFixture.exe");Reload(0);ShowFull();
            full.Navigate(Dashboard.OutputPage);await Task.Delay(350);
            await CheckManagerMenu();
            Select(1);CheckMovedBinding(Edited.Exe);
            log.WriteLine("PASS arc input complete");return;
        }
        if(ProbeMorph){await ProbeDisplay(log,Check);return;}
        if(Environment.GetCommandLineArgs().Contains("--tray-cycle")){
            Look.FlowLight=true;ApplyAppearance(false);
            await TrayCycles(8);
            return;
        }

        if(Environment.GetCommandLineArgs().Contains("--orbit-check")){
            SaveGeneral(General with{FloatingApps=true});
            SetTheme(true,false);Mode(OutputMode.XInput);ShowFull();full.Navigate(Dashboard.OverviewPage);Tick();
            var xbox=Demo with{Mode=OutputMode.XInput,Xbox=true,Note="XInput · 已连接"};
            full.Render(xbox,"");await Task.Delay(350);
            Check(General.FloatingApps && full.ProcessSky.Children.Count>0,$"floating apps after opt-in enabled={General.FloatingApps} scans={full.ProcessScans} size={full.ProcessSky.ActualWidth}x{full.ProcessSky.ActualHeight} presenting={full.Presenting}");
            var mainOrb=full.heroOrb!;
            if(ProtocolVisual.Motion){
                var main=(Dashboard.PlanCallout)full.ActiveLink;
                var add=(Dashboard.PlanCallout)full.AddRoute;
                // Initial typography and telemetry can still change the sky height.
                for(int i=0;i<100 && add.Current!=add.Target;i++)await Task.Delay(10);
                var start=add.Current;
                Check(start==add.Target && Math.Abs(start.Y-full.VanishingPoint.Y)<.01,$"initial layout settled {start}");
                var demo=new Profile{Exe=@"D:\Demo\Motion\Motion.exe"};
                Config.Profiles.Add(demo);full.Sync();full.UpdateLayout();
                Check(full.AddRoute==add && add.Current==start && Math.Abs(add.Target.Y-start.Y)>20,
                    $"insert retains new-plan line at {start.Y:F1}, destination={add.Target.Y:F1}");
                for(int i=0;i<50 && Math.Abs(add.Current.Y-start.Y)<3;i++)await Task.Delay(6);
                var mid=add.Current;
                Check(mid.Y>start.Y && mid.Y<add.Target.Y && Math.Abs(Canvas.GetTop(add)+32-mid.Y)<1,
                    $"existing label travels with its line mid={mid.Y:F1}");
                await Capture(full,"branch-sliding",0);
                var prior=add.Current;
                Config.Profiles.Remove(demo);full.Sync();full.UpdateLayout();
                Check(full.AddRoute==add && add.Current==prior && add.Target==start && full.ActiveLink==main,
                    $"remove from {prior} now={add.Current}, target={add.Target}, start={start}, same={full.AddRoute==add}/{full.ActiveLink==main}");
                for(int i=0;i<95 && add.Current!=start;i++)await Task.Delay(10);
                Check(add.Current==start && Math.Abs(Canvas.GetTop(add)+32-start.Y)<1,"reflow returns to exact position");
            }
            async Task CheckMore(Dashboard panel,string tag){
                panel.UsePad();panel.FocusItem(panel.MoreActions);
                panel.ActionsMenu.ShowAt(panel.MoreActions);await Task.Delay(450);
                var root=Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(panel.XamlRoot)
                    .LastOrDefault(p=>p.IsOpen)?.Child;
                Check(panel.ActionsMenu.IsOpen && root!=null && root.ActualSize.X>150 && root.ActualSize.Y is >65 and <110 &&
                    panel.ActionsMenu.Items.OfType<MenuFlyoutItem>().Select(it=>it.Text).SequenceEqual(new[]{"重新连接","退出 D2X"}),
                    $"more popup {tag} {root?.ActualSize}");
                await Capture(root!,"more-"+tag,0);
                panel.PadPress(2);await Task.Delay(210);
                Check(!panel.ActionsMenu.IsOpen,"more dismiss "+tag);
                panel.ExitPad();
            }
            await CheckMore(full,"full");
            full.Render(xbox,"");
            bool animateLight=ProtocolVisual.Motion && Environment.GetCommandLineArgs().Contains("--orb-motion");
            if(animateLight && !new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast){
                bool wasEnabled=Manage;
                Manage=false;
                Click(full.ManageDevice);
                var shield=BoundsOf(full.ManageDevice);
                var wave=full.TakeoverWave;
                var mask=full.TakeoverMask;
                var scale=full.TakeoverScale;
                double cx=Canvas.GetLeft(wave)+wave.Width/2,cy=Canvas.GetTop(wave)+wave.Height/2;
                Check(Manage && mask.Visibility==Visibility.Visible && !mask.IsHitTestVisible &&
                    Math.Abs(cx-shield.Left-shield.Width/2)<1 && Math.Abs(cy-shield.Top-shield.Height/2)<1,
                    $"takeover wave starts at shield ({cx:F1},{cy:F1}), input passes through");
                for(int i=0;i<70 && scale.ScaleX<.28;i++)await Task.Delay(8);
                Check(scale.ScaleX is >0 and <1 && scale.ScaleY==scale.ScaleX,"takeover expands evenly");
                await Capture(full,"takeover-spreading",0);
                for(int i=0;i<90 && scale.ScaleX<1;i++)await Task.Delay(8);
                double farX=Math.Max(cx,full.ActualWidth-cx),farY=Math.Max(cy,full.ActualHeight-cy);
                Check(scale.ScaleX==1 && wave.Width/2>Math.Sqrt(farX*farX+farY*farY) && mask.Opacity>.15,
                    "green covers all corners before fading");
                await Capture(full,"takeover-covered",0);
                for(int i=0;i<100 && mask.Visibility==Visibility.Visible;i++)await Task.Delay(10);
                Check(mask.Visibility==Visibility.Collapsed && mask.Opacity==0,"takeover tint fades completely");
                Click(full.ManageDevice);
                for(int i=0;i<70 && mask.Opacity<.1;i++)await Task.Delay(8);
                Check(!Manage && mask.Visibility==Visibility.Visible && mask.Opacity is >0 and <.31 &&
                    full.ReleaseWave.Data is Microsoft.UI.Xaml.Media.PathGeometry {Figures.Count:1},"disable fades the full surface to green");
                await Capture(full,"release-tint",0);
                for(int i=0;i<90 && full.ReleaseWave.Data is not Microsoft.UI.Xaml.Media.PathGeometry {Figures.Count:2};i++)await Task.Delay(8);
                await Task.Delay(140);
                Check(full.ReleaseWave.Data is Microsoft.UI.Xaml.Media.PathGeometry {Figures.Count:2} && mask.Opacity>.25,
                    "disable opens transparent disc inside full tint");
                await Capture(full,"release-spreading",0);
                for(int i=0;i<100 && mask.Visibility==Visibility.Visible;i++)await Task.Delay(10);
                Check(mask.Visibility==Visibility.Collapsed && full.ReleaseWave.Data==null,"release mask clears after last corner");
                Click(full.ManageDevice);
                for(int i=0;i<80 && scale.ScaleX<.32;i++)await Task.Delay(8);
                double growing=scale.ScaleX,alpha=mask.Opacity;
                var shieldInk=full.ShieldColor;
                Click(full.ManageDevice);
                Check(!Manage && mask.Visibility==Visibility.Visible && full.ReleaseWave.Data==null &&
                    growing is >0 and <1 && scale.ScaleX==growing && mask.Opacity==alpha && full.ShieldColor==shieldInk,
                    "mid-expansion reversal keeps radius, opacity and shield color");
                for(int i=0;i<60 && scale.ScaleX==growing;i++)await Task.Delay(8);
                Check(scale.ScaleX<growing,"expansion contracts instead of opening a full mask");
                for(int i=0;i<100 && mask.Visibility==Visibility.Visible;i++)await Task.Delay(10);
                Click(full.ManageDevice);
                for(int i=0;i<130 && (scale.ScaleX<1 || mask.Opacity>=alpha);i++)await Task.Delay(8);
                double dim=mask.Opacity;
                Click(full.ManageDevice);
                Check(!Manage && dim>0 && dim<alpha && mask.Opacity==dim,$"reverse fade restores light without clearing dim={dim} before={alpha} now={mask.Opacity} manage={Manage}");
                for(int i=0;i<130 && (full.ReleaseWave.Data==null || full.WaveProgress<.26);i++)await Task.Delay(8);
                double hole=full.WaveProgress;
                var shape=full.ReleaseWave.Data;
                Click(full.ManageDevice);
                Check(Manage && hole is >0 and <1 && full.WaveProgress==hole && full.ReleaseWave.Data==shape &&
                    mask.Opacity==alpha,"reverse release keeps current hole and opacity");
                for(int i=0;i<60 && full.WaveProgress==hole;i++)await Task.Delay(8);
                Check(full.WaveProgress<hole,"reverse release closes the hole before fading");
                for(int i=0;i<120 && mask.Visibility==Visibility.Visible;i++)await Task.Delay(10);
                Click(full.ManageDevice);
                for(int i=0;i<80 && mask.Opacity<.08;i++)await Task.Delay(8);
                dim=mask.Opacity;
                Click(full.ManageDevice);
                Check(Manage && dim>0 && dim<alpha && mask.Opacity==dim,"release fade-in reverses from displayed opacity");
                for(int i=0;i<120 && mask.Visibility==Visibility.Visible;i++)await Task.Delay(10);
                Check(mask.Visibility==Visibility.Collapsed,"rapid toggle leaves no overlay");
                Click(full.ManageDevice);
                for(int i=0;i<80 && mask.Opacity<.12;i++)await Task.Delay(8);
                var beforeSwitch=mask.Opacity;
                full.OverclockWave(true,mainOrb);
                Check(beforeSwitch>0 && mask.Opacity==beforeSwitch && wave.Fill is Microsoft.UI.Xaml.Media.SolidColorBrush green &&
                    green.Color==ProtocolTheme.XInput,"switching wave source retains current frame");
                for(int i=0;i<100 && (wave.Fill as Microsoft.UI.Xaml.Media.SolidColorBrush)?.Color!=ProtocolTheme.DSE;i++)await Task.Delay(8);
                Check((wave.Fill as Microsoft.UI.Xaml.Media.SolidColorBrush)?.Color==ProtocolTheme.DSE,"wave hands off to purple");
                for(int i=0;i<140 && mask.Visibility==Visibility.Visible;i++)await Task.Delay(10);
                SetManage(wasEnabled);full.Render(xbox,"");await Task.Delay(320);
            }
            double connectedLight=mainOrb.CurrentLight;
            Check(mainOrb.HasGlow && connectedLight>0,"test begins with glowing output");
            async Task MidLight(bool up){
                if(!animateLight)return;
                for(int k=0;k<45 && (up?mainOrb.CurrentLight<connectedLight*.28:mainOrb.CurrentLight>connectedLight*.72);k++)
                    await Task.Delay(8);
                double mid=mainOrb.CurrentLight;
                Check(mid>0 && mid<connectedLight && mainOrb.HasGlow && mainOrb.Exchange==0 && mainOrb.SweepDirectionX==0,
                    $"pause light rising={up} intermediate={mid:F3} peak={connectedLight:F3}");
                await Capture(full,up?"resume-mid":"pause-mid",0);
            }
            Check(mainOrb.MiddleAt(mainOrb.InputCenter) && Paused,"middle input pauses");
            full.Render(xbox with{Released=true,Mode=OutputMode.Direct,Raw=null},"");
            await MidLight(false);
            for(int k=0;k<50 && mainOrb.HasGlow;k++)await Task.Delay(12);
            Check(!mainOrb.HasGlow && mainOrb.CurrentLight==0,"pause fades out completely");
            await Capture(full,"paused",0);
            Check(mainOrb.MiddleAt(mainOrb.InputCenter) && !Paused,"middle input resumes");
            full.Render(xbox with{Released=true,Mode=OutputMode.Direct,Raw=null},"");
            Check(mainOrb.SolidPair && !mainOrb.HasGlow,"stale release keeps paused solid pair");
            full.Render(new Status(),"");
            Check(mainOrb.SolidPair && !mainOrb.HasGlow,"first empty reconnect sample keeps both faces solid");
            await Capture(full,"resume-pending",20);
            full.Render(xbox,"");
            Check(mainOrb.HasGlow && mainOrb.SweepDirectionX==0 && mainOrb.Exchange==0,"resume with stale direct frame restores color without sweep");
            await MidLight(true);
            for(int k=0;k<50 && mainOrb.CurrentLight!=connectedLight;k++)await Task.Delay(12);
            Check(mainOrb.CurrentLight==connectedLight,"resume reaches original glow");
            await Capture(full,"resumed",0);
            if(animateLight){
                mainOrb.MiddleAt(mainOrb.InputCenter);full.Render(xbox,"");
                await Task.Delay(100);
                double previous=mainOrb.CurrentLight;
                mainOrb.MiddleAt(mainOrb.InputCenter);full.Render(xbox,"");
                Check(previous>0 && previous<connectedLight && Math.Abs(mainOrb.CurrentLight-previous)<.001,"reverse glow from current light");
                await Task.Delay(360);
            }
            bool initialAuto=AutomaticProfiles;
            Mode(OutputMode.Direct);
            var passthrough=xbox with{Mode=OutputMode.Direct,Raw=null,Released=true};
            full.Render(passthrough,"");await Task.Delay(550);
            Check(mainOrb.SingleRing && mainOrb.HasGlow,"direct is one lit ring");
            Check(mainOrb.MiddleAt(mainOrb.OutputCenter) && Paused && AutomaticProfiles==initialAuto,"middle ring pauses rather than toggling automatic");
            full.Render(passthrough,"");await Task.Delay(370);
            Check(mainOrb.SingleRing && !mainOrb.HasGlow && mainOrb.CurrentLight==0 && mainOrb.OutputAccent==ProtocolTheme.MutedGray,
                "paused direct stays a single unlit gray ring");
            await Capture(full,"direct-paused",0);
            Check(mainOrb.MiddleAt(mainOrb.OutputCenter) && !Paused && AutomaticProfiles==initialAuto,"middle ring resumes direct");
            full.Render(passthrough,"");await Task.Delay(350);
            Check(mainOrb.SingleRing && mainOrb.HasGlow && mainOrb.OutputAccent==ProtocolTheme.DSE,"direct ring lights without splitting");
            await Capture(full,"direct-resumed",0);
            Mode(OutputMode.XInput);full.Render(xbox,"");await Task.Delay(540);
            Check(mainOrb.MiddleAt(mainOrb.OutputCenter) && !Paused && AutomaticProfiles!=initialAuto,"split output middle still toggles automatic");
            mainOrb.MiddleAt(mainOrb.OutputCenter);await Task.Delay(850);
            Check(mainOrb.RightAt(mainOrb.OutputCenter) && !General.FloatingApps,"right output disables floating applications");
            await Task.Delay(410);
            Check(mainOrb.RightAt(mainOrb.InputCenter) && !General.FloatingApps,"refresh never toggles visibility");
            Check(mainOrb.RightAt(mainOrb.OutputCenter) && General.FloatingApps,"right output enables floating applications");
            await Capture(full,"floating-processes",700);
            var chips=full.ProcessSky.Children.OfType<Button>().ToArray();
            Check(chips.Length is >=1 and <=4 && chips.All(b=>b.IsTabStop && b.ActualWidth>0),"floating candidates have pad stops");
            Check(chips.All(b=>b.Content is TextBlock caption && !caption.Text.Contains(".exe") && caption.Text!="未命名应用"),"application labels instead of process names");
            long padTime=0;
            var rawPad=new PadInput{Route=new(true,false,false,k=>{
                if(k is PadInput.DragStart or PadInput.DragEnd or PadInput.DragCancel)full.PadDrag(k);
                else if((k&PadInput.StickSample)!=0)full.PadStick((k&255)-128,((k>>8)&255)-128,padTime);
                else if(k>=PadShortcuts.Command)RunShortcut(k-PadShortcuts.Command,true);
                else full.PadPress(k);
            },Cursor:true,FullPanel:true,Bindings:General.Buttons)};
            void Sample(int buttons=0,byte rt=0,byte lx=128,int ms=16,byte lt=0){
                padTime+=ms;
                rawPad.Read(Demo.Raw!.Value with{Bits=buttons,RT=rt,LX=lx,LT=lt},Edited,true,false,padTime);
            }
            void Arrow(int key){Sample(1<<key);Sample();}
            full.UsePad();full.FocusHome();Sample();
            var firstPlan=(Dashboard.PlanCallout)full.ActiveLink;
            Arrow(4);
            Check(HasFocus(firstPlan),"map up enters plan field");
            firstPlan.SetHover(true);full.UpdateLayout();
            Arrow(7);
            await Task.Delay(370);
            Check(HasFocus(full.AddRoute) && firstPlan.HoverLight==0 && ((Dashboard.PlanCallout)full.AddRoute).HoverLight>.9 &&
                !Dashboard.PadControls(full.PanelLayers).Contains(full.RenameLine),"right moves glow off mouse-hovered plan and closes pointer commands");
            await Capture(full,"pad-cross",0);
            Arrow(7);Check(!HasFocus(full.AddRoute),"right exits rightmost plan");
            full.FocusItem(firstPlan);Arrow(6);
            Check(!HasFocus(firstPlan),"left exits leftmost plan");
            full.FocusItem(firstPlan);Arrow(5);
            Check(HasFocus(full.ManageDevice),"down exits plan to footer with background apps visible");
            Arrow(4);Arrow(4);
            Check(HasFocus(full.MinimizePanel),"top plan reaches caption");
            Arrow(5);Arrow(4);
            Check(HasFocus(firstPlan),"caption to footer to plan");
            for(int i=0;i<4;i++)Sample(lx:255);
            Sample();await Task.Delay(270);
            Check(full.Magnet!=firstPlan && firstPlan.HoverLight==0 &&
                (full.Magnet!=null || full.PadRing.Visibility==Visibility.Visible),
                $"stick leaves label in four samples, x={full.CursorPoint.X:F1} end={BoundsOf(firstPlan).Right:F1}");
            full.FocusHome();Arrow(6);
            var chip=chips.Cast<Dashboard.AppLabel>().Single(c=>HasFocus(c));
            Check(HasFocus(chip) && chip.Held,"focus locks background app during rotation");await Task.Delay(120);
            Check(!ProtocolVisual.Motion || chip.Opacity is >.38 and <1,"300ms fade still in flight");
            await Capture(full,"floating-hover",310);
            Check(chip.Opacity==1 && !chip.UseSystemFocusVisuals && Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementChildVisual(chip)!=null,"preview without a focus box");
            byte away=Canvas.GetLeft(chip)<full.VanishingPoint.X?(byte)255:(byte)0;
            for(int i=0;i<6;i++)Sample(lx:away);
            Sample();await Task.Delay(380);
            Check(full.Magnet!=chip && !chip.Held && Math.Abs(chip.Opacity-.38)<.01,
                $"stick releases floating text and rotation held={chip.Held} opacity={chip.Opacity:F2}");
            full.FocusHome();full.FocusItem(chip);
            int scans=full.ProcessScans;
            double fixedX=Canvas.GetLeft(chip),fixedY=Canvas.GetTop(chip);
            Check(mainOrb.RightAt(mainOrb.InputCenter),"right input refresh");
            await Task.Delay(120);
            Check(full.ProcessScans==scans+1 && HasFocus(chip) && full.ProcessSky.Children.Contains(chip) &&
                Canvas.GetLeft(chip)==fixedX && Canvas.GetTop(chip)==fixedY,"refresh scans immediately and retains focused label");
            var freeChip=chips.Cast<Dashboard.AppLabel>().FirstOrDefault(c=>c!=chip);
            if(freeChip!=null && ProtocolVisual.Motion){
                double start=Canvas.GetLeft(freeChip);
                freeChip.Glide(new(start>full.ActualWidth/2?-.5:.5,0));
                await Task.Delay(370);
                Check(Math.Abs(Canvas.GetLeft(freeChip)-start)>32 && !freeChip.Held,"app label coasts and settles");
            }
            double Spring(double x)=>Dashboard.SpringEdge(x,-5,300,true);
            Check(Spring(120)==115 && Spring(38)-33>0 && 12-Spring(12)<38-Spring(38) && Spring(1)>.8 &&
                Dashboard.SpringEdge(25,-20000,300,true)==0 && Dashboard.SpringEdge(280,20000,300,true)==300 &&
                Dashboard.SpringEdge(0,11,300,true)==11,"spring: free interior, progressive edges, bounded and no sticking");
            var textA=new Windows.Foundation.Rect(100,80,62,18);
            var textB=new Windows.Foundation.Rect(100,103,62,18);
            var strong=Dashboard.LabelPush(textA,textB,true);var lightPush=Dashboard.LabelPush(textA,textB,false);
            Check(strong.Y>lightPush.Y && lightPush.Y>0 && Dashboard.LabelPush(textB,textA,true).Y<0,
                $"strong profile and soft app repulsion {strong.Y:F2}/{lightPush.Y:F2}");
            if(freeChip!=null){
                var orbCorner=mainOrb.TransformToVisual(full.ProcessSky).TransformPoint(new(14,14));
                Canvas.SetLeft(freeChip,orbCorner.X-freeChip.Width*.5);Canvas.SetTop(freeChip,orbCorner.Y-freeChip.Height*.5);
                full.UpdateLayout();
                CheckInput(freeChip,"drag label inside transparent orb corner");
                var center=mainOrb.TransformToVisual(full.ProcessSky).TransformPoint(mainOrb.InputCenter);
                double grabX=freeChip.Width*.33,grabY=freeChip.Height*.4;
                freeChip.BeginMove(new(Canvas.GetLeft(freeChip)+grabX,Canvas.GetTop(freeChip)+grabY));
                foreach(int sign in new[]{1,-1}){
                    freeChip.DragTo(new(3000*sign,3000*sign));
                    freeChip.DragTo(new(2800*sign,2600*sign));
                    freeChip.DragTo(new(144,102));
                    Check(Math.Abs(Canvas.GetLeft(freeChip)+grabX-144)<.01 && Math.Abs(Canvas.GetTop(freeChip)+grabY-102)<.01,
                        "app label returns to original grab after two-axis overshoot "+sign);
                }
                double minGap=double.MaxValue;
                for(double u=center.X-150;u<=center.X;u+=3){
                    freeChip.DragTo(new(u,center.Y));
                    minGap=Math.Min(minGap,full.OrbClearance(freeChip));
                }
                Check(minGap>4 && Canvas.GetLeft(freeChip)+freeChip.Width<center.X,$"app blocked by arc, min clearance={minGap:F2}");
                await Capture(full,"app-arc-contact",0);
                freeChip.DragTo(new(145,115));
                Check(Math.Abs(Canvas.GetLeft(freeChip)+grabX-145)<.01 && Math.Abs(Canvas.GetTop(freeChip)+grabY-115)<.01,
                    "app returns to grab after orb contact");
                freeChip.DragTo(new(center.X,center.Y));
                freeChip.Glide(default);await Task.Delay(260);
                Check(full.OrbClearance(freeChip)>13,"label settles outside orb");
                CheckInput(freeChip,"drag after orb repulsion");
                await Capture(full,"orb-repulsion",0);
                var beside=mainOrb.TransformToVisual(full.ProcessSky).TransformPoint(new(124,36));
                Canvas.SetLeft(freeChip,beside.X-freeChip.Width*.5);Canvas.SetTop(freeChip,beside.Y-freeChip.Height*.5);
                mainOrb.ExchangeTo(true);
                for(int i=0;i<105 && (mainOrb.Exchange!=1 || full.OrbClearance(freeChip)<14);i++)await Task.Delay(12);
                Check(mainOrb.Exchange==1 && full.OrbClearance(freeChip)>=14,"direct circle displaces stationary text");
                await Capture(full,"direct-repulsion",60);
                mainOrb.ExchangeTo(false);
                for(int i=0;i<105 && (mainOrb.Exchange!=0 || full.OrbClearance(freeChip)<14);i++)await Task.Delay(12);
                Check(mainOrb.Exchange==0 && full.OrbClearance(freeChip)>=14,"split circles clear stationary text");
                freeChip.DragTo(new(5000,-5000));freeChip.Glide(new(1,-1));await Task.Delay(550);
                Check(Canvas.GetLeft(freeChip)>=0 && Canvas.GetLeft(freeChip)+freeChip.Width<=full.ProcessSky.ActualWidth+.01 &&
                    Canvas.GetTop(freeChip)>=0 && Canvas.GetTop(freeChip)+freeChip.Height<=full.ProcessSky.ActualHeight+.01,
                    "floating label and fling stay bounded");
                var oldWidth=full.ProcessSky.ActualWidth;
                Shell.Place(panelWindow,890,600,false,true);
                await Task.Delay(460);
                Check(full.ProcessSky.ActualWidth<oldWidth && Canvas.GetLeft(freeChip)+freeChip.Width<=full.ProcessSky.ActualWidth+.01 &&
                    full.OrbClearance(freeChip)>13,"shrinking sky keeps text in bounds and off faces");
                Shell.Place(panelWindow,largeSize.width,largeSize.height,false,true);
                await Task.Delay(360);
            }
            full.SmokeSignalTime=135;
            Sample(1<<1);Sample();await Task.Delay(220);
            Check(!ProtocolVisual.Motion || full.Signal is {HasSignal:true,Progress:>0 and <1} created &&
                ReferenceEquals(created.Tag,Config.Profiles[1]),"binding grows the new branch even when global remains active");
            await Capture(full,"floating-bind",30);
            full.SmokeSignalTime=null;
            await Task.Delay(530);
            Check(Config.Profiles.Count==2 && !full.ProcessSky.Children.Contains(chip) && HasFocus((Control)full.RouteLinks.Children[1]),"confirm binds one game and focuses its plan");
            Check(full.Signal==null && Config.Profiles[1].Title==((TextBlock)chip.Content).Text,"bound name remains the application label");
            Check(Config.Profiles[1].Mode==OutputMode.Direct,"quick binding starts direct even from Xbox global");
            Mode(OutputMode.XInput,Config.Profiles[1]);
            full.ShowOrbOptions();await Task.Delay(420);
            Check(full.ProcessSky.Children.Count==0,"disable clears candidates");
            full.FocusItem(full.ToolStandby);full.PadPress(1);await Task.Delay(260);
            CheckInput(full.SectionLink(0),"mapping tool");
            Click(full.SectionLink(0));await Task.Delay(310);
            Check(full.Tab==0 && full.Map!=null && full.Editor.Visibility==Visibility.Visible &&
                full.SectionTitle.Text=="按键映射  ·  "+Edited.Title,"mapping tool opens former home card with profile title");
            await Capture(full,"home-mapping");
            CheckInput(full.Map!.Rows[0],"map row");
            Check(!full.Map.Rows[0].UseSystemFocusVisuals || full.Map.Rows[0].FocusVisualMargin.Left<0,"no outer map focus");
            Check(!full.HomeScroll.IsHitTestVisible && !full.HomeScroll.IsEnabled && full.SheetScrim.Visibility==Visibility.Visible,"mapping blocks background clicks");
            Click(full.Map.Rows[0]);await Task.Delay(310);
            Check(full.Map.Choosing && full.Map.Options.Count==25,"target opens all candidates directly");
            CheckInput(full.Map.Options[0],"nested mapping");
            await Capture(full,"target-options");
            full.PadPress(2);full.PadPress(2);await Task.Delay(220);
            Check(full.Tab==Dashboard.OverviewPage && full.Map==null && full.Root.IsHitTestVisible && full.HomeScroll.IsHitTestVisible &&
                HasFocus(full.SectionLink(0)),"nested mapping returns focus and input");
            var pinned=Config.Profiles[1];
            var line=full.RouteLinks.Children.OfType<Dashboard.PlanCallout>().Single(b=>ReferenceEquals(b.Tag,pinned));
            full.FocusItem(line);
            Sample();Arrow(5);
            Check(HasFocus(full.AddRoute),"down selects next plan on same side");
            Arrow(4);Check(HasFocus(line),"up returns from new to game");
            Arrow(7);Check(HasFocus(full.ManageDevice),"no floating labels: right edge reaches shield");
            Arrow(4);Arrow(6);Check(HasFocus(full.ManageDevice),"no floating labels: left edge reaches shield");
            Arrow(4);Arrow(7);Check(HasFocus(line),"cross back to game without focus reset");
            Sample(rt:220);Sample(rt:220,ms:260);Sample();
            Check(!full.DraggingWithPad && !full.AlignmentPending,"short R2 does not drag");
            Sample(rt:220);Sample(rt:220,ms:315);
            Check(full.DraggingWithPad,"R2 hold grabs focused plan");
            double startX=Canvas.GetLeft(line);
            for(int i=0;i<8;i++)Sample(rt:220,lx:(byte)(line.Right?0:255));
            Check(Math.Abs(Canvas.GetLeft(line)-startX)>36 && HasFocus(line),"stick moves grabbed label without losing focus");
            Sample(rt:220);Sample();
            Check(!full.DraggingWithPad && full.AlignmentPending,"release R2 commits position");
            Sample(1<<11);Sample();
            Check(full.LiveMode==OutputMode.DS4 && HasFocus(line) && full.AlignmentPending,"R1 cycles without aligning");
            Sample(1<<10);Sample();
            Check(full.LiveMode==OutputMode.XInput && HasFocus(line),"L1 reverses output on focused line");
            Sample(lt:110);Sample();
            Check(full.AlignmentPending,"light L2 pressure does not align");
            Sample(lt:220);Sample();
            Check(!full.AlignmentPending && HasFocus(line) && full.Tab==Dashboard.OverviewPage,"L2 immediately aligns without changing pages");
            Sample(rt:220);Sample(rt:220,ms:315);
            rawPad.Reset();
            Check(!full.DraggingWithPad && !full.AlignmentPending,"disconnect cancels R2");
            await Task.Delay(440);
            double gripX=line.ActualWidth*.65,gripY=line.ActualHeight*.43;
            full.BeginBranchDrag(line,new(Canvas.GetLeft(line)+gripX,Canvas.GetTop(line)+gripY));
            full.MoveBranch(new(-1500,-1800));full.MoveBranch(new(-900,-600));full.MoveBranch(new(149,96));
            Check(Math.Abs(Canvas.GetLeft(line)+gripX-149)<1 && Math.Abs(Canvas.GetTop(line)+gripY-96)<1,
                "profile returns to original grip after window overshoot");
            var facePoint=mainOrb.TransformToVisual(full.RouteLinks).TransformPoint(mainOrb.InputCenter);
            full.MoveBranch(facePoint);
            Check(full.OrbClearance(line)<0 && Math.Abs(Canvas.GetLeft(line)+gripX-facePoint.X)<1 &&
                Math.Abs(Canvas.GetTop(line)+gripY-facePoint.Y)<1,"plan follows original grip through centre");
            await Capture(full,"plan-over-centre",0);
            var releaseX=Canvas.GetLeft(line);
            full.EndBranchDrag(true);
            if(ProtocolVisual.Motion){
                Check(Math.Abs(Canvas.GetLeft(line)-releaseX)<1 && line.Straight,"centre release starts at pointer");
                for(int i=0;i<50 && Math.Abs(Canvas.GetLeft(line)-releaseX)<10;i++)await Task.Delay(6);
                Check(line.Straight && Math.Abs(Canvas.GetLeft(line)-releaseX)>=10,"plan glides back without snapping");
                await Capture(full,"plan-returning",0);
                for(int i=0;i<120 && line.Straight;i++)await Task.Delay(8);
            }
            Check(!line.Straight && full.OrbClearance(line)>6 && line.ReleasedAt==null,"released plan rests outside both faces");
            await Capture(full,"plan-returned",0);
            full.BeginBranchDrag(line,new(Canvas.GetLeft(line)+gripX,Canvas.GetTop(line)+gripY));
            full.MoveBranch(facePoint);
            full.MoveBranch(new(149,96));
            Check(Math.Abs(Canvas.GetLeft(line)+gripX-149)<1 && Math.Abs(Canvas.GetTop(line)+gripY-96)<1,"large label reattaches after crossing circle");
            full.MoveBranch(new(-90,150));
            Check(Canvas.GetLeft(line)<0,"drag can move beyond left edge");
            Check(!full.DroppedOutside(line,new(10,10)) && full.DroppedOutside(line,new(-2,150)),"drop boundary is the entire window");
            full.EndBranchDrag(false);full.DropPlan(pinned);
            Check(Config.Profiles.Count==1 && Config.Owner(pinned.Exe)<0,"drop removes bindings");
            full.Navigate(Dashboard.OutputPage);await Task.Delay(310);
            CheckInput(full.UndoDrop,"undo");
            Click(full.UndoDrop);await Task.Delay(240);
            Check(ReferenceEquals(Config.Profiles[1],pinned) && Config.Owner(pinned.Exe)==1,"undo restores exact plan and bindings");
            full.Navigate(Dashboard.OverviewPage);await Task.Delay(320);
            var anchor=(Dashboard.PlanCallout)full.RouteLinks.Children[1];
            async Task CheckSide(bool right){
                string side=right?"right":"left";
                Check(anchor.Right==right && (Canvas.GetLeft(anchor)+anchor.ActualWidth/2>full.VanishingPoint.X)==right,"plan placed "+side);
                full.ExitPad();anchor.SetHover(true);full.UpdateLayout();
                if(animateLight){
                    for(int k=0;k<45 && full.DeleteReveal<.42;k++)await Task.Delay(8);
                    Check(full.DeleteReveal>0 && full.DeleteReveal<full.RenameReveal && (right?full.DeleteOffset>0:full.DeleteOffset<0),
                        $"inward reveal {side} opacity={full.RenameReveal:F2}/{full.DeleteReveal:F2} offset={full.DeleteOffset:F1}");
                    await Capture(full,"line-unfold-"+side,0);
                }
                await Task.Delay(280);
                var name=BoundsOf(anchor.CaptionText);var pencil=BoundsOf(full.RenameLine);var trash=BoundsOf(full.DeleteLine);
                double gap=right?name.Left-pencil.Right:pencil.Left-name.Right;
                Check(full.RenameReveal==1 && full.DeleteReveal==1 && full.DeleteOffset==0 &&
                    Math.Abs(right?trash.Right-pencil.Left:trash.Left-pencil.Right)<1 && gap>=0 && gap<9 &&
                    Math.Abs(name.Top+name.Height/2-pencil.Top-pencil.Height/2)<2,
                    $"inward adjacent tools {side} gap={gap:F1} pencil={pencil} trash={trash}");
                CheckInput(full.RenameLine,"hover rename "+side);CheckInput(full.DeleteLine,"hover delete "+side);
                await Capture(full,"line-hover-"+side,0);
                anchor.SetHover(false);await Task.Delay(260);
                full.UsePad();full.FocusItem(anchor);Sample();Sample(8);Sample();await Task.Delay(300);
                Check(anchor.ContextFlyout==null && HasFocus(full.RenameLine),"triangle opens inline line commands "+side);
                CheckInput(full.RenameLine,"rename icon");CheckInput(full.DeleteLine,"delete icon");
                Arrow(right?6:7);Check(HasFocus(full.DeleteLine),"select delete inward "+side);
                Arrow(right?7:6);Check(HasFocus(full.RenameLine),"return to pencil "+side);
                Arrow(right?7:6);Check(HasFocus(anchor),"return to owner "+side);
            }
            async Task ChangeSide(bool right){
                var origin=anchor.Current;
                full.BeginBranchDrag(anchor,origin);
                full.MoveBranch(new(right?full.RouteLinks.ActualWidth-60:60,full.VanishingPoint.Y));
                full.EndBranchDrag(true);
                await Task.Delay(640);
            }
            if(!anchor.Right)await ChangeSide(true);
            await CheckSide(true);
            await ChangeSide(false);
            await CheckSide(false);
            await ChangeSide(true);
            Sample(8);Sample();await Task.Delay(290);
            await Capture(full,"line-options");
            Sample(lx:0);Sample();Check(HasFocus(full.DeleteLine),"stick follows inward tools");
            Sample(lx:255);Sample();Check(HasFocus(full.RenameLine),"stick returns to pencil");
            Sample(1<<1);Sample();
            await Task.Delay(440);
            var box=full.LineName;
            Check(full.PadDialog==null && !Busy && HasFocus(box) && box.Visibility==Visibility.Visible &&
                Math.Abs(BoundsOf(box).Top+box.ActualHeight/2-BoundsOf(anchor).Top-anchor.ActualHeight/2)<1.2 && BoundsOf(box).Left<BoundsOf(anchor).Right &&
                BoundsOf(box).Right>BoundsOf(anchor).Left && anchor.CaptionText.Opacity==0,"rename replaces original label in place");
            CheckInput(box,"rename textbox");
            await Capture(full,"inline-rename",60);
            box.Text="远征";full.PadPress(1);await Task.Delay(210);
            Check(!Busy && pinned.Title=="远征" && HasFocus(anchor) && anchor.CaptionText.Opacity==1,"rename saves on the clicked plan");
            full.PadPress(3);full.PadPress(1);await Task.Delay(90);
            box.Text="取消这次";full.PadPress(2);
            Check(pinned.Title=="远征" && box.Visibility==Visibility.Collapsed,"cancel inline rename");
            full.PadPress(3);full.PadPress(6);full.PadPress(1);await Task.Delay(150);
            Check(full.PadDialog==null && !Busy && Config.Profiles.Count==2 &&
                ((FontIcon)full.DeleteLine.Content).Foreground is Microsoft.UI.Xaml.Media.SolidColorBrush red &&
                red.Color.R>red.Color.G+100,"first delete arms in red without a dialog");
            await Capture(full,"delete-red",0);
            full.PadPress(2);full.PadPress(3);full.PadPress(6);full.PadPress(1);await Task.Delay(80);
            Check(Config.Profiles.Count==2 && full.DeleteArmed && HasFocus(full.DeleteLine),
                $"cancel and re-arm on same line count={Config.Profiles.Count} armed={full.DeleteArmed} focused={HasFocus(full.DeleteLine)}");
            full.PadPress(1);
            if(ProtocolVisual.Motion){
                for(int i=0;i<50 && (anchor.Art.Clip==null || anchor.Art.Clip.Bounds.Width>Math.Abs(anchor.Current.X-anchor.Tip.X)*.75+38);i++)
                    await Task.Delay(8);
                var mask=anchor.Art.Clip?.Bounds??default;
                Check(Config.Profiles.Count==2 && anchor.CaptionText.Opacity>.3 && mask.Contains(anchor.Current) && !mask.Contains(anchor.Tip),
                    $"delete wipes tip first and keeps tail {mask} tip={anchor.Tip} end={anchor.Current}");
                await Capture(full,"delete-moving",0);
            }
            for(int i=0;i<80 && Config.Profiles.Count!=1;i++)await Task.Delay(10);
            Check(!Busy && full.PadDialog==null && Config.Profiles.Count==1 && Config.Owner(pinned.Exe)<0,$"second delete removes target without confirmation window busy={Busy} count={Config.Profiles.Count} owner={Config.Owner(pinned.Exe)} armed={full.DeleteArmed}");
            full.Navigate(Dashboard.OutputPage);await Task.Delay(260);Click(full.UndoDrop);await Task.Delay(240);
            Check(ReferenceEquals(Config.Profiles[1],pinned),"undo restores icon deletion");
            full.Navigate(Dashboard.OverviewPage);await Task.Delay(300);
            FullscreenPath=@"D:\Demo\Racing\Racing.exe";full.Render(xbox,"");full.UpdateLayout();await Task.Delay(400);
            var shortcut=full.FullscreenRoute??throw new Exception("no fullscreen offer");
            var createLine=(Dashboard.PlanCallout)full.AddRoute;
            void MoveShortcut(Dashboard.PlanCallout target,bool right){
                var origin=target.Current;
                full.BeginBranchDrag(target,origin);
                full.MoveBranch(new(right?full.RouteLinks.ActualWidth-8:8,full.VanishingPoint.Y));
                Check(target.Right==right,"shortcut crosses center: "+target.Key);
                Check(!full.EndBranchDrag(true) && target.Right==right,"shortcut drag without activation: "+target.Key);
            }
            MoveShortcut(shortcut,true);
            await Task.Delay(420);
            MoveShortcut(createLine,false);
            await Task.Delay(420);
            var quickBefore=shortcut.Target;var newBefore=createLine.Target;
            full.BeginBranchDrag(anchor,anchor.Current);full.MoveBranch(new(anchor.Current.X,anchor.Current.Y+12));
            Check(shortcut.Right && !createLine.Right && Math.Abs(quickBefore.Y-shortcut.Target.Y)<65 &&
                Math.Abs(newBefore.Y-createLine.Target.Y)<65,"moving another plan does not pin shortcuts");
            full.EndBranchDrag(false);
            await Capture(full,"free-shortcuts",520);
            var freeStart=createLine.Current;
            var paths=new[]{createLine,shortcut}.Select(label=>(label,x:Canvas.GetLeft(label),y:Canvas.GetTop(label))).ToArray();
            full.TidyBranches();
            if(animateLight){
                Check(createLine.Current==freeStart && createLine.Target.X>full.VanishingPoint.X,"tidy changes destination only");
                for(int i=0;i<45 && createLine.Current==freeStart;i++)await Task.Delay(6);
                Check(createLine.Current.X>freeStart.X && createLine.Current.X<createLine.Target.X,
                    $"tidy transfer mid-frame {freeStart.X:F1} < {createLine.Current.X:F1} < {createLine.Target.X:F1}");
                double offLine=0;
                bool captured=false;
                for(int i=0;i<100 && createLine.Current!=createLine.Target;i++){
                    foreach(var (label,x,y) in paths){
                        double dx=label.Target.X+(label.Right?4-label.ActualWidth:-4)-x,dy=label.Target.Y-32-y;
                        double cross=dx*(Canvas.GetTop(label)-y)-dy*(Canvas.GetLeft(label)-x);
                        offLine=Math.Max(offLine,Math.Abs(cross)/Math.Max(1,Math.Sqrt(dx*dx+dy*dy)));
                    }
                    if(!captured && Math.Abs(createLine.Current.X-full.VanishingPoint.X)<105){
                        captured=true;
                        await Capture(full,"tidy-sliding",0);
                    }
                    await Task.Delay(6);
                }
                Check(captured && offLine<1 && paths.All(p=>!p.label.Straight && p.label.ReleasedAt==null),
                    $"tidy takes shortest caption paths, max deviation={offLine:F2}");
            }
            await Task.Delay(520);
            var allLines=full.RouteLinks.Children.Cast<Dashboard.PlanCallout>().ToArray();
            Check(Math.Abs(createLine.Current.X-createLine.Target.X)<1 && !shortcut.Right && createLine.Right && shortcut.Target.Y==allLines.Min(b=>b.Target.Y) &&
                createLine.Target.Y==allLines.Max(b=>b.Target.Y),"tidy places fullscreen top left and new bottom right");
            await Capture(full,"sorted-shortcuts",0);
            FullscreenPath="";full.Render(xbox,"");full.UpdateLayout();
            Click(full.AddRoute);await Task.Delay(360);
            var pick=full.ActivePicker??throw new Exception("missing picker");
            CheckInput(pick.Query,"search");CheckInput(pick.Command("CloseButton"),"cancel");
            var shade=pick.HostCard!.surface;
            Check(pick.Creating && shade.CornerRadius.TopLeft==20 && shade.BorderThickness==new Thickness(1) &&
                shade.Background is Microsoft.UI.Xaml.Media.AcrylicBrush && pick.Background==null &&
                pick.BorderThickness==new Thickness(0) && pick.Query.ActualHeight>=39.5 && pick.Query.CornerRadius.TopLeft==20,
                $"create uses scheme shade and pill search {shade.ActualWidth}x{shade.ActualHeight}");
            pick.Populate([new(@"D:\Demo\星际轨道\Orbit.exe","星际轨道",true,false),
                new(@"D:\Demo\拉力赛\Rally.exe","拉力赛",true,false),new(@"D:\Demo\极光远征\Sample.exe","极光远征",true,false)]);
            pick.Rows.SelectedIndex=0;
            pick.PadPress(4);pick.PadPress(4);
            var collapseHeader=pick.Title as Button??throw new Exception("missing collapse header");
            CheckInput(collapseHeader,"full width collapse header");
            Check(HasFocus(collapseHeader) && collapseHeader.ActualHeight==40 && Math.Abs(collapseHeader.ActualWidth-pick.Query.ActualWidth)<1,
                "shade header matches scheme collapse strip");
            await Capture(full,"new-plan-shade",120);
            CheckInput(pick.Command("PrimaryButton"),"create from shade");
            CheckInput(pick.Command("SecondaryButton"),"browse from shade");
            full.PadPress(1);
            if(ProtocolVisual.Motion){
                for(int i=0;i<40 && shade.Opacity==1 && shade.IsLoaded;i++)await Task.Delay(6);
                Check(shade.IsLoaded && shade.Opacity is >0 and <1 && !shade.IsHitTestVisible && !full.Root.IsHitTestVisible,
                    "create shade closes smoothly above blocked background");
            }
            for(int i=0;i<65 && Busy;i++)await Task.Delay(10);
            Check(!Busy && full.ActivePicker==null && full.Root.IsHitTestVisible,"picker closed via header");
            full.ExitPad();Click(full.AddRoute);
            for(int i=0;i<70 && full.ActivePicker==null;i++)await Task.Delay(10);
            var pointerPicker=full.ActivePicker??throw new Exception("missing pointer picker");
            pointerPicker.Populate([new(@"D:\Demo\拉力赛\Rally.exe","拉力赛",true,false),
                new(@"D:\Demo\极光远征\Sample.exe","极光远征",true,false),new(@"D:\Demo\星际轨道\Orbit.exe","星际轨道",true,false)]);
            await Capture(full,"new-plan-pointer",315);
            CheckInput((ListViewItem)pointerPicker.Rows.Items[0],"application row in new-plan card");
            Click(pointerPicker.Command("CloseButton"));
            for(int i=0;i<65 && Busy;i++)await Task.Delay(10);
            Check(!Busy && full.ActivePicker==null && full.Root.IsHitTestVisible,"picker closed via button");
            full.Navigate(Dashboard.SoundPage);await Capture(full,"audio");
            CheckInput(full.HomeRumble,"sound slider");
            CheckInput(full.SpeakerLevel,"speaker slider");
            full.SpeakerLevel.Value=37;full.SpeakerSwitch.IsOn=false;
            Check(!full.SpeakerLevel.IsEnabled && full.SpeakerLevel.Value==37,"speaker off retains level");
            full.SpeakerSwitch.IsOn=true;
            Check(full.SpeakerLevel.IsEnabled && full.SpeakerLevel.Value==37,"speaker on restores level");
            {
                var beforeAudio=Edited.AudioRumble;
                var oldStatus=AudioRumbleStatus;
                var controls=Dashboard.PadControls(full.Page);
                string NameOf(Control c)=>Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(c);
                var toggle=controls.OfType<ToggleSwitch>().Single(c=>NameOf(c)=="音频模拟震动");
                Check(!toggle.IsOn && !controls.Any(c=>NameOf(c)=="音频来源"),"audio defaults to collapsed");
                toggle.IsOn=true;
                var audioSource=controls.OfType<PageComboBox>().Single(c=>NameOf(c)=="音频来源");
                var preset=controls.OfType<PageComboBox>().Single(c=>NameOf(c)=="震动风格");
                var gain=controls.OfType<PageSlider>().Single(c=>NameOf(c)=="灵敏度");
                var threshold=controls.OfType<PageSlider>().Single(c=>NameOf(c)=="触发阈值");
                audioSource.SelectedIndex=1;preset.SelectedIndex=1;gain.Value=72;threshold.Value=18;
                Check(Edited.AudioRumble==new AudioRumbleSettings{Enabled=true,Source=AudioRumbleSource.System,
                    Preset=AudioRumblePreset.Bass,Gain=72,Threshold=18},"audio controls update edited profile");
                var priorActive=active;
                active=Edited;
                AudioRumbleStatus="系统音频运行中";
                full.Render(xbox,"");full.UpdateLayout();
                full.Scroll.ChangeView(null,full.Scroll.ScrollableHeight,null,true);
                await Capture(full,"audio-rumble"+(dark?"-dark":""),180);
                Check(full.Scroll.ScrollableWidth<1 && gain.ActualWidth>0 && threshold.ActualWidth>0,
                    "expanded audio layout fits sound page");
                CheckInput(threshold,"audio threshold");
                var thresholdRow=(Grid)threshold.Parent;
                var percent=(TextBlock)thresholdRow.Children[2];
                var state=((StackPanel)thresholdRow.Parent).Children.OfType<TextBlock>().Single();
                Check(percent.Text=="18%" && BoundsOf(full.Scroll).Right-BoundsOf(percent).Right>=ControlMetrics.GroupGap,
                    "audio percentage clears overlay scrollbar");
                Check(state.Text==AudioRumbleStatus,"audio active profile shows daemon status");
                AudioRumbleStatus="已暂停";
                full.Render(xbox,"");
                Check(state.Text=="已暂停","audio updates on status change");
                active=priorActive;
                toggle.IsOn=false;
                Check(!Edited.AudioRumble.Enabled && Edited.AudioRumble.Gain==72 &&
                    !controls.Contains(threshold) && state.Text=="","audio off keeps levels and removes hidden controls from navigation");
                Edited.AudioRumble=beforeAudio;
                AudioRumbleStatus=oldStatus;
                Change();
            }
            float[] channels=[.8f,.8f,.52f,.91f];
            foreach(var level in new[]{37,0,37})
                Check(PadSpeaker.FrontPair(i=>channels[i],(i,v)=>{if(i>1)throw new Exception("rear write");channels[i]=v;},level)==level &&
                    channels[2]==.52f && channels[3]==.91f,"front only, haptics unchanged "+level);
            Check(PadSpeaker.Supported(4,0x33,4) && PadSpeaker.Supported(4,0x603,4) && !PadSpeaker.Supported(2,3,2) &&
                !PadSpeaker.Supported(4,0,4) && !PadSpeaker.Supported(4,0x33,2),"reject stereo, missing mask and linked channels");
            full.Navigate(Dashboard.OverviewPage);await Task.Delay(270);
            SetAutomaticProfiles(true);full.ToggleAutomation();await Capture(full,"off",250);
            Check(full.heroOrb!.AutoText=="Off","middle-click disables");
            full.ToggleAutomation();await Capture(full,"auto",240);
            Check(full.heroOrb!.AutoText=="Auto","middle-click enables");
            await Task.Delay(820);Check(full.heroOrb.AutoText=="","restore glyph");
            full.Render(xbox,"");await Task.Delay(300);
            full.Render(xbox with{Mode=OutputMode.DS4,Xbox=false,Note="DS4 · 已连接"},"");
            Check(!ProtocolVisual.Motion || full.LastOutputSlide==1,"full output moves horizontally");
            await Capture(full,"output-motion",85);
            Select(0);Mode(OutputMode.XInput);Apply(true);
            ShowQuick();compact.Render(xbox,"");await Task.Delay(280);compact.UsePad();compact.FocusHome();
            await CheckMore(compact,"compact");
            compact.UsePad();compact.FocusHome();
            var eventsSent=new System.Collections.Generic.List<int>();
            var pad=new PadInput{Route=new(true,false,false,k=>{eventsSent.Add(k);compact.PadPress(k);},Cursor:true,Bindings:General.Buttons)};
            var rest=Demo.Raw!.Value;
            foreach(int key in new[]{11,10}){
                pad.Read(rest,Edited,true,false,0);
                pad.Read(rest with{Bits=1<<key},Edited,true,false,10);
                pad.Read(rest,Edited,true,false,60);
                Check(active?.Mode==(key==11?OutputMode.DS4:OutputMode.XInput) && eventsSent.LastOrDefault()==key && HasFocus(compact.Bind),
                    $"raw shoulder {key} sent={string.Join('/',eventsSent)} active={active?.Mode} focus={HasFocus(compact.Bind)}");
            }
            Check(compact.QuickScroll==null,"quick editor scroll starts unloaded");
            compact.PadScroll(127,100);compact.PadScroll(0,120);
            Check(HasFocus(compact.Bind),"compact pad scroll safe before quick editor loads");
            compact.FocusItem(compact.QuickMap);compact.PadPress(1);await Task.Delay(250);
            var mapping=compact.Map!;
            Click(mapping.ListenButtons[0]);await Task.Delay(170);
            Check(mapping.Listening && mapping.Card==null && (string)mapping.ListenButtons[0].Content=="监听中...","listen directly without popup");
            mapping.Receive(2);await Task.Delay(120);
            Check(!mapping.Listening && mapping.Detail && mapping.Actions.Count>=2,"review real key inline");
            await Capture(compact,"review");
            compact.PadPress(2);compact.PadPress(2);compact.PadPress(2);
            ShowFull();Mode(OutputMode.Keyboard);full.Navigate(0);await Task.Delay(300);
            var keyChoice=(Button)((Grid)full.MappingTiles!.Children[1]).Children[2];
            for(int pass=1;pass<=2;pass++){
                Click(keyChoice);await Task.Delay(420);
                Check(full.ShortcutEditor?.IsLoaded==true,"inline keyboard open "+pass);
                await Capture(full,"key-choice",160);
                full.PadPress(2);await Task.Delay(230);
                Check(full.ShortcutEditor==null && !Busy,"inline keyboard close "+pass);
            }
            // Quick actions follow the live profile, not the one selected for editing.
            full.ExitPad();full.Navigate(Dashboard.OverviewPage);await Task.Delay(300);
            var mergeTarget=Config.Profiles[Config.Bind(@"D:\QuickBind\Game.exe")];
            int planCount=Config.Profiles.Count;
            Reload(0);UseProfile(Config.Profiles[0]);
            FullscreenPath=@"D:\Games\Launcher\Launcher.exe";
            full.Render(xbox,"");full.UpdateLayout();
            var offer=full.FullscreenRoute??throw new Exception("missing quick bind offer");
            Check(offer.CaptionText.Text.StartsWith("快捷添加 ＋ "),"global offer creates an independent plan");
            UseProfile(mergeTarget);full.Render(xbox,"");full.UpdateLayout();
            Check(index==0 && full.FullscreenRoute==offer && offer.CaptionText.Text=="加入当前 ＋ "+ApplicationNames.For(FullscreenPath),
                "same fullscreen offer follows live plan instead of edited plan");
            await Capture(full,"quick-merge-offer",220);
            Click(offer);
            for(int i=0;i<80 && !mergeTarget.Includes(FullscreenPath);i++)await Task.Delay(10);
            Check(Manual && ReferenceEquals(active,mergeTarget) && ReferenceEquals(Edited,mergeTarget) &&
                Config.Profiles.Count==planCount && mergeTarget.Includes(FullscreenPath) && full.FullscreenRoute==null,
                "fullscreen quick merge keeps pinned plan and consumes dashed offer");
            if(animateLight && !new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast)
                Check(full.Signal==full.ActiveLink,"quick merge lights the existing branch");
            const string helperPath=@"D:\QuickBind\Helper.exe";
            await full.QuickBind(helperPath);
            await full.QuickBind(helperPath);
            Check(Manual && ReferenceEquals(active,mergeTarget) && Config.Profiles.Count==planCount &&
                mergeTarget.Includes(helperPath) && mergeTarget.AdditionalApps.Length==2,
                "successive program names merge once without clearing manual mode");

            FullscreenPath=@"D:\Games\Overlay\Overlay.exe";
            UseProfile(Config.Profiles[0]);ShowQuick();
            Check(QuickVisible && compact.IsLoaded,"compact quick bind panel is visible");
            compact.Render(xbox,"");
            Check(compact.QuickSchemeAdd.Content as string=="＋ 快捷添加全屏游戏","global compact quick action");
            UseProfile(mergeTarget);compact.Render(xbox,"");
            Check(compact.QuickSchemeAdd.Content as string=="＋ 加入当前方案" &&
                ToolTipService.GetToolTip(compact.Bind) as string==$"加入「{mergeTarget.Title}」 · {ApplicationNames.For(FullscreenPath)}",
                "compact hint follows live plan without a path change");
            Click(compact.Bind);
            for(int i=0;i<80 && !mergeTarget.Includes(FullscreenPath);i++)await Task.Delay(10);
            compact.Render(xbox,"");
            Check(Manual && ReferenceEquals(active,mergeTarget) && Config.Profiles.Count==planCount &&
                mergeTarget.Includes(FullscreenPath) && compact.ActivePicker==null &&
                compact.QuickFeedback.Text==$"已加入「{mergeTarget.Title}」 · {ApplicationNames.For(FullscreenPath)}" &&
                compact.QuickSchemeAdd.Content as string=="＋ 快捷添加全屏游戏","compact merge clears offer and names target");
            Click(compact.Bind);await Task.Delay(100);
            Check(Config.Profiles.Count==planCount && mergeTarget.AdditionalApps.Length==3 &&
                compact.QuickFeedback.Text.StartsWith("已绑定 · "),"compact repeat keeps original binding");

            FullscreenPath=@"D:\QuickBind\Separate.exe";compact.Render(xbox,"");
            var manualMenu=(MenuFlyout)compact.QuickSchemeAdd.ContextFlyout;
            InvokeMenu(manualMenu.Items.OfType<MenuFlyoutItem>().Single(item=>item.Text=="手动添加应用"));
            for(int i=0;i<100 && compact.ActivePicker?.IsLoaded!=true;i++)await Task.Delay(10);
            var separate=compact.ActivePicker??throw new Exception("missing manual create picker");
            Check(separate.Creating && active==mergeTarget,"manual add keeps the create picker while pinned");
            separate.Populate([new(FullscreenPath,"Separate",true,false)]);
            separate.Rows.SelectedIndex=0;
            await Capture(compact,"quick-merge-manual",310);
            Click(separate.Command("PrimaryButton"));
            for(int i=0;i<120 && Busy;i++)await Task.Delay(10);
            Check(!Busy && Config.Profiles.Count==planCount+1 && Edited.Exe==FullscreenPath &&
                !mergeTarget.Includes(FullscreenPath),"manual add creates a separate plan instead of merging");
            UseProfile(mergeTarget);
            FullscreenPath=@"D:\QuickBind\WheelHelper.exe";
            OpenWheel();await Task.Delay(190);
            Check(Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(wheelView!.Side(1))=="加入当前",
                "wheel quick label uses the live profile");
            Click(wheelView.Side(1));await Task.Delay(190);
            Check(!WheelOpen && mergeTarget.Includes(FullscreenPath) && Config.Profiles.Count==planCount+1 &&
                ReferenceEquals(active,mergeTarget),"wheel joins the current plan without creating an extra one");
            FullscreenPath="";
            OpenWheel();await Task.Delay(150);
            Check(Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(wheelView.Side(1))=="快捷添加",
                "wheel missing fullscreen uses picker label");
            Click(wheelView.Side(1));
            for(int i=0;i<120 && full.ActivePicker?.IsLoaded!=true;i++)await Task.Delay(10);
            Check(!WheelOpen && FullVisible && full.ActivePicker is {Creating:true,IsLoaded:true},"wheel opens full create picker without a fullscreen candidate");
            await Task.Delay(320);
            Click(full.ActivePicker!.Command("CloseButton"));
            for(int i=0;i<120 && Busy;i++)await Task.Delay(10);
            Check(!Busy && full.ActivePicker==null,"wheel create picker can be dismissed");
            FullscreenPath=@"D:\QuickBind\WheelFresh.exe";UseProfile(Config.Profiles[0]);
            OpenWheel();WheelCommand(WheelGesture.QuickAdd);
            Check(!WheelOpen && Config.Profiles.Count==planCount+2 && Edited.Exe==FullscreenPath &&
                Edited.Mode==OutputMode.Direct,"wheel creates independent direct plan from global");
            CheckChrome(wheelWindow!,dark,"wheel",Check);
            await CheckOfferConversion(2,Check);
            await CheckOfferConversion(6,Check);
            await CheckOfferConversion(9,Check);
            log.WriteLine("PASS orbit complete");return;
        }
        Check(typeof(App).Assembly.GetType("D2X.WelcomeGuide")==null,"no onboarding or agreement gate");
        var prompts=new KeyLine();
        prompts.Events("× 叉 按下 · → 右 松开 230 ms · 触控板 长按");
        Check(prompts.Icons==3 && prompts.Children.OfType<TextBlock>().Select(t=>t.Text).SequenceEqual(["按下","松开 230 ms","长按"]),
            "icon prompt keeps event details without literal key symbols");
        prompts.Events("A 按下 · → 松开 20 ms",OutputMode.XInput);
        Check(prompts.Icons==2 && prompts.Children.OfType<Viewbox>().All(box=>((Canvas)box.Child).Children[0] is Image),
            "Xbox prompt image for face and dpad");
        prompts.Events("键盘 A 按下",OutputMode.Keyboard);
        Check(prompts.Icons==0 && prompts.Children.OfType<TextBlock>().Single().Text=="键盘 A 按下","keyboard prompt format preserved");
        var origin=new Shell.FocusTarget(44,3,9);
        Check(CanHoldPanel(origin,origin,true,false,true) &&
            !CanHoldPanel(origin,origin with{Window=66},true,false,true) &&
            !CanHoldPanel(origin,origin with{Pid=16},true,false,true) &&
            !CanHoldPanel(origin,origin with{Thread=18},true,false,true) &&
            !CanHoldPanel(origin,origin,false,false,true) && !CanHoldPanel(origin,origin,true,true,true) &&
            !CanHoldPanel(origin,origin,true,false,false),"panel fallback limited to original visible game session");
        Check(origin.CanReturn(12,12,3,9,true) && !origin.CanReturn(12,77,3,9,true) &&
            !origin.CanReturn(12,12,8,9,true) && !origin.CanReturn(12,12,3,11,true) &&
            !origin.CanReturn(12,12,3,9,false),"Fn restores only valid original foreground window");
        var moved=Shell.DragTo(new(-410,120),new(-291,141),new(-71,188));
        Check(moved.X==-190 && moved.Y==167,"quick drag preserves grab offset across monitors");
        var corner=Shell.Corner(new(-1920,-100,1920,1040),532,583);
        Check(corner.X==-544 && corner.Y==345,"quick reopens at work area bottom right on a secondary monitor");
        Observe(@"D:\Games\Aurora\Game.exe");
        Observe("");
        Observe(@"C:\Windows\explorer.exe");
        Check(FullscreenPath=="" && FullscreenApp.Covers(-1920,0,1920,1080,-1920,0,0,1080) &&
            !FullscreenApp.Covers(-1920,32,1920,1008,-1920,0,0,1080) &&
            !FullscreenApp.Eligible(@"C:\Windows\explorer.exe") && !FullscreenApp.Eligible(@"C:\Windows\GameBar.exe"),
            "fullscreen matcher accepts secondary display, rejects shell and maximized clients");
        Check(!FullscreenApp.WindowStyle(32,0,false) && !FullscreenApp.WindowStyle(0,0x00c40000,true) &&
            FullscreenApp.WindowStyle(0,0,true) && !FullscreenApp.Eligible(@"C:\Windows\TextInputHost.exe") &&
            !FullscreenApp.Eligible(@"C:\Windows\ApplicationFrameHost.exe"),"exclude transparent overlays, shell hosts and normal maximized windows");
        string processPath=Environment.ProcessPath!;
        var snapshotHosts=await Task.Run(()=>Snapshot([processPath,Path.Combine("Z:\\missing",Path.GetFileName(processPath))]));
        Check(snapshotHosts.SetEquals([processPath.ToUpperInvariant()]),"process snapshot matches full path, not just filename");
        var ownSnapshot=await Task.Run(()=>Snapshot([processPath.ToUpperInvariant()]));
        Check(ownSnapshot.SetEquals([processPath]) && Snapshot([]).Count==0,"running app matches case-insensitively and ignores empty bindings");
        Check(Native.ImagePath(0)=="" && Native.ImagePath(Environment.ProcessId).Equals(processPath,StringComparison.OrdinalIgnoreCase),
            "image path agrees with process executable");
        var desktopPick=await Task.Run(FullscreenApp.Find);
        Check(desktopPick=="" || FullscreenApp.Eligible(desktopPick),"native fullscreen enumeration");
        using(var proc=System.Diagnostics.Process.GetCurrentProcess())
            log.WriteLine($"START private={proc.PrivateMemorySize64} workingSet={proc.WorkingSet64}");
        Check(full.EditorPending && full.MappingTiles==null,"defer hidden editor");
        ShowQuick();Tick();
        await Task.Delay(400);
        Check(compact.IsLoaded && QuickVisible && !logging,"quick panel without input recording");
        Check(shell?.HasTray==true,"tray icon");
        if(ProtocolVisual.Motion){
            var interrupted=ExpandQuick(Dashboard.OverviewPage,false);
            Check(Expanding && !panelHost.IsHitTestVisible,"interrupt during fade out");
            ShowQuick();
            await interrupted;
            var layer=Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(panelContent);
            Check(!Expanding && QuickVisible && NativeResizes==0 && stageCount==0 && panelHost.IsHitTestVisible &&
                cancelPanelFade==null && completedFades==0 && panelContent.Opacity==1 &&
                layer.Opacity==1 && layer.Scale==System.Numerics.Vector3.One && layer.CenterPoint==System.Numerics.Vector3.Zero,
                "cancelled fade restores input and composition without resize or layout");
        }
        await TrayCycles(1);
        if(panelWindow.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter){
            full.UsePad();
            presenter.Minimize();
            await Task.Delay(180);Tick();
            Check(!PanelActive && !QuickVisible && !FullVisible && !full.Presenting && !full.UsingPad && !logging,
                "minimized panel stops rendering, pad and recording");
            presenter.Restore(false);
            await Task.Delay(240);Tick();
            Check(FullVisible && full.Presenting && logging,"restore restarts visible panel only");
        }
        ShowQuick();Tick();
        void ExpectIcon(Status status,string expected){
            RefreshIcons(status);
            Check(shell!.TrayState==expected && taskbarState==expected,"tray and taskbar "+expected);
        }
        ExpectIcon(new Status(),"Waiting");
        foreach(string model in new[]{"DualSense","DualSense Edge"}){
            ExpectIcon(Demo with{Model=model,Released=true,Mode=OutputMode.Direct},"Direct");
            foreach(var iconMode in Enum.GetValues<OutputMode>().Where(m=>m!=OutputMode.Direct))
                ExpectIcon(Demo with{Model=model,Mode=iconMode},(model=="DualSense"?"DS5-":"DSE-")+iconMode);
        }
        ExpectIcon(new Status{Released=true},"Direct");
        Paused=true;ExpectIcon(Demo,"Paused");Paused=false;
        ExpectIcon(Demo with{Mode=OutputMode.XInput},"DSE-XInput");
        full.Render(Demo with{Mode=OutputMode.XInput},"");
        Check(full.FindName("PauseFull")==null && full.FindName("OverviewPause")==null,"pause moved to input orb");
        TrayAction(0);Check(!QuickVisible,"tray hide");
        TrayAction(0);Check(QuickVisible,"tray restore");
        ShowFull();Tick();
        await Task.Delay(300);
        Tick();
        Check(full.IsLoaded && !QuickVisible && logging && full.Overview.Children.Count==1,"dashboard single card");

        double RightOf(FrameworkElement item)=>item.TransformToVisual(full).TransformPoint(default).X+item.ActualWidth;
        Check(full.FindName("Rail")==null && full.FindName("Scheme")==null && full.LiveCard.Background==null,"single surface without rail, card or scheme dropdown");
        Check(full.DockTools.Children.SequenceEqual(new UIElement[]{full.MoreActions,full.Theme,full.Preferences}) && BoundsOf(full.ToolStandby).Left>=RightOf(full.DockPill)+6,"independent arrow beside toolbar");
        Check(!full.EditorPending && full.Tab==Dashboard.OverviewPage && full.Overview.ActualWidth>0 &&
            full.Wordmark.ActualWidth>120 && full.Footer.Visibility==Visibility.Collapsed,"default overview with logo and no footer");
        Check(full.FindName("FloatingSectionBar")==null && !full.ToolsExpanded && full.ToolStandby.Visibility==Visibility.Visible &&
            full.ToolStandby.Width==40 && full.ToolArrow.Glyph=="\uE76B" &&
            ToolTipService.GetToolTip(full.ToolStandby) as string=="详细设置","single details icon opens tool dock");
        foreach(var surface in new[]{full,compact}){
            var commands=surface.ActionsMenu.Items.OfType<MenuFlyoutItem>().ToArray();
            Check(surface.MoreActions.Content is FontIcon {Glyph:"\uE700"} &&
                commands.All(item=>item.Visibility==Visibility.Visible && item.Icon is FontIcon) &&
                commands.Select(item=>item.Text).SequenceEqual(new[]{"重新连接","退出 D2X"}) &&
                surface.ActionsMenu.Placement==Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.TopEdgeAlignedLeft,
                "matching more glyph, placement and commands");
        }
        double dockLeft=BoundsOf(full.MoreActions).Left;
        var closedArrow=BoundsOf(full.ToolStandby);
        var closedShield=BoundsOf(full.ManageDevice);
        Check(Math.Abs(BoundsOf(full.ArrowPlate).Left+closedShield.Right-full.ActualWidth)<2.2 &&
            Math.Abs(closedShield.Left-RightOf(full.ArrowPlate)-12)<1.1 && full.FindName("HomeMap")==null,"details arrow and shield centred as a pair");
        await Capture(full,"dock-closed",0);
        foreach(var (toggle,caption) in new[]{(full.ToolStandby,"details"),(full.ManageDevice,"shield")}){
            var dockRoot=(Grid)Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(toggle,0);
            var dockFace=dockRoot.Children.OfType<Border>().Single(v=>v.Name=="Face");
            var dockInk=dockRoot.Children.OfType<Border>().Single(v=>v.Name=="Ink");
            var baseBrush=toggle.Background;
            foreach(var (dockState,expectedInk) in new[]{("PointerOver",.10),("Pressed",.18),("Normal",0d)}){
                Check(VisualStateManager.GoToState(toggle,dockState,true),caption+" state "+dockState);
                await Task.Delay(220);
                Check(baseBrush!=null && dockFace.Background==baseBrush && dockFace.Opacity==1 &&
                    dockInk.Background!=null && Math.Abs(dockInk.Opacity-expectedInk)<.01 &&
                    !full.ToolsExpanded && full.ToolExpandedHost.Visibility==Visibility.Collapsed,
                    caption+" retains dock background "+dockState);
                if(dockState=="PointerOver")await Capture(full,caption+"-hover",0);
            }
        }
        Click(full.ToolStandby);await Task.Delay(320);full.UpdateLayout();
        var sectionIcons=new[]{Dashboard.OutputPage,0,1,Dashboard.SoundPage,Dashboard.OverviewPage}.Select(full.SectionLink).ToArray();
        Check(!full.ToolStandby.UseSystemFocusVisuals && !full.MoreActions.UseSystemFocusVisuals &&
            !full.Theme.UseSystemFocusVisuals && !full.Preferences.UseSystemFocusVisuals &&
            sectionIcons.All(b=>!b.UseSystemFocusVisuals),"toolbar expansion never adds a system focus outline");
        await Capture(full,"dock-open",0);
        Check(full.ToolsExpanded && full.ToolExpandedHost.ActualWidth>=167 && full.ToolExpandedHost.Clip==null &&
            sectionIcons.All(b=>b.Content is FontIcon && b.Width==32 && b.Height==32 && b.CornerRadius.TopLeft==16) &&
            sectionIcons.Select(b=>((FontIcon)b.Content).Glyph).Distinct().Count()==5 &&
            Math.Abs(BoundsOf(full.MoreActions).Left-dockLeft)<1 && RightOf(full.Preferences)<=BoundsOf(sectionIcons[0]).Left+1 &&
            BoundsOf(full.ArrowPlate).Left<=BoundsOf(sectionIcons[0]).Left &&
            RightOf(sectionIcons[^1])<=BoundsOf(full.ToolStandby).Left+1,
            $"five icons fit between left tools and arrow: {RightOf(full.Preferences):F1} < {BoundsOf(sectionIcons[0]).Left:F1}, {RightOf(sectionIcons[^1]):F1} <= {BoundsOf(full.ToolStandby).Left:F1}");
        Check(Math.Abs(BoundsOf(full.ArrowPlate).Left+RightOf(full.ArrowPlate)-full.ActualWidth)<2.2 &&
            full.OutputActions.Visibility==Visibility.Collapsed && !full.ManageDevice.IsEnabled,
            "expanded tools centre and hide shield");
        Click(full.ToolStandby);
        for(int frame=0;frame<60 && full.ToolExpandedHost.Visibility!=Visibility.Collapsed;frame++)await Task.Delay(16);
        full.UpdateLayout();
        Check(!full.ToolsExpanded && full.ToolExpandedHost.Visibility==Visibility.Collapsed &&
            full.OutputActions.Visibility==Visibility.Visible && full.ManageDevice.IsEnabled &&
            BoundsOf(full.ToolStandby)==closedArrow && BoundsOf(full.ManageDevice)==closedShield,"second click restores centred pair");
        full.UsePad();full.FocusItem(full.ToolStandby);full.PadPress(1);await Task.Delay(280);
        await CheckDockFocus();full.ExitPad();
        full.Render(new Status(),"");
        Check(full.InputModel.Text=="等待手柄" && full.OutputModel.Text=="无输出","overview disconnected");
        full.Render(new Status(Model:"DualSense Edge"){Released=true,PanelInput=true},"");
        Check(full.InputDetails.Text=="直连模式" && full.OutputModel.Text=="直连","overview direct has no stale metrics");
        var changedNote=Demo with{Mode=OutputMode.XInput,Note="XInput · 首次"};
        full.Render(changedNote,"");full.Render(changedNote,"");
        Check(full.OutputDetails.Text=="首次","stable overview output");
        full.Render(changedNote with{Note="XInput · 已更新"},"");
        Check(full.OutputDetails.Text=="已更新","overview detail invalidated by note");
        full.Navigate(0);Tick();await Task.Delay(160);
        Check(!logging && buttonPairs==null,"leave overview stops recording");
        Check(full.MappingTiles!=null,"materialize mapping editor on navigation");
        Check(!StartAtLogin && General.Silent && !StartInTray("--login",false,false) &&
            StartInTray("--login",true,false) && StartInTray("",true,false) &&
            StartInTray("--tray",false,true) && !StartInTray("--restart-admin",true,false),"independent login and tray flags");
        Check(LoginCommand(@"C:\Apps Folder\D2X.exe")=="\"C:\\Apps Folder\\D2X.exe\" --login","quoted login command");
        Check(Bound(0) && !Bound(1) && General.Bindings[0].ToString()=="Ctrl + Alt + F12","default global shortcuts");
        Check(ChangeShortcut(1,new(3,123))!="" && !Bound(1) && Bound(0),"reject duplicate shortcuts");
        Check(ChangeShortcut(1,new(4,65))!="" && ChangeShortcut(1,new(1,115))!="" && !Bound(1),"reject unsafe shortcuts");
        Check(ChangeShortcut(1,new(6,80))=="" && Bound(1),"custom shortcut");
        var roundTrip=GeneralOptions.Parse(System.Text.Json.JsonSerializer.Serialize(General with{Silent=true}));
        Check(roundTrip.Silent && roundTrip.Bindings[1].ToString()=="Ctrl + Shift + P","persist silent and shortcuts");
        Check(GeneralOptions.Parse("{}").QuickMask==0 && GeneralOptions.Parse("{\"Silent\":true,\"QuickModifier\":16,\"QuickButton\":9}") is {Silent:true,QuickMask:0},
            "old settings and conflicting quick chord preserve preferences");
        var customPanel=GeneralOptions.Parse(System.Text.Json.JsonSerializer.Serialize(General with{QuickModifier=17,QuickButton=8,PadBindings=null}));
        Check(customPanel.QuickMask==(1<<17|1<<8),"custom quick chord persists");
        try{shell!.Assign(1,new(3,78),()=>throw new IOException());throw new Exception("missing save error");}
        catch(IOException){Check(Bound(1) && General.Bindings[1]==new Shortcut(6,80),"retain previous binding on save failure");}
        Check(ChangeShortcut(1,default)=="" && !Bound(1),"unbind shortcut");
        full.Navigate(1);Click(full.Preferences);await Task.Delay(220);
        Check(full.Tab==7 && Shortcut.Global.All(i=>full.BindingButtons[i].ActualHeight>=32),"gear opens general");
        Check(full.DeviceScroll.Visibility==Visibility.Collapsed && full.BackToProfile.Visibility==Visibility.Visible &&
            full.Page.Children.OfType<Border>().Count()==4,"settings fill the panel in four groups");
        full.Scroll.ChangeView(null,0,null,true);await Task.Delay(100);
        for(int i=0;i<12;i++)full.PadScroll(127,1000+i*8);
        full.PadScroll(0,1100);await Task.Delay(160);
        double scrolled=full.Scroll.VerticalOffset;
        Check(scrolled>50,"right stick scrolls down in general");
        full.PadScroll(12,1150);await Task.Delay(100);
        Check(full.Scroll.VerticalOffset==scrolled,"right stick stops at neutral");
        for(int i=0;i<16;i++)full.PadScroll(-128,1200+i*8);
        full.PadScroll(0,1350);await Task.Delay(160);
        Check(full.Scroll.VerticalOffset<1,"right stick scrolls up to top");
        var backKey=full.BackToProfile.KeyboardAccelerators.Single();
        Check(backKey.IsEnabled && backKey.Key==Windows.System.VirtualKey.Left &&
            backKey.Modifiers==Windows.System.VirtualKeyModifiers.Menu,"Alt+Left on settings back button");
        Click(full.BackToProfile);await Task.Delay(150);
        Check(backKey.IsEnabled,"back accelerator remains available on overlay");
        Check(full.Tab==1 && full.SectionTitle.Text=="摇杆与扳机与触控板","back restores the selected profile tab");
        Click(full.Preferences);await Task.Delay(150);
        Check(full.SilentToggle!.IsOn,"silent launch switch defaults on");
        full.LoginToggle!.IsOn=true;Check(StartAtLogin && General.Silent,"login toggle independent");
        full.SilentToggle.IsOn=false;Check(StartAtLogin && !General.Silent,"silent toggle independent");
        full.LoginToggle.IsOn=false;full.SilentToggle.IsOn=true;
        Check(!StartAtLogin && General.Silent,"restore launch defaults");
        var pickerDialog=full.ShortcutDialog(0); // No OS-level shortcut registration in smoke mode.
        var opened=full.ExpandCommand(pickerDialog,full.BindingButtons[0]);await Capture(full,"shortcut",540);
        Check(!pickerDialog.IsPrimaryButtonEnabled && pickerDialog.IsSecondaryButtonEnabled,"shortcut begins in listening mode");
        var keyboardCapture=(Dashboard.ChordDialog)pickerDialog;
        keyboardCapture.ReceiveKeyboard!(new(0,65));Check(!pickerDialog.IsPrimaryButtonEnabled,"reject bare key");
        keyboardCapture.ReceiveKeyboard!(new(6,79));
        Check(pickerDialog.IsPrimaryButtonEnabled && !keyboardCapture.Recording,"capture Ctrl Shift O");
        CheckInput(pickerDialog.Command("PrimaryButton"),"keyboard save");
        pickerDialog.Hide();await opened;
        var legacyOptions=GeneralOptions.Parse("{\"Bindings\":[{\"Modifiers\":3,\"Key\":123},{},{},{}],\"QuickModifier\":17,\"QuickButton\":8}");
        Check(legacyOptions.Bindings.Length==Shortcut.Count && legacyOptions.Bindings[0]==new Shortcut(3,123) &&
            legacyOptions.Buttons[Shortcut.Mini]==((1<<17)|(1<<8)),"migrate keyboard and controller bindings");
        var legacyLocal=Shortcut.Defaults();legacyLocal[Shortcut.Resize]=1<<13;
        var oldKeyboard=Shortcut.DefaultKeyboard();oldKeyboard[Shortcut.Gear]=new(6,77);
        legacyLocal[Shortcut.Live]=1<<10;legacyLocal[Shortcut.Theme]=1<<8;
        oldKeyboard[Shortcut.Mapping]=new(6,80);
        var migrated=GeneralOptions.Parse(System.Text.Json.JsonSerializer.Serialize(new GeneralOptions{PadBindings=legacyLocal,Bindings=oldKeyboard}));
        Check(migrated.Buttons[Shortcut.Resize]==1<<9 && migrated.Bindings[Shortcut.Gear]==default &&
            ChangePadShortcut(Shortcut.Resize,1<<13)!="" && ChangeShortcut(Shortcut.Gear,new(6,77))!="" && !Bound(Shortcut.Gear),"local actions fixed and never registered globally");
        Check(migrated.Buttons[Shortcut.Live]==0 && migrated.Buttons[Shortcut.Theme]==0 && migrated.Bindings[Shortcut.Mapping]==default &&
            ChangeShortcut(Shortcut.Mapping,new(6,77))!="" && ChangePadShortcut(Shortcut.Live,1<<8)!="","retired shortcuts cannot capture input");
        Check(ChangeShortcut(Shortcut.Full,new(6,77))=="" &&
            Bound(Shortcut.Full) && ChangeShortcut(Shortcut.Full,default)=="","global keyboard binding and clear");
        var hide=Dashboard.PadControls(full.Page).OfType<ToggleSwitch>().Single(t=>Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(t)=="隐藏实体手柄 · HidHide");
        full.UsePad();full.FocusItem(hide);await Task.Delay(240);
        var priorOffset=full.Scroll.VerticalOffset;
        bool wasManaged=Manage;
        full.PadPress(1);await Task.Delay(150);
        Check(Manage!=wasManaged && HasFocus(hide) && hide.IsLoaded && Math.Abs(full.Scroll.VerticalOffset-priorOffset)<1,"HidHide keeps general page scroll and focus");
        full.PadPress(1);Check(Manage==wasManaged,"restore simulated management");
        full.UsePad();full.FocusItem(full.PadButtons[Shortcut.Wheel]);await Task.Delay(230);
        await Capture(full,"shortcuts");
        full.PadPress(1);await Task.Delay(390);
        Check(Busy && full.ShortcutEditor!=null,"pad opens controller shortcut editor");
        var chord=(Dashboard.ChordDialog)full.ShortcutEditor!;
        Check(chord.Recording && !chord.IsPrimaryButtonEnabled,"listen for pad chord");
        var capturePad=new PadInput{Route=new(true,false,false,_=>throw new Exception("shortcut leaked"),CaptureChord:chord.ReceivePad)};
        var neutral=Demo.Raw!.Value;
        void Report(int bits)=>capturePad.Read(neutral with{Bits=bits},Edited,true,false,Environment.TickCount64);
        Report(2);Report(0);Report(1<<10);Report(0);
        Check(chord.Recording && !chord.IsPrimaryButtonEnabled,"opening press ignored and single shoulder reserved");
        Report(1<<16);Report((1<<16)|(1<<9));Report(1<<9);Report(0);
        Check(!chord.Recording && chord.IsPrimaryButtonEnabled,"pad chord on release");
        await Capture(full,"controller-shortcut");
        var saveChord=chord.Command("PrimaryButton");
        Check(!saveChord.UseSystemFocusVisuals || saveChord.FocusVisualMargin.Left<0,"no outer shortcut focus");
        full.PadPress(2);await Task.Delay(430);
        Check(!Busy && full.ShortcutEditor==null && HasFocus(full.PadButtons[Shortcut.Wheel]),"cancel shortcut restores focus");
        full.ExitPad();
        RunShortcut(Shortcut.Full,false);
        Check(FullVisible && !full.UsingPad,"global keyboard shortcut opens without controller focus");
        full.Navigate(1);full.Navigate(5);Click(full.Preferences);await Task.Delay(220);
        Check(full.Tab==1,"gear returns to previous profile page");
        ShowQuick();Click(compact.Preferences);await Task.Delay(600);
        Check(full.Tab==7 && FullVisible,"compact opens settings");
        Click(full.Preferences);await Task.Delay(220);
        Check(full.Tab==1,"return from compact settings");
        if(Environment.GetCommandLineArgs().Contains("--verify-folder")){
            full.Navigate(6);await Task.Delay(400);
            Click(full.DebugExport!);await Task.Delay(350);
            for(int i=0;i<600 && Busy;i++)await Task.Delay(100);
            Check(!Busy && full.DebugExport!.IsEnabled,"folder picker closed and export reenabled");
            return;
        }
        ShowQuick();
        Check(ParsePermission("ask-admin")==true && ParsePermission("standard")==false && ParsePermission("unexpected")==null,"startup preference validation");
        Check(!AutoRequest(null,false,false) && AutoRequest(true,false,false) && !AutoRequest(true,true,false) && !AutoRequest(true,false,true),"admin startup and setup guard");
        Check(ResumeFlags(false,true,true)==" --permissions --paused" && ResumeFlags(true,false,false)==" --tray","preserve pause and destination");
        Check(!permissionPending && AlwaysAdmin!=true,"no permission prompt on first use");
        Check(compact.FindName("ModeStrip")==null && full.FindName("OutputCard")==null &&
            (compact.Dock==null || compact.Dock.Visibility==Visibility.Collapsed),"single compact orb without an output strip");
        Mode(OutputMode.XInput);
        compact.UsePad();compact.FocusHome();
        foreach(var mode in Dashboard.OverviewModes.Skip(2).Concat(Dashboard.OverviewModes.Take(2))){
            compact.PadPress(11);await Task.Delay(60);
            Check(Edited.Mode==mode && HasFocus(compact.Bind),"compact right shoulder cycles "+mode);
        }
        compact.PadPress(10);await Task.Delay(110);
        Check(Edited.Mode==OutputMode.Direct,"left shoulder goes back to direct");
        compact.PadPress(11);await Task.Delay(110);
        Check(Edited.Xbox && compact.RouteLabel=="","right shoulder restores Xbox without extra caption");
        compact.SetQuickSchemeOpen(true);await Task.Delay(250);
        compact.PadPress(11);Check(Edited.Xbox,"shade blocks shoulder mapping");
        compact.SetQuickSchemeOpen(false);await Task.Delay(270);
        compact.ExitPad();
        compact.ScrollRoute(-60,100);
        Check(Edited.Xbox,"precision wheel partial delta");
        compact.ScrollRoute(-60,150);
        Check(Edited.Mode==OutputMode.DS4,"wheel cycles to DS4");
        compact.ToggleRoute();
        Check(Edited.Mode==OutputMode.Direct,"orb direct");
        compact.ToggleRoute();
        Check(Edited.Mode==OutputMode.DS4,"orb restores last mode");
        Mode(OutputMode.XInput);
        var savedRumble=Edited.Rumble;
        OpenWheel();
        Check(WheelOpen && wheelWindow!.AppWindow.IsVisible,"open output wheel");
        await Task.Delay(200);
        double firstAngle=wheelView!.OrbitAngle;
        await Task.Delay(235);
        Check(!ProtocolVisual.Motion || Math.Abs(wheelView.OrbitAngle-firstAngle)>.1,"dotted orbit turns");
        Check(wheelView.LitScale>1.05,"wheel enlarges pending selection");
        Shell.Place(wheelWindow!,550,340,false,true);
        await Task.Delay(180);
        var wingLeft=wheelView.Side(6).TransformToVisual(wheelView).TransformPoint(new(0,0));
        var wingRight=wheelView.Side(2).TransformToVisual(wheelView).TransformPoint(new(wheelView.Side(2).ActualWidth,0));
        Check(wingLeft.X>=0 && wingRight.X<=wheelView.ActualWidth && wingRight.X-wingLeft.X>400,
            "narrow wheel keeps both wings fully visible");
        Check(wheelView.GlowClearance(),"narrow wheel all 14 halos have clear margins");
        Shell.Place(wheelWindow!,OutputWheel.WindowWidth,OutputWheel.WindowHeight,false,true);await Task.Delay(180);
        var gesture=new WheelGesture();
        void WheelInput(int bits,byte y=128){
            var f=Demo.Raw!.Value with{Bits=bits,LY=y};
            gesture.Navigate(f,bits,Environment.TickCount64,WheelCommand);
        }
        WheelInput(0);WheelInput(16);WheelInput(16);
        Check(wheelView.Held==16 && wheelLevel==savedRumble,"dpad hold highlights without applying");
        WheelInput(0);
        Check(wheelLevel==Math.Min(100,savedRumble+10) && wheelView.Held==0 && Edited.Rumble==savedRumble,
            "dpad release previews ten without saving");
        WheelInput(64);WheelInput(0);
        Check(wheelView.Hint.Text=="左马达 · "+wheelLevel+"%","left pulse uses preview");
        Click(wheelView.Side(7));await Task.Delay(120);
        Check(wheelView.Hint.Text=="右马达 · "+wheelLevel+"%","right mouse pulse uses preview");
        WheelCommand(WheelGesture.Next);
        WheelInput(1,255);WheelInput(5);WheelInput(4);
        WheelCommand(WheelGesture.Confirm);
        Check(WheelOpen && wheelView.Held==4 && wheelView.Hint.Text.Contains("不保存"),"circle suppresses held square and stick confirmation");
        WheelInput(0);
        Check(!WheelOpen && Edited.Xbox && Edited.Rumble==savedRumble && wheelView.Held==0,"circle release discards both values and resets highlights");
        OpenWheel();
        wheelView.HandleMouseWheel(120);
        Check(wheelLevel==Math.Min(100,savedRumble+10) && wheelIndex==0,"mouse wheel up increases wheel rumble without changing output mode");
        wheelView.HandleMouseWheel(-120);
        Check(wheelLevel==savedRumble && wheelIndex==0,"mouse wheel down decreases wheel rumble without changing output mode");
        WheelCommand(WheelGesture.Louder);
        WheelCommand(WheelGesture.Next);
        WheelCommand(WheelGesture.Cancel);
        Check(!WheelOpen && Edited.Xbox && Edited.Rumble==savedRumble,"wheel cancel discards changes");
        OpenWheel();
        WheelCommand(WheelGesture.Quieter);
        WheelCommand(WheelGesture.Confirm);
        Check(!WheelOpen && Edited.Xbox && Edited.Rumble==savedRumble-10,"wheel commits rumble without switching output");
        OpenWheel();
        WheelCommand(WheelGesture.Louder);
        WheelCommand(WheelGesture.Confirm);
        Check(Edited.Rumble==savedRumble,"wheel restores rumble");
        OpenWheel();
        WheelCommand(WheelGesture.Next);
        WheelCommand(WheelGesture.Confirm);
        Check(Edited.Mode==OutputMode.DS4 && !WheelOpen,"wheel commit selected mode");
        OpenWheel();WheelCommand(WheelGesture.Quieter);WheelCommand(WheelGesture.Prev);
        Click(wheelView.Side(0));await Task.Delay(200);
        Check(!WheelOpen && QuickVisible && Edited.Xbox && Edited.Rumble==savedRumble-10,"square commits mode and gain then opens mini");
        OpenWheel();WheelCommand(WheelGesture.Louder);WheelCommand(WheelGesture.Next);
        Click(wheelView.Side(3));
        for(int i=0;i<180 && (WheelOpen || Expanding || !FullVisible);i++)await Task.Delay(15);
        Check(!WheelOpen && FullVisible && Edited.Mode==OutputMode.DS4 && Edited.Rumble==savedRumble,"triangle commits and opens full");
        ShowQuick();await Task.Delay(250);
        Mode(OutputMode.XInput);
        Save();
        foreach(bool dark in new[]{false,true}){
            SetTheme(dark,false);Tick();
            await CheckOobe(dark,Check);
            await CheckTrayMenu(dark,Check);
            full.Navigate(0);
            var demoInput=Demo with {Raw=Demo.Raw!.Value with {LX=39,LY=60,RX=222,RY=158,LT=87,RT=198,
                Bits=(1<<1)|(1<<7)|(1<<10)|(1<<14)|(1<<15)|(1<<21),Finger=7,TouchX=423,TouchY=340,Finger2=43,TouchX2=1510,TouchY2=727}};
            full.Navigate(Dashboard.OverviewPage);ShowFull();Tick();
            await Task.Delay(160);
            var view=new InputPreview(Events,true);
            var f=demoInput.Raw!.Value;
            var idle=Demo.Raw!.Value;
            void FrameAt(Frame raw,long time,ushort mask=0)=>Events.Record(new(raw,OutputMode.XInput,new Output(mask,0,0,0,0,0,0)),time);
            FrameAt(idle,100);
            FrameAt(f,120,0x1000);
            FrameAt(f,121,0x1000);
            FrameAt(f with{Finger=43,Finger2=7},122,0x1000);
            FrameAt(f with{Finger=-1},123,0x1000);
            FrameAt(idle,252);
            view.Drain();
            var diagnostic=Events.Snapshot().Rows;
            Check(diagnostic.Sum(e=>e.Raw.Split("触摸").Length-1)==2 && diagnostic.Sum(e=>e.Raw.Split("抬起").Length-1)==2,"dual touch swap "+dark);
            Check(view.Entries.Any(e=>e.Raw.Contains("左背键 松开 132 ms") && e.Mapped.Contains("A 松开 132 ms")),"Edge timing "+dark);
            FrameAt(idle with{Bits=2},300,0x4000);FrameAt(idle,303);view.Drain();
            Check(view.Entries.Last().Raw.EndsWith("3 ms") && view.Entries.Last().Mapped=="X 松开 3 ms","fast tap "+dark);
            FrameAt(idle with{Bits=2},400);
            var holdProfile=new Profile{Mode=OutputMode.XInput};
            holdProfile.Hold[1]=4;
            var holdMapper=new Mapper();
            var held=idle with{Bits=2};
            holdMapper.Apply(held,holdProfile,.2);
            var heldOut=holdMapper.Apply(held,holdProfile,.2);
            Events.Record(new(held,OutputMode.XInput,heldOut,HoldStarted:holdMapper.HoldStarted),800);
            view.Drain();
            Check(view.Entries.All(e=>e.Mapped!="—" && e.Raw!="—" && e.Submitted!=null) && view.Entries[^1] is {Raw:"× 叉 长按",Mapped:"Y 按下",Time:"00:00:00"},"delayed hold paired at submission");
            FrameAt(idle,810);
            Events.Record(new(idle with{Bits=4},OutputMode.Keyboard,Waiting:true),900);
            Events.Record(new(idle,OutputMode.Keyboard),940);
            Events.Record(new(idle with{Bits=2},OutputMode.Keyboard,Keys:"键盘 空格 按下"),1000);
            Events.Record(new(null,OutputMode.Keyboard,Keys:"键盘 空格 松开"),1010);
            view.Drain();
            Check(view.Entries.Last().Mapped=="键盘 空格 按下" && Events.Snapshot().Rows[^1].Mapped.EndsWith("松开") &&
                !view.Entries.Any(e=>e.Mapped=="等待前台"),"paired keyboard changes exclude waiting and autonomous release");
            Events.Push(new(null));view.Drain();
            Check(Events.Snapshot().Rows.Last().Raw=="采集结束","disconnect retained in diagnostics "+dark);
            for(int n=0;n<550;n++)FrameAt(idle with{Bits=n%2},1100+n,(ushort)((n%2)*0x4000));
            view.Drain();Check(view.Entries.Count==500,"bounded log");
            int created=view.CreatedRows;
            if(dark){
                using var process=System.Diagnostics.Process.GetCurrentProcess();
                for(int batch=0;batch<60;batch++){
                    for(int n=0;n<1000;n++)FrameAt(idle with{Bits=(n+batch)%2},3000+batch*1000+n,(ushort)(((n+batch)%2)*0x4000));
                    view.Drain();
                    if(batch%10==9){
                        await Task.Delay(45);
                        process.Refresh();
                        log.WriteLine($"STRESS frames={(batch+1)*1000} rows={view.Entries.Count} created={view.CreatedRows} private={process.PrivateMemorySize64} managed={GC.GetTotalMemory(false)} handles={process.HandleCount}");
                    }
                }
            }
            Check(view.Entries.Count==500 && view.CreatedRows==created && view.LastVisible==view.Entries[^1].Raw,"recycle log rows and preserve order");
            if(dark)Check(Events.Snapshot() is {Rows.Length:10000,Dropped:>0},"bounded debug history");
            view.ClearLog();Check(view.Entries.Count==0 && Events.Snapshot().Rows.Length==0,"clear log");
            Events.Clear(true);
            var drift=idle with{LX=150};
            var dead=new Mapper().Apply(drift,new Profile{Mode=OutputMode.XInput,Left=30},.004);
            Events.Record(new(drift,OutputMode.XInput,dead),1800);
            Events.Record(new(idle with{Finger=7,TouchX=50,TouchY=120},OutputMode.XInput),1850);
            Events.Record(new(idle with{Finger=7,TouchX=55,TouchY=124},OutputMode.XInput,new Output(0,0,0,0,0,0,0,5,4)),1860);
            view.Drain();
            Check(view.Entries.Count==1 && Events.Snapshot().Rows[1].Raw.Contains("左摇杆"),"dead zone excluded from paired log");
            Check(view.Entries[^1].Raw.Contains("移动") && view.Entries[^1].Mapped=="鼠标 Δ(5, 4)","touch maps to mouse");
            UpdateLog(false);
            Check(Events.Entries.Count==0 && Events.Snapshot().Rows.Length==0,"hidden panels clear history");
            UpdateLog(true);
            FrameAt(idle,2000);
            FrameAt(idle with{Bits=2},2010,0x1000);FrameAt(idle,2130);
            FrameAt(idle with{Bits=1<<21},2200,0x0100);FrameAt(idle,2262);
            FrameAt(idle with{Bits=1<<17},2300);FrameAt(idle,2340);
            Events.Record(new(idle with{Bits=1<<14,LT=160},OutputMode.XInput,new Output(0,148,0,0,0,0,0)),2420);
            FrameAt(idle,2580);
            FrameAt(idle with{Bits=4},2630,0x2000);FrameAt(idle,2712);
            FrameAt(idle with{Bits=2},2900,0x1000);view.Drain();
            Check(view.Displayed==view.Entries.Count && view.Displayed>0,"diagnostic rows independent of dashboard");
            full.Navigate(0);Tick();
            Check(!logging && view.Entries.Count==0,"leaving dashboard stops input recording "+dark);
            ShowQuick();
            Mode(OutputMode.XInput);Save();
            demoInput=demoInput with{Mode=OutputMode.XInput,Xbox=true,Note="XInput · 已连接"};
            compact.Render(demoInput,"");full.Render(demoInput,"");
            await Capture(compact,"compact"+(dark?"-dark":""),ProtocolVisual.Motion?1490:310);
            Windows.Foundation.Rect MiniBox(FrameworkElement e)=>e.TransformToVisual(compact).TransformBounds(new(0,0,e.ActualWidth,e.ActualHeight));
            var rumbleBox=MiniBox(compact.HomeRumble);
            var micBox=MiniBox(compact.HomeMic);
            Check(rumbleBox.Width>100 && Math.Abs(rumbleBox.Left-micBox.Left)<1 && rumbleBox.Bottom<=micBox.Top+.5 &&
                compact.DeviceScroll.ScrollableHeight<1,$"compact stacked levels {rumbleBox} {micBox} scroll={compact.DeviceScroll.ScrollableHeight}");
            double CenterY(FrameworkElement e){var b=MiniBox(e);return b.Top+b.Height/2;}
            double toLevel=CenterY(compact.HomeRumble)-CenterY(compact.Bind);
            double toMic=CenterY(compact.HomeMic)-CenterY(compact.HomeRumble);
            Check(Math.Abs(toLevel-toMic)<5 && toMic>=39 && compact.FindName("Pause")==null && compact.FindName("OutputHeading")==null,
                $"compact optical pitch {toLevel:F1}/{toMic:F1}");
            var compactActions=new[]{compact.Bind,compact.QuickMap,compact.Full};
            var addTitle=(TextBlock)((StackPanel)compact.Bind.Content).Children[0];
            Check(compactActions.All(b=>Math.Abs(b.ActualHeight-40)<1 && b.CornerRadius.TopLeft==20 &&
                b.FontSize==14 && b.Background!=null && b.Background==compact.CompactDockPill.Background) &&
                addTitle.FontSize==14 && Math.Abs(MiniBox(compact.QuickMap).Left-MiniBox(compact.Bind).Right-8)<1,
                "three compact actions share dock fill, type, corner and spacing");
            compact.UsePad();compact.FocusHome();compact.PadPress(4);
            Check(HasFocus(compact.QuickSchemeToggle),"up from add to scheme");
            compact.PadPress(5);Check(HasFocus(compact.Bind) && compact.FindName("OrbOutput")==null,"pad skips both circles");
            Check(HasFocus(compact.Bind) && MiniBox(compact.QuickMap).Top==MiniBox(compact.Bind).Top && MiniBox(compact.Bind).Bottom<=rumbleBox.Top,
                "compact actions above levels");
            compact.PadPress(5);
            await Capture(compact,"compact-focus"+(dark?"-dark":""),205);
            Check(HasFocus(compact.HomeRumble) && compact.HomeRumble.Glowing && compact.HomeRumble.GlowOffset()<1 && compact.PadRing.Visibility==Visibility.Collapsed,$"compact slider glows after pad down offset={compact.HomeRumble.GlowOffset()}");
            compact.ExitPad();
            Check(!compact.HomeRumble.Glowing,"compact glow released");
            bool systemContrast=new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast;
            foreach(var (state,tint) in new[]{("PointerOver",.10),("Pressed",.18),("Normal",0d)}){
                Check(VisualStateManager.GoToState(compact.Preferences,state,false),"compact settings state "+state);
                foreach(var action in compactActions)
                    Check(VisualStateManager.GoToState(action,state,false),action.Name+" compact state "+state);
                await Capture(compact,"dock-"+state+(dark?"-dark":""),160);
                foreach(var action in compactActions){
                    if(systemContrast){
                        Check(action.BorderThickness.Left==1 && action.Template!=full.ToolStandby.Template,
                            action.Name+" keeps system contrast feedback");
                        continue;
                    }
                    var actionRoot=(Grid)Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(action,0);
                    var actionFace=actionRoot.Children.OfType<Border>().Single(b=>b.Name=="Face");
                    var highlight=actionRoot.Children.OfType<Border>().Single(b=>b.Name=="Ink");
                    Check(action.Template==full.ToolStandby.Template && actionFace.CornerRadius.TopLeft==20 &&
                        Math.Abs(actionFace.ActualHeight-40)<1 && actionFace.Background==compact.CompactDockPill.Background &&
                        actionFace.Opacity==1 && Math.Abs(highlight.Opacity-tint)<.01,
                        action.Name+" keeps compact dock background "+state);
                }
                var face=Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(compact.Preferences,0) as ContentPresenter;
                Check(face!=null && Math.Abs(face.ActualWidth-face.ActualHeight)<1 &&
                    Math.Abs(face.CornerRadius.TopLeft*2-face.ActualHeight)<1,"round compact background "+state);
            }
            if(ProtocolVisual.Motion){
                double startPhase=compact.RadarPhase;
                await Capture(compact,"mini-wave"+(dark?"-dark":""),260);
                Check(startPhase>0 && Math.Abs(compact.RadarPhase-startPhase)>.005,"compact waves advance");
            }
            await CheckIsland(compact,true,dark,demoInput);
            compact.Render(demoInput with{Raw=idle with{Bits=1<<7},Mapped=default},"");
            Check(compact.RouteLabel=="","compact right dpad is not an output separator");
            compact.Render(demoInput with{Raw=idle with{Bits=1<<7},Mapped=new Output(8,0,0,0,0,0,0)},"");
            Check(compact.RouteLabel=="" && compact.HeroPreviewCount==0,"compact hides mapped right dpad");
            compact.Render(demoInput with{Raw=idle with{Bits=1<<7},Mapped=new Output(8,0,0,0,0,0,0)},"",2);
            Check(compact.RouteLabel=="","compact no stale output for accumulated presses");
            compact.Render(demoInput with{Raw=f with{Bits=2,LT=0,RT=0},Mapped=new Output(0x1000,0,0,0,0,0,0)},"");
            await Task.Delay(180);
            Check(compact.HeroPreviewCount==0 && compact.RouteLabel=="" && compact.Wordmark.Visibility==Visibility.Collapsed &&
                compact.QuickSchemeToggle.TransformToVisual(compact).TransformPoint(default).Y is >=9 and <=12 && compact.QuickSchemeToggle.ActualHeight==40,"compact title has balanced top inset and no press stream");
            var idleOrb=MiniBox(compact.MiniOrb);
            var idleInfo=MiniBox(compact.MiniIdentity);
            var idleBind=MiniBox(compact.Bind);
            compact.Feedback("已绑定 · Deadlock");
            if(ProtocolVisual.Motion){
                for(int i=0;i<24 && compact.CaptionOffset>=13;i++)await Task.Delay(10);
                Check(compact.CaptionMoving && compact.CaptionOffset is >0 and <22 && MiniBox(compact.MiniOrb)==idleOrb &&
                    MiniBox(compact.Bind)==idleBind,"only text translates in compact feedback");
                await Capture(compact,"hint-mid"+(dark?"-dark":""),0);
                await Task.Delay(270);
            }
            Check(MiniBox(compact.MiniOrb)==idleOrb && MiniBox(compact.Bind)==idleBind &&
                Math.Abs(idleInfo.Top-MiniBox(compact.MiniIdentity).Top-22)<1 &&
                compact.CaptionOffset==0,"fixed orb, reserved caption travel 22");
            compact.UpdateLayout();
            var hintBox=compact.QuickFeedback.TransformToVisual(compact).TransformBounds(new(0,0,compact.QuickFeedback.ActualWidth,compact.QuickFeedback.ActualHeight));
            Check(Math.Abs(hintBox.Left+hintBox.Right-compact.ActualWidth)<3 && compact.QuickFeedback.TextAlignment==TextAlignment.Center &&
                !compact.QuickFeedback.IsTextTrimmed,"compact feedback centered "+hintBox);
            await Capture(compact,"pressed"+(dark?"-dark":""));
            compact.Render(demoInput with{Raw=idle,Mapped=default},"");
            Check(compact.HeroPreviewCount==0 && compact.heroOrb!.IsLoaded && compact.RouteLabel=="已绑定 · Deadlock","compact feedback survives input");
            compact.Render(demoInput with{Raw=idle,Mode=OutputMode.DS4,Mapped=default},"");
            Check(compact.HeroPreviewCount==0,"compact press stream clears on source change");
            await Task.Delay(1310);compact.Render(demoInput with{Raw=idle,Mapped=default},"");
            if(ProtocolVisual.Motion){
                for(int i=0;i<24 && compact.CaptionOffset<=2;i++)await Task.Delay(10);
                Check(compact.CaptionMoving && compact.CaptionOffset is >0 and <22 && MiniBox(compact.MiniOrb)==idleOrb &&
                    MiniBox(compact.Bind)==idleBind,"only text translates back");
            }
            for(int i=0;i<50 && compact.CaptionMoving;i++)await Task.Delay(10);
            await Capture(compact,"compact-idle"+(dark?"-dark":""),32);
            Check(MiniBox(compact.MiniOrb)==idleOrb && MiniBox(compact.MiniIdentity)==idleInfo && MiniBox(compact.Bind)==idleBind &&
                !compact.CaptionMoving,"only caption returns to idle");
            double infoGap=MiniBox(compact.Bind).Top-MiniBox(compact.Connection).Bottom;
            double compactGap=MiniBox(compact.CompactDockPill).Top-MiniBox(compact.HomeMic).Bottom;
            Check(compactGap>=0 && compactGap<29,$"compact mic to dock gap={compactGap:F1}");
            Check(compact.RouteLabel=="" && compact.QuickFeedback.Visibility==Visibility.Collapsed && infoGap is >=12 and <20,
                $"compact no idle hint or spacer gap={infoGap:F1}");
            FullscreenPath=@"D:\Games\Sample\Sample.exe";
            compact.Render(demoInput,"");
            await Capture(compact,"compact-game"+(dark?"-dark":""),150);
            Check(compact.AddProcess.Text=="Sample" && (string)ToolTipService.GetToolTip(compact.Bind)=="Sample" && compact.AddProcess.ActualHeight>0 && !compact.AddProcess.IsTextTrimmed,"compact target shown below add");
            FullscreenPath="";compact.Render(demoInput,"");
            if(ProtocolVisual.Motion && Environment.GetCommandLineArgs().Contains("--orb-motion")){
                var badge=compact.heroOrb!;
                int priorRipples=badge.Ripples;
                Check(badge.HasGlow && badge.PressAt(new(68,54)) && badge.Ripples==priorRipples+1 && badge.RippleBehindOutput,"compact glow and rear ripple");
                Check(badge.PressAt(new(106,92)) && Edited.Mode==OutputMode.Direct &&
                    badge.PressAt(new(106,92)) && Edited.Mode==OutputMode.XInput,"compact output toggle and restore");
                await Task.Delay(600);
                Check(badge.Exchange==0 && badge.Ripples==priorRipples+1,"compact exchange restored without output ripple");
                var testHint=compact.RouteLabel;
                compact.ScrollRoute(-120,2000);
                Check(badge.SweepDirectionX==1 && Edited.Mode==OutputMode.DS4,"compact sweep right to DS4");
                compact.Render(demoInput with{Raw=idle,Mode=OutputMode.DS4,Xbox=false,Note="DS4 · 已连接"},"");
                Check(compact.LastOutputSlide==1 && compact.RouteLabel==testHint,"forward output text motion preserves existing haptic feedback");
                await Capture(compact,"quick-sweep"+(dark?"-dark":""),95);
                compact.ScrollRoute(120,2300);
                Check(badge.SweepDirectionX==-1 && Edited.Mode==OutputMode.XInput,"compact sweep left to Xbox");
                compact.Render(demoInput,"");
                Check(compact.LastOutputSlide==-1,"reverse output text motion");
            }
            OpenWheel();
            await Capture(wheelView!,"wheel"+(dark?"-dark":""));
            var meter=wheelView!;
            Check(meter.GlowClearance(),"all 14 wheel halos inside canvas "+dark);
            for(int i=0;i<8;i++)Check(meter.PromptReady(i,dark),"side prompt loaded and themed "+i+" "+dark);
            WheelCommand(WheelGesture.HoldMask|72);
            await Capture(meter,"wheel-held"+(dark?"-dark":""));
            Check(meter.Held==72 && meter.Highlighted(6) && meter.Highlighted(3) && !meter.Highlighted(1),
                "both wings light up independently");
            meter.PointTo(3);
            // Render the rightmost halo without arming the session's cancel latch.
            meter.Hold((1<<2)|(1<<5)|(1<<7));
            await Capture(meter,"wheel-bottom"+(dark?"-dark":""));
            Check(meter.Highlighted(2) && meter.Highlighted(5) && meter.Highlighted(7),"lower and right edges glow");
            WheelCommand(WheelGesture.HoldMask);
            Check(meter.Held==0,"release clears wing highlight");
            Check(Enumerable.Range(0,6).All(i=>meter.Tile(i).CornerRadius.TopLeft==31 && meter.Tile(i).Content is string && meter.Tile(i).Width==meter.Tile(i).Height),"round wheel buttons with centered names");
            meter.Display("小黑盒",5,80);
            await Capture(meter,"tiles"+(dark?"-dark":""));
            void CheckWheelTheme(bool night){
                CheckChrome(wheelWindow!,night,"wheel",Check);
                var glow=ProtocolTheme.Glow(ProtocolTheme.Keyboard,night);
                Check(meter.LightPeak==ProtocolTheme.WithAlpha(glow,night?(byte)235:(byte)126) &&
                    meter.SelectionInk==ProtocolTheme.Label(OutputMode.Keyboard,night),"theme wheel preserves selection and updates glow dark="+night);
            }
            CheckWheelTheme(dark);
            SetTheme(!dark,false);CheckWheelTheme(!dark);
            SetTheme(dark,false);CheckWheelTheme(dark);
            Check(meter.LitIndex==5 && meter.AimColor==ProtocolVisual.Tone(OutputMode.Keyboard),"keyboard tile lights orange");
            meter.Display("全局默认",0,100);
            WheelCommand(WheelGesture.Aim+340);
            Check(meter.LitIndex==1 && meter.AimColor==ProtocolTheme.DS4,"nearest tile glows in its own color");
            meter.PointTo(5.7);
            Check(meter.LitIndex==0 && meter.AimColor==ProtocolTheme.XInput,"wheel highlights across zero");
            meter.PointTo(0);
            Check(meter.Hint.Text=="","wheel instructions moved to guide");
            foreach(int percent in new[]{0,25,50,80,100}){
                meter.Display("全局默认",0,percent);
                Check(Math.Abs(meter.FillFraction-percent/100d)<.001,"wheel bottom fill "+percent);
            }
            meter.Display("全局默认",4,50);
            Check(meter.FillColor.A<=64 && (meter.FillColor.A==0 || meter.FillColor.B>meter.FillColor.G),"muted DSE fill");
            await Capture(meter,"wheel-half"+(dark?"-dark":""));
            Check(Math.Abs(meter.VisibleFraction-.5)<.001,"wheel animated fill settles");
            Check(ProtocolVisual.Tone(OutputMode.Direct,"DualSense Edge")==ProtocolTheme.DSE &&
                ProtocolVisual.Tone(OutputMode.Direct,"DualSense")==ProtocolTheme.DS5 && ProtocolVisual.Tone(OutputMode.Direct)==ProtocolTheme.DSE,"direct follows input family, unspecified protocol swatch retains violet");
            CloseWheel();
            ShowFull();await Task.Delay(140);
            full.Navigate(Dashboard.OverviewPage);
            Click(full.SectionLink(Dashboard.OverviewPage));await Task.Delay(220);
            Tick();
            full.Render(demoInput,"");
            var demoRoute=demoInput with{Raw=f with{Bits=2,LT=0,RT=0},Mapped=new Output(0x1000,0,0,0,0,0,0),Managed=true};
            full.Render(demoRoute with{Raw=idle},"");
            full.Render(demoRoute,"");
            Check(full.Tab==Dashboard.JournalPage && full.HeldKeys.ActualWidth>0,"live stream visible in journal");
            await Task.Delay(195);
            Check(full.HeroPreviewCount>=1 && full.KeyAt(0)==1,"live key preview on dashboard");
            var journal=full.Journal!;
            Events.Clear(true);
            Events.Push(new(idle,OutputMode.XInput));
            Events.Push(new(held,OutputMode.XInput,new Output(0x1000,0,0,0,0,0,0)));
            Events.Push(new(idle,OutputMode.XInput));
            journal.Drain();
            full.Render(demoRoute with{Raw=idle,Mapped=default},"",2);
            Check(journal.Displayed==2 && journal.Entries[0] is {Raw:"× 叉 按下",Mapped:"A 按下"} && journal.LastKind=="实际输出","short press paired before UI refresh");
            Events.Push(new(held with{Bits=4},OutputMode.XInput,Blocked:true));
            journal.Drain();
            full.Render(demoRoute with{Raw=idle with{Bits=4},Mapped=default},"");
            Check(journal.Displayed==2,"blocked press keeps last valid pair");
            full.Render(demoRoute,"");
            await Task.Delay(200);
            Check(full.HeroPreviewCount>=3 && full.KeyAt(0)==1 && full.KeyAt(1)==2 && full.KeyAt(2)==1,
                "press stream shows re-press at left and oldest at right");
            int countBeforeHold=full.HeroPreviewCount;
            full.Render(demoRoute,"");
            Check(full.HeroPreviewCount==countBeforeHold,"press stream ignores held repeats");
            full.Render(demoRoute with{Raw=idle,Mapped=default},"",12,[8,4,8]);
            await Capture(full,"stream"+(dark?"-dark":""));
            Check(full.KeyAt(0)==3 && full.KeyAt(1)==2 && full.KeyAt(2)==3 &&
                full.KeyLeft(0)<full.KeyLeft(1) && full.KeyLeft(1)<full.KeyLeft(2),"press stream preserves ordered taps within one frame");
            int capacity=(int)Math.Ceiling(full.HeldKeys.ActualWidth/30);
            full.Render(demoRoute with{Raw=idle,Mapped=default},"",1,Enumerable.Repeat(1,capacity+6).ToArray());
            await Task.Delay(710);
            Check(full.HeroPreviewCount>0 && full.HeroPreviewCount<=capacity && capacity<32,$"press stream fades overflow at right edge width={full.HeldKeys.ActualWidth} remaining={full.HeroPreviewCount}");
            await Task.Delay(1490);
            Check(full.HeroPreviewCount==0,"press stream expires after timeout");
            Events.Push(new(idle,OutputMode.XInput));
            Events.Push(new(held,OutputMode.XInput));
            Events.Push(new(held,OutputMode.XInput,heldOut,HoldStarted:2));
            journal.Drain();
            Check(journal.LastVisible=="× 叉 长按" && journal.LastOutput=="Y 按下","hold paired at actual output");
            Events.Push(new(idle,OutputMode.Keyboard));
            Events.Push(new(held,OutputMode.Keyboard,Keys:"键盘 空格 按下"));
            journal.Drain();
            Check(journal.LastOutput=="键盘 空格 按下","paired keyboard press");
            full.Render(demoRoute,"");
            full.PadPress(2);await Task.Delay(230);
            Check(full.Tab==Dashboard.OverviewPage && HasFocus(full.SectionLink(Dashboard.OverviewPage)),"journal back restores tab");
            full.Render(demoRoute,"",2,[2]);
            Check(full.HeroPreviewCount==0,"no invisible key animations on overview");
            full.ExitPad();full.Render(demoRoute,"");
            Check(full.ManageDevice.ActualHeight==40 && full.FindName("HeroModes")==null,"single home shield");
            Check(new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast ||
                full.heroOrb!.OutputAccent==ProtocolTheme.XInput,"flat hero uses live output color");
            Check(full.heroOrb is {IsLoaded:true,ActualWidth:>=170} && full.RouteLabel.EndsWith("A"),"dashboard hero and routed input");
            Check(Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(full.heroOrb!).Contains("HidHide"),"hero managed indicator");
            {
                var originalManage=Manage;
                Manage=true;
                Check(full.ShieldTip.Text.Contains("（正在生效）") && full.ShieldColor==ProtocolTheme.Label(OutputMode.XInput,dark),"verified shield green and active");
                string failure="未接管 · HidHide 未加载，请安装后重新插拔手柄。";
                var unhidden=demoRoute with{Managed=false,HideFailure=failure,Warning=failure};
                full.Render(unhidden,failure);
                await Capture(full,"hidhide-failed"+(dark?"-dark":""),340);
                Check(full.AdminText.Text.Contains("未加载") && full.AdminText.Text.Contains("重连") && !full.AdminText.IsTextTrimmed &&
                    full.ShieldColor==Dashboard.HideWarningColor(dark) && !full.ShieldTip.Text.Contains("正在生效") &&
                    full.AdminRestart.Visibility==Visibility.Collapsed && !full.WarningOpen,"yellow shield with reason and fix, no duplicate");
                Click(full.AdminDismiss);await Task.Delay(260);full.Render(unhidden,failure);
                Check(full.AdminIsland.Visibility==Visibility.Collapsed && full.ShieldColor==Dashboard.HideWarningColor(dark),"dismiss leaves yellow until verified");
                full.Render(demoRoute,"");
                Check(full.ShieldTip.Text.Contains("正在生效") && dismissedHide==null,"successful recheck resets dismissal");
                full.Render(unhidden with{Mode=OutputMode.Keyboard},"");
                Check(full.AdminIsland.Visibility==Visibility.Collapsed && !full.ShieldTip.Text.Contains("正在生效"),"keyboard not a hiding failure");
                hideSetupError="未找到 HidHide · 请在设备诊断安装后重连";
                Manage=false;full.Render(demoInput,"");await Task.Delay(295);
                Check(full.AdminIsland.Visibility==Visibility.Visible && !full.AdminText.IsTextTrimmed && full.AdminText.Text==hideSetupError,"missing driver prompt before enabling");
                hideSetupError="";Manage=originalManage;full.Render(demoRoute,"");await Task.Delay(280);
            }
            if(Environment.GetCommandLineArgs().Contains("--orb-motion") && new Windows.UI.ViewManagement.UISettings().AnimationsEnabled &&
                !new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast){

                full.Render(demoRoute with{Raw=idle},"");
                await Task.Delay(150); // Leave the signal pulse debounce window after resetting input.
                var beforePulse=full.heroOrb!.LastPulse;
                full.Render(demoRoute,"");
                Check(full.heroOrb.LastPulse>beforePulse,"hero input starts motion");
                int effects=full.heroOrb.ClickEffects;
                Check(!full.heroOrb.PressAt(new(1,1)) && full.heroOrb.PressAt(new(68,54)) &&
                    full.heroOrb.ClickEffects==effects+1 && full.heroOrb.RippleBehindOutput,"input ripple behind output");
                var orb=full.heroOrb;
                int ripples=orb.Ripples;
                Check(orb.WheelHit(orb.OutputCenter) && orb.WheelHit(orb.InputCenter) && !orb.WheelHit(default),"wheel targets only the two circular faces");
                Check(DualCircleOrb.ClockPulse(0)==0 && DualCircleOrb.ClockPulse(.27)==1 &&
                    DualCircleOrb.ClockPulse(.72)<0 && DualCircleOrb.ClockPulse(1)==0,"overclock bounce peaks, reverses and settles");
                Check(DualCircleOrb.PulseOffset(0,.081,-.12)==.081 &&
                    DualCircleOrb.PulseOffset(0,-.07,.035)==-.07 && DualCircleOrb.PulseOffset(1,-.08,.12)==0,
                    "overclock reversal and ticks start at displayed scale");
                void ClockTicks(int count,int delta){
                    while(count-->0)orb.WheelAt(orb.ClockOnOutput?orb.OutputCenter:orb.InputCenter,delta);
                }
                void CheckClockWave(bool on){
                    var source=orb.TransformToVisual(full.PanelLayers).TransformPoint(orb.ClockOnOutput?orb.OutputCenter:orb.InputCenter);
                    var disk=full.TakeoverWave;
                    var stops=((Microsoft.UI.Xaml.Media.LinearGradientBrush)((Microsoft.UI.Xaml.Shapes.Ellipse)((Grid)full.FindName("Radar")).Children[0]).Stroke).GradientStops;
                    Check(ClockState.Active==on && full.RadarOverclockTint==on && compact!.RadarOverclockTint==on &&
                        stops.Select(s=>(int)s.Color.A).SequenceEqual(new[]{0,6,145,210,145,6,0}) &&
                        stops.All(s=>on?s.Color is {R:184,G:132,B:238}:s.Color is {R:151,G:151,B:151}),"clock radar color and alpha "+on);
                    Check(full.TakeoverMask.Visibility==Visibility.Visible && !full.TakeoverMask.IsHitTestVisible &&
                        (disk.Fill as Microsoft.UI.Xaml.Media.SolidColorBrush)?.Color==ProtocolTheme.DSE &&
                        Math.Abs(Canvas.GetLeft(disk)+disk.Width/2-source.X)<1 && Math.Abs(Canvas.GetTop(disk)+disk.Height/2-source.Y)<1 &&
                        (full.ReleaseWave.Data==null)==on,"clock wave centered at physical face "+on);
                }
                var originalTargets=ClockOptions;
                SaveClockOptions(originalTargets with{OverclockRate=500,EdgeOverclockRate=4000});
                DisplayClock(SimulatedUsb(false));
                ClockTicks(2,120);orb.MoveAt(default);ClockTicks(2,120);
                Check(!ClockState.Active && !full.RadarOverclockTint,"leave resets unfinished overclock gesture");
                async Task WaitBoost(Func<bool> ready,int timeout=1250){
                    long end=Environment.TickCount64+timeout;
                    while(!ready() && Environment.TickCount64<end)await Task.Delay(20);
                }
                async Task ConfirmBoost(bool enable,bool direct,string image){
                    await WaitBoost(()=>orb.BoostLevel==1);
                    string name=Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(orb);
                    Check(orb.BoostArmed && orb.BoostLevel==1 && orb.BoostFacesRed && orb.OriginalBoostFaces() &&
                        name.Contains(enable?"点击确认开启超频":"点击确认关闭超频") &&
                        ClockState.Active!=enable && full.RadarOverclockTint!=enable,
                        "red faces retain glyphs and accessible confirmation, no device change "+image);
                    await Capture(full,"clock-boost-"+image+(dark?"-dark":""),90);
                    Check(orb.PressAt(direct?orb.OutputCenter:orb.InputCenter) && !orb.BoostArmed &&
                        orb.Ripples==ripples && orb.ClickEffects==effects+1+(direct?1:0),"confirmation consumes only boost "+image);
                    CheckClockWave(enable);
                }
                ClockTicks(1,120);
                Check(orb.BoostArmed && !ClockState.Active,"third tick only arms");
                ClockTicks(1,-120);
                Check(!orb.BoostArmed && !ClockState.Active,"reverse cancels before confirmation");
                ClockTicks(3,120);
                orb.CheckBoostContext(new Profile(),ClockState);
                Check(!orb.BoostArmed && !ClockState.Active,"profile switch clears pending boost");
                ClockTicks(3,120);
                orb.Update(demoRoute,true,dark);
                Check(!orb.BoostArmed && !ClockState.Active,"pause clears pending boost");
                full.Render(demoRoute,"");
                ClockTicks(3,120);
                Check(orb.BoostArmed,"timeout check armed");
                await WaitBoost(()=>!orb.BoostArmed && orb.BoostLevel==0,5300);
                Check(!orb.BoostArmed && !ClockState.Active && orb.OriginalBoostFaces() &&
                    orb.OutputAccent==ProtocolTheme.XInput && full.BoostBackdrop.Opacity==0,"four second timeout restores protocol");
                ClockTicks(3,120);
                await ConfirmBoost(true,false,"dual");
                Check(ClockState.TargetHz==500,"triple scroll uses saved DS5 rate");
                Check(Edited.Mode==OutputMode.XInput,"input wheel preserves virtual output");
                double boostGoal=ProtocolTheme.BoostOpacity(dark);
                await WaitBoost(()=>Math.Abs(full.BoostBackdrop.Opacity-boostGoal)<1e-7);
                Check(Math.Abs(full.BoostBackdrop.Opacity-boostGoal)<1e-7,
                    $"boost pulse peak {full.BoostBackdrop.Opacity:R} / {boostGoal:R}");
                await Capture(full,"clock-enabled"+(dark?"-dark":""),0);
                await WaitBoost(()=>full.BoostBackdrop.Opacity<boostGoal-.001);
                Check(full.BoostBackdrop.Opacity>0 && full.BoostBackdrop.Opacity<boostGoal-.001,"pulse fades smoothly");
                await WaitBoost(()=>full.BoostBackdrop.Opacity==0);
                DisplayClock(ClockState);
                await WaitBoost(()=>full.TakeoverMask.Visibility==Visibility.Collapsed);
                await Task.Delay(100);
                Check(full.BoostBackdrop.Opacity==0 && ClockState.Active && full.RadarOverclockTint,
                    "repeated active probe does not replay completed pulse");
                Check(full.PanelLayers.Children[0]==full.BoostBackdrop && !full.BoostBackdrop.IsHitTestVisible,
                    "boost backdrop behind controls and transparent to input");
                Check(orb.OutputAccent==ProtocolTheme.XInput && orb.BoostLevel==0,"restored protocol and icon");
                await Capture(full,"clock-boost-active"+(dark?"-dark":""),60);
                ClockTicks(3,120);
                Check(ClockState.Active && !orb.BoostArmed && full.TakeoverMask.Visibility==Visibility.Collapsed,"same direction never replays enable");
                ClockTicks(3,-120);
                await ConfirmBoost(false,false,"off");
                Check(full.BoostBackdrop.Opacity==0,"turning off after fade never flashes");
                await Task.Delay(1000);
                Check(full.BoostBackdrop.Opacity==0,"boost backdrop fades out");
                ClockTicks(3,-120);
                Check(!ClockState.Active && !orb.BoostArmed && full.TakeoverMask.Visibility==Visibility.Collapsed,"same direction never replays disable");
                var neutralClock=ClockState;
                DisplayClock(neutralClock with{Active=true});
                await WaitBoost(()=>full.BoostBackdrop.Opacity>0);
                double reversing=full.BoostBackdrop.Opacity;
                DisplayClock(neutralClock);
                Check(reversing>0 && reversing<boostGoal && Math.Abs(full.BoostBackdrop.Opacity-reversing)<.005,
                    $"reverse backdrop from actual opacity {reversing:R}");
                await WaitBoost(()=>full.BoostBackdrop.Opacity==0);
                Check(full.BoostBackdrop.Opacity==0,"interrupted tint returns to zero");
                orb.MoveAt(orb.OutputCenter);
                await Task.Delay(225);
                Check(orb.OutputScale>1.035 && orb.InputScale<1.01,"independent hover");
                Check(orb.BeginAt(orb.OutputCenter) && Edited.Mode==OutputMode.XInput,"press does not toggle");
                await Task.Delay(220);
                Check(orb.OutputScale<.96 && Edited.Mode==OutputMode.XInput,"press held");
                orb.MoveAt(orb.InputCenter);
                Check(!orb.ReleaseAt(orb.OutputCenter) && Edited.Mode==OutputMode.XInput,"leave cancels even on return");
                Check(orb.BeginAt(orb.InputCenter) && !orb.ReleaseAt(new(1,1)) && orb.ClickEffects==effects+1,"cancel vibration outside");
                Check(orb.PressAt(orb.OutputCenter) && Edited.Mode==OutputMode.Direct,"release switches to direct");
                full.Render(new Status(Model:"DualSense Edge"){Released=true,PanelInput=true},"");
                await Task.Delay(570);
                Check(orb.Exchange==1 && orb.OutputCenter==orb.InputCenter && orb.OutputScale>=1.47 &&
                    orb.OutputAccent==ProtocolTheme.DSE && orb.Ripples==ripples,"direct centered enlarged purple output without ripple");
                await Capture(full,"direct"+(dark?"-dark":""));
                DisplayClock(SimulatedUsb(true));
                ClockTicks(3,120);
                await ConfirmBoost(true,true,"direct");
                Check(ClockState.TargetHz==4000,"direct triple scroll uses independent DSE rate");
                await Capture(full,"clock-direct-on"+(dark?"-dark":""),170);
                for(int i=0;i<100 && full.TakeoverMask.Opacity>=(dark?.30:.24);i++)await Task.Delay(8);
                double clockAlpha=full.TakeoverMask.Opacity;
                ClockTicks(3,-120);
                Check(orb.BoostArmed && orb.OriginalBoostFaces() && ClockState.Active &&
                    orb.PressAt(orb.OutputCenter) && !orb.BoostArmed,"immediate direct disable confirmation");
                Check(clockAlpha>0 && full.TakeoverMask.Opacity==clockAlpha && full.TakeoverScale.ScaleX==1,
                    "direct overclock reversal keeps full disk and displayed alpha");
                for(int i=0;i<110 && full.ReleaseWave.Data==null;i++)await Task.Delay(8);
                CheckClockWave(false);
                await Capture(full,"clock-direct-off"+(dark?"-dark":""),145);
                await Task.Delay(470);
                await WaitBoost(()=>full.TakeoverMask.Visibility==Visibility.Collapsed);
                ClockTicks(3,120);
                Check(orb.BoostArmed && orb.PressAt(orb.OutputCenter) && ClockState.Active,"re-enable direct for settled prompt");
                await WaitBoost(()=>full.TakeoverMask.Visibility==Visibility.Collapsed);
                ClockTicks(3,-120);
                await ConfirmBoost(false,true,"direct-off");
                await WaitBoost(()=>full.TakeoverMask.Visibility==Visibility.Collapsed);
                Check(Edited.Mode==OutputMode.Direct && orb.SingleRing && !full.RadarOverclockTint,"single ring wheel never switches output");
                SaveClockOptions(originalTargets);
                Check(orb.PressAt(orb.OutputCenter) && Edited.Mode==OutputMode.XInput,"center of hollow direct output restores mapping");
                full.Render(demoRoute,"");
                orb.MoveAt(new(0,0));
                await Task.Delay(570);
                Check(orb.HasGlow && orb.Exchange==0 && orb.ClickEffects==effects+3,"direct splits back into two faces");
                var usb=Demo with{Mode=OutputMode.XInput,Xbox=true};
                var activeEdge=SimulatedUsb(true) with{Active=true,TargetHz=4000};
                DisplayClock(activeEdge);
                full.Render(usb,"");
                await WaitBoost(()=>full.BoostBackdrop.Opacity>0);
                await WaitBoost(()=>full.BoostBackdrop.Opacity==0);
                full.UpdateLayout();
                Check(full.InputDetails.Text=="USB · 1000 Hz · Boost 4000 Hz · 100%" &&
                    !full.InputDetails.IsTextTrimmed,"DSE report rate and Boost target are distinct");
                await Capture(full,"clock-boost-status"+(dark?"-dark":""),40);
                DisplayClock(activeEdge with{TargetHz=8000});
                full.Render(usb,"");
                Check(full.InputDetails.Text=="USB · 1000 Hz · Boost 8000 Hz · 100%","target-only change updates cached subtitle");
                full.Render(usb with{Raw=usb.Raw!.Value with{BT=true}},"");
                Check(full.InputDetails.Text=="蓝牙 · 1000 Hz · 100%","bluetooth never claims USB boost");
                DisplayClock(SimulatedUsb(true));
                full.Render(usb,"");
                Check(full.InputDetails.Text=="USB · 1000 Hz · 100%","disabled filter clears polling target");
                Check(orb.InputCenter.X<orb.OutputCenter.X && orb.OutputScale==1,"faces do not replay entrance");
                full.Render(demoRoute,"");
                foreach(int orbStep in new[]{1,-1}){
                    for(int k=1;k<=15;k++){
                        full.ScrollRoute(-120*orbStep,500+k);
                        Check(Edited.Mode==Dashboard.OrbScrollModes[(15+orbStep*k)%5] && Edited.Mode!=OutputMode.Direct,
                            $"orb mapping wrap {orbStep}/{k}");
                    }
                }
                full.ScrollRoute(120,1200);
                Check(Edited.Mode==OutputMode.Keyboard && full.heroOrb.SweepDirectionX==-1,"wheel up sweeps left across wrap");
                full.Render(demoRoute with{Mode=OutputMode.Keyboard},"");
                await Capture(full.heroOrb,"sweep-left"+(dark?"-dark":""),165);
                full.ScrollRoute(-120,1600);
                Check(Edited.Mode==OutputMode.XInput && full.heroOrb.SweepDirectionX==1,"wheel down sweeps right across wrap");
                full.Render(demoRoute,"");
                await Capture(full.heroOrb,"sweep-right"+(dark?"-dark":""),165);
                await Task.Delay(240);
                Check(full.heroOrb.SweepDirectionX==0,"sweep clears after switch");
                var originalColor=full.heroOrb.OutputAccent;
                var initialMode=full.LiveMode;
                full.ScrollRoute(-120,2000);
                full.Render(demoRoute with{Mode=OutputMode.DS4,Xbox=false},"");
                await Task.Delay(90);
                var midway=full.heroOrb.OutputAccent;
                Check(midway!=originalColor && midway!=ProtocolTheme.DS4 && full.LiveMode==OutputMode.DS4 &&
                    full.heroOrb.SplitTint,"output uses a moving color gradient on output change");
                full.ScrollRoute(120,2090);
                full.Render(demoRoute,"");
                Check(full.heroOrb.OutputAccent==midway && full.heroOrb.SweepDirectionX==-1,"wheel reversal starts from displayed color");
                await Task.Delay(370);
                Check(full.heroOrb.OutputAccent==originalColor && full.LiveMode==initialMode,"wheel blend settles");
                foreach(int delta in new[]{-60,-60,-120})orb.WheelAt(orb.OutputCenter,delta);
                await Task.Delay(125);
                Check(Edited.Mode==OutputMode.DS5,"wheel coalesces precision deltas in one frame");
                full.heroOrb.QueueWheel(240);await Task.Delay(380);
                Check(Edited.Mode==OutputMode.XInput,"wheel multi-detent reverse");
                Events.Push(new(idle,OutputMode.XInput));
                Events.Push(new(held,OutputMode.XInput,new Output(0x1000,0,0,0,0,0,0)));
                full.Render(demoRoute,"");
            }
            void InspectBranches(byte[] bgra,int w,int h){
                var toScene=full.RouteArt.TransformToVisual(panelScene);
                foreach(var button in new[]{full.ActiveLink,full.AddRoute}){
                    var branch=(Dashboard.PlanCallout)button;
                    var point=toScene.TransformPoint(branch.Current);
                    var elbow=toScene.TransformPoint(branch.Elbow);
                    int y=(int)Math.Round(point.Y*h/panelScene.ActualHeight);
                    int left=(int)Math.Ceiling((Math.Min(point.X,elbow.X)+9)*w/panelScene.ActualWidth);
                    int right=(int)Math.Floor((Math.Max(point.X,elbow.X)-9)*w/panelScene.ActualWidth);
                    int sharp=0;
                    for(int x=left;x<right;x++){
                        int Green(int row)=>dark?bgra[4*(row*w+x)+1]:255-bgra[4*(row*w+x)+2];
                        // Green on dark, inverse red on light: a thin stroke must
                        // have a sharp peak above the surrounding diffuse glow.
                        int peak=0;
                        for(int j=y-3;j<=y+3;j++)
                            peak=Math.Max(peak,Green(j)-Math.Max(Green(j-4),Green(j+4)));
                        if(peak>24)sharp++;
                    }
                    Check(right-left>=12 && sharp>(right-left)*.45,
                        $"fine line pixels {(button==full.ActiveLink?"active":"add")} sharp={sharp}/{right-left} y={y}");
                }
            }
            void CheckPlanPaint(OutputMode protocol,bool night){
                var label=(Dashboard.PlanCallout)full.ActiveLink;
                var tone=ProtocolVisual.Tone(protocol);
                var glow=ProtocolTheme.Glow(tone,night);
                Check(label.TextInk==ProtocolTheme.Label(protocol,night) && label.LineInk==tone &&
                    label.GlowInk==ProtocolTheme.WithAlpha(glow,night?(byte)255:(byte)132) &&
                    full.heroOrb!.GlowPeak==ProtocolTheme.WithAlpha(glow,night?(byte)142:(byte)108),
                    $"plan text, fine stroke, light and orb {protocol} dark={night}");
                Check((protocol==OutputMode.Keyboard?full.ShieldColor!=ProtocolTheme.Label(OutputMode.XInput,night):
                    full.ShieldColor==ProtocolTheme.Label(OutputMode.XInput,night)) &&
                    full.LiveColor==ProtocolTheme.Symbol(tone,night),"live and managed symbols dark="+night);
            }
            full.Render(demoRoute,"");
            await Capture(full,"overview"+(dark?"-dark":""),740,inspect:InspectBranches);
            CheckPlanPaint(OutputMode.XInput,dark);
            var caption=((Dashboard.PlanCallout)full.ActiveLink).CaptionText;
            byte[]? captionPixels=null;
            for(int frameIndex=0;frameIndex<3;frameIndex++){
                await Capture(caption,"plan-text-"+frameIndex+(dark?"-dark":""),frameIndex==0?0:495,(px,w,h)=>{
                    Check(px.Any(v=>v>0) && (captionPixels==null || captionPixels.SequenceEqual(px)),
                        $"idle glyphs pixel stable {frameIndex} dark={dark} {w}x{h}");
                    captionPixels=px;
                });
            }
            foreach(var plan in new[]{(Dashboard.PlanCallout)full.ActiveLink,(Dashboard.PlanCallout)full.AddRoute}){
                var stroke=plan.FineStroke.StrokeDashArray;
                var before=plan.TextInk;
                plan.SetHover(true);
                string tag=plan==full.ActiveLink?"active":"idle";
                await Capture(full,"branch-hover-"+tag+(dark?"-dark":""),245);
                Check(plan.HoverLight>0 && !plan.UseSystemFocusVisuals && ToolTipService.GetToolTip(plan)==null &&
                    plan.TextInk==before && ReferenceEquals(plan.FineStroke.StrokeDashArray,stroke) && !plan.HasSignal,
                    "hover glows without box, tooltip, recolor or dash rewrite "+tag);
                plan.SetHover(false);
                for(int i=0;i<75 && plan.HoverLight>0;i++)await Task.Delay(10);
                Check(plan.HoverLight==0,$"branch hover clears {tag}, opacity={plan.HoverLight}");
            }
            full.Navigate(Dashboard.SoundPage);await Task.Delay(320);
            var nativeSwitch=full.NativePsToggle!;
            Check(nativeSwitch.IsLoaded && nativeSwitch.IsTabStop && nativeSwitch.IsOn && General.BluetoothNativePs,"BT native feedback enabled by default");
            nativeSwitch.IsOn=false;
            Check(!General.BluetoothNativePs,"BT native feedback toggles global preference");
            nativeSwitch.IsOn=true;
            Check(General.BluetoothNativePs,"BT native feedback restored");
            nativeSwitch.StartBringIntoView();await Task.Delay(170);
            await Capture(full,"bt-native"+(dark?"-dark":""));
            full.HomeRumble.StartBringIntoView();await Task.Delay(170);
            full.UsePad();full.FocusItem(full.HomeRumble);
            if(ProtocolVisual.Motion){
                for(int i=0;i<30 && full.HomeRumble.GlowLevel<.12;i++)await Task.Delay(8);
                Check(full.HomeRumble.GlowLevel is >0 and <.84,"slider light fades in");
            }
            await Capture(full,"level-focus"+(dark?"-dark":""),310);
            Check(full.HomeRumble.Glowing && full.HomeRumble.GlowOffset()<1 && full.PadRing.Visibility==Visibility.Collapsed,"track and thumb glow without pad rectangle");
            full.Navigate(Dashboard.OverviewPage);await Task.Delay(350);
            var glowLink=(Dashboard.PlanCallout)full.AddRoute;
            full.FocusItem(glowLink);
            if(ProtocolVisual.Motion){
                for(int i=0;i<30 && glowLink.HoverLight<.2;i++)await Task.Delay(8);
                Check(glowLink.HoverLight is >0 and <.96,"plan focus fades in");
            }
            await Capture(full,"plan-focus"+(dark?"-dark":""),310);
            Check(!full.HomeRumble.Glowing && glowLink.HoverLight>.9 && full.PadRing.Visibility==Visibility.Collapsed &&
                glowLink.CaptionText.TextDecorations==Windows.UI.Text.TextDecorations.None,"pad lights line and text, no box or underline");
            full.FocusHome();full.ExitPad();await Task.Delay(240);
            Check(glowLink.HoverLight==0,"plan glow clears on focus change");
            int baselineSignals=full.SignalStarts;
            SetTheme(!dark,false);CheckPlanPaint(OutputMode.XInput,!dark);
            SetTheme(dark,false);CheckPlanPaint(OutputMode.XInput,dark);
            Check(full.Signal==null && full.SignalStarts==baselineSignals,"recolor never starts a branch signal");
            await CheckIsland(full,false,dark,demoRoute);
            if(ProtocolVisual.Motion){
                string suffix=dark?"-dark":"";
                var route=(Dashboard.PlanCallout)full.ActiveLink;
                var fine=route.FineStroke;
                var dash=fine.StrokeDashArray;
                var originalDash=dash.ToArray();
                Check(route.RenderTransform is not Microsoft.UI.Xaml.Media.TranslateTransform && route.UseLayoutRounding,"branch label avoids blurry RenderTransform cache");
                full.SmokeSignalTime=155;
                Mode(OutputMode.DS4);Mode(OutputMode.XInput);Save();full.Render(demoRoute,"");
                Check(full.Signal==route && route.HasSignal && route.HasSignalClip && full.SignalStarts>=baselineSignals+2,"rapid protocol switch replaces signal");
                long innerTravelGreen=0,outerTravelGreen=0;
                await Capture(full,"signal-travel"+suffix,105,(pixels,w,h)=>{
                    var origin=full.RouteArt.TransformToVisual(full).TransformPoint(default);
                    double scale=w/full.ActualWidth;
                    int mid=(int)((origin.Y+route.Current.Y)*scale);
                    int headX=(int)((origin.X+route.Head.X)*scale);
                    int tipX=(int)((origin.X+route.Tip.X)*scale);
                    int outerX=(int)((origin.X+route.Current.X)*scale);
                    long SampleSpan(int a,int b){
                        int lo=Math.Min(a,b),hi=Math.Max(a,b);
                        long sum=0;
                        for(int y=mid-10;y<=mid+10;y++)for(int x=lo;x<hi;x++){
                            int o=4*(y*w+x);
                            sum+=Math.Max(0,pixels[o+1]-pixels[o+2]);
                        }
                        return sum;
                    }
                    int innerLo=Math.Min(headX,tipX)+(headX<tipX?6:12);
                    int innerHi=Math.Max(headX,tipX)-(headX<tipX?18:6);
                    int outerLo=Math.Min(outerX,headX)+8;
                    int outerHi=Math.Max(outerX,headX)-8;
                    if(innerHi>innerLo)innerTravelGreen=SampleSpan(innerLo,innerHi);
                    if(outerHi>outerLo)outerTravelGreen=SampleSpan(outerLo,outerHi);
                });
                Check(route.Progress is >.45 and <.65 && route.Head!=route.Current && route.Head!=route.Tip &&
                    innerTravelGreen>outerTravelGreen*2 && innerTravelGreen>900 &&
                    Math.Abs(fine.StrokeThickness-1.55)<.001 && ReferenceEquals(dash,fine.StrokeDashArray),
                    $"travel paints inner arc color while outer remains gray progress={route.Progress:F2} in={innerTravelGreen} out={outerTravelGreen}");
                var oldPos=route.Current;var oldHead=route.Head;
                route.Draw(new(oldPos.X,oldPos.Y+13));
                Check(route.Head!=oldHead,"beam follows layout mid-flight");
                route.Draw(oldPos);
                double[] beamPixels=new double[4];
                int beamIndex=0;
                var activeInk=ProtocolTheme.Label(OutputMode.XInput,dark);
                var dipInk=ProtocolVisual.Tint(activeInk,(byte)Math.Round(255*BranchLight.DipLevel));
                foreach(var (time,phase) in new[]{(345,"dip1"),(420,"peak1"),(500,"dip2"),(580,"peak2")}){
                    full.SmokeSignalTime=time;
                    await Capture(full,"signal-"+phase+suffix,90,(pixels,w,h)=>{
                        // Sample the green Xbox glow around the horizontal leg, not the orb or title.
                        var origin=full.RouteArt.TransformToVisual(full).TransformPoint(default);
                        double scale=w/full.ActualWidth;
                        int left=(int)((origin.X+Math.Min(route.Current.X,route.Elbow.X)+12)*scale);
                        int right=(int)((origin.X+Math.Max(route.Current.X,route.Elbow.X)-12)*scale);
                        int mid=(int)((origin.Y+route.Current.Y)*scale);
                        long energy=0;
                        for(int y=mid-10;y<=mid+10;y++)for(int x=left;x<right;x++){
                            int offset=4*(y*w+x);
                            energy+=Math.Max(0,pixels[offset+1]-pixels[offset+2]);
                        }
                        beamPixels[beamIndex++]=energy;
                    });
                    bool isDip=time is 345 or 500;
                    Check(route.Progress==1 && !route.HasSignalClip && Math.Abs(route.Head.X-route.Current.X)<.01 &&
                        (isDip?Math.Abs(route.Lit-BranchLight.DipLevel)<.01 && route.Pulse<.01 && route.TextInk==dipInk:
                            route.Lit>.99 && route.Pulse>.34 && route.TextInk==activeInk),
                        $"beam 75%-100% flash {phase}{suffix} lit={route.Lit:F2} pulse={route.Pulse:F2}");
                }
                Check(Math.Min(beamPixels[0],beamPixels[2])>800 &&
                    Math.Min(beamPixels[1],beamPixels[3])>Math.Max(beamPixels[0],beamPixels[2])*1.18,
                    $"two gentle 75%-100% peaks without going gray {string.Join("/",beamPixels)} dark={dark}");
                full.SmokeSignalTime=null;
                await Task.Delay(720);
                Check(full.Signal==null && !route.HasSignal && !route.HasSignalClip && route.TextInk==activeInk &&
                    ReferenceEquals(dash,fine.StrokeDashArray) && originalDash.SequenceEqual(dash) &&
                    Math.Abs(((Dashboard.PlanCallout)full.AddRoute).FineStroke.StrokeThickness-.95)<.001,"signal released, both thin strokes intact");
                Mode(OutputMode.DS4);full.BeginBranchDrag(route,route.Current);
                Check(full.Signal==null && !route.HasSignal,"drag interrupts signal");full.EndBranchDrag(false);
                Mode(OutputMode.XInput);
                Check(full.Signal==route,"next mode re-arms after drag");
                full.SetActivePresentation(false);
                Check(full.Signal==null && !route.HasSignal,"hidden dashboard releases signal");
                full.SetActivePresentation(true);
                Check(full.Signal==null,"resume does not pulse");
                Mode(OutputMode.DS4);full.Navigate(Dashboard.OutputPage);
                Check(full.Signal==null && !route.HasSignal,"leaving overview releases signal");
                Mode(OutputMode.XInput);Save();full.Navigate(Dashboard.OverviewPage);full.Render(demoRoute,"");
                await Task.Delay(760);
                await Capture(full,"signal-rest"+suffix,0,InspectBranches);
            }
            if(!dark){
                foreach(var (protocol,title) in new[]{(OutputMode.DS4,"DS4"),(OutputMode.DSE,"DSE"),(OutputMode.Keyboard,"键盘"),(OutputMode.XInput,"Xbox")}){
                    Mode(protocol);Save();
                    full.Render(demoRoute with{Mode=protocol,Xbox=protocol==OutputMode.XInput,Note=title+" · 已连接"},"");
                    await Capture(full,"overview-"+(protocol==OutputMode.XInput?"xbox":protocol.ToString().ToLowerInvariant()),760);
                    CheckPlanPaint(protocol,false);
                }
            }
            full.Render(demoInput,"");
            Check(full.Overview.Children.Single()==full.LiveCard && full.ActiveName==Edited.Title,"one card and active route");
            full.UsePad();full.FocusHome();await Task.Delay(210);
            long clock=100;
            void Motion(int x,int y)=>full.PadStick(x,y,clock+=8);
            Motion(50,0);
            Check(full.Magnet==full.ManageDevice,"cursor snaps to shield");
            full.SquareCursor(true,clock);
            var originX=full.CursorPoint.X;
            for(int i=0;i<4;i++)Motion(127,0);
            if(ProtocolVisual.Motion)Check(full.PadRing.Width>26,"square starts from current highlight");
            await WaitRing(full);
            Check(full.Magnet==null && full.PadRing.Width==26 && full.CursorPoint.X-originX>29,"square free circle ignores magnet and drag");
            for(int i=0;i<4;i++)Motion(-127,0);
            Check(full.Magnet==null && Math.Abs(full.CursorPoint.X-originX)<.2,"square crosses control without snapping");
            if(dark)await Capture(full,"square-halo");
            full.SquareCursor(false,clock+400);
            Check(full.Magnet==full.ManageDevice,"square release restores magnet in place");
            await Task.Delay(195);
            for(int i=0;i<5;i++)Motion(0,-127);
            Check(full.Magnet==full.ManageDevice,"cursor resists leaving button");
            for(int i=0;i<6;i++)Motion(0,-127);
            Motion(0,0);
            double oldWidth=full.PadRing.Width;
            await Task.Delay(55);
            if(ProtocolVisual.Motion)Check(full.PadRing.Width>26 && full.PadRing.Width<oldWidth,"button contracts smoothly to free cursor");
            await WaitRing(full);
            Check(full.Magnet==null && full.PadRing.Width==26 && full.PadRing.CornerRadius.TopLeft==13,
                "free cursor becomes circle");
            full.PadPress(1);
            Check(full.Magnet==null && Edited.Mode==OutputMode.XInput,"blank cursor ignores confirm");
            if(dark)await Capture(full,"cursor-free");
            for(int i=0;i<10 && full.Magnet==null;i++)Motion(0,127);
            Motion(0,0);await WaitRing(full);
            Check(full.Magnet==full.ManageDevice && Math.Abs(full.PadRing.Width-full.ManageDevice.ActualWidth)<1 &&
                (new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast || full.PadRing.BorderThickness.Left==0 && full.PadRing.Background!=null),"magnet lights button without outline");
            if(dark)await Capture(full,"cursor-snap");
            full.PadPress(4);
            Check(HasFocus(full.ActiveLink),"pad moves up from shield to active plan");
            for(int i=0;i<4 && !HasFocus(full.MinimizePanel);i++)full.PadPress(4);
            Check(HasFocus(full.MinimizePanel),"pad reaches window controls");
            full.PadPress(7);Check(HasFocus(full.MaximizePanel),"pad reaches maximize");
            full.PadPress(7);Check(HasFocus(full.ClosePanel),"pad reaches close");
            full.PadPress(6);full.PadPress(5);
            Check(HasFocus(full.ManageDevice),"pad returns from caption");
            double MidY(FrameworkElement e)=>e.TransformToVisual(full).TransformPoint(new(0,e.ActualHeight/2)).Y;
            Check(Math.Abs(MidY(full.TitleIdentity)-MidY(full.ClosePanel))<1.1,"caption aligned with logo");
            Check(full.FindName("Customize")==null && full.FindName("LogHost")==null && full.FindName("SchemeCard")==null && full.FindName("AxisHost")==null,"no cards under keys");
            full.ExitPad();
            Tick();
            FrameAt(idle,3000);
            FrameAt(idle with{Bits=2},3040,0x1000);
            FrameAt(idle,3120);
            FrameAt(idle with{Bits=1},3190,0x4000);
            FrameAt(idle,3300);
            FrameAt(idle with{Bits=1<<10},3360,0x100);
            FrameAt(idle,3520);
            FrameAt(idle with{LT=92,LX=40},3620);
            full.Render(demoInput,"");
            Check(full.InputModel.Text=="DualSense Edge" && full.OutputModel.Text=="Xbox 360" &&
                full.InputDetails.Text.Contains("1000 Hz") && full.InputDetails.Text.Contains("100%"),"live overview identity and telemetry");
            Check(full.LiveMode==OutputMode.XInput && full.ActiveName==Edited.Title,"overview sync with scheme");
            await Capture(full,"monitors"+(dark?"-dark":""));
            double orbCenterX=full.OrbBox.TransformToVisual(full.LiveCard).TransformPoint(default).X+full.OrbBox.ActualWidth/2;
            if(ProtocolVisual.Motion){
                double phase=full.RadarPhase;
                await Task.Delay(180);
                Check(phase>0 && Math.Abs(phase-full.RadarPhase)>.002,"radar rings advance");
            }
            Check(Math.Abs(orbCenterX-full.LiveCard.ActualWidth/2)<2 && full.InputModel.TransformToVisual(full.OrbBox).TransformPoint(default).Y>full.OrbBox.ActualHeight,"center orb above telemetry");
            full.ToggleRoute();await Task.Delay(295);
            Check(new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast ||
                full.ManageDevice.BorderThickness.Left==0,"shield has no hairline");
            full.Render(new Status(){Released=true,DirectAxes=new AxisSample(40,128,150,60,77,0)},"");
            Check(Edited.Mode==OutputMode.Direct && compact.QuickAuto.IsEnabled,"overview direct leaves automatic switching available");
            Check(full.LiveMode==OutputMode.Direct && full.OutputModel.Text=="直连","direct follows profile");
            full.ToggleRoute();await Task.Delay(80);
            full.Render(demoInput,"");
            TogglePause();full.Render(demoInput,"");
            Check(full.OutputModel.Text=="已暂停" && !full.PreviewKeys.IsEnabled,"overview pause clears active output");
            TogglePause();full.Render(demoInput,"");
            full.UsePad();full.FocusHome();
            Check(HasFocus(full.ManageDevice),"pad enters overview");
            full.PadPress(5);Check(HasFocus(full.ToolStandby),"pad reaches tools from shield");
            full.FocusItem(full.SectionLink(Dashboard.OverviewPage));full.PadPress(1);await Task.Delay(260);
            Tick();full.PadPress(4);Check(HasFocus(full.PreviewKeys),"pad reaches preview");
            HideQuick();Tick();
            Click(full.PreviewKeys);
            full.PadPress(9);full.PadPress(11);
            Check(full.TestingKeys && full.Tab==Dashboard.JournalPage && !QuickVisible,"key preview blocks panel actions");
            var probe=new PadInput{Route=new(true,false,true,_=>{},Preview:true,KeyTest:true),Pairs=buttonPairs};
            var probeProfile=new Profile{Mode=OutputMode.XInput};
            probeProfile.Keys[1]=4;
            probe.Read(idle,probeProfile,true,false,0);
            bool blockedPress=probe.Read(held,probeProfile,true,false,5);
            Events.Push(new(held,OutputMode.XInput,Blocked:true));
            probe.Read(idle,probeProfile,true,false,12);
            int sampled=probe.TakePresses(out var ordered);
            full.Render(demoRoute with{Raw=idle,Mapped=default},"",sampled,ordered);
            journal.Drain();
            Check(blockedPress && journal.LastVisible=="× 叉" && journal.LastOutput=="Y" && journal.LastKind=="映射预览" && full.HeroPreviewCount==1,"preview shows blocked custom remap");
            int beforeBatch=journal.Displayed;
            var archiveCount=Events.Snapshot().Rows.Length;
            var directPairs=probe.Pairs!;
            foreach(int bit in new[]{2,11,1,1}){
                directPairs.Simulate(idle with{Bits=1<<bit},probeProfile,25);
                directPairs.Simulate(idle,probeProfile,30);
            }
            journal.Drain();
            Check(journal.Displayed==beforeBatch+4 && journal.LastOutput=="Y" && journal.Entries.TakeLast(4).All(x=>x.Submitted==null && x.Time!="—"),"single preview table retains rapid taps and timestamps");
            await Capture(full,"key-test"+(dark?"-dark":""));
            Check(journal.HasVisibleRows,"single paired table with visible icons");
            directPairs.Simulate(held,new Profile{Mode=OutputMode.Direct},80);
            journal.Drain();
            Check(journal.LastKind=="原生直连" && journal.LastVisible==journal.LastOutput,"direct native preview");
            var keyboardPlan=new Profile{Mode=OutputMode.Keyboard};
            keyboardPlan.KeyboardKeys[1]=32;
            directPairs.Simulate(held,keyboardPlan,100);
            journal.Drain();
            Check(journal.LastOutput=="键盘 "+KeyboardOutput.Labels[32],"keyboard preview uses assigned key");
            directPairs.Simulate(idle,holdProfile,120);
            for(int n=1;n<=5;n++)directPairs.Simulate(held,holdProfile,120+100*n);
            journal.Drain();
            Check(journal.LastVisible.Contains("长按") && journal.LastOutput=="Y","dry-run long press uses private mapper");
            Check(Events.Snapshot().Rows.Length==archiveCount,"preview stays out of submitted diagnostics");
            int frozen=journal.Displayed;
            var freeze=(Microsoft.UI.Xaml.Controls.Primitives.ToggleButton)journal.Commands.Children[0];
            var clearJournal=(Button)journal.Commands.Children[1];
            Check(freeze.Style==(Style)Application.Current.Resources["SubtleToggleButtonStyle"] &&
                clearJournal.Style==(Style)Application.Current.Resources["SubtleButtonStyle"] &&
                freeze.BorderThickness==new Thickness(0) && clearJournal.BorderThickness==new Thickness(0) &&
                freeze.Width==32 && freeze.Height==32 && freeze.CornerRadius.TopLeft==16,
                "embedded InputPreview Freeze and Clear use borderless subtle icon chrome");
            var standalonePreview=new InputPreview(Events);
            var standaloneFreeze=(Microsoft.UI.Xaml.Controls.Primitives.ToggleButton)standalonePreview.Commands.Children[0];
            var standaloneClear=(Button)standalonePreview.Commands.Children[1];
            var standaloneCard=(Border)standalonePreview.FindName("Card");
            Check(standaloneFreeze.Style==(Style)Application.Current.Resources["CommandToggleButton"] &&
                standaloneClear.Style==(Style)Application.Current.Resources["CommandButton"] &&
                standaloneFreeze.BorderThickness==new Thickness(0) && standaloneClear.BorderThickness==new Thickness(0) &&
                standaloneFreeze.CornerRadius.TopLeft==20 && standaloneCard.CornerRadius.TopLeft==14 && standaloneCard.BorderThickness==new Thickness(1),
                "standalone InputPreview Freeze/Clear borderless and 14px card");
            freeze.IsChecked=true;
            directPairs.Simulate(held,new Profile{Mode=OutputMode.Direct},680);
            journal.Drain();
            Check(journal.Displayed==frozen,"pause holds combined history");
            freeze.IsChecked=false;journal.Drain();
            Check(journal.Displayed==frozen+1,"resume drains combined history");
            journal.ClearLog();
            Check(journal.Displayed==0 && journal.Entries.Count==0,"clear combined history");
            Events.Preview("× 叉","A",OutputMode.XInput);journal.Drain();
            Check(journal.Displayed==1,"populate journal before hiding");
            UpdateLog(false);
            Check(journal.Displayed==0 && Events.Entries.Count==0 && Events.Snapshot().Rows.Length==0,"hidden journal releases retained XAML rows");
            UpdateLog(true);
            full.PadPress(2);Check(!full.TestingKeys,"key preview exits");
            full.FocusItem(freeze);full.PadPress(1);await Task.Delay(50);
            Check(freeze.IsChecked==true && ((FontIcon)freeze.Content).Glyph=="\uE768","pad pause updates history command");
            full.PadPress(1);await Task.Delay(50);
            Check(freeze.IsChecked==false && ((FontIcon)freeze.Content).Glyph=="\uE769","pad resume updates history command");
            full.PadPress(2);await Task.Delay(230);
            Check(full.Tab==Dashboard.OverviewPage && HasFocus(full.SectionLink(Dashboard.OverviewPage)),"preview returns to live tab");
            foreach(var panel in new[]{compact,full}){
                foreach(var button in new[]{panel.Theme,panel.Preferences,panel.MoreActions})
                    Check(button.Height==button.Width && button.CornerRadius.TopLeft*2==button.Height,"round dock tool "+button.Name);
            }
            bool highContrast=new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast;
            Check(new[]{full.Theme,full.Preferences,full.MoreActions,full.MinimizePanel,compact.Theme,compact.Preferences}
                .All(b=>b.Height==32 && b.Width==32 && b.CornerRadius.TopLeft==16) &&
                full.DockPill.Height==40 && compact.CompactDockPill.Height==40 && full.QuickButton.Height==40 &&
                full.QuickButton.CornerRadius.TopLeft==20 && compact.Full.CornerRadius.TopLeft==20 &&
                full.QuickButton.FontSize==14 && compact.Full.FontSize==14 &&
                (highContrast || full.QuickButton.BorderThickness==new Thickness(0) && compact.Full.BorderThickness==new Thickness(0) &&
                full.QuickButton.Template==compact.Full.Template),
                "matching dock, title, Quick/Full and tool geometry");
            Check(full.OutputActions.Children.Count==1 && full.OutputActions.Children[0]==full.ManageDevice &&
                ToolTipService.GetToolTip(full.ManageDevice) is ToolTip {Content:TextBlock tip} &&
                tip.Text.Contains("重复输入") && tip.Text.Split('\n').Length==2 && tip.TextAlignment==TextAlignment.Center &&
                tip.TextWrapping==TextWrapping.NoWrap,"single shield, functional shield tooltip");
            full.FocusItem(full.ToolStandby);full.PadPress(7);Check(HasFocus(full.ManageDevice),"arrow to shield");
            full.PadPress(7);Check(HasFocus(full.QuickButton),"shield to compact switch");
            full.PadPress(6);Check(HasFocus(full.ManageDevice),"compact switch returns to shield");
            full.PadPress(4);Check(HasFocus(full.ActiveLink),"pad reaches glowing plan");

            await Capture(full,"plan-focus"+(dark?"-dark":""),240);
            Check(full.ActiveLink.Padding.Left>=8 && full.ActiveLink.Padding.Top>=3,"roomy plan label focus");
            full.ExitPad();
            Save();
            full.Navigate(0);Tick();full.Render(demoInput,"");
            await Capture(full,"advanced"+(dark?"-dark":""));
            Check(full.FindName("Glow")==null && compact.FindName("Glow")==null,"no pointer glow overlays");
            Check(full.FindName("FloatingStatus")==null && full.FindName("StatusGroup")==null &&
                full.DeviceScroll.Visibility==Visibility.Collapsed && full.OutputReady,"no duplicate status pill on subpages");
            Check(full.ToolStandby.Visibility==Visibility.Visible && full.ToolsExpanded && full.Editor.BorderThickness.Top==1 &&
                full.Editor.Background is Microsoft.UI.Xaml.Media.AcrylicBrush,"acrylic tool card keeps fixed tools");
            Check(!full.ActionsMenu.Items.Contains(full.Import) && !full.ActionsMenu.Items.Contains(full.Reset) &&
                full.PlanToolsMenu.Items.Contains(full.Import) && full.PlanToolsMenu.Items.Contains(full.Reset) && full.PlanToolsMenu.Items.Count==5,
                "profile tools retained in manager context menu");
            full.Navigate(Dashboard.OverviewPage);await Task.Delay(190);
            foreach(int toolId in new[]{0,1,Dashboard.SoundPage,Dashboard.OverviewPage,Dashboard.OutputPage}){
                full.UsePad();full.FocusItem(full.SectionLink(toolId));full.PadPress(1);await Task.Delay(160);

                Check(full.Tab==(toolId==Dashboard.OverviewPage?Dashboard.JournalPage:toolId) && HasFocus(full.SectionLink(toolId)),"expand tool "+toolId);
                if(toolId==Dashboard.OverviewPage){Tick();Check(logging && full.Journal!=null,"expanded input journal");}
                Check(!ProtocolVisual.Motion || full.SheetFrames>1 && full.SheetProgress>0,"animated sheet opens "+toolId);
                if(!dark && toolId==Dashboard.OutputPage)await Capture(full,"sheet-mid",0);
                await WaitSheet(toolId);
                full.UpdateLayout();
                var frame=BoundsOf(full.Editor);
                var closeBounds=BoundsOf(full.BackToProfile);
                Check(Math.Abs(frame.Width-672)<1.1 && Math.Abs(frame.Left+frame.Width/2-full.ActualWidth/2)<1.1 &&
                    full.Editor.CornerRadius.TopLeft==20 && full.SectionTitle.FontSize==16 && closeBounds.Left>frame.Right-58 &&
                    closeBounds.Right<frame.Right && full.HomeScroll.Opacity==1 && !full.HomeScroll.IsEnabled && full.SheetScrim.Opacity==1 &&
                    full.Editor.Background is Microsoft.UI.Xaml.Media.AcrylicBrush && frame.Bottom<BoundsOf(full.ToolStandby).Top,
                    $"floating tool {toolId} frame={frame} close={closeBounds} progress={full.SheetProgress} scrim={full.SheetScrim.Opacity}");
                var captionShade=BoundsOf(full.CaptionScrim);
                var bodyShade=BoundsOf(full.SheetScrim);
                Check(full.CaptionScrim.Visibility==Visibility.Visible && !full.CaptionScrim.IsHitTestVisible &&
                    full.CaptionScrim.Opacity==full.SheetScrim.Opacity && ReferenceEquals(full.CaptionScrim.Background,full.SheetScrim.Background) &&
                    captionShade.Top==0 && captionShade.Height>0 && Math.Abs(captionShade.Bottom-bodyShade.Top)<.01 &&
                    Math.Abs(captionShade.Left-bodyShade.Left)<.01 && Math.Abs(captionShade.Right-bodyShade.Right)<.01,
                    $"continuous sheet shade {toolId} caption={captionShade} body={bodyShade}");
                if(toolId==1)CheckInput(full.ClosePanel,"caption close above sheet shade");
                CheckInput(full.BackToProfile,"tool close "+toolId);
                await Capture(full,"tool-"+toolId+(dark?"-dark":""),0);
                var title=full.SectionTitle.Text;
                int pageRows=full.Page.Children.Count;
                full.PadPress(1);
                Check(!ProtocolVisual.Motion || full.SheetMoving && full.SectionTitle.Text==title && full.Page.Children.Count==pageRows &&
                    full.Editor.Visibility==Visibility.Visible && !full.Editor.IsHitTestVisible,"outgoing card retained during close "+toolId);
                await WaitSheet(toolId);
                Check(full.Tab==Dashboard.OverviewPage && HasFocus(full.SectionLink(toolId)) && full.ActiveLink.ActualWidth>0,"second press closes tool "+toolId);
                Check(full.CaptionScrim.Visibility==Visibility.Collapsed,"caption shade closes with tool "+toolId);
                Check(!full.SheetMoving && full.Editor.RenderTransform is not Microsoft.UI.Xaml.Media.CompositeTransform && full.Page.Children.Count==0 && full.HomeScroll.Opacity==1,$"sheet close resets motion {toolId} progress={full.SheetProgress} rows={full.Page.Children.Count} opacity={full.HomeScroll.Opacity} transform={full.Editor.RenderTransform?.GetType().Name}");
                full.PadPress(1);await WaitSheet(toolId);
                full.PadPress(4);full.PadPress(2);await WaitSheet(toolId);
                Check(full.Tab==Dashboard.OverviewPage && HasFocus(full.SectionLink(toolId)) && full.Editor.Visibility==Visibility.Collapsed,
                    "circle closes tool and restores focus "+toolId);
                full.ExitPad();
            }

            if(!full.ToolsExpanded)Click(full.ToolStandby);await Task.Delay(270);full.UpdateLayout();
            double overviewTabsY=full.ToolStandby.TransformToVisual(full).TransformPoint(default).Y;
            Click(full.SectionLink(Dashboard.OutputPage));await Task.Delay(330);
            Check(full.Tab==Dashboard.OutputPage && full.Bind.ActualHeight>0 && full.FindName("ModeStrip")==null,"manager hides redundant output strip");
            Check(full.BoundApp.Text=="所有未单独绑定的应用" && !full.BoundApp.IsTextTrimmed,"global binding visible");
            await Capture(full,"output"+(dark?"-dark":""));
            double tabsY=full.ToolStandby.TransformToVisual(full).TransformPoint(default).Y;
            Check(Math.Abs(tabsY-overviewTabsY)<1.5,$"subpage keeps tabs in original position {overviewTabsY:F1} -> {tabsY:F1}");
            Click(full.SectionLink(0));await Task.Delay(285);
            Check(full.SlideDirection==1 && Math.Abs(full.ToolStandby.TransformToVisual(full).TransformPoint(default).Y-tabsY)<2,"forward slide keeps tabs anchored");

            Check(full.Map!=null && full.SectionTitle.Text=="按键映射  ·  "+Edited.Title,"return from output");
            Click(full.SectionLink(1));Click(full.SectionLink(Dashboard.OutputPage));
            Check(full.SlideDirection==-1,"reverse slide follows tab order");
            Click(full.SectionLink(0));
            await Task.Delay(280);
            Check(full.Map?.Rows.Count==22 && full.Editor.Visibility==Visibility.Visible,"mapping overlay after rapid switching");
            HideQuick();
            full.Navigate(Dashboard.OverviewPage);full.UpdateLayout();await Task.Delay(260);
            if(full.ToolsExpanded){
                Check(full.OutputActions.Visibility==Visibility.Collapsed,"return to expanded details keeps shield hidden");
                Click(full.ToolStandby);await Task.Delay(270);full.UpdateLayout();
            }
            Check(full.Tab==Dashboard.OverviewPage && full.SectionLink(Dashboard.OutputPage).FontWeight.Weight!=Microsoft.UI.Text.FontWeights.SemiBold.Weight && full.ActiveName==compact.MiniName.Text,"matching default profile summaries");
            await Capture(full,"home"+(dark?"-dark":""));
            var cardPos=full.SummaryCard.TransformToVisual(full).TransformPoint(default);
            double Mid(FrameworkElement e){var b=BoundsOf(e);return b.Top+b.Height/2;}
            double step=Mid(full.ManageDevice)-Mid(full.QuickButton);
            double dockGap=Mid(full.DockPill)-Mid(full.ManageDevice);
            var footerActions=BoundsOf(full.OutputActions);
            Check(!full.HomeRumble.IsLoaded && !full.HomeMic.IsLoaded && Math.Abs(dockGap)<1.1 &&
                Math.Abs((BoundsOf(full.ArrowPlate).Left+footerActions.Right-full.ActualWidth)/2)<1.1 && full.ManageDevice.Height==40 &&
                full.ManageDevice.CornerRadius.TopLeft==20 && Math.Abs(footerActions.Width-40)<1.1 &&
                Math.Abs(footerActions.Left-RightOf(full.ArrowPlate)-12)<1.1 && footerActions.Right<BoundsOf(full.QuickButton).Left,
                $"single centered footer row gap={dockGap:F1} footerActions={footerActions} width={full.ActualWidth}");
            Check(full.FindName("HomeAdd")==null && full.FindName("HomeAuto")==null && full.FindName("HomeScheme")==null,
                "no home command row");
            Check(Math.Abs(step)<1 && full.HomeScroll.ScrollableHeight<1,
                $"home optical pitch {step:F1} scroll={full.HomeScroll.ScrollableHeight:F1}");
            Check(Math.Abs(full.DockPill.TransformToVisual(full).TransformPoint(default).X-cardPos.X)<1.1 &&
                Math.Abs(RightOf(full.QuickButton)-RightOf(full.SummaryCard))<1.1,"footer follows both card edges");
            full.UsePad();full.FocusHome();full.PadPress(5);
            await Task.Delay(250);
            Check(!full.ToolsExpanded && HasFocus(full.ToolStandby) && Math.Abs(full.PadRing.Height-40)<1,"pad waits at dock arrow");
            await Capture(full,"standby"+(dark?"-dark":""));
            full.PadPress(1);await Task.Delay(270);Check(full.ToolsExpanded,"pad expands only on confirm");
            await CheckDockFocus();
            full.PadPress(2);await Task.Delay(200);
            full.ExitPad();
            await AuditPanel(full,"full home");
            full.UsePad();full.FocusItem(full.AddRoute);
            Check(HasFocus(full.AddRoute),"pad selects quick add in full panel");
            full.PadPress(1);await Task.Delay(400);
            Check(full.ActivePicker!=null && Busy,"full quick add opens app picker");
            full.PadPress(2);await Task.Delay(480);
            Check(!Busy && HasFocus(full.AddRoute),"cancel quick add restores focus");
            full.UsePad();full.FocusItem(full.QuickButton);
            Check(HasFocus(full.QuickButton) && full.QuickButton.IsEnabled,"size control focused after closing picker");
            int beforeShrink=transitionId;
            full.PadPress(1);
            Check(transitionId!=beforeShrink,"controller starts shrink after picker");
            await WaitPanel(true);
            Check(QuickVisible && compact.Opacity==1 && full.Visibility==Visibility.Collapsed,"shrink only reveals compact controls");
            Check(QuickVisible && !FullVisible && HasFocus(compact.Full),"collapse keeps size button focus");
            await AuditPanel(compact,"compact home");
            compact.UsePad();compact.FocusItem(compact.Full);compact.PadPress(1);await WaitPanel(false);
            Check(HasFocus(full.QuickButton) && compact.Visibility==Visibility.Collapsed,"expand reveals full controls and keeps size button focus");
            Check(!QuickVisible && FullVisible && !Expanding && full.Root.Opacity==1 &&
                panelHost.IsHitTestVisible && full.Opacity==1 && (!ProtocolVisual.Motion || completedFades==2),"expand from quick and release snapshot");
            var afterExpandMode=Edited.Mode;
            Check(full.Signal==null,"expansion itself has no branch pulse");
            Mode(afterExpandMode==OutputMode.DS4?OutputMode.XInput:OutputMode.DS4);
            Check(!ProtocolVisual.Motion || full.Signal==full.ActiveLink,"first switch right after expansion pulses");
            Mode(afterExpandMode);Save();
            full.Navigate(0);await Task.Delay(220);

            if(!dark){
                Shell.Place(panelWindow,890,600,false,true);
                Check(FullVisible && !QuickVisible && !Expanding,"manual resize keeps full layout");
                await Capture(full,"narrow");
                Check(RightOf(full.DockPill)<BoundsOf(full.QuickButton).Left && !full.SectionTitle.IsTextTrimmed && full.SectionLink(0).ActualHeight>=28,"narrow workspace");
                full.Navigate(Dashboard.OverviewPage);Tick();full.Render(demoInput,"");
                await Capture(full,"overview-narrow",1500);
                Check(full.ActiveName==Edited.Title && full.HomeScroll.VerticalOffset==0 && full.ActiveLink.ActualWidth is >20 and <125 &&
                    !full.RouteArt.IsHitTestVisible && full.AddRoute.Tag==null,"label-only activation and add plan on narrow dashboard");
                Check(!full.InputModel.IsTextTrimmed && !full.OutputModel.IsTextTrimmed && full.Wordmark.ActualWidth>=120 &&
                    full.QuickButton.ActualWidth>=30,"narrow overview and caption fit");
                Shell.Place(panelWindow,820,545,false,true);
                await Task.Delay(380);
                if(!full.ToolsExpanded)Click(full.ToolStandby);
                await Capture(full,"minimum-tools",320);
                var plateRect=BoundsOf(full.ArrowPlate);
                if(full.UsingPad){
                    var toolBounds=BoundsOf(full.SectionLink(Dashboard.OutputPage));
                    var focusRect=BoundsOf(full.PadRing);
                    Check(HasFocus(full.SectionLink(Dashboard.OutputPage)) && full.PadRing.Visibility==Visibility.Visible &&
                        Math.Abs(focusRect.Left-toolBounds.Left)<1.1 && Math.Abs(focusRect.Top-toolBounds.Top)<1.1 &&
                        Math.Abs(focusRect.Width-toolBounds.Width)<1.1,$"expanded icon tracks centred toolbar ring={focusRect} toolBounds={toolBounds}");
                }
                Check(RightOf(full.DockPill)+6<=plateRect.Left && full.ToolExpandedHost.ActualWidth>=167 &&
                    full.OutputActions.Visibility==Visibility.Collapsed && plateRect.Right<BoundsOf(full.QuickButton).Left &&
                    Math.Abs((plateRect.Left+plateRect.Right-full.ActualWidth)/2)<1.1,
                    $"minimum toolbar: left={RightOf(full.DockPill):F1} tools={plateRect} shield hidden");
                Click(full.ToolStandby);
                Shell.Place(panelWindow,890,600,false,true);
                await Task.Delay(540);
                int originalCount=Config.Profiles.Count;
                for(int game=1;game<=20;game++){
                    Config.Profiles.Add(new Profile{Exe=$@"C:\Games\Sample{game}.exe"});
                    if(Config.Profiles.Count is not (2 or 3))continue;
                    full.Sync();full.UpdateLayout();await Task.Delay(550);
                    var few=full.RouteLinks.Children.Cast<Dashboard.PlanCallout>().ToArray();
                    if(few.Length==4){
                        foreach(var col in few.GroupBy(b=>b.Right)){
                            var pair=col.OrderBy(b=>b.Target.Y).ToArray();
                            Look.Branches[pair[0].Key]=new(col.Key,.85,.14);
                            Look.Branches[pair[1].Key]=new(col.Key,.85,col.Key?.90:.50);
                        }
                        full.Sync();full.UpdateLayout();await Task.Delay(550);
                    }
                    var ys=few.Select(b=>Math.Round(b.Current.Y)).Distinct().OrderBy(y=>y).ToArray();
                    Check(ys.Length==2 && ys[1]-ys[0]<=79 && few.GroupBy(b=>b.Right).All(g=>g.Select(b=>Math.Round(b.Current.Y)).Distinct().Count()==g.Count()),
                        $"shared consecutive rows labels={few.Length} y={string.Join(",",ys)}");
                    await Capture(full,"routes-"+few.Length);
                    full.ResetBranches();
                }
                full.Sync();full.UpdateLayout();
                Check(full.RouteLinks.Children.Count==7 && full.RouteArt.Children.Count==7 && full.ActiveName==Edited.Title,"six visible profiles plus new plan");
                await Capture(full,"routes-narrow",1450);
                var branches=full.RouteLinks.Children.Cast<Dashboard.PlanCallout>().ToArray();
                var drag=branches[1];
                var dragStart=drag.Current;
                var keep=active;
                full.BeginBranchDrag(drag,dragStart);
                full.MoveBranch(new(dragStart.X+1,dragStart.Y+2));
                Check(full.EndBranchDrag(true) && Look.Branches.Count==0,"small pointer motion remains a click");
                full.BeginBranchDrag(drag,dragStart);
                var neighbour=branches.Where(b=>b.Right && b!=drag).MinBy(b=>b.Target.Y)!;
                double originalY=neighbour.Target.Y;
                full.MoveBranch(new(dragStart.X,originalY-46));
                Check(neighbour.Target.Y>originalY,$"nearby labels repel before contact {dragStart.Y} {originalY} -> {neighbour.Target.Y}");
                full.MoveBranch(new(full.VanishingPoint.X+drag.ActualWidth/2-4,dragStart.Y+14));
                Check(drag.Art.Visibility==Visibility.Collapsed,"crossing the center retracts the leader");
                full.MoveBranch(new(15,dragStart.Y+60));
                Check(!full.EndBranchDrag(false) && Look.Branches.Count==0,"cancel branch move leaves settings intact");
                await Task.Delay(440);
                full.BeginBranchDrag(drag,dragStart);
                full.MoveBranch(new(22,dragStart.Y+57));
                await Task.Delay(21);
                full.MoveBranch(new(22,dragStart.Y+82));
                Check(!full.EndBranchDrag(true) && ReferenceEquals(keep,active),"dragging never activates a plan");
                Check(full.AlignmentPending && (!ProtocolVisual.Motion || drag.Target.Y>dragStart.Y+82),"fling coasts beyond pointer and schedules alignment");
                await Capture(full,"routes-custom",570);
                var savedLayout=Appearance.Parse(System.Text.Json.JsonSerializer.Serialize(Look));
                Check(!drag.Right && savedLayout.Branches[drag.Key]==Look.Branches[drag.Key],"crossing center swaps sides and persists layout");
                var vp=full.VanishingPoint;
                Check(branches.All(b=>Math.Abs((b.Elbow.X-vp.X)*(b.Tip.Y-vp.Y)-(b.Elbow.Y-vp.Y)*(b.Tip.X-vp.X))<.1),"all terminal segments share vanishing point");
                Check(branches.All(b=>branches.All(c=>c==b || b.Right!=c.Right || Math.Abs(c.Current.Y-b.Current.Y)>34)),"compact branches make room without overlap");
                full.UsePad();full.FocusItem(drag);
                Check(!drag.UseSystemFocusVisuals && full.PadRing.Visibility==Visibility.Collapsed && ToolTipService.GetToolTip(drag)==null,"no outline or floating hint on branch");
                await Capture(full,"branch-focus");
                var below=branches.Where(b=>b.Right==drag.Right && b.Target.Y>drag.Target.Y).MinBy(b=>b.Target.Y);
                if(below!=null){full.PadPress(5);Check(HasFocus(below),"pad follows rearranged branches");}
                full.ExitPad();
                var orderBefore=branches.OrderBy(b=>b.Right).ThenBy(b=>b.Target.Y).Select(b=>(b.Right,b.Key)).ToArray();
                await Task.Delay(3570);
                Check(!full.AlignmentPending && branches.OrderBy(b=>b.Right).ThenBy(b=>b.Current.Y).Select(b=>(b.Right,b.Key)).SequenceEqual(orderBefore),
                    "idle alignment preserves sides and order");
                double topBound=34,bottomBound=Math.Max(topBound,vp.Y*2-7);
                int slotCount=branches.GroupBy(b=>b.Right).Max(g=>g.Count());
                double gridGap=Math.Min(78,(bottomBound-topBound)/Math.Max(1,slotCount-1));
                double gridTop=Math.Clamp(vp.Y-gridGap*(slotCount-1)*.5,topBound,Math.Max(topBound,bottomBound-gridGap*(slotCount-1)));
                foreach(var side in branches.GroupBy(b=>b.Right)){
                    var alignedColumn=side.OrderBy(b=>b.Current.Y).ToArray();
                    var slotIndices=alignedColumn.Select(b=>(int)Math.Round((b.Current.Y-gridTop)/gridGap)).ToArray();
                    Check(slotIndices.Zip(slotIndices.Skip(1),(a,b)=>b==a+1).All(v=>v) &&
                        alignedColumn.Select((b,i)=>Math.Abs(b.Current.X-alignedColumn[0].Current.X)<1 &&
                        Math.Abs(b.Current.Y-(gridTop+slotIndices[i]*gridGap))<1).All(v=>v),
                        "nearest-slot aligned branch column "+side.Key);
                }
                await Capture(full,"routes-aligned");
                var newRoute=branches.Single(b=>b.IsNew);
                Check(newRoute.Right && newRoute.Target.Y==branches.Max(b=>b.Target.Y),"new pinned bottom right");
                var prior=branches.ToDictionary(b=>b.Key,b=>b.Right);
                int diff=branches.Count(b=>b.Right)-branches.Count(b=>!b.Right);
                var transfer=branches.Where(b=>!b.IsNew && b.Right==(diff>0)).OrderByDescending(b=>b.Target.Y).Take(Math.Abs(diff)/2).Select(b=>b.Key).ToHashSet();
                full.TidyBranches();await Task.Delay(540);
                Check(branches.All(b=>b.Right==(prior[b.Key]^transfer.Contains(b.Key))) &&
                    Math.Abs(branches.Count(b=>b.Right)-branches.Count(b=>!b.Right))<=1,"middle alignment moves lowest surplus only");
                full.ResetBranches();await Task.Delay(540);
                Check(Look.Branches.Count==0 && drag.Right && Math.Abs(drag.Current.Y-dragStart.Y)<1,"restore default branch layout");
                Check(full.ActiveLink.ContextFlyout==null && full.AddRoute.ContextFlyout==null,"no branch right-click menu");
                Config.Profiles.RemoveRange(originalCount,Config.Profiles.Count-originalCount);
                Shell.Place(panelWindow,1110,792,false,true);
                full.Navigate(0);Tick();
                await Task.Delay(160);
            }
            full.Render(demoInput,"");compact.Render(demoInput,"");await Task.Delay(100);
            void CheckDock(string phase){
                // Transform both corners, including the animated sheet scale.
                var status=BoundsOf(full.DockPill);
                var toggle=BoundsOf(full.QuickButton);
                var content=BoundsOf(full.Scroll);
                Check(status.Top>full.ActualHeight-65 && status.Right<toggle.Left &&
                    status.Top>=content.Bottom && Math.Abs(status.Top+status.Height/2-toggle.Top-toggle.Height/2)<1.1,
                    $"floating tools anchored bottom left without overlap {phase} y={status.Top:F1} bottom={content.Bottom:F1} gap={toggle.Left-status.Right:F1}");
            }
            CheckDock("transition");
            await Task.Delay(200);
            CheckDock("settled");
            ShowQuick();Tick();compact.Render(demoInput,"");await Task.Delay(160);
            {
                var surface=compact;
                Check(surface.Footer.Background==null && surface.DeviceScroll.Background==null && surface.CompactDockPill.ActualHeight>=38,"unified borderless compact panel with floating footer");
                double dockRight=surface.CompactDockPill.TransformToVisual(surface).TransformPoint(default).X+surface.CompactDockPill.ActualWidth;
                Check(surface.MoreActions.TransformToVisual(surface).TransformPoint(default).X<28 &&
                    surface.Preferences.TransformToVisual(surface).TransformPoint(default).Y>surface.ActualHeight-56 &&
                    dockRight<surface.FooterActions.TransformToVisual(surface).TransformPoint(default).X,"floating compact footer clearance "+surface.ActualWidth);
            }
            ShowFull();Tick();full.Render(demoInput,"");await Task.Delay(150);
            var guideChoice=full.Map!.Guide.Children.OfType<Grid>().SelectMany(row=>row.Children.OfType<PageComboBox>())
                .Single(c=>Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(c)=="PS / Guide 键");
            Check(guideChoice.SelectedIndex==0 && Edited.Guide==GuideMethod.Disabled && guideChoice.SelectedItem?.ToString()=="不呼出","Guide disabled by default");
            foreach(var choice in new[]{GuideMethod.Auto,GuideMethod.Native,GuideMethod.GameBar,GuideMethod.Disabled}){
                guideChoice.SelectedIndex=((int)choice+1)%4;
                Check(Edited.Guide==choice,"UI Guide "+choice);
            }
            Check(RightOf(full.DockPill)+4<=BoundsOf(full.ArrowPlate).Left && RightOf(full.ArrowPlate)<BoundsOf(full.QuickButton).Left,"dock has no status spacer");
            Check(!compact.MiniOutputModel.IsTextTrimmed && compact.MiniOutputModel.Text=="Xbox 360","compact status fits");
            Check(compact.OutputReady && !compact.MiniOutputDetails.IsTextTrimmed && !full.Model.IsTextTrimmed &&
                !compact.Model.IsTextTrimmed && compact.DeviceScroll.ScrollableHeight<1,"connected without clipping "+dark);
            ShowQuick();compact.Render(demoInput,"");await Task.Delay(150);
            Check(Microsoft.UI.Xaml.Automation.AutomationProperties.GetItemStatus(compact.MiniOutputModel)=="Xbox 360" &&
                Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(compact.QuickAuto)=="自动切换游戏方案","mode and auto switch accessible");
            compact.Render(demoInput with{Mode=OutputMode.Direct,Xbox=false,Note="转换未就绪"},"");
            Check(!compact.OutputReady && compact.MiniOutputDetails.Text=="转换未就绪" && compact.Model.Text=="DualSense Edge","connected input with no output");
            compact.Render(new Status(Note:"等待 DualSense 接入"),"");
            Check(!compact.OutputReady && compact.MiniOutputDetails.Text=="等待连接" && compact.QuickWarnIcon.Visibility==Visibility.Collapsed,"waiting without warning");
            if(!dark)await Capture(compact,"waiting");
            compact.Render(demoInput with{Mode=OutputMode.Direct,Xbox=false},"驱动未就绪，请检查虚拟手柄。");
            if(!dark)await Capture(compact,"warning");else await Task.Delay(150);
            Check(compact.QuickWarnIcon.Visibility==Visibility.Visible &&
                ToolTipService.GetToolTip(compact.QuickWarnIcon) as string=="驱动未就绪，请检查虚拟手柄。","top-left warning triangle and tooltip");
            Check(compact.DeviceScroll.ScrollableHeight<1,$"warning and profile fit {compact.DeviceScroll.ScrollableHeight}");
            compact.Render(demoInput,"");
            await Task.Delay(100);
            Check(compact.QuickWarnIcon.Visibility==Visibility.Collapsed && compact.OutputReady && compact.DeviceScroll.ScrollableHeight<1,"clear warning on recovery");
            Check(Dashboard.AccentInk(Microsoft.UI.Colors.Red)==Microsoft.UI.Colors.Black &&
                Dashboard.AccentInk(Microsoft.UI.Colors.Blue)==Microsoft.UI.Colors.White,"contrast on saturated accents");

            Check(compact.ActualTheme==full.ActualTheme && (full.ActualTheme==ElementTheme.Dark)==dark,"theme "+dark);
            Check(new KeyVisual("□ 方块").CreatePath().Data.Bounds.Width>10,"vector geometry");
            Check(Profile.Targets.Count(key=>new KeyVisual(key).SystemGlyph!=null)==16,"Windows controller glyphs");
            Check(Profile.Sources.Concat(Profile.Targets).All(key=>new KeyVisual(key).Icon().Children.Count>0),"every controller key has content");
            ShowFull();Tick();full.Render(demoInput,"");await Task.Delay(150);
            var quickAt=full.QuickButton.TransformToVisual(full).TransformPoint(default);
            Check(Math.Abs(quickAt.Y+full.QuickButton.ActualHeight/2-full.DockPill.TransformToVisual(full).TransformPoint(default).Y-full.DockPill.ActualHeight/2)<1.1 && Math.Abs(full.QuickButton.ActualHeight-40)<1.1 && RightOf(full.DockPill)<quickAt.X &&
                quickAt.Y>full.ActualHeight-60,"tool pill and size button frame the footer");
            Check(!logging && buttonPairs==null,"no pair recording away from dashboard");
            var sim=new Operation(f,OutputMode.XInput,new Output(0x2101,35,100,-32767,32767,0,0),true);
            Check(InputEvents.Project(f,sim) is {Bits:50196,LX:0,LY:0,LT:35,RT:100,Contacts:0},"XInput actual mapped report");
            foreach(var mode in new[]{OutputMode.DS4,OutputMode.DS5,OutputMode.DSE}){
                var output=InputEvents.Project(f,sim with{Mode=mode});
                Check(output.Held(17) && output.Held(21)==(mode==OutputMode.DSE) &&
                    output.Contacts==(mode==OutputMode.DS4?0:2),"mapped report "+mode);
            }
            Events.Clear(true);
            full.UpdateLayout();
            var filters=full.Map!.Filters.ToArray();
            var originalWidths=filters.Select(b=>b.ActualWidth).ToArray();
            foreach(int layer in new[]{0,1,2}){
                full.MappingLayer!.SelectedIndex=layer;
                var list=full.Map!;
                // WinUI can finish measure before Loaded is dispatched for the new groups.
                full.UpdateLayout();
                for(int frame=0;frame<60 && list.Rows.Any(row=>!row.IsLoaded);frame++)await Task.Delay(16);
                double scale=full.XamlRoot.RasterizationScale;
                Check(full.MappingLayer.SelectedIndex==layer && list.Rows.Count==22 &&
                    list.Rows.All(row=>row.IsLoaded && Math.Abs(row.ActualHeight-40)*scale<=1.01),
                    $"output rows {layer} selected={full.MappingLayer.SelectedIndex} loaded={list.Rows.Count(row=>row.IsLoaded)}/{list.Rows.Count} height={list.Rows.FirstOrDefault()?.ActualHeight:F2} scale={scale}");
                list.Direction.SelectedIndex=1;
                full.UpdateLayout();
                for(int frame=0;frame<60 && list.Rows.Any(row=>!row.IsLoaded);frame++)await Task.Delay(16);
                Check(list.Rows.Count==25 && list.Rows.All(row=>row.Content is Canvas or FontIcon && row.Width==46 && ((Grid)row.Parent).Children[0] is Grid line && line.Children[0] is Canvas),"source rows "+layer);
                var sameRows=list.Rows.ToArray();
                list.Open(1);
                full.UpdateLayout();
                Check(list.Options.Count==(layer==0?23:24) && list.Options.TakeLast(5).Select(b=>(int)b.Tag).SequenceEqual(Enumerable.Range(18,5)),"manual outputs "+layer);
                Check(list.Rows.Concat(list.Options).All(b=>b.CornerRadius.TopLeft==20) &&
                    filters.All(b=>b.Height==40 && b.CornerRadius.TopLeft==20),"mapping shapes "+layer);
                Check(list.InlineVisible && sameRows.SequenceEqual(list.Rows) && sameRows.All(b=>b.IsLoaded) &&
                    filters.Length==5 && originalWidths.All(w=>w>0) && filters.Select(b=>b.ActualWidth).SequenceEqual(originalWidths) &&
                    filters.Count(b=>Microsoft.UI.Xaml.Automation.AutomationProperties.GetItemStatus(b)=="已选中")==2,
                    $"inline grid preserves all rows and five filter widths {layer} loaded={sameRows.Count(b=>b.IsLoaded)} same={sameRows.SequenceEqual(list.Rows)} inline={list.InlineVisible} widths={string.Join(',',filters.Select(b=>b.ActualWidth))} original={string.Join(',',originalWidths)}");
                if(layer==0){
                    await Capture(full,"inline-map"+(dark?"-dark":""));
                    var choiceView=list.Card!.View;
                    var top=list.Options[0].TransformToVisual(choiceView).TransformPoint(default).Y;
                    var bottom=list.Options[^1].TransformToVisual(choiceView).TransformPoint(default).Y+list.Options[^1].ActualHeight;
                    Check(top>=-1 && bottom<=choiceView.ActualHeight+choiceView.ScrollableHeight+1 && list.Card.Parent==full.PanelLayers,$"floating choices {top:F1}..{bottom:F1}/{choiceView.ActualHeight:F1}");
                }
                list.Back();list.Back();
                list.Direction.SelectedIndex=0;
                list.Open(1);
                Check(list.InlineVisible && list.Choosing && list.BackButton!=null,"inline options before capture "+layer);
                if(layer==0)await Capture(full,"inline-actions"+(dark?"-dark":""));
                list.Back();
                Click(list.ListenButtons[0]);await Task.Delay(120);
                Check(list.Listening && list.Card==null && (string)list.ListenButtons[0].Content=="监听中...","listening on row "+layer);
                list.Receive(2);
                Check(!list.Listening && list.Detail && list.Actions.Count>=2,"review input "+layer);
                list.Back();list.Back();
                Check(Edited.Keys[2]==2 && Edited.Alternate[2]==-1 && Edited.Hold[2]==-1,"cancel has no side effects "+layer);
            }
            full.MappingLayer!.SelectedIndex=0;
            ShowQuick();compact.UsePad();compact.FocusItem(compact.QuickMap);compact.PadPress(1);await Task.Delay(230);
            Save();compact.Render(demoInput,"");
            var quickMap=compact.Map!;
            var stableRows=quickMap.Rows.ToArray();
            foreach(var icon in new[]{compact.Theme,compact.Preferences,compact.MoreActions}){
                Check(Math.Abs(icon.ActualWidth-icon.ActualHeight)<1 && Math.Abs(icon.CornerRadius.TopLeft*2-icon.ActualWidth)<1,"round compact hover "+icon.Name);
            }
            await Capture(compact,"bindings"+(dark?"-dark":""));
            Check(quickMap.Rows.Count==22 && ((Grid)quickMap.Rows[0].Parent).ActualWidth>280 && quickMap.ListenButtons.All(b=>b.ActualHeight>=39.5 && b.IsLoaded),"compact mapping rows");

            compact.UsePad();compact.FocusHome();
            await Task.Delay(220);
            compact.PadPress(5);await Task.Delay(120);
            Check(ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(compact.XamlRoot),quickMap.Rows[1]),"D-pad next compact row");
            compact.PadPress(4);compact.PadPress(1);await Task.Delay(180);
            bool Focused(Control control)=>ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(compact.XamlRoot),control);
            Check(quickMap.Detail && !quickMap.Listening && quickMap.Guide.Children.Count==1,"compact details and Guide options before listening");
            await Capture(compact,"details"+(dark?"-dark":""));
            Check(quickMap.Choosing && quickMap.Options.Count==25 && Focused(quickMap.Options[0]),"manual selection grid");
            compact.PadPress(6);compact.PadPress(4);
            Check(Focused(quickMap.Options[0]),"left and top edges stay in the grid");
            compact.PadPress(7);compact.PadPress(5);
            Check(Focused(quickMap.Options[5]),"grid right then down");
            compact.PadPress(6);compact.PadPress(4);
            Check(Focused(quickMap.Options[0]) && compact.PadRing.Visibility==Visibility.Visible,"grid left then up with pad ring");
            await Capture(compact,"choices"+(dark?"-dark":""));
            var anchor=quickMap.Rows[0].TransformToVisual(compact.QuickScroll).TransformPoint(default).Y;
            Check(anchor>=-1 && anchor<compact.QuickScroll.ActualHeight-42,"compact inline anchor visible "+anchor);
            Click(compact.MapBack);await Task.Delay(100);
            Check(!quickMap.Choosing && !quickMap.Detail && !quickMap.Listening && Focused(stableRows[0]),"arrow returns directly to row");
            compact.PadPress(7);compact.PadPress(1);await Task.Delay(100);
            Check(quickMap.Listening,"explicit start listening");
            await Capture(compact,"listening"+(dark?"-dark":""));
            quickMap.Receive(2);await Task.Delay(180);
            await Capture(compact,"confirm"+(dark?"-dark":""));
            compact.PadPress(1);await Task.Delay(160);
            Check(Edited.Keys[2]==1 && Edited.Keys[1]==2 && !quickMap.Detail && stableRows.SequenceEqual(quickMap.Rows) &&
                Focused(stableRows[0]),"swap from compact preserves list and focus");
            quickMap.StartListening(1);quickMap.Receive(1);
            Click(quickMap.Actions[0]);await Task.Delay(160);
            Check(Edited.Keys[1]==1 && Edited.Keys[2]==2,"swap back");
            quickMap.StartListening(9);quickMap.Receive(21);
            Check(quickMap.Actions.Count==3,"multiple Back sources");
            Click(quickMap.Actions[1]);await Task.Delay(160);
            Check(Edited.Keys[21]==9 && Edited.Keys[8]==9 && Edited.Keys[17]==9,"share without overwriting either source");
            compact.FocusItem(quickMap.Direction);
            compact.PadPress(1);await Task.Delay(180);
            Check(quickMap.Direction.IsDropDownOpen,"pad opens mapping dropdown");
            compact.PadPress(5);await Task.Delay(80);
            Check(quickMap.Direction.SelectedIndex==0 && quickMap.Direction.IsDropDownOpen &&
                Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(compact.XamlRoot) is ComboBoxItem option &&
                quickMap.Direction.IndexFromContainer(option)==1,"browse without committing");
            compact.PadPress(2);await Task.Delay(140);
            Check(!quickMap.Direction.IsDropDownOpen && quickMap.Direction.SelectedIndex==0 && Focused(quickMap.Direction),"cancel dropdown");
            compact.PadPress(1);await Task.Delay(160);compact.PadPress(5);compact.PadPress(1);await Task.Delay(150);
            Check(!quickMap.Direction.IsDropDownOpen && quickMap.Direction.SelectedIndex==1,"accept dropdown");
            quickMap.Open(21);
            Click(quickMap.Options[0]);await Task.Delay(100);
            Click(quickMap.Actions[0]);await Task.Delay(160);
            Check(Edited.Keys[21]==0,"clear in input view");
            compact.PadPress(2);
            Check(compact.Map==null && compact.DeviceScroll.Visibility==Visibility.Visible,"circle back from compact list");
            await Task.Delay(130);
            compact.FocusItem(compact.Bind);await Task.Delay(240);
            compact.SquareCursor(true,10);await WaitRing(compact);
            Check(compact.Magnet==null && compact.PadRing.Visibility==Visibility.Visible &&
                compact.PadRing.Width==26 && compact.PadRing.Height==26 && compact.PadRing.CornerRadius.TopLeft==13,
                $"compact square free cursor {compact.PadRing.Width}x{compact.PadRing.Height} radius={compact.PadRing.CornerRadius.TopLeft}");
            compact.SquareCursor(false,360);
            await WaitRing(compact);
            Check(compact.Magnet==compact.Bind && (new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast ||
                compact.RingHalo.Visibility==Visibility.Visible && compact.RingHalo.Width==compact.PadRing.Width),"compact halo tracks selection");
            double start=Canvas.GetLeft(compact.PadRing);
            compact.PadPress(7);
            Check(Focused(compact.QuickMap),"right from add to mapping");
            double end=compact.QuickMap.TransformToVisual(compact.Root).TransformPoint(default).X;
            // Rendering can start after a fixed 55 ms sample. Require a real intermediate
            // frame; a stalled ring or a jump straight to the destination must still fail.
            long ringDeadline=Environment.TickCount64+750;
            while(compact.RingMoving && Canvas.GetLeft(compact.PadRing)==start &&
                Environment.TickCount64<ringDeadline)await Task.Delay(8);
            double middle=Canvas.GetLeft(compact.PadRing);
            compact.PadPress(6);Check(Focused(compact.Bind),"left from mapping returns to add");
            if(new Windows.UI.ViewManagement.UISettings().AnimationsEnabled && !new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast){
                Check(middle>start && middle<end && Math.Abs(Canvas.GetLeft(compact.PadRing)-middle)<.1,
                    $"ring redirects from current frame {start:F1} < {middle:F1} < {end:F1}");
            }
            await WaitRing(compact);
            Check(Math.Abs(Canvas.GetLeft(compact.PadRing)-start)<.1 && Math.Abs(compact.PadRing.Width-compact.Bind.ActualWidth)<.1,
                "highlight reaches final position and width");
            compact.PadPress(3);
            Check(Focused(compact.Bind) && compact.Map==null && compact.QuickSchemeToggle.Visibility==Visibility.Visible,"triangle stays on quick item without context menu");
            compact.FocusHome();await Task.Delay(180);
            Check(HasFocus(compact.Bind) && compact.PadRing.Visibility==Visibility.Visible,"quick pad starts at add");
            compact.SquareCursor(true,400);compact.SquareCursor(false,700);
            Check(compact.Magnet==compact.Bind && !Dashboard.PadControls(compact.Root).Any(b=>b.Name=="OrbOutput"),"cursor ignores orb");
            await Capture(compact,"navigation"+(dark?"-dark":""));
            compact.ExitPad();
            Check(!compact.UsingPad && compact.PadRing.Visibility==Visibility.Collapsed && !compact.Bind.UseSystemFocusVisuals,
                "keyboard and pointer restore native focus and release pad ring");
            compact.SetQuickSchemeOpen(true);compact.UpdateLayout();
            compact.QuickAuto.Focus(FocusState.Keyboard);
            bool beforeAuto=Config.Auto;
            compact.PadPress(1);
            Check(Config.Auto!=beforeAuto && compact.QuickAuto.IsOn==Config.Auto,"pad toggles quick auto switch");
            compact.PadPress(1);
            Check(Config.Auto==beforeAuto && compact.QuickAuto.IsOn==beforeAuto,"pad restores quick auto switch");
            compact.PadPress(9);await WaitPanel(false);
            Check(full.Tab==Dashboard.OverviewPage && FullVisible && !QuickVisible && HasFocus(full.ManageDevice),"Options returns to shield on expansion");
            full.FocusItem(full.AddRoute);full.PadPress(9);await WaitPanel(true);
            Check(HasFocus(compact.Bind),"Options keeps add focus on collapse");
            compact.FocusItem(compact.Bind);compact.PadPress(9);await WaitPanel(false);
            Check(HasFocus(full.AddRoute),"Options restores equivalent add action");
            full.FocusHome();
            var initialOutput=full.LiveMode;
            foreach(int key in new[]{11,10}){
                var cycle=Dashboard.OverviewModes;
                for(int cycleStep=1;cycleStep<=cycle.Length;cycleStep++){
                    full.PadPress(key);
                    int next=(Array.IndexOf(cycle,initialOutput)+(key==11?cycleStep:-cycleStep)+cycle.Length)%cycle.Length;
                    Check(full.LiveMode==cycle[next] && full.Tab==Dashboard.OverviewPage && HasFocus(full.ManageDevice),
                        $"home shoulder wraparound {key}/{cycleStep}");
                }
            }
            full.PadPress(2);
            Check(!full.ToolsExpanded && HasFocus(full.ToolStandby),"circle rests on compact arrow");
            full.PadPress(1);await Task.Delay(260);
            Check(full.ToolsExpanded && HasFocus(full.SectionLink(Dashboard.OutputPage)),"confirm arrow focuses first profile tool");
            full.PadPress(1);await Task.Delay(190);
            Check(full.Tab==Dashboard.OutputPage,"manager expands immediately");
            full.PadPress(4);
            Check(full.Tab==Dashboard.OutputPage && HasFocus((Control)full.ProfileRows.Children[index]),"up from expanded tab enters manager");
            full.PadPress(8);full.PadPress(11);
            Check(full.Tab==0 && HasFocus(full.SectionLink(0)),"right shoulder from manager to mapping");
            foreach(int page in new[]{1,Dashboard.SoundPage,Dashboard.JournalPage,Dashboard.OutputPage}){
                full.PadPress(11);Check(full.Tab==page && full.SlideDirection==1,"R1 detail cycle "+page);
            }
            full.PadPress(10);Check(full.Tab==Dashboard.JournalPage && full.SlideDirection==-1,"L1 wraps to journal");
            full.PadPress(11);
            full.PadPress(2);full.PadPress(7);full.PadPress(1);await Task.Delay(170);
            Check(full.Tab==0 && full.Map!=null,"mapping from tool row");
            full.PadPress(2);full.PadPress(7);full.PadPress(1);await Task.Delay(160);
            full.PadPress(4);
            Check(full.Tab==1 && HasFocus(full.AxisTest!),"up from stick tool focuses preview");
            full.PadPress(1);await Task.Delay(100);
            full.PadPress(5);full.PadPress(11);full.PadPress(9);full.PadPress(1);full.PadPress(3);
            full.PadPress(8);
            Check(full.TestingAxes && full.Tab==1 && !QuickVisible && HasFocus(full.AxisTest!) &&
                full.AxisTest!.Style==(Style)Application.Current.Resources["AccentButtonStyle"],
                "exclusive preview ignores panel controls and highlights AxisTest");
            full.Render(demoInput,"");
            await Capture(full,"testing"+(dark?"-dark":""));
            full.PadPress(2);
            Check(!full.TestingAxes && HasFocus(full.AxisTest!) &&
                full.AxisTest!.Style==(Style)Application.Current.Resources["CommandButton"] &&
                (new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast || full.AxisTest.BorderThickness==new Thickness(0)),
                "circle restores controller focus and AxisTest CommandButton style");
            var axis=full.Page.Children.OfType<Grid>().SelectMany(row=>row.Children.OfType<PageSlider>()).First();
            axis.Focus(FocusState.Keyboard);
            var beforeSlide=axis.Value;
            full.PadPress(1);
            full.PadPress(7);
            await Capture(full,"axis-focus"+(dark?"-dark":""),150);
            Check(axis.Value==beforeSlide+1 && axis.Glowing && axis.GlowOffset()<1 && full.PadRing.Visibility==Visibility.Collapsed,"adjust full slider with pad");
            full.PadPress(2);
            Check(axis.Value==beforeSlide,"circle reverts slider");
            full.PadPress(10);
            Check(full.Tab==0,"left bumper leaves idle slider for mapping");
            full.PadPress(11);
            full.PadPress(2);full.PadPress(6);full.PadPress(1);await Task.Delay(180);
            Check(full.Tab==0 && full.Map!=null,"left then confirm returns to mapping");
            full.FocusHome();
            var rows=full.Map!.Rows;
            Check(full.MappingTiles!.ColumnDefinitions.Count==2,"two columns in mapping editor");
            full.PadPress(7);Check(HasFocus(full.Map.ListenButtons[0]),"right to listen");
            full.PadPress(7);Check(HasFocus(rows[1]),"right to paired mapping");
            full.PadPress(6);full.PadPress(6);Check(HasFocus(rows[0]),"left to paired mapping");
            for(int k=2;k<rows.Count;k+=2){
                full.PadPress(5);
                Check(HasFocus(rows[k]),"mapping down stays in column "+k);
                if(k+1<rows.Count){
                    full.PadPress(7);full.PadPress(7);Check(HasFocus(rows[k+1]),"right column "+k);
                    full.PadPress(6);full.PadPress(6);
                }
            }
            full.FocusHome();await Task.Delay(220);
            full.SquareCursor(true,10);full.SquareCursor(false,380);
            Check(!full.Map!.Listening,"holding square skips mapping shortcut");
            full.SquareCursor(true,420);full.SquareCursor(false,505);
            Check(full.Map!.Listening,"square starts full panel listening");
            full.Map.Receive(2);
            Check(full.Map.Reviewing && !full.Map.Listening && Edited.Keys[1]==1,"review before apply");
            full.FocusItem(full.Map.Actions[^1]);
            full.PadPress(5);full.PadPress(6);
            Check(HasFocus(full.Map.Actions[^1]),"detail focus cannot leak to footer or side panel");
            Click(full.Map.BackButton!);await Task.Delay(120);
            Check(!full.Map.Detail,"full back arrow returns to list");
            full.PadPress(2);
            Check(!QuickVisible && full.Tab==Dashboard.OverviewPage && HasFocus(full.SectionLink(0)),"circle closes mapping and selects its button");
            full.PadPress(3);
            Check(full.Tab==Dashboard.OverviewPage && HasFocus(full.SectionLink(0)) && full.Dock.Children.Count==1,"triangle no longer jumps to settings");
            full.FocusItem(full.Preferences);
            full.PadPress(1);await Task.Delay(270);
            Check(full.Tab==7 && HasFocus(full.SettingsTabs.SelectedItem),"enter general tab via gear");
            foreach(var page in new[]{5,8,4,6,7}){
                full.PadPress(11);
                Check(full.Tab==page && full.SlideDirection==1 && HasFocus(full.SettingsTabs.SelectedItem),"R1 settings cycle "+page);
            }
            full.PadPress(10);Check(full.Tab==6 && full.SlideDirection==-1,"L1 wraps to about");
            full.PadPress(11);full.PadPress(4);Check(HasFocus(full.BackToProfile),"settings up to back");
            full.PadPress(4);Check(HasFocus(full.MinimizePanel),"settings up to window actions");
            full.PadPress(5);
            var settings=full.Page.Children.OfType<Border>().SelectMany(b=>((StackPanel)b.Child).Children)
                .SelectMany(x=>x is Grid row?row.Children.OfType<Control>():new[]{x}.OfType<Control>())
                .Where(c=>c.IsEnabled && c is ToggleSwitch or Button or PageComboBox).ToArray();
            Check(Shortcut.Global.SequenceEqual([Shortcut.Pause,Shortcut.Mini,Shortcut.Full,Shortcut.Wheel]) && Enumerable.Range(0,Shortcut.Count).All(i=>!Shortcut.IsGlobal(i)?
                full.PadButtons[i]==null && full.BindingButtons[i]==null:full.PadButtons[i].ActualHeight>30 && full.BindingButtons[i].ActualHeight>30),"only global commands have keyboard and controller buttons");
            Check(ChangePadShortcut(Shortcut.Mini,(1<<16)|(1<<8))=="" && General.Buttons[Shortcut.Mini]==((1<<16)|(1<<8)),"quick chord selection saved");
            Check(ChangePadShortcut(Shortcut.Mini,(1<<16)|(1<<9))!="" && ChangePadShortcut(Shortcut.Wheel,(1<<16)|(1<<8))!="","reject conflicts both ways");
            Check(ChangePadShortcut(Shortcut.Mini,0)=="" && General.Buttons[Shortcut.Mini]==0,"quick chord can be disabled");
            Check(settings.OfType<ToggleSwitch>().Count()==7 && settings.Last()==full.AdminToggle,"general includes Steam and device switches");
            var steamChoice=settings.OfType<ToggleSwitch>().Single(c=>Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(c)=="Steam Input 兼容");
            Check(steamChoice.IsOn && General.SteamInputGuard,"Steam guard shown as enabled");
            steamChoice.IsOn=false;
            Check(!General.SteamInputGuard && General.SteamAdded==null,"Steam guard can be disabled without owned entries");
            steamChoice.IsOn=true;
            Check(General.SteamInputGuard && GeneralOptions.Parse(System.Text.Json.JsonSerializer.Serialize(General)).SteamInputGuard,"Steam compatibility persists");
            foreach(var c in settings){
                full.PadPress(5);await Task.Delay(55);
                Check(HasFocus(c),"general down to "+Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(c));
                if(c==steamChoice){
                    await WaitRing(full);
                    Check(Math.Abs(full.PadRing.Height-20)<1.1 && Math.Abs(full.PadRing.Width-40)<1.1 && full.PadRing.CornerRadius.TopLeft>=9,"pad outline follows painted switch");
                    await Capture(full,"switch-focus"+(dark?"-dark":""));
                }
                if(c==full.SilentToggle){
                    bool old=General.Silent;full.PadPress(1);
                    Check(General.Silent!=old,"pad changes selected setting");full.PadPress(1);
                }
            }
            await Capture(full,"general-pad"+(dark?"-dark":""));
            var adminPos=full.AdminToggle!.TransformToVisual(full.Root).TransformPoint(default);
            double trackTop=adminPos.Y+(full.AdminToggle.ActualHeight-20)/2;
            Check(full.PadRing.Visibility==Visibility.Visible && full.Scroll.VerticalOffset>0 && HasFocus(full.AdminToggle) &&
                Math.Abs(full.PadRing.Height-20)<1.1 && Math.Abs(Canvas.GetTop(full.PadRing)-trackTop)<1,
                $"pad scrolls to administrator switch: pad={full.UsingPad} ring={full.PadRing.Visibility} top={Canvas.GetTop(full.PadRing)} trackTop={trackTop} admin={adminPos.Y} offset={full.Scroll.VerticalOffset} focused={HasFocus(full.AdminToggle)}");
            foreach(var c in settings.Reverse().Skip(1)){
                full.PadPress(4);await Task.Delay(55);Check(HasFocus(c),"general up to "+Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(c));
            }
            full.PadPress(2);await Task.Delay(170);
            Check(full.Tab==Dashboard.OverviewPage && !QuickVisible && HasFocus(full.ToolStandby),"settings back restores dock arrow");
            full.ExitPad();compact.ExitPad();
            ShowQuick();Tick();
            Mode(OutputMode.Direct);Save();
            Check(compact.Profiles.Visibility==Visibility.Collapsed && compact.MiniName.ActualWidth>0 && !compact.QuickSchemeOpen,"quick profile summary without dropdown");
            ShowFull();Tick();await Task.Delay(120);
            foreach(int i in new[]{0,1,4,5,6,7,8}){
                full.Navigate(i);Tick();await Task.Delay(70);
                if(Edited.Mode==OutputMode.Direct)full.Render(new Status(Note:"直连"){Released=true},"");
                Check(full.Tab==i && full.Page.Children.Count>0,"page "+i);

                if(i==8){
                    var tone=SpeakerCheck.Chime();
                    Check(tone.Length==96000 && tone.Max()>0 && tone[0]==0 && tone[48000]==0,"stereo test tone");
                    Check(full.AdaptiveSwitch==null,"no duplicate trigger controls");
                    var testButtons=Dashboard.PadControls(full.Page).OfType<Button>().ToArray();
                    Check(testButtons.Select(b=>Grid.GetRow(b)*2+Grid.GetColumn(b)).SequenceEqual(new[]{0,1,2,3}) &&
                        testButtons.All(b=>b.ActualWidth>0 && b.Parent==testButtons[0].Parent && b.CornerRadius.TopLeft==20 && Math.Abs(b.ActualHeight-40)<1),
                        "two by two controller tests");
                    await Capture(full,"controller-test"+(dark?"-dark":""));
                }
                if(i==1){
                    var directChart=full.AxisView!;
                    var passThrough=new Status("DualSense Edge","直连"){Released=true,PanelInput=true,DirectAxes=AxisSample.From(f)};
                    full.Render(passThrough,"");
                    Check(directChart.Live && !directChart.MappedVisible && !full.OutputReady &&
                        directChart.TriggerReadout(1)==$"{f.RT/255d:P0}" && !directChart.StickReadout(0).Contains("→"),"direct input only");
                    Click(full.AxisTest!);await Task.Delay(110);
                    Check(full.TestingAxes && full.Model.Text=="DualSense Edge" && !full.OutputReady && directChart.Live,"direct test mode and passthrough status");
                    full.PadPress(2);full.ExitPad();
                    var thumbKey="SliderThumbBackground";
                    Check(((Microsoft.UI.Xaml.Media.SolidColorBrush)full.Page.Resources[thumbKey]).Color==Microsoft.UI.Colors.Gray,"direct sliders use gray");
                    await Capture(full,"direct-axes"+(dark?"-dark":""));
                    string oldLeft=directChart.StickReadout(0);
                    full.Render(passThrough with{DirectAxes=new(128,128,128,128,0,255)},"");
                    Check(directChart.StickReadout(0)!=oldLeft && directChart.TriggerReadout(1).Contains("100"),"direct movement");
                    Paused=true;full.Render(passThrough,"");Paused=false;
                    Check(!directChart.Live,"direct pause clears axes");
                    full.Render(passThrough,"");full.Render(new Status{Released=true},"");
                    Check(!directChart.Live && directChart.TriggerReadout(0)=="—","direct unplug clears axes");
                    Check(full.TriggerScope?.SelectedIndex==0,"profile triggers by default");
                    Mode(OutputMode.XInput);
                    var sliders=full.Page.Children.OfType<Grid>().SelectMany(g=>g.Children.OfType<PageSlider>()).Take(4).ToArray();
                    var initial=sliders.Select(s=>s.Value).ToArray();
                    for(int k=0;k<4;k++)sliders[k].Value=new[]{16,27,12,155}[k];
                    Check(Edited.Left==16 && Edited.Right==27 && Edited.Trigger==12 && Edited.Curve==155,"preview slider binding");
                    var padSection=full.Page.Children.OfType<StackPanel>().Single(x=>x.Tag is "touchpad");
                    var enablePad=Dashboard.PadControls(padSection).OfType<ToggleSwitch>().First();
                    enablePad.IsOn=true;full.UpdateLayout();
                    var padSliders=Dashboard.PadControls(padSection).OfType<PageSlider>().ToArray();
                    padSliders[0].Value=135;padSliders[1].Value=46;
                    Check(Edited.TouchMouse && Edited.TouchSensitivity==135 && Edited.TouchInertia==46 &&
                        !full.SectionTitle.IsTextTrimmed,"virtual touchpad settings and untrimmed title");
                    padSliders[0].Value=100;padSliders[1].Value=35;enablePad.IsOn=false;
                    Check(Mapper.Response(.16,16,155)==0 && Mapper.Response(1.1,27,155)==1 &&
                        Math.Abs(Mapper.Response(.6,20,200)-.25)<1e-8 && Mapper.Response(.5,0,50)>.5,"radial curve boundaries");
                    Check(Mapper.TriggerValue(25,10)==0 && Mapper.TriggerValue(255,90)==255 &&
                        !KeyboardOutput.PastThreshold(25,10) && KeyboardOutput.PastThreshold(26,10),"trigger cutoffs");
                    Save();full.Render(demoInput,"");
                    var chart=full.AxisView!;
                    Check(chart.Live && chart.TriggerReadout(0).Contains("25"),"live response from raw report");
                    SetTheme(!dark,false);
                    Check(chart.LabelColor(0)==ProtocolTheme.Label(OutputMode.DS5,!dark) &&
                        chart.LabelColor(1)==ProtocolTheme.Label(OutputMode.Keyboard,!dark),"axis labels update synchronously");
                    SetTheme(dark,false);
                    Check(full.Model.Text=="DualSense Edge" && full.OutputReady && demoInput.Mode==OutputMode.XInput,"restore Xbox status after direct");
                    Check(((Microsoft.UI.Xaml.Media.SolidColorBrush)full.Page.Resources[thumbKey]).Color==Accent,"restore theme accent after direct");
                    await Capture(full,"axes"+(dark?"-dark":""));
                    if(dark){
                        chart.Width=320;await Task.Delay(130);
                        Check(chart.ActualHeight>330,"narrow response graph on separate row");
                        await Capture(chart,"axes-narrow");
                        chart.Width=double.NaN;
                    }
                    full.Render(demoInput with{Released=true},"");
                    Check(!chart.Live && chart.TriggerReadout(0).StartsWith("死区"),"release clears marker");
                    for(int k=0;k<4;k++)sliders[k].Value=initial[k];
                    Mode(OutputMode.Direct);Save();Tick();
                    full.AdaptiveSwitch!.IsOn=true;
                    full.EffectMode[0].SelectedIndex=1;
                    Click(full.ApplyEffects!);await Task.Delay(110);
                    Check(Edited.TriggerEffects is {Enabled:true,Synchronized:true,Left.Style:TriggerStyle.Constant,Right.Style:TriggerStyle.Constant} && !Triggers.Enabled,"save synced profile triggers");
                    Check((Edited with{Mode=OutputMode.Direct}).Effective(false,false).Adaptive==null,"direct releases synced triggers");
                    var applied=(Edited with{Mode=OutputMode.DSE}).Effective(false,false);
                    var report=Reports.Make(false,0,applied,0,false,true,false);
                    Check(report.AsSpan(11,11).SequenceEqual(report.AsSpan(22,11)) && report[11]==0x21,"synced L2 R2 report");
                    Check(TriggerPair.Parse(System.Text.Json.JsonSerializer.Serialize(Edited.TriggerEffects))!.Synchronized,"persist synchronization");
                    full.ApplyEffects!.StartBringIntoView(new BringIntoViewOptions{AnimationDesired=false,VerticalAlignmentRatio=1});
                    await Capture(full,"synced-triggers"+(dark?"-dark":""));
                    full.AdaptiveSwitch.IsOn=false;
                    Check(full.EffectMode[1].SelectedIndex==1,"split starts from applied synchronized values");
                    full.TriggerScope!.SelectedIndex=1;
                    full.GlobalOverride!.IsOn=true;
                    full.AdaptiveSwitch!.IsOn=false;
                    full.EffectMode[0].SelectedIndex=2;full.EffectMode[1].SelectedIndex=3;
                    var triggerControls=Dashboard.PadControls(full.Page).ToArray();
                    Check(full.EffectMode.All(c=>triggerControls.Contains(c)) && triggerControls.OfType<Slider>().Count()>=6,"pad discovers trigger controls inside content hosts");
                    Check(!Triggers.Enabled,"trigger changes pending");
                    Click(full.ApplyEffects!);
                    await Task.Delay(110);
                    Check(Triggers.Enabled && Triggers.Left.Style==TriggerStyle.Progressive && Triggers.Right.Style==TriggerStyle.Pulse,"apply trigger pair");
                    full.ApplyEffects!.StartBringIntoView(new BringIntoViewOptions{AnimationDesired=false,VerticalAlignmentRatio=1});
                    await Capture(full,"triggers"+(dark?"-dark":""));
                    full.GlobalOverride.IsOn=false;Check(!Triggers.Enabled,"restore profile effects");
                    full.TriggerScope.SelectedIndex=0;
                    Check(full.AdaptiveSwitch.IsOn && full.EffectMode[0].SelectedIndex==1,"profile survived global override");
                    full.TriggerScope.SelectedIndex=1;
                    full.GlobalOverride!.IsOn=true;
                    Check(!full.AdaptiveSwitch!.IsOn && full.EffectMode[0].SelectedIndex==2 && full.EffectMode[1].SelectedIndex==3,"restore independent global trigger settings");
                    full.GlobalOverride.IsOn=false;
                    Edited.TriggerEffects=null;
                    SetTriggers(TriggerPair.Default);
                }
                if(i==6){
                    var groups=full.Page.Children.OfType<Border>().Select(b=>(StackPanel)b.Child).ToArray();
                    var choices=groups.SelectMany(g=>g.Children.OfType<CheckBox>()).ToArray();
                    Check(groups.Length==3 && choices.Length==2,"support settings groups");
                    full.UsePad();full.FocusItem(choices[1]);full.PadPress(1);await Task.Delay(50);
                    Check(choices[1].IsChecked==true && groups.SelectMany(g=>g.Children.OfType<TextBlock>()).Any(t=>t.Text.StartsWith("原文可能包含")),"controller updates privacy warning");
                    full.PadPress(1);full.ExitPad();
                }
                if(i==7){
                    var toggle=full.AdminToggle!;
                    Check(Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(toggle)==Dashboard.AdminTitle,
                        "protected install explains one-time consent");
                    toggle.IsOn=true;Check(AlwaysAdmin==true && AdminTaskReady,"admin opt in");
                    toggle.StartBringIntoView(new BringIntoViewOptions{AnimationDesired=false,VerticalAlignmentRatio=.65});
                    await Capture(full,"permission-on"+(dark?"-dark":""));
                    toggle.IsOn=false;Check(AlwaysAdmin==false && !AdminTaskReady,"admin opt out");
                    full.LoginToggle!.StartBringIntoView(new BringIntoViewOptions{AnimationDesired=false,VerticalAlignmentRatio=0});
                    var actions=full.Page.Children.OfType<Border>().SelectMany(card=>((StackPanel)card.Child).Children.OfType<Button>()).ToArray();
                    Check(actions.Single(b=>b.Content is "已获得管理员权限" or "申请管理员权限并重启").IsEnabled!=VirtualSense.Elevated,"current access reflects token");
                    Check(!actions.Any(b=>b.Content is string label && (label.Contains("操作引导") || label.Contains("用户协议"))),"general settings omit onboarding and agreement");
                    await Capture(full,"general"+(dark?"-dark":""));
                }
                if(i==4){
                    for(int j=0;j<60 && full.ComponentStatus.Contains("检测中");j++)await Task.Delay(50);
                    Check(!full.ComponentStatus.Contains("检测中") && full.ComponentStatus.Contains("HidHide"),full.ComponentStatus);
                    Check(full.ClockToggle is {IsLoaded:true,IsOn:false,ActualWidth:>0} &&
                        full.EdgeClockRate is {IsLoaded:true,SelectedIndex:2,ActualWidth:>0} &&
                        full.EdgeClockRate.Items.Cast<string>().SequenceEqual(new[]{"2000 Hz","4000 Hz","8000 Hz"}) &&
                        !Dashboard.PadControls(full.Page).Contains(full.ClockRate!),"DSE diagnostics only offer high-speed presets");
                    await Capture(full,"diagnostics"+(dark?"-dark":""));
                    var replay=Dashboard.PadControls(full.Page).OfType<Button>().Single(b=>b.Content is "重新打开新手引导（OOBE）");
                    Click(replay);
                    await Task.Delay(220);
                    Check(welcome?.Step==0,"diagnostics reopens onboarding");
                    Click(welcome!.Skip);
                    for(int attempt=0;attempt<80 && welcome!=null;attempt++)await Task.Delay(20);
                    Check(welcome==null && FullVisible && full.Tab==4,"skip returns to diagnostics");
                    var originalClock=ClockState;
                    DisplayClock(originalClock with{DriverMissing=true,Hvci=true,Message="未安装 hidusbf 驱动"});
                    full.UpdateLayout();
                    Check(Dashboard.PadControls(full.Page).OfType<Button>().Count(b=>b.Content is string title &&
                        title.Contains("hidusbf",StringComparison.OrdinalIgnoreCase))==1 &&
                        Dashboard.PadControls(full.Page).OfType<Button>().Any(b=>b.Content is "手动导入 hidusbf.sys…"),
                        "diagnostics exposes offline import without requiring a browser");
                    full.ClockToggle!.StartBringIntoView(new BringIntoViewOptions{AnimationDesired=false,VerticalAlignmentRatio=.35});
                    await Capture(full,"clock-diagnostics"+(dark?"-dark":""));
                    full.ClockToggle.IsOn=true;
                    Check(ClockState.Active && !ClockState.DriverMissing,"simulation installs driver and applies in one operation");
                    full.ClockToggle.IsOn=false;
                    DisplayClock(originalClock);
                    full.ClockToggle.IsOn=true;
                    Check(ClockState.Active && full.RadarOverclockTint,"diagnostic toggle enables simulated USB filter");
                    Check(ClockState.IsEdge && ClockState.TargetHz==8000,"DSE defaults to 8000 Hz");
                    full.EdgeClockRate!.SelectedIndex=1;
                    Check(ClockState.TargetHz==4000,"DSE applies 4000 Hz");
                    bool ShowsInterval()=>full.Page.Children.OfType<Border>().SelectMany(b=>((StackPanel)b.Child).Children)
                        .OfType<TextBlock>().Any(t=>t.Text.Contains(Dashboard.EdgePollingHint));
                    Check(ShowsInterval(),"DSE explains report frame and USB polling intervals");
                    await Capture(full,"clock-dse"+(dark?"-dark":""));
                    full.ClockToggle.IsOn=false;
                    DisplayClock(SimulatedUsb(false));
                    full.UpdateLayout();
                    Check(full.ClockRate!.Items.Cast<string>().SequenceEqual(new[]{"500 Hz","1000 Hz"}) &&
                        full.ClockRate.SelectedIndex==1 && !Dashboard.PadControls(full.Page).Contains(full.EdgeClockRate),
                        "DS5 diagnostics exclude high-speed targets");
                    full.ClockToggle.IsOn=true;
                    Check(ClockState.TargetHz==1000 && !ClockState.IsEdge && !ShowsInterval(),"DS5 defaults to 1000 Hz without DSE hint");
                    full.ClockRate.SelectedIndex=0;
                    Check(ClockState.TargetHz==500 && ClockOptions.EdgeOverclockRate==4000,"DS5 change keeps DSE rate");
                    await Capture(full,"clock-ds5"+(dark?"-dark":""));
                    full.ClockToggle.IsOn=false;
                    DisplayClock(new(true,false,"未连接 USB DualSense"));
                    full.UpdateLayout();
                    Check(!full.ClockToggle.IsEnabled && full.ClockRate.IsEnabled && full.EdgeClockRate.IsEnabled &&
                        full.ClockRate.SelectedIndex==0 && full.EdgeClockRate.SelectedIndex==1,"offline preferences survive detach");
                    full.ClockRate.SelectedIndex=1;
                    full.EdgeClockRate.SelectedIndex=0;
                    Check(!ClockState.Active && ClockOptions.OverclockRate==1000 && ClockOptions.EdgeOverclockRate==2000,
                        "offline selections save separately without touching the driver");
                    DisplayClock(originalClock);
                    full.ClockToggle.IsOn=true;
                    Check(ClockState.TargetHz==2000,"reconnected DSE uses selected offline target");
                    full.EdgeClockRate.SelectedIndex=2;
                    Check(ClockState.TargetHz==8000,"diagnostic target rate change");
                    full.ClockToggle.IsOn=false;
                    Check(!ClockState.Active && !full.RadarOverclockTint,"diagnostic toggle clears simulated USB filter");
                }
                if(i==5){
                    var filePicker=full.CreatePicker(Dashboard.PictureTypes);
                    Check(filePicker.FileTypeFilter.Contains(".png") && filePicker.FileTypeFilter.Contains(".webp"),"desktop picker with picture filters");
                    var colorButton=Dashboard.PadControls(full.Page).OfType<Button>()
                        .Single(b=>ToolTipService.GetToolTip(b) as string=="选择自定义主题色");
                    full.UsePad();full.FocusItem(colorButton);full.PadPress(1);await Task.Delay(390);
                    Check(Busy && full.PadDialog?.Content is ColorPicker,"controller opens color dialog");
                    full.PadPress(2);await Task.Delay(430);
                    Check(!Busy && full.PadDialog==null && HasFocus(colorButton),"circle closes color dialog and restores focus");
                    full.ExitPad();
                    Look.Transparency=62;Look.Frost=60;Look.Font="Microsoft YaHei UI";
                    await LoadPicture(FileInApp("controller.png"));
                    Check(BackgroundPhoto!=null && full.FontFamily.Source==Look.Font,"picture and font "+dark);
                    var fieldDialog=full.RenameDialog(out var fieldBox);
                    Check(fieldDialog.FontFamily.Source==Look.Font && full.Bind.FontFamily.Source==Look.Font &&
                        compact.Bind.FontFamily.Source==Look.Font && full.BoundApp.FontFamily.Source==Look.Font,
                        $"global font {fieldDialog.FontFamily.Source} {full.Bind.FontFamily.Source} {compact.Bind.FontFamily.Source} {full.BoundApp.FontFamily.Source}");
                    var fit=WallpaperLayer.Fit(400,300,100,100,1);
                    Check(fit.Width==300 && fit.X==50 && WallpaperLayer.Fit(400,300,100,100,0).Y==-50 &&
                        WallpaperLayer.Fit(400,300,100,100,2).Height==300 && WallpaperLayer.Fit(400,300,100,100,4).X==150,"wallpaper fit geometry");
                    var placement=full.Page.Children.OfType<Border>().SelectMany(b=>((StackPanel)b.Child).Children.OfType<Grid>())
                        .SelectMany(row=>row.Children.OfType<PageComboBox>()).Single(box=>Microsoft.UI.Xaml.Automation.AutomationProperties.GetLabeledBy(box) is TextBlock{Text:"显示方式"});
                    Check(placement.Items.Cast<string>().SequenceEqual(new[]{"填充","适应","拉伸","平铺","居中","跨区"}) &&
                        placement.FontFamily.Source==Look.Font && fieldBox.FontFamily.Source==Look.Font && full.Import.FontFamily.Source==Look.Font,"appearance dropdown, textbox and menu font");
                    Check(full.PreviewKeys.FontFamily.Source==Look.Font,"preview follows font");
                    placement.StartBringIntoView(new BringIntoViewOptions{AnimationDesired=false});
                    await Task.Delay(170);
                    bool dropdownOpened=false;
                    EventHandler<object> onOpened=(_,_)=>dropdownOpened=true;
                    placement.DropDownOpened+=onOpened;
                    try{
                        full.UpdateLayout();
                        placement.Focus(FocusState.Programmatic);
                        placement.IsDropDownOpen=true;await Task.Delay(240);
                        var entry=placement.ContainerFromIndex(1) as ComboBoxItem;
                        Check((placement.IsDropDownOpen || dropdownOpened) && entry?.FontFamily.Source==Look.Font,
                            $"wallpaper dropdown item font opened={placement.IsDropDownOpen} seen={dropdownOpened} item={entry?.FontFamily.Source}");
                    }finally{
                        placement.DropDownOpened-=onOpened;
                        placement.IsDropDownOpen=false;
                    }
                    for(int style=0;style<=5;style++){
                        placement.SelectedIndex=style;full.UpdateLayout();
                        Check(full.BackgroundLayer.Mode==style && compact.BackgroundLayer.Mode==style &&
                            full.BackgroundLayer.Children.Count>=(style==3?2:1) &&
                            Appearance.Parse(System.Text.Json.JsonSerializer.Serialize(Look)).PictureMode==style,"wallpaper layout "+style);
                    }
                    placement.SelectedIndex=3;full.UpdateLayout();
                    var sourceBefore=((Image)full.BackgroundLayer.Children[0]).Source;
                    ApplyAppearance(false);
                    Check(ReferenceEquals(sourceBefore,((Image)full.BackgroundLayer.Children[0]).Source),"appearance edits retain wallpaper tile");
                    placement.SelectedIndex=0;
                    var photo=BackgroundPhoto;Look.Frost=40;await BlurPicture(false);
                    Check(ReferenceEquals(BackgroundPhoto,photo),"reuse background bitmap");
                    int beforeBlur=blurVersion;
                    Look.Frost=60;
                    var cancelledBlur=BlurPicture(false);
                    Look.Frost=30;
                    var queuedBlur=BlurPicture(true);
                    Look.Frost=40;
                    await Task.WhenAll(cancelledBlur,queuedBlur,BlurPicture(false));
                    Check(blurVersion==beforeBlur+1 && pendingBlur==null && blurSlot.CurrentCount==1 &&
                        ReferenceEquals(BackgroundPhoto,photo),"only latest frost request commits and worker is released");
                    Check(Math.Abs(full.Dimming-(dark?.42:0))<.001,"auto dim "+dark);
                    Look.AutoDim=false;ApplyAppearance();Check(full.Dimming==0,"disable dim");
                    Look.AutoDim=true;Look.Palette=3;Look.Custom=0x326699;ApplyAppearance();
                    Check(Accent.R==50 && Accent.B==153,"custom accent");
                    Look.Palette=2;ApplyAppearance();
                    Check(Accent==Extract(await Wallpaper.Read(FileInApp("controller.png"))),"photo accent");
                    full.BuildEditor();
                    await Capture(full,"theme"+(dark?"-dark":""));
                    Check(full.DockPill.Background!=null && full.Editor.Background!=null,"floating controls retain wallpaper contrast");
                    Look.Palette=1;await RefreshPalette();
                    Check(full.appliedColor==Accent && compact.appliedColor==Accent,"desktop wallpaper or system fallback "+dark);
                    var restored=Appearance.Parse(System.Text.Json.JsonSerializer.Serialize(Look));
                    Check(restored.Palette==1 && restored.Custom==0x326699,"saved palette "+dark);
                    Look=new();await LoadPicture("");
                    Check(full.Bind.FontFamily.Source!="Microsoft YaHei UI" && full.FontFamily.Source==Microsoft.UI.Xaml.Media.FontFamily.XamlAutoFontFamily.Source,"restore default font");
                }
            }
        }
        ShowQuick();Tick();await Task.Delay(120);
        compact.UsePad();compact.FocusItem(compact.QuickSchemeToggle);compact.PadPress(1);await Task.Delay(240);
        Check(compact.QuickSchemeOpen && compact.QuickSchemeList.Children.Count==Config.Profiles.Count && compact.QuickAuto.ActualWidth>0 && compact.QuickSchemeAdd.ActualWidth>0,"compact notification shade lists schemes, auto switch and add row");
        await Capture(compact,"compact-shade-dark");
        await CheckShadeFocus();
        compact.PadPress(2);
        Check(!ProtocolVisual.Motion || compact.ShadeMoving && compact.QuickSchemeShade.Opacity>.95 && compact.QuickSchemeOverlay?.IsHitTestVisible!=true,"quick shade retracts from visible state");
        await Task.Delay(260);
        Check(!compact.ShadeMoving && (compact.QuickSchemeOverlay==null || compact.QuickSchemeOverlay.Visibility==Visibility.Collapsed),"shade collapse releases animation");
        Check(!compact.QuickSchemeOpen && HasFocus(compact.QuickSchemeToggle),"circle closes compact scheme shade");
        compact.PadPress(9);await WaitPanel(false);
        Check(FullVisible && !QuickVisible,"Options expands to full");
        full.PadPress(9);await WaitPanel(true);
        Check(QuickVisible && !FullVisible,"Options returns to compact");
        ShowFull();Tick();
        full.Navigate(5);await Task.Delay(210);
        var flowSwitch=Dashboard.PadControls(full.Page).OfType<ToggleSwitch>().Single(x=>Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(x)=="背景流光");
        full.UsePad();full.FocusItem(flowSwitch);full.PadPress(1);
        Check(Look.FlowLight && full.FlowVisible==ProtocolVisual.Motion && compact.FlowVisible==ProtocolVisual.Motion && Appearance.Parse(System.Text.Json.JsonSerializer.Serialize(Look)).FlowLight,"flow toggle and persistence");
        full.UpdateLayout();
        var flowOptions=Dashboard.PadControls(full.Page).OfType<PageComboBox>()
            .Where(c=>Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(c).StartsWith("流光")).ToArray();
        Check(flowOptions.Length==2 && flowOptions.All(c=>c.IsLoaded && c.ActualHeight>0),"flow controls reachable");
        var originalFlow=SharedSurface.FlowOrigin;
        foreach(int i in Enumerable.Range(0,ThemeSurface.Palettes.Length)){
            flowOptions[0].SelectedIndex=i;
            Check(Look.FlowPalette==i && SharedSurface.FlowOrigin==originalFlow,"flow palette preserves animation "+i);
        }
        flowOptions[0].SelectedIndex=2;flowOptions[1].SelectedIndex=2;
        var glass=(Microsoft.UI.Xaml.Media.AcrylicBrush)full.Editor.Background!;
        var levels=Dashboard.PadControls(full.Page).OfType<PageSlider>().ToArray();
        double oldOpacity=levels[0].Value,oldBlur=levels[1].Value;
        levels[0].Value=78;levels[1].Value=76;
        Check(full.Editor.Background is Microsoft.UI.Xaml.Media.AcrylicBrush liveGlass && liveGlass.TintOpacity!=glass.TintOpacity &&
            liveGlass.TintLuminosityOpacity!=glass.TintLuminosityOpacity,"live material changes without closing settings");
        levels[0].Value=oldOpacity;levels[1].Value=oldBlur;
        var restoredLook=Appearance.Parse(System.Text.Json.JsonSerializer.Serialize(Look));
        Check(restoredLook.FlowPalette==2 && restoredLook.FlowSpeed==2,"flow colors and speed persist");
        Check(full.FindName("FloatingStatus")==null && full.Dock.Children.Count==1,"appearance does not restore status capsule");
        full.ExitPad();compact.ExitPad();
        await Capture(full,"flow-settings");
        var flowStatus=Demo with{Mode=OutputMode.XInput,Xbox=true,Note="XInput · 已连接"};
        var beforeFlowMode=Edited.Mode;
        Mode(OutputMode.XInput);
        full.Navigate(Dashboard.OverviewPage);full.Render(flowStatus,"");await Task.Delay(320);await Capture(full,"flow-dark");
        Look.FlowPalette=1;Look.FlowSpeed=1;ApplyAppearance(false);
        await Capture(full,"flow-blue");
        full.Navigate(0);
        await Task.Delay(230);
        var flowAnchor=SharedSurface.FlowOrigin;
        if(ProtocolVisual.Motion){
            var interruptedTheme=SwitchTheme(!dark);
            CancelThemeReveal();
            await interruptedTheme;
            Check(!switching && !irisRunning && !panelHost.Children.Contains(themeCover) && themeCover.Source==null,
                "cancel theme while capturing leaves no overlay");
        }
        async Task VerifyTheme(bool toDark,string name){
            async Task<double> Brightness(){
                var frame=new RenderTargetBitmap();
                await frame.RenderAsync(panelHost);
                var bgra=(await frame.GetPixelsAsync()).ToArray();
                double sum=0;int count=0;
                for(int i=0;i<bgra.Length;i+=4*97){sum+=bgra[i+1];count++;}
                return sum/count;
            }
            void CheckPalette(bool night,string stage){
                if(full.Tab!=Dashboard.OverviewPage || full.ActiveLink is not Dashboard.PlanCallout plan || plan.Tag is not Profile activePlan)return;
                var tone=ProtocolVisual.Tone(activePlan.Mode);
                Check(plan.TextInk==ProtocolTheme.Label(activePlan.Mode,night) && plan.LineInk==tone &&
                    plan.GlowInk==ProtocolTheme.WithAlpha(ProtocolTheme.Glow(tone,night),night?(byte)255:(byte)132),
                    stage+" protocol palette "+name);
            }
            double before=await Brightness();
            Click(CurrentPanel.Theme);
            if(ProtocolVisual.Motion){
                long until=Environment.TickCount64+1700;
                while(Environment.TickCount64<until && !irisRunning)await Task.Delay(8);
                await Task.Delay(125);
                Check(themeCover.ActualWidth==panelHost.ActualWidth && themeCover.ActualHeight==panelHost.ActualHeight &&
                    double.IsNaN(themeCover.Width) && double.IsNaN(themeCover.Height) &&
                    ((Microsoft.UI.Xaml.Media.SolidColorBrush)panelHost.Background).Color==ProtocolTheme.SurfaceBase(!toDark) &&
                    ((Microsoft.UI.Xaml.Media.SolidColorBrush)panelScene.Background).Color==ProtocolTheme.SurfaceBase(toDark),
                    "stretched iris cover keeps previous host color "+name);
                CheckChrome(panelWindow,!toDark,"iris frame "+name,Check);
                Check(irisRunning && irisOrigin.X<CurrentPanel.ActualWidth*.3 && irisOrigin.Y>CurrentPanel.ActualHeight*.65,
                    $"iris starts at theme button {name} {irisOrigin}");
                var inactive=CurrentPanel==full?compact:full;
                Check(inactive.RequestedTheme==(toDark?ElementTheme.Light:ElementTheme.Dark) &&
                    CurrentPanel.RequestedTheme==(toDark?ElementTheme.Dark:ElementTheme.Light),"only visible panel changes during iris "+name);
                CheckPalette(CurrentPanel==full?toDark:!toDark,"mid-reveal");
                var mid=new RenderTargetBitmap();
                await mid.RenderAsync(panelHost);
                var pixels=(await mid.GetPixelsAsync()).ToArray();
                int At(double x,double y)=>pixels[4*((int)(mid.PixelHeight*y)*mid.PixelWidth+(int)(mid.PixelWidth*x))+1];
                int near=At(.03,.84),far=At(.96,.06);
                double midSum=0;int midCount=0;
                for(int i=0;i<pixels.Length;i+=4*97){midSum+=pixels[i+1];midCount++;}
                double middle=midSum/midCount;
                await Capture(panelHost,"theme-"+name,0);
                while(switching && Environment.TickCount64<until)await Task.Delay(10);
                double after=await Brightness();
                Check(toDark?far-near>90:near-far>90,$"iris split {name} near={near}, far={far}");
                Check(toDark?before>middle+5 && middle>after+5:before+5<middle && middle+5<after,
                    $"theme pixels {name} {before:F1} -> {middle:F1} -> {after:F1}");
            }else{
                await Task.Delay(120);
                double after=await Brightness();
                Check(toDark?before>after+5:before+5<after,$"theme pixels {name} {before:F1} -> {after:F1}");
            }
            Check(!ProtocolVisual.Motion || (flowAnchor!=null && ReferenceEquals(flowAnchor,SharedSurface.FlowOrigin)),"theme keeps running flow layers "+name);
            CheckChrome(panelWindow,toDark,"completed iris "+name,Check);
            CheckPalette(toDark,"completed");
            Check(compact.RequestedTheme==full.RequestedTheme && ((Microsoft.UI.Xaml.Media.SolidColorBrush)panelHost.Background).Color==
                ProtocolTheme.SurfaceBase(toDark),"inactive panel and host synchronized "+name);
            Check(!switching && themeCover.Source==null && !panelHost.Children.Contains(themeCover) &&
                CurrentPanel.ActualTheme==(toDark?ElementTheme.Dark:ElementTheme.Light),"theme cleanup "+name);
        }
        await VerifyTheme(false,"full-light");
        full.Navigate(Dashboard.OverviewPage);full.Render(flowStatus,"");await Task.Delay(250);await Capture(full,"flow");
        await VerifyTheme(true,"full-dark");
        ShowQuick();await Task.Delay(180);
        await VerifyTheme(false,"mini-light");
        await VerifyTheme(true,"mini-dark");
        if(ProtocolVisual.Motion){
            var interrupted=SwitchTheme(false);
            long deadline=Environment.TickCount64+2000;
            while(!irisRunning && Environment.TickCount64<deadline)await Task.Delay(10);
            Check(irisRunning,"interrupt during active reveal");
            CancelThemeReveal();
            await interrupted;
            Check(!switching && themeCover.Source==null && !dark &&
                ((Microsoft.UI.Xaml.Media.SolidColorBrush)panelHost.Background).Color==ProtocolTheme.SurfaceBase(false) &&
                full.RequestedTheme==ElementTheme.Light && compact.RequestedTheme==ElementTheme.Light,
                "cancel commits backdrop and inactive dashboard");
            CheckChrome(panelWindow,false,"interrupted iris",Check);
            await SwitchTheme(true);
        }
        Mode(beforeFlowMode);
        Look.FlowLight=false;ApplyAppearance();
        Check(!full.FlowVisible && !compact.FlowVisible,"flow removed from both panels");
        ShowFull();await Task.Delay(180);
        const string path=@"D:\Games\Aurora\Game.exe";
        RenameProfile("常用方案");
        Check(Edited.Title=="常用方案" && compact.Profiles.SelectedItem as string==Edited.Title,"rename global");
        void InvokeMenu(MenuFlyoutItem item){
            var peer=new Microsoft.UI.Xaml.Automation.Peers.MenuFlyoutItemAutomationPeer(item);
            ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer).Invoke();
        }
        full.Navigate(Dashboard.OutputPage);await Task.Delay(200);
        Observe(@"D:\Games\Sample\Sample.exe");
        full.Render(Demo,"");
        Check(full.FindName("QuickBind")==null && full.FindName("RecentApp")==null && full.FindName("ApplySelection")==null &&
            full.FindName("PlanActions")==null && full.FindName("AddGameRow")==null,"manager has no fullscreen, tools or apply commands");
        FullscreenPath=@"D:\Games\Sample\Sample.exe";
        Observe(@"C:\Windows\explorer.exe");
        full.Render(Demo,"");
        full.UpdateLayout();
        Check(RightOf(full.Bind)<BoundsOf(full.Auto).Left && Math.Abs(BoundsOf(full.Bind).Top-BoundsOf(full.Auto).Top)<4 &&
            full.Lifetime.Visibility==Visibility.Collapsed,"add application beside automatic switch, no unbound lifetime");
        full.Navigate(Dashboard.OverviewPage);await Task.Delay(250);
        var prompt=full.FullscreenRoute!;
        Check(prompt!=null && prompt.CaptionText.Text.Contains("快捷添加") && prompt.CaptionText.Text.Contains("Sample") &&
            prompt.FineStroke.StrokeDashArray.Count==2 && full.AddRoute!=prompt,"fullscreen is a separate dashed line with app name");
        Check(!prompt!.Right && prompt.Target.Y==full.RouteLinks.Children.OfType<Dashboard.PlanCallout>().Min(b=>b.Target.Y),"quick add pinned top left");
        await Capture(full,"home-game",260);
        full.SmokeSignalTime=140;
        var promptAnchor=prompt.Current;
        Click(prompt!);await Task.Delay(180);
        Check(ReferenceEquals(prompt.Tag,Edited) && prompt.Current==promptAnchor && prompt.Target==promptAnchor,"first profile replaces the top-left dashed offer");
        Check(Config.Profiles.Count==2 && Edited.Exe==FullscreenPath && AutomaticProfiles,"home quick bind fullscreen behind foreground window");
        Check(full.FullscreenRoute==null && full.AddRoute.Tag==null && (!ProtocolVisual.Motion || full.Signal is {Progress:>0 and <1}),"bound quick line grows into ordinary plan, new stays available");
        await Capture(full,"quick-bind",100);
        full.SmokeSignalTime=null;await Task.Delay(630);
        ClearManual();Config.Profiles.RemoveAt(1);Reload(0);Change();
            ShowQuick();compact.Render(Demo,"");await Task.Delay(160);Click(compact.Bind);await Task.Delay(160);
            Check(!Busy && compact.ActivePicker==null && Config.Profiles.Count==2 && Edited.Exe==FullscreenPath,"compact fullscreen one click add skips picker");
            ShowFull();full.Navigate(Dashboard.OverviewPage);await Task.Delay(180);
        FullscreenPath=path;
        Config.Profiles.RemoveAt(1);Observe(path);Observe("");Reload(0);Change();
        full.Navigate(Dashboard.OverviewPage);await Task.Delay(180);
        full.Render(Demo,"");full.UpdateLayout();
        Click(full.AddRoute);
        await Task.Delay(460);
        Check(full.ActivePicker!=null && Busy,"new plan link opens app picker");
        var create=full.ActivePicker!;
        create.Populate([new(@"E:\Game\Windowed.exe","A window",true,false),new(path,"极光远征",true,false)]);
        Check(create.SelectedPath==path && create.Rows.SelectedIndex==0,"new scheme defaults to fullscreen");
        await Capture(create,"create-scheme");
        create.PadPress(5);await Task.Delay(90);
        create.PadPress(1);await Task.Delay(460);
        Check(!Busy && index==1 && Config.Profiles.Count==2 && Edited.Exe==path,"create game scheme from header");
        Check(Edited.Mode==OutputMode.Direct && Edited.WhileRunning==true,"new game starts direct for its process lifetime");
        Mode(OutputMode.XInput); // Exercise virtual output, tray switching and rename persistence below.
        Click((Button)full.RouteLinks.Children[0]);await Task.Delay(240);
        Check(index==0 && active==Edited && full.ActiveName=="常用方案",$"global label selects global scheme, index={index} live={active?.Title} name={full.ActiveName}");
        await Task.Delay(500);
        bool animateOrb=ProtocolVisual.Motion && Environment.GetCommandLineArgs().Contains("--orb-motion");
        var sameOutput=Edited.Mode==Config.Profiles[1].Mode;
        Click((Button)full.RouteLinks.Children[1]);await Task.Delay(90);
        Check(ReferenceEquals(active,Config.Profiles[1]),"profile click activates second scheme");
        if(ProtocolVisual.Motion)Check(full.Signal!=null && full.Signal==full.ActiveLink &&
            !((Dashboard.PlanCallout)full.RouteLinks.Children[0]).HasSignal,"switch moves signal to newly active plan");
        if(!animateOrb)Check(full.heroOrb!.OutputLift==0 && full.heroOrb.SweepDirectionX==0,"static capture does not animate scheme changes");
        if(animateOrb){
            var orb=full.heroOrb!;
            Check((sameOutput?orb.OutputLift>0 && orb.SweepDirectionX==0:orb.SweepDirectionX==1),
                "profile change picks feedback without replaying entrance");
        }
        await Task.Delay(270);
        var originalMode=Config.Profiles[0].Mode;
        Config.Profiles[0].Mode=Edited.Mode;
        UseProfile(Config.Profiles[0]);await Task.Delay(95);
        if(animateOrb)Check(full.heroOrb!.OutputLift>3 && full.heroOrb.SweepDirectionX==0,"same output bounces without sweep");
        await Task.Delay(255);
        Check(full.heroOrb!.OutputLift==0,"output settles after one bounce");
        Config.Profiles[0].Mode=Edited.Mode==OutputMode.XInput?OutputMode.DS4:OutputMode.XInput;
        UseProfile(Edited);
        if(animateOrb)Check(full.heroOrb.SweepDirectionX==1 && full.heroOrb.OutputLift==0,"different output uses gradient sweep");
        Config.Profiles[0].Mode=originalMode;
        await Task.Delay(320);
        Check(index==1 && active==Edited && compact.Profiles.SelectedIndex==1 && full.ActiveLink==full.RouteLinks.Children[1],"callout activates game in both panels");
        Check(Edited.Name=="" && Edited.Title=="Aurora","new binding starts with application name");
        var gameProfile=Edited;
        var gameLine=(Dashboard.PlanCallout)full.ActiveLink;
        gameLine.SetHover(true);full.UpdateLayout();
        Check(gameLine.ContextFlyout==null && full.DeleteLine.IsEnabled && Math.Abs(full.RenameLine.ActualWidth-24)<.9,"hover shows compact inline commands");
        gameLine.SetHover(false);await Task.Delay(230);
        full.Navigate(Dashboard.OutputPage);await Task.Delay(230);
        full.PlanToolsMenu.ShowAt(full.ProfileRows.Children[1] as FrameworkElement);await Task.Delay(230);
        InvokeMenu(full.PlanToolsMenu.Items.OfType<MenuFlyoutItem>().Single(i=>i.Text=="复制方案"));await Task.Delay(240);
        Check(Config.Profiles.Count==3 && Config.Profiles[2].Detached && !Config.Profiles[2].Apps.Any() &&
            !ReferenceEquals(Config.Profiles[2].Keys,gameProfile.Keys) && active==gameProfile && Edited==gameProfile,"copy retains independent mapping without stealing bindings");
        full.PlanToolsMenu.Hide();full.Navigate(Dashboard.OverviewPage);await Task.Delay(260);
        Config.Profiles.RemoveAt(2);Reload(1);Change();
        full.UsePad();full.FocusItem((Button)full.RouteLinks.Children[0]);full.PadPress(1);await Task.Delay(230);
        full.PadPress(3);
        Check(HasFocus(full.RenameLine) && !full.DeleteLine.IsEnabled,"global cannot be deleted");
        full.PadPress(2);
        Check(active==Config.Profiles[0] && index==0,"pad activates global profile");
        full.Navigate(Dashboard.OutputPage);await Task.Delay(160);
        Observe(path);Observe(@"C:\Windows\explorer.exe");full.Render(Demo,"");
        full.ApplyManagerProfile(1);await Task.Delay(140);
        FullscreenPath="";
        Check(ReferenceEquals(active,gameProfile) && Config.Profiles.Count==2,"apply manager row reuses existing profile");
        Check(ReferenceEquals(ResolveProfile(file=>file==path),gameProfile) && Manual,"manual game running in background");
        Check(ResolveProfile(_=>false).Global && !Manual,"release manual game after simulated exit");
        full.Navigate(Dashboard.OverviewPage);await Task.Delay(150);
        UseProfile(gameProfile);
        Select(0);Observe("");Apply();Tick();
        Check(active==gameProfile && Manual && index==0 && !compact.QuickAuto.IsOn && !full.Auto.IsOn,"manual game survives foreground and edit changes");
        var globalBefore=Edited.Mode;
        // Exercise a mapped controller, not a new profile's default direct ring.
        Mode(OutputMode.XInput,gameProfile);
        var gameBefore=gameProfile.Mode;
        compact.ScrollRoute(-120,3200);
        Check(index==0 && Edited.Mode==globalBefore && gameProfile.Mode!=gameBefore &&
            compact.Profiles.SelectedIndex==1 && full.LiveMode==gameProfile.Mode,
            "compact and dashboard target active game without changing editor");
        compact.ScrollRoute(120,3400);
        full.Render(Demo with{Mode=OutputMode.XInput,Xbox=true,Note="XInput · 已连接"},"");
        await Capture(full,"manual-dark");
        compact.QuickAuto.IsOn=true;Tick();
        Check(active==Config.Profiles[0] && !Manual && full.Auto.IsOn,"quick auto restores matching");
        full.Navigate(Dashboard.OutputPage);await Task.Delay(180);
        Check(full.ProfileRows.Children.Count==2,"manager lists all schemes");
        await CheckManagerMenu();
        full.FocusItem((Button)full.ProfileRows.Children[1]);full.PadPress(1);await Task.Delay(190);
        Check(index==1 && active!=Edited && HasFocus(full.Bind),"manager selects for editing independently");
        full.FocusItem((Button)full.ProfileRows.Children[1]);await Task.Delay(200);
        full.SquareCursor(true,10);full.SquareCursor(false,380);
        Check(!Manual && active!=Edited,"holding square in manager keeps cursor without activating");
        full.PadPress(5);full.FocusItem((Button)full.ProfileRows.Children[1]);
        full.SquareCursor(true,420);full.SquareCursor(false,505);await Task.Delay(130);
        Check(Manual && active==Edited,"square applies highlighted plan");
        full.ApplyManagerProfile(1);
        Check(Manual && active==Edited,"double click activation is idempotent");
        Check(Config.Auto && !full.Snapshot(false,false).Auto,"environment reports effective manual state");
        full.Render(Demo with{Mode=OutputMode.XInput,Xbox=true,Note="XInput · 已连接"},"");
        await Capture(full,"manager-dark");
        full.Auto.IsOn=true;await Task.Delay(130);
        Check(!Manual && AutomaticProfiles,"automatic switch returns to matching");
        full.PadPress(2);Check(full.Tab==Dashboard.OverviewPage && HasFocus(full.SectionLink(Dashboard.OutputPage)),"manager returns to tool row");
        full.ExitPad();full.Navigate(Dashboard.OverviewPage);
        full.ToggleAutomation();
        Check(!AutomaticProfiles && full.heroOrb!.AutoText=="Off","disable automatic in orb");
        full.ToggleAutomation();
        Check(AutomaticProfiles && full.heroOrb!.AutoText=="Auto","enable automatic in orb");
        await Capture(full,"orb-auto",215);
        full.UpdateLayout();full.UsePad();full.FocusItem((Button)full.RouteLinks.Children[1]);full.PadPress(1);await Task.Delay(190);
        Check(ReferenceEquals(active,gameProfile) && !AutomaticProfiles && full.heroOrb!.AutoText=="Off","manual scheme shows Off");
        await Capture(full,"manual-selection");
        await Task.Delay(800);
        Check(full.heroOrb!.AutoText=="","orb restores protocol glyph");
        full.Navigate(Dashboard.SoundPage);await Task.Delay(290);
        int priorLevel=gameProfile.Rumble;
        full.HomeRumble.Value=43;
        Check(gameProfile.Rumble==43 && !full.HomeMic.IsEnabled,"home rumble updates active profile; no real mic in smoke");
        full.HomeRumble.Value=priorLevel;
        full.Navigate(Dashboard.OverviewPage);await Task.Delay(280);
        Mode(OutputMode.XInput,gameProfile);
        OnTrayScroll(120,default);
        Check(gameProfile.Mode==OutputMode.Direct,"tray wheel retains direct");
        OnTrayScroll(-120,default);
        Check(gameProfile.Mode==OutputMode.XInput,"tray wheel leaves direct");
        var beforeTray=gameProfile.Mode;
        OnTrayScroll(-60,default);
        Check(gameProfile.Mode==beforeTray,"tray high resolution partial step");
        OnTrayScroll(-60,default);
        Check(gameProfile.Mode!=beforeTray && toastLabel.Text.Contains(Dashboard.OutputName(gameProfile.Mode)),"tray changes active output and updates label");
        Check(!ProtocolVisual.Motion || toastMotion!=null,"tray capsule starts island animation");
        await CheckToast(Check);
        OnTrayScroll(120,default);Check(gameProfile.Mode==beforeTray,"tray reverse restores mode");
        AnimateToast(false);
        Check(!ProtocolVisual.Motion || toastMotion!=null,"tray capsule exit animates");
        await Task.Delay(360);Check(!routeToast!.Visible,"tray capsule closes");
        full.ExitPad();SetAutomaticProfiles(true);
        gameProfile.WhileRunning=false;
        Select(0);Observe(path);Apply(true);
        ToggleFnPanel();
        Check(ReferenceEquals(Edited,gameProfile) && compact.Profiles.SelectedIndex==index,"Fn edits active game profile");
        padPanel=compact;Observe("");Apply();
        Check(ReferenceEquals(active,gameProfile),"panel focus keeps foreground-only game profile");
        ToggleFnPanel();padPanel=null;
        Check(!QuickVisible,"Fn closes quick panel");
        ShowFull();padPanel=full;
        ReturnToGame();
        Check(!FullVisible && padPanel==null && !quitting,"return to game hides full panel without quitting");
        ShowFull();
        gameProfile.WhileRunning=true;
        Tick();
        full.Navigate(6);
        Check(full.ToolStandby.Visibility==Visibility.Collapsed && !full.ToolsExpanded,"settings hide profile tools");await Capture(full,"support-dark");
        var links=full.Page.Children.OfType<Border>().Select(b=>(StackPanel)b.Child)
            .SelectMany(g=>g.Children.OfType<StackPanel>()).SelectMany(panel=>panel.Children.OfType<HyperlinkButton>()).ToArray();
        Check(links.All(link=>link.Padding.Left>=8 && link.ActualHeight>=31),"padded links without reveal outlines");
        Check(links.Length==3 && links.All(link=>link.ActualWidth>0 && link.NavigateUri.Scheme=="https")
            && links[0].NavigateUri.AbsoluteUri==Release.Latest && links[1].NavigateUri.AbsoluteUri==Dashboard.NewIssue
            && links[2].NavigateUri.AbsoluteUri==Dashboard.Repository,"GitHub support links");
        Check(!Automatic && full.CheckUpdate!.IsEnabled && full.InstallUpdate!.Visibility==Visibility.Collapsed,"manual update by default");
        Check(RetryCheck(100,new(false,true),new System.Net.Http.HttpRequestException())==21600100 &&
            RetryCheck(100,new(false,true),new TaskCanceledException())==21600100 &&
            RetryCheck(100,new(false,false),new TimeoutException())==long.MaxValue &&
            RetryCheck(100,new(false,true),new InvalidDataException())==100+Interval,"update retry respects preferences");
        Check(Updates.Startup && !Updates.Preview && NextCheck(100,Updates,true)==5100 &&
            NextCheck(100,new(false),true)==long.MaxValue && NextCheck(100,new(false,true),true)==100+Interval,"independent startup preference");
        var prefs=new UpdateOptions(false,true,true);
        Check(UpdateOptions.Parse(System.Text.Json.JsonSerializer.Serialize(prefs))==prefs,"persist preview channel and switches");
        full.AutoUpdate!.IsOn=true;
        Check(Automatic,"opt into updates");full.AutoUpdate.IsOn=false;
        Check(!Automatic && !SafeToRestart(true,false,false,false,false,true)
            && !SafeToRestart(false,false,true,false,false,true) && !SafeToRestart(false,false,false,true,false,false)
            && !SafeToRestart(false,false,false,false,false,false) && SafeToRestart(false,false,false,false,true,false)
            && SafeToRestart(false,false,false,false,false,true),"defer when busy or mapping");
        byte[] bytes=[12,2,34,71,90];
        string digest=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        string assetName="D2X-0.0.10-Setup.exe";
        string Remote(string hash,string repository,bool preview=false,bool draft=false)=>System.Text.Json.JsonSerializer.Serialize(new{
            tag_name="v0.0.10",draft,prerelease=preview,assets=new[]{new{name=assetName,size=bytes.Length,digest="sha256:"+hash,
                browser_download_url=repository+"/releases/download/v0.0.10/"+assetName}}});
        var local=new BuildId(new Version(0,0,9));
        var release=Release.Parse(Remote(digest,Dashboard.Repository),local)!;
        Check(release.Version==new BuildId(new Version(0,0,10)) && Release.Parse(Remote(digest,Dashboard.Repository),release.Version)==null
            && Release.Parse(Remote(digest,Dashboard.Repository),new BuildId(new Version(0,1,0)))==null,"numeric stable versions only");
        Check(Release.Parse(Remote(digest,Dashboard.Repository,true),local)==null &&
            Release.Parse(Remote(digest,Dashboard.Repository,false,true),local)==null,"skip draft and preview");
        var stable=Remote(digest,Dashboard.Repository);
        var beta=Remote(digest,Dashboard.Repository,true).Replace("0.0.10","0.0.11-preview.2");
        var feed="["+stable+","+beta+","+beta.Replace("preview.2","preview.10")+"]";
        Check(Release.Parse(feed,local)!.Version==release.Version && Release.Parse(feed,local,true)!.Version.ToString()=="0.0.11-preview.10","preview channel includes stable and ranks numerically");
        var rc=new BuildId(new Version(0,0,10),2);
        Check(Release.Parse(stable,rc)!.Version==release.Version && Release.Parse(beta,rc)==null &&
            Release.Parse(stable,BuildId.Read("0.0.11-preview.2")!.Value)==null,"graduate to stable without downgrading");
        Check(BuildId.Read("0.0.11-preview.0")==null && BuildId.Read("0.0.11-preview.3+foo")==null && BuildId.Current.Core.Build>=0,"canonical build id");
        foreach(bool timeout in new[]{false,true}){
            using var fixtureHandler=new UpdateFixture(timeout);
            using var client=new System.Net.Http.HttpClient(fixtureHandler);
            var budget=new UpdateRound(client);
            bool stopped=false;
            try{
                using var metadata=await budget.Get(new Uri(Release.Api),default);
                using var response=await budget.Open(release.Url,default);
            }catch(InvalidOperationException)when(!timeout){stopped=true;}
            catch(OperationCanceledException)when(timeout){stopped=true;}
            Check(stopped && fixtureHandler.Calls==budget.Requests && budget.Requests==(timeout?1:3),
                timeout?"stop immediately on timeout":"three requests including metadata and redirects");
        }
        foreach(var bad in new[]{Remote("",Dashboard.Repository),Remote(digest,"https://example.org")}){
            bool refused=false;try{Release.Parse(bad,local);}catch(InvalidDataException){refused=true;}
            Check(refused,"reject untrusted asset or missing hash");
        }
        using(var result=new MemoryStream()){
            await release.VerifyCopy(new MemoryStream(bytes),result,default);
            Check(result.ToArray().SequenceEqual(bytes),"verified download");
        }
        foreach(var bad in new[]{bytes[..2],new byte[bytes.Length],new byte[bytes.Length+1]}){
            bool refused=false;try{await release.VerifyCopy(new MemoryStream(bad),Stream.Null,default);}catch(InvalidDataException){refused=true;}
            Check(refused,"reject corrupt download");
        }
        Check(full.DebugFolder()!=null,"folder picker created");
        full.Navigate(6);
        var fixture=Directory.CreateDirectory(FileInApp("support-"+Guid.NewGuid().ToString("N"))).FullName;
        var stamp=new DateTimeOffset(2026,1,2,3,4,5,TimeSpan.Zero).AddTicks(1234567);
        Events.Record(new(Demo.Raw!.Value with{Bits=2},OutputMode.XInput,new Output(0x1000,0,0,0,0,0,0),
            Received:stamp,Submitted:stamp.AddTicks(3333)),2300,stamp.AddMilliseconds(8));
        var masked=DebugReport.Mask("at 12:34:56 [2001:db8::abcd]:443 fe80::1%7 ::ffff:192.0.2.1\npath=..\\Aurora\\a.exe\n./private/store\nlogs\\private.txt");
        Check(masked.Contains("12:34:56") && !masked.Contains("abcd") && !masked.Contains("fe80") &&
            !masked.Contains("192.0") && !masked.Contains("Aurora") && !masked.Contains("private"),"mask ipv6 and relative paths");
        var logs=new[]{"helper.log","helper.log.old","setup.log","setup.log.old"};
        var original=string.Join("\n",Enumerable.Range(1,610).Select(n=>$"{n} event"))+
            "\nWarning D:\\Games\\Aurora\\Game.exe\nHID\\VID_054C&PID_0DF2\\TESTSERIAL\nlast-event";
        foreach(var name in logs)File.WriteAllText(Path.Combine(fixture,name),original);
        var savedGeneral=General;
        General=General with{SteamConfig=@"C:\Users\PrivateSteamFixture\Steam\config\config.vdf"};
        var data=full.Snapshot(true,true);
        General=savedGeneral;
        string bundle=await Task.Run(()=>data.Export(fixture,fixture,false));
        string ReadZip(System.IO.Compression.ZipArchive zip,string name){
            using var reader=new StreamReader(zip.GetEntry(name)!.Open());return reader.ReadToEnd();
        }
        using(var zip=System.IO.Compression.ZipFile.OpenRead(bundle)){
            Check(zip.Entries.All(e=>!e.FullName.Contains("..") && !e.FullName.Contains('\\')),"safe zip names");
            foreach(var item in zip.Entries){
                var body=ReadZip(zip,item.FullName);
                Check(!body.Contains("Game.exe") && !body.Contains("Aurora") && !body.Contains("TESTSERIAL") &&
                    !body.Contains("controller.png"),"masked "+item.FullName);
                if(item.Name.EndsWith(".json")){
                    using var doc=System.Text.Json.JsonDocument.Parse(body);
                    var root=doc.RootElement;
                    Check(item.Name switch{
                        "system.json"=>root.GetProperty("Windows").GetString()!.Length>0,
                        "components.json"=>root[0].GetProperty("Name").GetString()=="ViGEmBus",
                        "devices.json"=>root.TryGetProperty("XInputSlotsUsed",out _),
                        "status.json"=>root.TryGetProperty("Actual",out _),
                        "settings.json"=>root.GetProperty("Profiles")[1].GetProperty("Options").GetProperty("Exe").GetString()=="",
                        "manifest.json"=>root.GetProperty("OperationCount").GetInt32()>0,
                        _=>false
                    },"populated "+item.Name);
                }
            }
            Check(logs.All(n=>ReadZip(zip,"logs/"+n).StartsWith("1 event") && ReadZip(zip,"logs/"+n).EndsWith("last-event")),"no log tail truncation");
            var summary=ReadZip(zip,"environment.md");
            Check(summary.Contains("### D2X") && summary.Contains("HidHide") && !summary.Contains("按下") && !summary.Contains("event"),"public issue summary");
            var ops=ReadZip(zip,"logs/operations.log");
            using var entry=System.Text.Json.JsonDocument.Parse(ops.TrimEnd().Split('\n').Last());
            var row=entry.RootElement;
            Check(row.GetProperty("Received").GetDateTimeOffset()==stamp && row.GetProperty("Submitted").GetDateTimeOffset()==stamp.AddTicks(3333)
                && row.GetProperty("Mapped").GetString()!.Contains("A 按下") && row.GetProperty("Raw").GetString()!.Contains("× 叉"),"input and submission timestamps in debug log");
            Check(!ReadZip(zip,"settings.json").Contains("PrivateSteamFixture"),"diagnostic zip excludes Steam configuration path");
            Check(ReadZip(zip,"settings.json").Contains("KeyboardKeys") && ReadZip(zip,"settings.json").Contains("TriggerEffects"),"all profile settings");
        }
        var rawData=full.Snapshot(true,false);
        var rawZip=await Task.Run(()=>rawData.Export(fixture,fixture,true));
        using(var zip=System.IO.Compression.ZipFile.OpenRead(rawZip)){
            Check(zip.GetEntry("logs/operations.log")==null && logs.All(n=>ReadZip(zip,"logs/"+n)==original),"original logs optional without key history");
        }
        Check(bundle!=rawZip && !Directory.EnumerateFiles(fixture,"*.partial").Any(),"unique complete ZIP files");
        Events.Clear(true);
        full.Navigate(0);
        Check(Edited.Xbox && compact.Profiles.SelectedIndex==Config.Profiles.IndexOf(active!) && full.Profiles.SelectedIndex==1,"profile sync with independent editor");
        full.Navigate(Dashboard.OutputPage);await Task.Delay(220);
        full.UsePad();full.FocusItem(full.RenameSelection);full.PadPress(1);await Task.Delay(340);
        Check(Busy && full.PadDialog?.Title is "重命名方案","rename routed to controller dialog");
        var renameDialog=full.PadDialog!;
        Check(renameDialog.Background==null && renameDialog.BorderThickness==new Thickness(0) &&
            renameDialog.HostCard!=null && renameDialog.HostCard.surface.BorderThickness==new Thickness(1) &&
            renameDialog.HostCard.surface.CornerRadius.TopLeft==14,
            "CommandDialog uses single FloatingCard border");
        var nameInput=((StackPanel)renameDialog.Content).Children.OfType<TextBox>().Single();
        nameInput.Text="极光远征";
        await Capture(renameDialog,"rename");
        full.PadPress(2);await Task.Delay(430);
        Check(!Busy && full.PadDialog==null,"circle dismisses rename without saving");full.ExitPad();
        Check(Edited.Name=="" && nameInput.MaxLength==Profile.MaxNameLength && full.RenameSelection.Visibility==Visibility.Visible,"cancel rename");
        full.Navigate(0);
        var beforeRename=full.MappingTiles;
        RenameProfile("  极光远征  ");
        Check(full.BoundApp.Text=="Aurora" && ToolTipService.GetToolTip(full.BoundApp) as string==Path.GetDirectoryName(path),"binding shows application and folder after rename");
        Check(Edited.Title=="极光远征" && gameProfile.Title==Edited.Title && compact.Profiles.SelectedItem as string==active!.Title &&
            full.Profiles.SelectedItem as string==Edited.Title && ReferenceEquals(beforeRename,full.MappingTiles),"sync edited name without rebuilding controls");
        Check(Edited.Exe==path && ReferenceEquals(Config.Match(path),Edited) && Edited.Xbox,"renaming preserves game binding and mode");
        var namedFile=Path.Combine(fixture,"named-profiles.json");
        Config.Save(namedFile);
        var namedProfiles=Settings.Load(namedFile);
        Check(namedProfiles.Match(path).Title==Edited.Title && namedProfiles.Profiles[0].Title=="常用方案","named profile round trip");
        var maskedSettings=DebugReport.SettingsSnapshot(this);
        Check(!maskedSettings.Contains("极光远征") && !maskedSettings.Contains("常用方案"),"no custom names in support settings");
        await Capture(full,"named-profile");
        RenameProfile("   ");
        Check(Edited.Title=="Aurora" && Edited.Exe==path,"empty name restores application name");
        Config.Profiles[0].Name="";Reload(index);
        full.Navigate(3);
        Check(full.Tab==Dashboard.OverviewPage,"retired page falls back to overview");
        full.Navigate(2);
        Check(full.Tab==Dashboard.OverviewPage,"removed motion page cannot reopen");
        Edited.Rumble=21;
        full.Navigate(0);
        Check(Edited.Rumble==21 && Config.Profiles[0].Rumble==80,"independent values");
        Check(full.Lifetime.SelectedIndex==1 && Edited.WhileRunning==true,"default process lifetime");
        full.Lifetime.SelectedIndex=0;
        Check(!Edited.RunsInBackground(Edited.Exe,true) && Edited.WhileRunning==true,"application timing leaves profile default intact");
        full.Lifetime.SelectedIndex=1;
        foreach(var mode in Enum.GetValues<OutputMode>()){
            Mode(mode);
            Check(Edited.Mode==mode && Config.Profiles[0].Mode==OutputMode.Direct,"output "+mode);
        }
        Mode(OutputMode.DS4);Save();active=Edited;
        full.Navigate(0);
        full.Render(Demo with{Note="DS4 · 已连接",Mode=OutputMode.DS4,Name=Edited.Title},"");
        await Capture(full,"ds4-map-dark");
        full.Navigate(1);Tick();
        full.Render(Demo with{Note="DS4 · 已连接",Mode=OutputMode.DS4,Name=Edited.Title},"");
        await Capture(full,"application-dark");
        full.AdaptiveSwitch!.IsOn=false;full.EffectMode[0].SelectedIndex=2;full.EffectMode[1].SelectedIndex=3;
        await Task.Delay(100);
        full.ApplyEffects!.StartBringIntoView(new BringIntoViewOptions{AnimationDesired=false,VerticalAlignmentRatio=1});
        await Capture(full,"profile-triggers-dark");
        full.Navigate(0);
        Mode(OutputMode.XInput);
        full.Render(Demo with{Note="XInput · Game Bar",Mode=OutputMode.XInput,Xbox=true,Name=Edited.Title,
            Mapped=new Output(0x1108,45,192,16000,12500,0,0)},"");
        await Capture(full,"gamebar-dark");
        Mode(OutputMode.Direct);full.Navigate(Dashboard.OverviewPage);await Task.Delay(240);
        await Task.Delay(320);
        Check(full.heroOrb!.MiddleAt(full.heroOrb.InputCenter) && Paused && !Edited.Xbox,"pause from input circle");
        await Task.Delay(520);
        Check(full.heroOrb.MiddleAt(full.heroOrb.InputCenter) && !Paused,"resume from input circle");
        SetManage(true);
        Check(compact.heroOrb!.IsHitTestVisible && full.ManageDevice.IsEnabled && !Edited.Virtual && compact.QuickAuto.IsEnabled,"direct available under takeover");


        Mode(OutputMode.Keyboard);full.Navigate(0);await Task.Delay(180);
        Check(Edited.Mode==OutputMode.Keyboard && full.Tab==0 && full.MappingTiles?.Children.Count==25 && full.MappingLayer==null,"keyboard mapping page");
        var source=(Grid)full.MappingTiles!.Children[1];
        var keyButton=(Button)source.Children[2];
        Click(keyButton);await Task.Delay(260);
        var keyDialog=full.ShortcutEditor!;
        var keyGrid=(Grid)keyDialog.Content;
        Check(keyGrid.Children.Count==KeyboardOutput.Labels.Count && keyGrid.ActualWidth>=390 &&
            keyGrid.Background==null && keyDialog.Background==null && keyDialog.BorderThickness==new Thickness(0) &&
            keyDialog.HostCard!=null && keyDialog.HostCard.surface.BorderThickness==new Thickness(1) &&
            keyDialog.HostCard.surface.CornerRadius.TopLeft==14,
            "keyboard palette layout and single FloatingCard border");
        Check(keyGrid.Children.Cast<Button>().TakeLast(5).Select(b=>(int)b.Tag).SequenceEqual(new[]{1,2,4,5,6}),
            "keyboard mouse VK targets");
        await Capture(keyGrid,"keyboard-keys-dark");
        Click(keyGrid.Children.Cast<Button>().Single(x=>(int)x.Tag==32));await Task.Delay(210);
        Check(Edited.KeyboardKeys[1]==32 && Edited.Keys[1]==1 && Config.Profiles[0].KeyboardKeys[1]==0,"assign one keyboard key independently");
        active=Edited;
        full.Render(Demo with{Mode=OutputMode.Keyboard,Note="键盘 · 等待前台"},"");
        Check(!full.OutputReady,"keyboard waiting for focus");
        await Capture(full,"keyboard-dark");
        full.Navigate(1);
        var checkKeys=Demo with{Mode=OutputMode.Keyboard,Note="键盘",Raw=Demo.Raw!.Value with{Bits=3<<14,LT=1,RT=255}};
        full.Render(checkKeys,"");
        Check(full.AxisView is {Live:true} keyGraph && keyGraph.TriggerReadout(0).EndsWith("松开") &&
            keyGraph.TriggerReadout(1).EndsWith("触发"),"keyboard preview uses digital threshold");
        await Capture(full,"keyboard-axes-dark");
        full.UpdateLayout();
        var touchPanel=full.Page.Children.OfType<StackPanel>().Single(x=>x.Tag is "touchpad");
        var touchToggle=Dashboard.PadControls(touchPanel).OfType<ToggleSwitch>().First();
        Check(!full.SectionTitle.IsTextTrimmed && !touchToggle.IsOn,"keyboard touchpad title fits and defaults off");
        touchToggle.IsOn=true;full.UpdateLayout();
        Check(Edited.TouchMouse && Dashboard.PadControls(touchPanel).Count()==6,"keyboard touchpad controls");
        touchToggle.IsOn=false;
        full.Render(checkKeys with{Raw=null},"");
        Check(!full.AxisView!.Live,"disconnect clears preview");
        TogglePause();await Task.Delay(90);
        full.Render(checkKeys,"");
        Check(!full.AxisView!.Live,"pause ignores stale frames");
        full.Navigate(Dashboard.OverviewPage);full.Render(checkKeys,"");
        Check(!full.OutputReady && full.OutputModel.Text=="已暂停","stale frame cannot override pause");
        Check(Paused && Edited.Mode==OutputMode.Keyboard && full.InputModel.Text=="已暂停","pause preserves keyboard mode");
        full.Navigate(0);
        full.Navigate(Dashboard.OutputPage);await Task.Delay(140);
        Mode(OutputMode.Direct);await Task.Delay(110);
        Check(Paused && Edited.Mode==OutputMode.Direct,"editing does not resume paused output");
        Save();
        await Capture(full,"binding-dark");
        var bound=full.BoundApp;
        Check(bound.ActualWidth>0 && bound.ActualHeight>0 && !bound.IsTextTrimmed && bound.Text=="Aurora" &&
            RightOf(bound)<BoundsOf(full.Lifetime).Left && full.Lifetime.ActualHeight>0 &&
            RightOf(full.Lifetime)<BoundsOf(full.Remove).Left && Math.Abs(BoundsOf(full.Lifetime).Top-BoundsOf(full.Remove).Top)<1,
            $"bound app, timing, remove in one row {bound.Text} width={bound.ActualWidth}");
        TogglePause();
        Check(Manage && !Edited.Effective(true,false).Managed && Edited.KeyboardKeys[1]==32,"direct takes precedence, keeps key bindings");
        var direct=new Status(Note:"直连"){Released=true};
        full.Navigate(Dashboard.OverviewPage);
        ShowQuick();compact.Render(direct,"");full.Render(direct,"");
        Check(compact.MiniOutputModel.Text=="直连" && full.OutputModel.Text=="直连" && compact.Model.Text=="等待手柄","direct is not a physical model or missing output");
        await Capture(compact,"direct-dark");
        ShowFull();
        active=Config.Profiles[0];
        full.Navigate(Dashboard.OverviewPage);
        full.Render(Demo with{Note="XInput · 已连接",Mode=OutputMode.XInput,Xbox=true},"");
        Check(full.ActiveName==active.Title && full.OutputModel.Text=="Xbox 360" &&
            full.LiveMode==active.Mode,"dashboard controls follow active scheme independently of manager");
        await Capture(full,"overview-game-dark");
        full.Navigate(4);Tick();
        full.Render(Demo with{Note="XInput · 全局接管",Mode=OutputMode.XInput,Xbox=true,Managed=true,Name=Edited.Title},"");
        await Capture(full,"takeover-dark");
        SetManage(false);
        Check(!Manage && !Edited.Virtual && !full.HomeScroll.IsEnabled && !full.ManageDevice.IsEnabled,
            "settings protect underlying output buttons without changing direct");
        full.Navigate(Dashboard.OverviewPage);await Task.Delay(280);
        Check(full.HomeScroll.IsEnabled && full.ManageDevice.IsEnabled && !Edited.Virtual && compact.QuickAuto.IsEnabled,"restore direct");
        ShowQuick();await Task.Delay(150);
        var picker=new GamePicker(Config,path,create:true){RequestedTheme=compact.RequestedTheme};
        InterfaceFont.Dialog(picker);
        var scan=await Task.Run(picker.Scan);
        log.WriteLine($"Readable processes: {scan.Length}");
        string? target=Environment.GetCommandLineArgs().FirstOrDefault(s=>s.StartsWith("--verify-app="))?.Substring(13);
        if(!string.IsNullOrEmpty(target)){
            var found=scan.FirstOrDefault(p=>p.Windowed && string.Equals(Path.GetFileName(p.Exe),target,StringComparison.OrdinalIgnoreCase));
            Check(found!=null,"running window visible in picker");
            var sample=new Settings();
            var selected=sample.Profiles[sample.Bind(found!.Exe)];
            var foreground=Native.Foreground();
            log.WriteLine("Live foreground matches requested app: "+string.Equals(foreground,found.Exe,StringComparison.OrdinalIgnoreCase));
            var livePaths=await Task.Run(()=>Snapshot([found.Exe]));
            Check(sample.Resolve(found.Exe,null,livePaths.Contains)==selected,"live game exact binding");
            Check(sample.Resolve("",null,livePaths.Contains)==selected,"live background startup");
            selected.WhileRunning=null;
            Check(sample.Resolve("",selected,livePaths.Contains)==sample.Profiles[0],"return to global");
            sample.KeepRunning=true;
            Check(sample.Resolve("",selected,livePaths.Contains)==selected,"live game background retention");
        }
        picker.Populate([new(path,"极光远征",true,true),new(@"E:\Library\Orbit\Game.exe","Orbit",true,false),
            new(@"E:\Games\山地拉力\Rally.exe","山地拉力",true,false),new(path,"",false,true),new(@"C:\Games\启动器\Launcher.exe","",false,false)]);
        void CheckSearch(GamePicker dialog,string label){
            var commands=new[]{"PrimaryButton","SecondaryButton","CloseButton"}.Select(name=>dialog.Command(name)).ToArray();
            Check(commands.All(b=>b!=null && b.CornerRadius.TopLeft==20 && b.ActualHeight>=39.5),
                "dialog command radius x height "+label+" "+string.Join("/",commands.Select(b=>$"{b?.CornerRadius.TopLeft}x{b?.ActualHeight:F1}")));
            var q=dialog.Query;
            var b=dialog.RefreshButton;
            var icon=dialog.RefreshGlyph;
            var center=icon.TransformToVisual(b).TransformPoint(new(icon.ActualWidth/2,icon.ActualHeight/2));
            Check(icon.ActualWidth>0 && Math.Abs(center.X-b.ActualWidth/2)<1 && Math.Abs(center.Y-b.ActualHeight/2)<1,label+" glyph centered");
            var pos=b.TransformToVisual(q).TransformPoint(new Windows.Foundation.Point());
            var count=dialog.CountLabel;
            var apps=dialog.BackgroundApps;
            var text=count.TransformToVisual(q).TransformPoint(default);
            var check=apps.TransformToVisual(q).TransformPoint(default);
            var list=dialog.Rows.TransformToVisual(q).TransformPoint(default);
            Check(pos.Y>=q.ActualHeight+7 && Math.Abs(pos.X)<1 && q.ActualWidth>180 &&
                list.Y>=pos.Y+b.ActualHeight+7,label+" refresh below search gap="+(pos.Y-q.ActualHeight).ToString("0.0"));
            Check(text.X>=pos.X+b.ActualWidth+7 && check.X>=text.X+count.ActualWidth+7 &&
                check.X+apps.ActualWidth<=q.ActualWidth+1 && count.ActualWidth>0,label+$" toolbar separated [width {q.ActualWidth:0.0}, count {text.X:0.0}+{count.ActualWidth:0.0}, options {check.X:0.0}+{apps.ActualWidth:0.0}]");
        }
        var shown=compact.ExpandCommand(picker);await Task.Delay(300);
        CheckSearch(picker,"quick");
        await Capture(compact,"picker-create",130);
        Check(picker.Rows.Items.Count==3 && !picker.Rows.IsItemClickEnabled,"new plan filters windows without single-click confirmation");
        Check(picker.Rows.Items.Cast<ListViewItem>().All(row=>row.Tag is GamePicker.Entry item &&
            !item.Details.Contains(".exe",StringComparison.OrdinalIgnoreCase) && item.Caption!="未命名应用"),"picker displays only app names and directories");
        picker.Query.Text="山地拉力";picker.Filter();
        Check(picker.Rows.Items.Count==1 && picker.SelectedPath!.EndsWith("Rally.exe"),"application label resolves to executable");
        picker.Query.Text="";picker.Filter();
        picker.Rows.SelectedIndex=0;
        Check(picker.SelectedPath==path,"fullscreen process first");
        picker.Rows.SelectedIndex=-1;
        await Capture(picker,"picker-dark");
        picker.Query.Text=@"E:\Library\Orbit\Game.exe";picker.Filter();
        picker.RefreshState(true);
        await Task.Delay(140);
        CheckSearch(picker,"quick filled busy");
        await Capture(picker,"picker-quick-busy");
        picker.RefreshState(false);
        picker.Query.Text="极光";picker.Filter();
        Check(picker.SelectedPath==path,"title search");
        picker.Query.Text="";picker.BackgroundApps.IsChecked=true;picker.Filter();
        Check(picker.Rows.Items.Count==4,"background and deduplication");
        picker.Hide();await shown;
        ShowFull();await Task.Delay(150);
        var wide=new GamePicker(Config){RequestedTheme=ElementTheme.Light};
        InterfaceFont.Dialog(wide);
        wide.Populate([]);
        var wideShown=full.ExpandCommand(wide);await Task.Delay(350);
        CheckSearch(wide,"full");
        wide.RefreshState(true);
        wide.Query.Text="Game.exe";
        await Task.Delay(100);
        CheckSearch(wide,"busy");
        await Capture(wide,"picker-busy");
        wide.RefreshState(false);
        wide.Query.Text="";
        await Capture(wide,"picker-light");
        ((StackPanel)wide.Content).Width=226;
        wide.Query.Text=@"E:\Games\A very long directory\Game.exe";
        wide.Query.Focus(FocusState.Programmatic);
        await Task.Delay(150);
        CheckSearch(wide,"narrow filled");
        await Capture(wide,"picker-narrow");
        wide.Hide();await wideShown;
        full.Navigate(Dashboard.OutputPage);await Task.Delay(220);
        foreach(var panel in new[]{compact,full}){
            if(panel==compact)ShowQuick();else ShowFull();
            await Task.Delay(120);
            panel.UsePad();
            panel.FocusItem(panel.Bind);
            Check(ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(panel.XamlRoot),panel.Bind),"pad reaches visible binding button");
            panel.PadPress(1);
            // Opened sets the initial pad focus using the current row count.
            // Populate only after the empty picker has focused its toolbar.
            long openBy=Environment.TickCount64+1200;
            while(Environment.TickCount64<openBy && (panel.ActivePicker is not {} activePicker || !HasFocus(activePicker.BackgroundApps)))
                await Task.Delay(8);
            var game=panel.ActivePicker;
            Check(Busy && game!=null,"pad opens binding dialog");
            Check(HasFocus(game!.BackgroundApps) && game.Rows.Items.Count==0,
                $"empty picker focuses toolbar small={panel==compact} focus={Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(panel.XamlRoot)?.GetType().Name}");
            game.Populate([new(path,"极光远征",true,true),new(@"E:\Library\Orbit\Game.exe","Orbit",true,false)]);
            panel.PadPress(5);await Task.Delay(140);
            Check(game.Rows.SelectedIndex==0 && !game.Accepted,$"picker takes focus from toolbar small={panel==compact} index={game.Rows.SelectedIndex} focus={Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(panel.XamlRoot)?.GetType().Name}");
            panel.PadPress(5);await Task.Delay(130);
            Check(game.Rows.SelectedIndex==1 && !game.Accepted,"pad moves between apps");
            await Capture(game,panel==compact?"pad-picker":"pad-picker-full");
            panel.PadPress(5);await Task.Delay(80);
            Check(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(panel.XamlRoot) is Button,"picker footer focus");
            panel.PadPress(4);panel.PadPress(4);
            Check(game.Rows.SelectedIndex==0,"picker returns to list");
            panel.PadPress(4);panel.PadPress(7);panel.PadPress(1);
            Check(game.BackgroundApps.IsChecked==true,"picker toggles background apps");
            panel.PadPress(5);
            panel.PadPress(panel==compact?2:1);await Task.Delay(450);
            Check(!Busy && panel.ActivePicker==null && game.Accepted==(panel==full),"pad closes picker and returns control");
            Check(ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(panel.XamlRoot),panel.Bind),"picker restores visible trigger focus");
            panel.ExitPad();
        }
        Check(Config.Bind(path.ToUpperInvariant())==1 && Edited.Rumble==21,"binding reuse");
        const string secondary=@"E:\Library\Extra\Online.exe";
        Click(full.Bind);await Task.Delay(450);
        var addApp=full.ActivePicker!;
        addApp.Populate([new(path,"极光远征",true,true),new(secondary,"Online",true,false)]);
        var clickedRow=addApp.Rows.Items.Cast<ListViewItem>().Single(r=>r.Tag is GamePicker.Entry e && e.Exe==secondary);
        addApp.Rows.SelectedIndex=1-addApp.Rows.Items.IndexOf(clickedRow);
        addApp.UpdateLayout();
        Check(!addApp.Accepted && addApp.SelectedPath==path,"selecting a different row does not bind it");
        InvokeAppRow(clickedRow);
        long boundBy=Environment.TickCount64+3000;
        while(Busy && Environment.TickCount64<boundBy)await Task.Delay(16);
        Check(!Busy && Config.Profiles.Count==2 && index==1 && Edited.Includes(secondary) && full.ExtraBindings.Children.Count==1,"picker adds to existing profile");
        var extraTiming=(PageComboBox)((Grid)full.ExtraBindings.Children[0]).Children[1];
        int primaryTiming=full.Lifetime.SelectedIndex;
        extraTiming.SelectedIndex=1-primaryTiming;
        Check(Edited.RunsInBackground(secondary,false)!=(primaryTiming==1) && full.Lifetime.SelectedIndex==primaryTiming &&
            Edited.RunsInBackground(path,false)==(primaryTiming==1),"second application has independent timing");
        Check(!DebugReport.SettingsSnapshot(this).Contains("Online.exe") && !DebugReport.SettingsSnapshot(this).Contains("Game.exe"),"report hides timing paths");
        UseProfile(Edited);Observe("");
        Check(ResolveProfile(file=>file==secondary)==Edited && Manual,"manual secondary running");
        Check(ResolveProfile(_=>false).Global && !Manual,"manual releases after exit");
        Apply(true);RefreshViews();
        await Capture(full,"multi-app");
        var secondaryButton=(Button)((Grid)full.ExtraBindings.Children[0]).Children[2];
        full.UsePad();full.FocusItem(secondaryButton);full.PadPress(1);await Task.Delay(420);
        full.PadPress(6);full.PadPress(1);await Task.Delay(450);
        Check(!Edited.Includes(secondary) && Edited.Includes(path) && Edited.Rumble==21 && Config.Profiles.Count==2,"single unbind keeps original settings");
        full.ExitPad();
        CheckMovedBinding(path);
        Check(Config.Bind(@"E:\Library\Orbit\Game.exe")==2,"same-name paths");
        Reload(Config.Bind(@"E:\Library\Orbit\Game.exe"));
        await Task.Delay(220);
        int total=Config.Profiles.Count;
        UseProfile(Edited);
        full.UsePad();full.FocusItem(full.Remove);
        full.PadPress(1);await Task.Delay(420);
        var confirm=full.ActiveConfirmation!;
        Check(Busy && confirm!=null && HasFocus(confirm.CancelButton!),"unbind opens on cancel");
        full.PadPress(6);
        Check(HasFocus(confirm!.AcceptButton!),"left selects unbind");
        await Capture(confirm,"unbind-pad");
        full.PadPress(2);await Task.Delay(430);
        Check(!Busy && Config.Profiles.Count==total && HasFocus(full.Remove),"circle cancels unbind and restores focus");
        full.PadPress(1);await Task.Delay(420);
        full.PadPress(6);full.PadPress(7);full.PadPress(1);await Task.Delay(430);
        Check(!Busy && Config.Profiles.Count==total && HasFocus(full.Remove),"right then cross cancels unbind");
        full.PadPress(1);await Task.Delay(420);
        full.PadPress(6);full.PadPress(1);await Task.Delay(430);
        Check(!Busy && !Manual && Config.Profiles.Count==total && Edited.Detached && HasFocus(full.Bind),"last unbind keeps profile and focuses Bind");
        UseProfile(Edited);
        full.FocusItem(full.DeleteSelection);full.PadPress(1);await Task.Delay(420);
        Check(Busy && full.ActiveConfirmation!=null && HasFocus(full.ActiveConfirmation.CancelButton!),"delete defaults to cancel");
        var deletion=full.ActiveConfirmation!;
        foreach(var b in new[]{deletion.AcceptButton!,deletion.CancelButton!}){
            var name=b==deletion.AcceptButton?"accept":"cancel";
            CheckInput(b,"delete "+name);
            var root=(Grid)Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(b,0);
            var ink=root.Children.OfType<Border>().Single(v=>v.Name=="Ink");
            foreach(var (state,opacity) in new[]{("PointerOver",.13),("Pressed",.23),("Normal",0d)}){
                Check(VisualStateManager.GoToState(b,state,true),"delete "+name+" state "+state);
                await Task.Delay(170);
                Check(Math.Abs(ink.Opacity-opacity)<.01 && ink.Background!=null,"delete "+name+" feedback "+state);
                if(state!="Normal")await Capture(deletion,"delete-"+name+"-"+state,20);
            }
        }
        full.PadPress(6);full.PadPress(1);await Task.Delay(450);
        Check(!Busy && !Manual && Config.Profiles.Count==total-1 && index==0 && HasFocus(full.Bind) && !full.DeleteSelection.IsEnabled,"delete profile, protect global and restore focus");
        full.ExitPad();
        ShowFull();full.Navigate(Dashboard.OverviewPage);await Task.Delay(310);
        Click(full.Preferences);await Task.Delay(280);
        Click(full.Preferences);
        Check(!ProtocolVisual.Motion || full.SheetMoving && full.SettingsTabs.Visibility==Visibility.Visible && full.Page.Children.Count>0,"settings remains populated on retraction");
        await Task.Delay(290);
        Check(full.Tab==Dashboard.OverviewPage && !full.SheetMoving && full.Editor.Visibility==Visibility.Collapsed,"settings close completes");
        Click(full.Preferences);DismissFull();ShowFull();Tick();await Task.Delay(260);
        Check(full.Tab==Dashboard.OverviewPage && full.Editor.Visibility==Visibility.Collapsed && !full.SheetMoving,"reopen full after closing settings returns to overview");
        ShowQuick();compact.SetQuickSchemeOpen(true);await Task.Delay(80);
        HideQuick();ShowQuick();Tick();await Task.Delay(260);
        Check(!compact.QuickSchemeOpen && !compact.ShadeMoving && (compact.QuickSchemeOverlay==null || compact.QuickSchemeOverlay.Visibility==Visibility.Collapsed),"tray reopen discards open shade");
        // Verify PreviousMode survives snapshot replacement and Direct -> previous mode restoration.
        var snapProfile=Edited;
        RememberMode(snapProfile,OutputMode.DS4);
        snapProfile.Mode=OutputMode.Direct;
        var replacedConfig=new Settings{Profiles=Config.Profiles.Select(p=>new Profile{
            LayoutId=p.LayoutId,Name=p.Name,Mode=p.Mode,Exe=p.Exe,Detached=p.Detached
        }).ToList()};
        var replacedSnap=new DaemonSnapshot(Environment.ProcessId,"1.0.0",false,false,false,replacedConfig,
            index,false,false,false,General,Look,dark,Triggers,Updates,false,"尚未检查",null,
            AlwaysAdmin,StartAtLogin,SaveStatus,saveError,"",Audio,FullscreenPath,"",false,
            new bool[Shortcut.Count],new System.Collections.Generic.Dictionary<Guid,OutputMode>{[snapProfile.LayoutId]=OutputMode.DS4});
        ApplyDaemonSnapshot(replacedSnap with{AudioRumbleStatus="等待目标应用运行"},initial:false);
        Check(AudioRumbleStatus=="等待目标应用运行","audio status from daemon snapshot");
        OnDaemonStatusUpdate(new(Demo,0,[],false,SaveStatus,saveError,conflict,Audio,FullscreenPath,
            Paused,Manage,index,false,"系统音频运行中"));
        Check(AudioRumbleStatus=="系统音频运行中","audio status from incremental daemon packet");
        Check(PreviousMode(Edited)==OutputMode.DS4,"PreviousMode survives ApplyDaemonSnapshot replacement");
        // Verify lazy EnsureFull() + PadFocus.MatchingFocus expansion from Compact Bind focuses TryAddRoute cleanly.
        ShowQuick();Tick();await Task.Delay(120);
        full.Teardown();panelContent.Children.Remove(full);full=null!;
        compact.UsePad();compact.FocusItem(compact.Bind);
        compact.PadPress(9);await WaitPanel(false);
        Check(FullVisible && full!=null && full.TryAddRoute!=null && HasFocus(full.AddRoute),
            "lazy EnsureFull via pad Bind expansion focuses TryAddRoute");
        full!.ExitPad();
        log.WriteLine("PASS smoke complete");
    }
}