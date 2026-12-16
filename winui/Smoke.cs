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
namespace ControllerHelper;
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
    static readonly Status Demo=new("DualSense Edge","直连",new Frame(128,128,128,128,0,0,0,0,0,100,false,true,false),Rate:1000);
    static async Task Capture(UIElement view,string name){
        await Task.Delay(310);
        var bitmap=new RenderTargetBitmap();
        await bitmap.RenderAsync(view);
        var data=await bitmap.GetPixelsAsync();
        using var stream=new InMemoryRandomAccessStream();
        var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Premultiplied,(uint)bitmap.PixelWidth,(uint)bitmap.PixelHeight,96,96,data.ToArray());
        await encoder.FlushAsync();
        stream.Seek(0);
        using var reader=new DataReader(stream.GetInputStreamAt(0));
        await reader.LoadAsync((uint)stream.Size);
        var bytes=new byte[(int)stream.Size];reader.ReadBytes(bytes);
        File.WriteAllBytes(FileInApp(name+".png"),bytes);
    }
    async Task Smoke(){
        using var log=new StreamWriter(FileInApp("smoke-results.txt")){AutoFlush=true};
        void Check(bool ok,string label){
            if(!ok)throw new Exception(label);
            log.WriteLine("PASS "+label);
        }
        bool HasFocus(Control c)=>ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(c.XamlRoot),c);

        var origin=new Shell.FocusTarget(44,3,9);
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
        Check(Recent.EndsWith("Game.exe") && !RecentIsForeground,"recent app survives tray focus");
        using(var proc=System.Diagnostics.Process.GetCurrentProcess())
            log.WriteLine($"START private={proc.PrivateMemorySize64} workingSet={proc.WorkingSet64}");
        Check(full.EditorPending && full.MappingTiles==null,"defer hidden editor");
        ShowQuick();Tick();
        await Task.Delay(400);
        Check(compact.IsLoaded && quickWindow.AppWindow.IsVisible && !logging,"quick panel without input recording");
        Check(shell?.HasTray==true,"tray icon");
        void ExpectIcon(Status status,string expected){
            RefreshIcons(status);
            Check(shell!.TrayState==expected && taskbarState==expected,"tray and taskbar "+expected);
        }
        ExpectIcon(new Status(),"Waiting");
        foreach(string model in new[]{"DualSense","DualSense Edge"}){
            foreach(var iconMode in Enum.GetValues<OutputMode>().Where(m=>m!=OutputMode.Direct))
                ExpectIcon(Demo with{Model=model,Mode=iconMode},(model=="DualSense"?"DS5-":"DSE-")+iconMode);
        }
        ExpectIcon(new Status{Released=true},"Direct");
        Paused=true;ExpectIcon(Demo,"Paused");Paused=false;
        ExpectIcon(Demo with{Mode=OutputMode.XInput},"DSE-XInput");
        full.Render(Demo with{Mode=OutputMode.XInput},"");
        var stops=(full.PauseBadge.Background as Microsoft.UI.Xaml.Media.LinearGradientBrush)?.GradientStops;
        Check(stops?.Count==4 && stops[0].Color.R==151 && stops[3].Color.G==175,"pause input and output match tray");
        TrayAction(0);Check(!quickWindow.AppWindow.IsVisible,"tray hide");
        TrayAction(0);Check(quickWindow.AppWindow.IsVisible,"tray restore");
        ShowFull();Tick();
        await Task.Delay(300);
        Tick();
        Check(full.IsLoaded && !quickWindow.AppWindow.IsVisible && !logging && !full.JournalVisible && full.Gauge==null,"default dashboard skips input logging and preview");
        double RightOf(FrameworkElement item)=>item.TransformToVisual(full).TransformPoint(default).X+item.ActualWidth;
        Check(Math.Abs(RightOf(full.TitleIdentity)-RightOf(full.RailGlass))<1 && full.RailGlass.ActualHeight>=full.ActualHeight-1,"full-height glass and divider");
        Check(full.RailBottom.Children.SequenceEqual(new UIElement[]{full.PauseFull,full.Theme,full.QuickButton,full.Preferences,full.MoreActions}),"sidebar actions in order");
        Check(!full.EditorPending && full.Tab==Dashboard.OverviewPage && full.Overview.ActualWidth>0 &&
            full.Wordmark.ActualWidth>120 && full.Footer.Visibility==Visibility.Collapsed,"default overview with logo and no footer");
        Check(full.SectionLink(Dashboard.OverviewPage).TransformToVisual(full.Rail).TransformPoint(default).Y<
            full.SectionLink(Dashboard.OutputPage).TransformToVisual(full.Rail).TransformPoint(default).Y,"overview first in navigation");
        full.Render(new Status(),"");
        Check(full.InputModel.Text=="等待手柄" && full.OutputModel.Text=="无输出","overview disconnected");
        full.Render(new Status(Model:"DualSense Edge"){Released=true,PanelInput=true},"");
        Check(full.InputDetails.Text=="直连模式" && full.OutputModel.Text=="直连","overview direct has no stale metrics");
        full.Navigate(0);Tick();await Task.Delay(160);
        Check(!logging && full.Journal.Displayed==0,"leave overview stops journal");
        Check(full.MappingTiles!=null,"materialize mapping editor on navigation");
        Check(!StartAtLogin && !General.Silent && !StartInTray("--login",false,false) &&
            StartInTray("--login",true,false) && StartInTray("",true,false) &&
            StartInTray("--tray",false,true) && !StartInTray("--restart-admin",true,false),"independent login and tray flags");
        Check(LoginCommand(@"C:\Apps Folder\ControllerHelper.exe")=="\"C:\\Apps Folder\\ControllerHelper.exe\" --login","quoted login command");
        Check(Bound(0) && !Bound(1) && General.Bindings[0].ToString()=="Ctrl + Alt + F12","default global shortcuts");
        Check(ChangeShortcut(1,new(3,123))!="" && !Bound(1) && Bound(0),"reject duplicate shortcuts");
        Check(ChangeShortcut(1,new(4,65))!="" && ChangeShortcut(1,new(1,115))!="" && !Bound(1),"reject unsafe shortcuts");
        Check(ChangeShortcut(1,new(6,80))=="" && Bound(1),"custom shortcut");
        var roundTrip=GeneralOptions.Parse(System.Text.Json.JsonSerializer.Serialize(General with{Silent=true}));
        Check(roundTrip.Silent && roundTrip.Bindings[1].ToString()=="Ctrl + Shift + P","persist silent and shortcuts");
        try{shell!.Assign(1,new(3,78),()=>throw new IOException());throw new Exception("missing save error");}
        catch(IOException){Check(Bound(1) && General.Bindings[1]==new Shortcut(6,80),"retain previous binding on save failure");}
        Check(ChangeShortcut(1,default)=="" && !Bound(1),"unbind shortcut");
        full.Navigate(2);Click(full.Preferences);await Task.Delay(220);
        Check(full.Tab==7 && full.BindingButtons.All(b=>b.ActualHeight>=32),"gear opens general");
        Check(full.DeviceScroll.Visibility==Visibility.Collapsed && full.BackToProfile.Visibility==Visibility.Visible &&
            full.Page.Children.OfType<Border>().Count()==4,"settings fill the panel in four groups");
        var backKey=full.BackToProfile.KeyboardAccelerators.Single();
        Check(backKey.IsEnabled && backKey.Key==Windows.System.VirtualKey.Left &&
            backKey.Modifiers==Windows.System.VirtualKeyModifiers.Menu,"Alt+Left on settings back button");
        Click(full.BackToProfile);await Task.Delay(150);
        Check(!backKey.IsEnabled,"back accelerator disabled on profile page");
        Check(full.Tab==2 && full.SectionTitle.Text=="体感与触控","back restores the selected profile tab");
        Click(full.Preferences);await Task.Delay(150);
        full.LoginToggle!.IsOn=true;Check(StartAtLogin && !General.Silent,"login toggle independent");
        full.SilentToggle!.IsOn=true;full.LoginToggle.IsOn=false;
        Check(!StartAtLogin && General.Silent,"silent toggle independent");
        full.SilentToggle.IsOn=false;
        var pickerDialog=full.ShortcutDialog(0); // No OS-level shortcut registration in smoke mode.
        var opened=pickerDialog.ShowAsync();await Capture(pickerDialog,"shortcut");
        Check(pickerDialog.IsPrimaryButtonEnabled && pickerDialog.IsSecondaryButtonEnabled,"shortcut dialog");
        pickerDialog.Hide();await opened;
        full.Navigate(5);Click(full.Preferences);await Task.Delay(220);
        Check(full.Tab==2,"gear returns to previous profile page");
        ShowQuick();Click(compact.Preferences);await Task.Delay(240);
        Check(full.Tab==7 && fullWindow.AppWindow.IsVisible,"compact opens settings");
        Click(full.Preferences);await Task.Delay(220);
        Check(full.Tab==2,"return from compact settings");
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
        Check(compact.MoreModes.Visibility==Visibility.Collapsed && full.MoreModes.Visibility==Visibility.Visible &&
            compact.Rail.Visibility==Visibility.Collapsed && compact.Xbox.ActualWidth>compact.Direct.ActualWidth,"simple quick panel");
        Click(compact.Xbox);await Task.Delay(110);
        Check(Edited.Xbox,"one click Xbox");
        foreach(bool dark in new[]{false,true}){
            SetTheme(dark,false);Tick();
            full.Navigate(0);
            var demoInput=Demo with {Raw=Demo.Raw!.Value with {LX=39,LY=60,RX=222,RY=158,LT=87,RT=198,
                Bits=(1<<1)|(1<<7)|(1<<10)|(1<<14)|(1<<15)|(1<<21),Finger=7,TouchX=423,TouchY=340,Finger2=43,TouchX2=1510,TouchY2=727}};
            ShowPreview();
            await Task.Delay(160);
            var view=preview!;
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
            Check(view.Entries.Sum(e=>e.Raw.Split("触摸").Length-1)==2 && view.Entries.Sum(e=>e.Raw.Split("抬起").Length-1)==2,"dual touch swap "+dark);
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
            Check(view.Entries[^2] is {Mapped:"—",Time:"—"} && view.Entries[^1] is {Raw:"× 叉 长按",Mapped:"Y 按下",Time:"00:00:00"},"delayed hold paired at submission");
            FrameAt(idle,810);
            Events.Record(new(idle with{Bits=4},OutputMode.Keyboard,Waiting:true),900);
            Events.Record(new(idle,OutputMode.Keyboard),940);
            Events.Record(new(idle with{Bits=2},OutputMode.Keyboard,Keys:"键盘 空格 按下"),1000);
            Events.Record(new(null,OutputMode.Keyboard,Keys:"键盘 空格 松开"),1010);
            view.Drain();
            Check(view.Entries[^4].Mapped=="等待前台" && view.Entries[^2].Mapped=="键盘 空格 按下" && view.Entries[^1].Mapped.EndsWith("松开"),"keyboard focus and release");
            Events.Push(new(null));view.Drain();
            Check(view.Entries.Last().Raw=="采集结束","disconnect retained "+dark);
            for(int n=0;n<550;n++)FrameAt(idle with{Bits=n%2},1100+n);
            view.Drain();Check(view.Entries.Count==500,"bounded log");
            int created=view.CreatedRows;
            if(dark){
                using var process=System.Diagnostics.Process.GetCurrentProcess();
                for(int batch=0;batch<60;batch++){
                    for(int n=0;n<1000;n++)FrameAt(idle with{Bits=(n+batch)%2},3000+batch*1000+n);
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
            Check(view.Entries[1].Raw.Contains("左摇杆") && view.Entries[1].Mapped=="—","stick within profile dead zone");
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
            await Capture(view,"preview"+(dark?"-dark":""));
            Check(view.HasVisibleRows,"rendered log rows");
            previewWindow!.Close();
            Check(preview==null && !logging,"preview close stops input recording "+dark);
            Mode(OutputMode.XInput);Save();
            demoInput=demoInput with{Mode=OutputMode.XInput,Xbox=true,Note="XInput · 已连接"};
            compact.Render(demoInput,"");full.Render(demoInput,"");
            await Capture(compact,"compact"+(dark?"-dark":""));
            Click(full.SectionLink(Dashboard.OverviewPage));await Task.Delay(220);
            full.SetCards(Dashboard.DefaultCards());
            full.Render(demoInput,"");
            await Capture(full,"overview"+(dark?"-dark":""));
            Check(!logging && !full.JournalVisible && full.AxisHost.Visibility==Visibility.Collapsed,"default cards hide monitors");
            full.UsePad();full.FocusHome();full.PadPress(4);
            Check(HasFocus(full.Customize),"pad reaches card editor");
            full.PadPress(1);await Task.Delay(250);
            Check(full.CardMenu.IsLoaded && full.CardMenu.Children.Count==6,"card menu opens");
            await Capture(full.CardMenu,"cards"+(dark?"-dark":""));
            Button CardAction(int row,int col)=>(Button)((Grid)full.CardMenu.Children[row]).Children[col];
            Click(CardAction(0,2));await Task.Delay(150);
            Check(Grid.GetRow(full.SchemeCard)==0 && Grid.GetRow(full.LiveCard)==1,"reorder dashboard cards");
            Click(CardAction(2,0));await Task.Delay(140);
            Check(Look.Cards.SequenceEqual(new[]{"scheme","device","shortcuts"}),"add shortcuts");
            var layout=Appearance.Parse(System.Text.Json.JsonSerializer.Serialize(Look));
            Check(layout.Cards.SequenceEqual(Look.Cards) && Dashboard.ValidCards(["unused","axes","axes"]).SequenceEqual(new[]{"axes"}),"layout persistence and validation");
            Click(CardAction(2,0));await Task.Delay(130);
            Check(Look.Cards.Length==2,"hide shortcuts");
            Click(full.ResetCards);await Task.Delay(140);
            Check(Look.Cards.SequenceEqual(Dashboard.DefaultCards()),"restore default cards");
            Click(CardAction(3,0));await Task.Delay(150);
            Check(logging && full.JournalVisible && Grid.GetColumnSpan(full.LogHost)==2,"standalone journal");
            Click(CardAction(4,0));await Task.Delay(150);
            full.PadPress(2);await Task.Delay(180);full.ExitPad();
            Check(Grid.GetColumnSpan(full.LogHost)==1 && Grid.GetColumn(full.AxisHost)==1,"pair monitors");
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
            Check(full.OverviewMode.SelectedIndex==0 && full.LiveProfile.Text==Edited.Title,"overview sync with scheme");
            await Capture(full,"monitors"+(dark?"-dark":""));
            Check(logging && full.Journal.HasVisibleRows && full.Journal.Displayed==Events.Entries.Count,"inline journal full record");
            Check(full.Gauge is {Live:true,MappedVisible:true} && full.Gauge.TriggerReadout(0).Contains("→"),"overview live sticks and trigger");
            Click(full.Journal.PopOut);await Task.Delay(130);
            Check(preview?.HasVisibleRows==true && preview.LastVisible==full.Journal.LastVisible,"journal popout shares rows");
            previewWindow!.Close();Tick();
            Check(logging && full.Journal.Displayed>0,"closing popout preserves dashboard history");
            full.OverviewMode.SelectedIndex=1;
            full.Render(new Status(){Released=true,DirectAxes=new AxisSample(40,128,150,60,77,0)},"");
            Check(Edited.Mode==OutputMode.Direct && compact.QuickAuto.IsEnabled,"overview direct leaves automatic switching available");
            Check(full.Gauge is {Live:true,MappedVisible:false},"dashboard direct axes");
            full.OverviewMode.SelectedIndex=0;
            full.Render(demoInput,"");
            TogglePause();full.Render(demoInput,"");
            Check(full.OutputModel.Text=="已暂停" && !full.TestShortcut.IsEnabled,"overview pause clears active output");
            TogglePause();full.Render(demoInput,"");
            full.UsePad();full.FocusHome();
            Check(HasFocus(full.OverviewMode),"pad enters overview");
            full.PadPress(5);Check(HasFocus(full.OverviewAuto),"pad reaches automatic switching");
            bool priorAuto=Config.Auto;
            full.OverviewAuto.IsOn=!priorAuto;
            Check(Config.Auto!=priorAuto,"overview toggles automatic switching");
            full.OverviewAuto.IsOn=priorAuto;
            full.PadPress(5);Check(HasFocus(full.TestShortcut),"pad reaches dead zone shortcut");
            full.FocusItem(full.TestShortcut);full.PadPress(1);await Task.Delay(200);
            Check(full.TestingAxes && full.Tab==1,"overview launches exclusive test");
            full.PadPress(2);await Task.Delay(170);
            Check(!full.TestingAxes && full.Tab==Dashboard.OverviewPage && HasFocus(full.TestShortcut),"test returns to overview button");
            Tick();Check(logging && full.Gauge?.Live==true,"overview resumes after test");
            full.ExitPad();
            Save();
            full.Navigate(0);Tick();full.Render(demoInput,"");
            await Capture(full,"advanced"+(dark?"-dark":""));
            Check(full.FindName("Glow")==null && compact.FindName("Glow")==null,"no pointer glow overlays");
            Check(full.DevicePath.Visibility==Visibility.Visible && full.DeviceName.Text=="DualSense Edge" &&
                full.TargetIcon.ActualWidth>0 && full.Active.Text=="Xbox 360" && full.DeviceScroll.Visibility==Visibility.Collapsed,"device path replaces dashboard history");
            Click(full.Fold);await Task.Delay(310);
            Check(full.Folded && full.Rail.ActualWidth<=50 && full.SectionLink(1).ActualWidth>30,"collapsed navigation retains icon targets");
            Check(Math.Abs(full.RailGlass.ActualWidth-56)<1 && full.RailMark.Visibility==Visibility.Visible,"compact glass rail width and marker");
            Check(full.RailBottom.Children.Cast<Button>().Concat(new[]{full.SectionLink(0),full.Fold}).All(b=>Math.Abs(b.ActualWidth-b.ActualHeight)<1) &&
                full.Wordmark.TransformToVisual(full).TransformPoint(default).X-RightOf(full.RailGlass)>=12,"caption gap after collapsed rail");
            await Capture(full,"rail"+(dark?"-dark":""));
            Click(full.Fold);await Task.Delay(310);
            Check(!full.Folded && full.Rail.ActualWidth>=200,"expanded navigation");
            full.SetFolded(true);await Task.Delay(80);
            full.SetFolded(false);await Task.Delay(320);
            Check(!full.Folded && full.Rail.ActualWidth>=200 &&
                ToolTipService.GetToolTip(full.SectionLink(0)) as string=="按键映射","reverse sidebar transition and preserve tooltip");
            full.Navigate(Dashboard.OverviewPage);await Task.Delay(190);
            Click(full.Scheme);await Task.Delay(220);
            Check(full.SchemeList.IsOpen && full.SchemeList.Items.Contains(full.Import) && full.SchemeList.Items.Contains(full.NewScheme) && full.SchemeList.Items.Contains(full.Reset) && full.SchemeList.Items.Count==Config.Profiles.Count+6,"profile picker includes import and export");
            var menuRoot=Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(full.XamlRoot)
                .LastOrDefault(x=>x.IsOpen && x.Child is MenuFlyoutPresenter);
            Check(menuRoot?.Child is MenuFlyoutPresenter && full.SchemeList.Placement==Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft,"scheme opens below, aligned left");
            if(menuRoot?.Child is MenuFlyoutPresenter menu){
                Check(menu.Background is Microsoft.UI.Xaml.Media.SolidColorBrush { Color.A:255 },"opaque profile popup");
                await Capture(menu,"scheme-menu"+(dark?"-dark":""));
                double top=menu.TransformToVisual(null).TransformPoint(default).Y;
                double anchor=full.Scheme.TransformToVisual(null).TransformPoint(default).Y+full.Scheme.ActualHeight;
                Check(top>=anchor-3 && top<=anchor+16 && top+menu.ActualHeight<=full.ActualHeight+1,
                    $"scheme popup below button y={top} button bottom={anchor} height={menu.ActualHeight} window={full.ActualHeight}");
            }
            full.SchemeList.Hide();await Task.Delay(180);
            Click(full.SectionLink(Dashboard.OutputPage));await Task.Delay(180);
            Check(full.Tab==Dashboard.OutputPage && full.Bind.ActualHeight>0 && full.Xbox.ActualHeight>0,"output and binding workspace");
            Check(full.BoundApp.Text=="所有未单独绑定的应用" && !full.BoundApp.IsTextTrimmed && Math.Abs(full.Direct.ActualWidth-full.Xbox.ActualWidth)<2,"global binding and equal output columns");
            await Capture(full,"output"+(dark?"-dark":""));
            Click(full.SectionLink(0));await Task.Delay(170);
            Check(full.Map!=null && full.SectionTitle.Text=="按键映射","return from output");
            Click(full.SectionLink(1));Click(full.SectionLink(3));Click(full.SectionLink(0));
            await Task.Delay(280);
            var selectedRow=full.SectionLink(0);
            var markerY=full.RailMark.TransformToVisual(selectedRow).TransformPoint(new(0,full.RailMark.ActualHeight/2)).Y;
            Check(Math.Abs(markerY-selectedRow.ActualHeight/2)<2,"rail marker centered after rapid switching "+markerY);
            Check(full.Map?.Rows.Count==17 && full.RailGlass.ActualWidth>=200,"mapping groups after navigation");
            HideQuick();
            Click(full.QuickButton);await Task.Delay(200);
            Check(quickWindow.AppWindow.IsVisible,"quick button opens");
            quickWindow.AppWindow.Move(new(-20010,-20020));
            Click(full.QuickButton);await Task.Delay(160);
            Check(!quickWindow.AppWindow.IsVisible,"quick button hides");
            Click(full.QuickButton);await Task.Delay(200);
            Check(quickWindow.AppWindow.Position.X==-22000 && quickWindow.AppWindow.Position.Y==-22000,"reopen discards previous drag location");

            if(!dark){
                Shell.Place(fullWindow,890,600,false,true);
                await Capture(full,"narrow");
                Check(!full.Active.IsTextTrimmed && !full.SectionTitle.IsTextTrimmed && full.SectionLink(0).ActualHeight>=40,"narrow workspace");
                full.SetCards(Dashboard.DefaultCards());
                full.Navigate(Dashboard.OverviewPage);Tick();full.Render(demoInput,"");
                await Capture(full,"overview-narrow");
                Check(!full.ProfileTitle.IsTextTrimmed && full.Scroll.VerticalOffset==0 && full.Scheme.ActualWidth>100,"narrow profile controls visible");
                Check(!full.InputModel.IsTextTrimmed && !full.OutputModel.IsTextTrimmed && full.Wordmark.ActualWidth>=120 &&
                    full.QuickButton.ActualWidth>=30,"narrow overview and caption fit");
                int originalCount=Config.Profiles.Count;
                for(int game=1;game<=20;game++)Config.Profiles.Add(new Profile{Exe=$@"C:\Games\Sample{game}.exe"});
                Click(full.Scheme);await Task.Delay(250);
                var smallMenu=Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(full.XamlRoot)
                    .Select(x=>x.Child).OfType<MenuFlyoutPresenter>().Single();
                double smallTop=smallMenu.TransformToVisual(null).TransformPoint(default).Y;
                double smallAnchor=full.Scheme.TransformToVisual(null).TransformPoint(default).Y+full.Scheme.ActualHeight;
                Check(smallTop>=smallAnchor-3 && smallTop<=smallAnchor+16 && smallTop+smallMenu.ActualHeight<=full.ActualHeight+1,
                    $"narrow scheme menu y={smallTop} button bottom={smallAnchor} height={smallMenu.ActualHeight} window={full.ActualHeight}");
                var menuScroll=FindMenuScroll(smallMenu);
                Check(menuScroll is {ScrollableHeight:>0},"long scheme list scrolls");
                full.SchemeList.Hide();await Task.Delay(180);
                Config.Profiles.RemoveRange(originalCount,Config.Profiles.Count-originalCount);
                Shell.Place(fullWindow,1110,792,false,true);
                full.Navigate(0);Tick();
                await Task.Delay(160);
            }
            full.Render(demoInput,"");compact.Render(demoInput,"");await Task.Delay(100);
            double statusY=full.FloatingStatus.TransformToVisual(full).TransformPoint(default).Y;
            Check(statusY>full.ActualHeight-65 && RightOf(full.FloatingStatus)>full.ActualWidth-30 &&
                statusY>=full.Scroll.TransformToVisual(full).TransformPoint(default).Y+full.Scroll.ActualHeight,
                "floating status anchored bottom right without overlap");
            {
                var surface=compact;
                var status=surface.StatusGroup;
                double center=status.TransformToVisual(surface).TransformPoint(default).X+status.ActualWidth/2;
                Check(Math.Abs(center-surface.ActualWidth/2)<1.6,"status center "+surface.ActualWidth);
                Check(surface.Preferences.TransformToVisual(surface).TransformPoint(default).X<22 &&
                    surface.Preferences.TransformToVisual(surface).TransformPoint(default).Y>surface.ActualHeight-54 &&
                    center+status.ActualWidth/2<surface.FooterActions.TransformToVisual(surface).TransformPoint(default).X,"footer clearance "+surface.ActualWidth);
            }
            var guideChoice=full.Map!.Guide.Children.OfType<Grid>().SelectMany(row=>row.Children.OfType<PageComboBox>())
                .Single(c=>Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(c)=="PS / Guide 键");
            Check(guideChoice.SelectedIndex==0 && Edited.Guide==GuideMethod.Disabled && guideChoice.SelectedItem?.ToString()=="不呼出","Guide disabled by default");
            foreach(var choice in new[]{GuideMethod.Auto,GuideMethod.Native,GuideMethod.GameBar,GuideMethod.Disabled}){
                guideChoice.SelectedIndex=((int)choice+1)%4;
                Check(Edited.Guide==choice,"UI Guide "+choice);
            }
            Check(full.Rail.ActualWidth>=200 && !full.Active.IsTextTrimmed,"wide dashboard restored");
            Check(!compact.Active.IsTextTrimmed && compact.Active.Text=="XInput · 已连接","compact status fits");
            Check(compact.OutputReady && !compact.State.IsTextTrimmed && !full.Model.IsTextTrimmed &&
                !compact.Model.IsTextTrimmed && compact.DeviceScroll.ScrollableHeight<1,"connected without clipping "+dark);
            Check(Microsoft.UI.Xaml.Automation.AutomationProperties.GetItemStatus(compact.Xbox)=="已选中" &&
                Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(compact.QuickAuto)=="自动切换游戏方案","mode and auto switch accessible");
            compact.Render(demoInput with{Mode=OutputMode.Direct,Xbox=false,Note="转换未就绪"},"");
            Check(!compact.OutputReady && compact.State.Text=="转换未就绪" && compact.Model.Text=="DualSense Edge","connected input with no output");
            compact.Render(new Status(Note:"等待 DualSense 接入"),"");
            Check(!compact.OutputReady && compact.State.Text=="未连接" && !compact.Notice.IsOpen,"waiting without warning");
            if(!dark)await Capture(compact,"waiting");
            compact.Render(demoInput with{Mode=OutputMode.Direct,Xbox=false},"驱动未就绪，请检查虚拟手柄。");
            if(!dark)await Capture(compact,"warning");else await Task.Delay(150);
            var bottom=compact.Notice.TransformToVisual(compact.DeviceScroll).TransformPoint(default).Y+compact.Notice.ActualHeight;
            Check(compact.Notice.ActualHeight>0 && bottom<=compact.DeviceScroll.ActualHeight+1,"warning above fold");
            Check(compact.DeviceScroll.ScrollableHeight<1,$"warning and profile fit {compact.DeviceScroll.ScrollableHeight}");
            Check(compact.Notice.IsOpen && compact.Notice.Severity==InfoBarSeverity.Warning,"visible device warning");
            compact.Render(demoInput,"");
            await Task.Delay(100);
            Check(!compact.Notice.IsOpen && compact.OutputReady && compact.DeviceScroll.ScrollableHeight<1,"clear warning on recovery");
            Check(Dashboard.AccentInk(Microsoft.UI.Colors.Red)==Microsoft.UI.Colors.Black &&
                Dashboard.AccentInk(Microsoft.UI.Colors.Blue)==Microsoft.UI.Colors.White,"contrast on saturated accents");

            Check(compact.ActualTheme==full.ActualTheme && (full.ActualTheme==ElementTheme.Dark)==dark,"theme "+dark);
            Check(new KeyVisual("□ 方块").CreatePath().Data.Bounds.Width>10,"vector geometry");
            Check(Profile.Targets.Count(key=>new KeyVisual(key).SystemGlyph!=null)==16,"Windows controller glyphs");
            Check(Profile.Sources.Concat(Profile.Targets).All(key=>new KeyVisual(key).Icon().Children.Count>0),"every controller key has content");
            var quickAt=full.QuickButton.TransformToVisual(full).TransformPoint(default);
            Check(quickAt.Y<full.Preferences.TransformToVisual(full).TransformPoint(default).Y && RightOf(full.QuickButton)<=RightOf(full.RailGlass) &&
                full.MoreActions.TransformToVisual(full).TransformPoint(default).Y>full.ActualHeight-60,"rail quick action above settings and menu last");
            Check(!logging && preview==null,"no background journal on main page");
            var sim=new Operation(f,OutputMode.XInput,new Output(0x2101,35,100,-32767,32767,0,0),true);
            Check(InputEvents.Project(f,sim) is {Bits:50196,LX:0,LY:0,LT:35,RT:100,Contacts:0},"XInput actual mapped report");
            foreach(var mode in new[]{OutputMode.DS4,OutputMode.DS5,OutputMode.DSE}){
                var output=InputEvents.Project(f,sim with{Mode=mode});
                Check(output.Held(17) && output.Held(21)==(mode==OutputMode.DSE) &&
                    output.Contacts==(mode==OutputMode.DS4?0:2),"mapped report "+mode);
            }
            Events.Clear(true);
            foreach(int layer in new[]{0,1,2}){
                full.MappingLayer!.SelectedIndex=layer;
                var list=full.Map!;
                // WinUI can finish measure before Loaded is dispatched for the new groups.
                full.UpdateLayout();
                for(int frame=0;frame<60 && list.Rows.Any(row=>!row.IsLoaded);frame++)await Task.Delay(16);
                double scale=full.XamlRoot.RasterizationScale;
                Check(full.MappingLayer.SelectedIndex==layer && list.Rows.Count==17 &&
                    list.Rows.All(row=>row.IsLoaded && Math.Abs(row.ActualHeight-42)*scale<=1.01),
                    $"output rows {layer} selected={full.MappingLayer.SelectedIndex} loaded={list.Rows.Count(row=>row.IsLoaded)}/{list.Rows.Count} height={list.Rows.FirstOrDefault()?.ActualHeight:F2} scale={scale}");
                list.Direction.SelectedIndex=1;
                await Task.Delay(110);
                Check(list.Rows.Count==25 && list.Rows.All(row=>row.Content is Grid line && line.Children[0] is Canvas && line.Children[2] is Canvas or FontIcon),"source rows "+layer);
                list.Open(1);
                list.Choose();
                Check(list.Options.Count==(layer==0?18:19),"manual outputs "+layer);
                list.Back();list.Back();
                list.Direction.SelectedIndex=0;
                list.Open(1);
                Check(!list.Listening && list.BackButton!=null,"details before capture "+layer);
                list.Listen();
                Check(list.Listening,"listening for actual pad "+layer);
                list.Receive(2);
                Check(!list.Listening && list.Detail && list.Actions.Count>=2,"review input "+layer);
                list.Back();list.Back();
                Check(Edited.Keys[2]==2 && Edited.Alternate[2]==-1 && Edited.Hold[2]==-1,"cancel has no side effects "+layer);
            }
            full.MappingLayer!.SelectedIndex=0;
            ShowQuick();compact.OpenBindings();await Task.Delay(210);
            Save();compact.Render(demoInput,"");
            var quickMap=compact.Map!;
            await Capture(compact,"bindings"+(dark?"-dark":""));
            Check(quickMap.Rows.Count==17 && quickMap.Rows[0].ActualWidth>280,"compact mapping rows");

            compact.UsePad();compact.FocusHome();
            await Task.Delay(220);
            compact.PadPress(5);await Task.Delay(120);
            Check(ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(compact.XamlRoot),quickMap.Rows[1]),"D-pad next compact row");
            compact.PadPress(4);compact.PadPress(1);await Task.Delay(180);
            bool Focused(Control control)=>ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(compact.XamlRoot),control);
            Check(quickMap.Detail && !quickMap.Listening && quickMap.Guide.Children.Count==1,"compact details and Guide options before listening");
            await Capture(compact,"details"+(dark?"-dark":""));
            compact.PadPress(5);compact.PadPress(1);await Task.Delay(170);
            Check(quickMap.Choosing && quickMap.Options.Count==25 && Focused(quickMap.Options[0]),"manual selection grid");
            compact.PadPress(6);compact.PadPress(4);
            Check(Focused(quickMap.Options[0]),"left and top edges stay in the grid");
            compact.PadPress(7);compact.PadPress(5);
            Check(Focused(quickMap.Options[4]),"grid right then down");
            compact.PadPress(6);compact.PadPress(4);
            Check(Focused(quickMap.Options[0]) && compact.PadRing.Visibility==Visibility.Visible,"grid left then up with pad ring");
            await Capture(compact,"choices"+(dark?"-dark":""));
            Click(compact.MapBack);await Task.Delay(100);
            Check(!quickMap.Choosing && quickMap.Detail && !quickMap.Listening,"arrow goes back one page");
            compact.PadPress(1);await Task.Delay(100);
            Check(quickMap.Listening,"explicit start listening");
            await Capture(compact,"listening"+(dark?"-dark":""));
            quickMap.Receive(2);await Task.Delay(180);
            await Capture(compact,"confirm"+(dark?"-dark":""));
            compact.PadPress(1);await Task.Delay(160);
            Check(Edited.Keys[2]==1 && Edited.Keys[1]==2 && !quickMap.Detail,"swap from compact");
            quickMap.Open(1);quickMap.Listen();quickMap.Receive(1);
            Click(quickMap.Actions[0]);await Task.Delay(160);
            Check(Edited.Keys[1]==1 && Edited.Keys[2]==2,"swap back");
            quickMap.Open(9);quickMap.Listen();quickMap.Receive(21);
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
            quickMap.Choose();
            Click(quickMap.Options[0]);await Task.Delay(100);
            Click(quickMap.Actions[0]);await Task.Delay(160);
            Check(Edited.Keys[21]==0,"clear in input view");
            compact.PadPress(2);
            Check(compact.Map==null && compact.DeviceScroll.Visibility==Visibility.Visible,"circle back from compact list");
            await Task.Delay(130);
            var systemFocus=compact.Xbox.UseSystemFocusVisuals;
            compact.FocusItem(compact.Xbox);await Task.Delay(240);
            double start=Canvas.GetLeft(compact.PadRing);
            compact.PadPress(7);
            Check(Focused(compact.Direct),"right from Xbox goes to Direct");
            double end=compact.Direct.TransformToVisual(compact.Root).TransformPoint(default).X-3;
            await Task.Delay(55);
            double middle=Canvas.GetLeft(compact.PadRing);
            compact.PadPress(6);Check(Focused(compact.Xbox),"left from Direct returns to Xbox");
            if(new Windows.UI.ViewManagement.UISettings().AnimationsEnabled && !new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast){
                Check(middle>start && middle<end && Math.Abs(Canvas.GetLeft(compact.PadRing)-middle)<.1,
                    $"ring redirects from current frame {start:F1} < {middle:F1} < {end:F1}");
            }
            await Task.Delay(230);
            Check(Math.Abs(Canvas.GetLeft(compact.PadRing)-start)<.1 && Math.Abs(compact.PadRing.Width-compact.Xbox.ActualWidth-6)<.1,
                "focus ring reaches final position and width");
            compact.PadPress(3);
            Check(Focused(compact.Preferences) && compact.Map==null && compact.StatusGroup.Visibility==Visibility.Visible,"triangle targets quick gear and preserves status");
            compact.FocusItem(compact.Xbox);
            await Capture(compact,"navigation"+(dark?"-dark":""));
            compact.ExitPad();
            Check(!compact.UsingPad && compact.PadRing.Visibility==Visibility.Collapsed && compact.Xbox.UseSystemFocusVisuals==systemFocus,
                "keyboard and pointer restore native focus and release pad ring");
            compact.QuickAuto.Focus(FocusState.Keyboard);
            bool beforeAuto=Config.Auto;
            compact.PadPress(1);
            Check(Config.Auto!=beforeAuto && compact.QuickAuto.IsOn==Config.Auto,"pad toggles quick auto switch");
            compact.PadPress(1);
            Check(Config.Auto==beforeAuto && compact.QuickAuto.IsOn==beforeAuto,"pad restores quick auto switch");
            compact.PadPress(9);await Task.Delay(180);
            Check(full.Tab==Dashboard.OverviewPage && fullWindow.AppWindow.IsVisible && !quickWindow.AppWindow.IsVisible,"Options opens overview");
            full.PadPress(11);await Task.Delay(150);
            Check(full.Tab==Dashboard.OutputPage,"bumper from overview to output");
            full.PadPress(8);await Task.Delay(280);
            Check(full.Folded && full.PauseFull.ActualWidth>=32 && HasFocus(full.Xbox),"Create collapses sidebar with pause accessible");
            full.PadPress(8);await Task.Delay(280);
            Check(!full.Folded && full.Tab==Dashboard.OutputPage && HasFocus(full.Xbox),"Create expands sidebar preserving page and focus");
            full.PadPress(11);await Task.Delay(150);
            Check(full.Tab==0,"bumper from output to mapping");
            full.PadPress(11);await Task.Delay(140);
            Check(full.Tab==1,"right bumper switches tabs");
            Check(HasFocus(full.AxisTest!),"bumper focuses preview action");
            full.PadPress(1);await Task.Delay(100);
            full.PadPress(5);full.PadPress(11);full.PadPress(9);full.PadPress(1);full.PadPress(3);
            full.PadPress(8);
            Check(!full.Folded && full.TestingAxes && full.Tab==1 && !quickWindow.AppWindow.IsVisible && HasFocus(full.AxisTest!),"exclusive preview ignores panel controls");
            full.Render(demoInput,"");
            await Capture(full,"testing"+(dark?"-dark":""));
            full.PadPress(2);
            Check(!full.TestingAxes && HasFocus(full.AxisTest!),"circle restores controller focus");
            var axis=full.Page.Children.OfType<Grid>().SelectMany(row=>row.Children.OfType<PageSlider>()).First();
            axis.Focus(FocusState.Keyboard);
            var beforeSlide=axis.Value;
            full.PadPress(1);
            full.PadPress(7);
            Check(axis.Value==beforeSlide+1,"adjust full slider with pad");
            full.PadPress(2);
            Check(axis.Value==beforeSlide,"circle reverts slider");
            full.PadPress(10);await Task.Delay(150);
            Check(full.Tab==0 && full.Map!=null,"left bumper returns to mapping");
            full.FocusHome();
            var rows=full.Map!.Rows;
            for(int k=1;k<rows.Count;k++){
                full.PadPress(5);
                Check(HasFocus(rows[k]),"mapping scroll stays in list "+k);
            }
            full.FocusHome();await Task.Delay(120);
            full.PadPress(0);
            Check(full.Map!.Listening,"square starts full panel listening");
            full.Map.Receive(2);full.PadPress(2);
            Check(full.Map.Detail && !full.Map.Listening && Edited.Keys[1]==1,"cancel after listening");
            full.FocusItem(full.Map.Actions[^1]);
            full.PadPress(5);full.PadPress(6);
            Check(HasFocus(full.Map.Actions[^1]),"detail focus cannot leak to footer or side panel");
            Click(full.Map.BackButton!);await Task.Delay(120);
            Check(!full.Map.Detail,"full back arrow returns to list");
            full.PadPress(2);
            Check(!quickWindow.AppWindow.IsVisible && full.Tab==0 && HasFocus(full.SectionLink(0)),"circle returns to current rail item");
            full.PadPress(3);
            Check(full.Tab==0 && HasFocus(full.Preferences) && full.StatusGroup.Visibility==Visibility.Visible,"triangle only focuses settings");
            full.PadPress(1);await Task.Delay(270);
            Check(full.Tab==7 && Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(full.XamlRoot) is SelectorBarItem,"enter general tab via gear");
            var settings=full.Page.Children.OfType<Border>().SelectMany(b=>((StackPanel)b.Child).Children)
                .SelectMany(x=>x is Grid row?row.Children.OfType<Control>():new[]{x}.OfType<Control>())
                .Where(c=>c.IsEnabled && c is ToggleSwitch or Button).ToArray();
            Check(settings.OfType<ToggleSwitch>().Count()==5 && settings.Last()==full.AdminToggle,"general includes five switches");
            foreach(var c in settings){
                full.PadPress(5);await Task.Delay(55);
                Check(HasFocus(c),"general down to "+Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(c));
                if(c==full.SilentToggle){
                    bool old=General.Silent;full.PadPress(1);
                    Check(General.Silent!=old,"pad changes selected setting");full.PadPress(1);
                }
            }
            await Capture(full,"general-pad"+(dark?"-dark":""));
            var adminPos=full.AdminToggle!.TransformToVisual(full.Root).TransformPoint(default);
            Check(full.PadRing.Visibility==Visibility.Visible && full.Scroll.VerticalOffset>0 && Math.Abs(Canvas.GetTop(full.PadRing)+3-adminPos.Y)<1,
                $"pad scrolls to administrator switch: pad={full.UsingPad} ring={full.PadRing.Visibility} top={Canvas.GetTop(full.PadRing)} admin={adminPos.Y} offset={full.Scroll.VerticalOffset} focused={HasFocus(full.AdminToggle)}");
            foreach(var c in settings.Reverse().Skip(1)){
                full.PadPress(4);await Task.Delay(55);Check(HasFocus(c),"general up to "+Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(c));
            }
            full.PadPress(2);await Task.Delay(170);
            Check(full.Tab==0 && !quickWindow.AppWindow.IsVisible && HasFocus(full.SectionLink(0)),"circle returns to profile rail");
            full.ExitPad();compact.ExitPad();
            ShowQuick();Tick();
            Mode(OutputMode.Direct);Save();
            Check(compact.Profiles is PageComboBox && compact.QuickAuto.ActualWidth>0,"quick profile controls");
            for(int i=0;i<9;i++){
                full.Navigate(i);Tick();await Task.Delay(70);
                if(Edited.Mode==OutputMode.Direct)full.Render(new Status(Note:"直连"){Released=true},"");
                Check(full.Tab==i && full.Page.Children.Count>0,"page "+i);
                if(i==2){
                    var inertia=full.Page.Children.OfType<Grid>().SelectMany(row=>row.Children.OfType<PageSlider>()).Single(s=>Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(s)=="滑动惯性");
                    inertia.Value=77;Check(Edited.TouchInertia==77,"inertia slider updates profile");
                    inertia.Value=35;
                    if(dark)await Capture(full,"motion-dark");
                }
                if(i==8){
                    var tone=SpeakerCheck.Chime();
                    Check(tone.Length==96000 && tone.Max()>0 && tone[0]==0 && tone[48000]==0,"stereo test tone");
                    Check(full.AdaptiveSwitch==null,"no duplicate trigger controls");
                    await Capture(full,"controller-test"+(dark?"-dark":""));
                }
                if(i==1){
                    var directChart=full.AxisView!;
                    var passThrough=new Status("DualSense Edge","直连"){Released=true,PanelInput=true,DirectAxes=AxisSample.From(f)};
                    full.Render(passThrough,"");
                    Check(directChart.Live && !directChart.MappedVisible && !full.OutputReady &&
                        directChart.TriggerReadout(1)==$"{f.RT/255d:P0}" && !directChart.StickReadout(0).Contains("→"),"direct input only");
                    Click(full.AxisTest!);await Task.Delay(110);
                    Check(full.TestingAxes && full.DeviceName.Text=="DualSense Edge" && full.Active.Text=="直连","direct test mode and passthrough status");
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
                    Check(Mapper.Response(.16,16,155)==0 && Mapper.Response(1.1,27,155)==1 &&
                        Math.Abs(Mapper.Response(.6,20,200)-.25)<1e-8 && Mapper.Response(.5,0,50)>.5,"radial curve boundaries");
                    Check(Mapper.TriggerValue(25,10)==0 && Mapper.TriggerValue(255,90)==255 &&
                        !KeyboardOutput.PastThreshold(25,10) && KeyboardOutput.PastThreshold(26,10),"trigger cutoffs");
                    Save();full.Render(demoInput,"");
                    var chart=full.AxisView!;
                    Check(chart.Live && chart.TriggerReadout(0).Contains("25"),"live response from raw report");
                    Check(full.DeviceName.Text=="DualSense Edge" && full.Active.Text=="Xbox 360","restore Xbox status after direct");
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
                }
                if(i==7){
                    var toggle=full.AdminToggle!;
                    toggle.IsOn=true;Check(AlwaysAdmin==true,"admin opt in");
                    toggle.IsOn=false;Check(AlwaysAdmin==false,"admin opt out");
                    Check(full.Page.Children.OfType<Border>().SelectMany(card=>((StackPanel)card.Child).Children.OfType<Button>()).Single().IsEnabled!=VirtualSense.Elevated,"current access reflects token");
                    await Capture(full,"general"+(dark?"-dark":""));
                }
                if(i==4){
                    for(int j=0;j<60 && full.ComponentStatus.Contains("检测中");j++)await Task.Delay(50);
                    Check(!full.ComponentStatus.Contains("检测中") && full.ComponentStatus.Contains("HidHide"),full.ComponentStatus);
                    await Capture(full,"diagnostics"+(dark?"-dark":""));
                }
                if(i==5){
                    var filePicker=full.CreatePicker(Dashboard.PictureTypes);
                    Check(filePicker.FileTypeFilter.Contains(".png") && filePicker.FileTypeFilter.Contains(".webp"),"desktop picker with picture filters");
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
                        placement.FontFamily.Source==Look.Font && fieldBox.FontFamily.Source==Look.Font && full.NewScheme.FontFamily.Source==Look.Font,"appearance dropdown, textbox and menu font");
                    ShowPreview();await Task.Delay(160);
                    Check(preview?.FontFamily.Source==Look.Font && preview.PopOut.FontFamily.Source==Look.Font,"log window and toolbar font");
                    previewWindow!.Close();
                    placement.IsDropDownOpen=true;await Task.Delay(240);
                    Check(placement.IsDropDownOpen && placement.ContainerFromIndex(1) is ComboBoxItem entry && entry.FontFamily.Source==Look.Font,"wallpaper dropdown item font");
                    placement.IsDropDownOpen=false;
                    for(int style=0;style<=5;style++){
                        placement.SelectedIndex=style;full.UpdateLayout();
                        Check(full.BackgroundLayer.Mode==style && compact.BackgroundLayer.Mode==style &&
                            full.BackgroundLayer.Children.Count>=(style==3?2:1) &&
                            Appearance.Parse(System.Text.Json.JsonSerializer.Serialize(Look)).PictureMode==style,"wallpaper layout "+style);
                    }
                    placement.SelectedIndex=0;
                    var photo=BackgroundPhoto;Look.Frost=40;await BlurPicture(false);
                    Check(ReferenceEquals(BackgroundPhoto,photo),"reuse background bitmap");
                    Check(Math.Abs(full.Dimming-(dark?.42:0))<.001,"auto dim "+dark);
                    Look.AutoDim=false;ApplyAppearance();Check(full.Dimming==0,"disable dim");
                    Look.AutoDim=true;Look.Palette=3;Look.Custom=0x326699;ApplyAppearance();
                    Check(Accent.R==50 && Accent.B==153,"custom accent");
                    Look.Palette=2;ApplyAppearance();
                    Check(Accent==Extract(await Wallpaper.Read(FileInApp("controller.png"))),"photo accent");
                    full.BuildEditor();
                    await Capture(full,"theme"+(dark?"-dark":""));
                    full.SetFolded(true);await Task.Delay(300);
                    Check(full.RailGlass.Background is Microsoft.UI.Xaml.Media.AcrylicBrush && full.RailGlass.ActualHeight>=full.ActualHeight-1,"frosted fold button over wallpaper");
                    await Capture(full,"wallpaper-rail"+(dark?"-dark":""));
                    full.SetFolded(false);await Task.Delay(290);
                    Look.Palette=1;await RefreshPalette();
                    Check(full.appliedColor==Accent && compact.appliedColor==Accent,"desktop wallpaper or system fallback "+dark);
                    var restored=Appearance.Parse(System.Text.Json.JsonSerializer.Serialize(Look));
                    Check(restored.Palette==1 && restored.Custom==0x326699,"saved palette "+dark);
                    Look=new();await LoadPicture("");
                    Check(full.Bind.FontFamily.Source!="Microsoft YaHei UI" && full.FontFamily.Source==Microsoft.UI.Xaml.Media.FontFamily.XamlAutoFontFamily.Source,"restore default font");
                }
            }
        }
        full.Navigate(0);
        await Task.Delay(230);
        var reveal=SwitchTheme(false);
        await Task.Delay(165);
        bool showing=full.Revealing && compact.Revealing;
        await reveal;
        Check(showing && !full.Revealing && !compact.Revealing && full.ActualTheme==ElementTheme.Light,"circle reveal and cleanup");
        await SwitchTheme(true);
        const string path=@"D:\Games\Aurora\Game.exe";
        RenameProfile("常用方案");
        Check(Edited.Title=="常用方案" && compact.Profiles.SelectedItem as string==Edited.Title,"rename global");
        void InvokeMenu(MenuFlyoutItem item){
            var peer=new Microsoft.UI.Xaml.Automation.Peers.MenuFlyoutItemAutomationPeer(item);
            ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer).Invoke();
        }
        full.Navigate(Dashboard.OverviewPage);await Task.Delay(200);
        Click(full.Scheme);await Task.Delay(230);
        InvokeMenu(full.NewScheme);await Task.Delay(450);
        Check(full.ActivePicker!=null && Busy,"new game scheme opens app picker");
        var create=full.ActivePicker!;
        create.Populate([new(path,"极光远征",true,false)]);
        create.Rows.SelectedIndex=0;
        await Capture(create,"create-scheme");
        create.PadPress(5);await Task.Delay(90);
        create.PadPress(1);await Task.Delay(460);
        Check(!Busy && index==1 && Config.Profiles.Count==2 && Edited.Exe==path,"create game scheme from header");
        Click(full.Scheme);await Task.Delay(230);
        InvokeMenu((MenuFlyoutItem)full.SchemeList.Items[0]);await Task.Delay(240);
        Check(index==0 && full.ProfileTitle.Text=="常用方案","menu switches to global scheme");
        Click(full.Scheme);await Task.Delay(230);
        InvokeMenu((MenuFlyoutItem)full.SchemeList.Items[1]);await Task.Delay(240);
        Check(index==1 && compact.Profiles.SelectedIndex==1,"menu switches both panels to game");
        Check(Edited.Name=="" && Edited.Title=="Game.exe","new binding starts with executable name");
        var gameProfile=Edited;
        full.UsePad();full.FocusItem(full.Scheme);full.PadPress(1);await Task.Delay(260);
        full.PadPress(5);await Task.Delay(50);
        Check(HasFocus(full.NewScheme),"down skips first menu separator");
        full.PadPress(5);full.PadPress(5);full.PadPress(5);
        Check(HasFocus(full.Reset),"down skips second separator");
        full.PadPress(4);Check(HasFocus((MenuFlyoutItem)full.SchemeList.Items[^3]),"up skips menu separator");
        full.PadPress(2);await Task.Delay(200);
        Check(!full.SchemeList.IsOpen && HasFocus(full.Scheme),"menu returns to edit button");
        full.FocusItem(full.LiveChoice);full.PadPress(1);await Task.Delay(250);
        full.PadPress(5);full.PadPress(5);full.PadPress(1);await Task.Delay(230);
        Select(0);Observe("");Apply();Tick();
        Check(active==gameProfile && Manual && index==0 && !compact.QuickAuto.IsOn && !full.OverviewAuto.IsOn,"manual game survives foreground and edit changes");
        full.Render(Demo with{Mode=OutputMode.XInput,Xbox=true,Note="XInput · 已连接"},"");
        await Capture(full,"manual-dark");
        compact.QuickAuto.IsOn=true;Tick();
        Check(active==Config.Profiles[0] && !Manual && full.OverviewAuto.IsOn,"quick auto restores matching");
        full.Navigate(Dashboard.OutputPage);await Task.Delay(180);
        Check(full.ProfileRows.Children.Count==2,"manager lists all schemes");
        full.FocusItem((Button)full.ProfileRows.Children[1]);full.PadPress(1);await Task.Delay(190);
        Check(index==1 && active!=Edited && HasFocus(full.Xbox),"manager selects for editing independently");
        Click(full.ApplySelection);await Task.Delay(130);
        Check(Manual && active==Edited,"apply selected game immediately");
        full.Render(Demo with{Mode=OutputMode.XInput,Xbox=true,Note="XInput · 已连接"},"");
        await Capture(full,"manager-dark");
        Click(full.ApplySelection);await Task.Delay(130);
        Check(!Manual && AutomaticProfiles,"restore automatic from manager");
        full.PadPress(2);Check(HasFocus(full.SectionLink(Dashboard.OutputPage)),"manager returns to rail");
        full.ExitPad();full.Navigate(Dashboard.OverviewPage);
        gameProfile.WhileRunning=false;
        Select(0);Observe(path);Apply(true);
        ToggleFnPanel();
        Check(ReferenceEquals(Edited,gameProfile) && compact.Profiles.SelectedIndex==index,"Fn edits active game profile");
        padPanel=compact;Observe("");Apply();
        Check(ReferenceEquals(active,gameProfile),"panel focus keeps foreground-only game profile");
        ToggleFnPanel();padPanel=null;
        Check(!quickWindow.AppWindow.IsVisible,"Fn closes quick panel");
        gameProfile.WhileRunning=true;
        ShowQuick();
        full.Navigate(6);
        Check(full.Rename.Visibility==Visibility.Collapsed,"hide rename in settings");await Capture(full,"support-dark");
        var links=full.Page.Children.OfType<Border>().Select(b=>(StackPanel)b.Child)
            .SelectMany(g=>g.Children.OfType<StackPanel>()).SelectMany(panel=>panel.Children.OfType<HyperlinkButton>()).ToArray();
        Check(links.All(link=>link.Padding.Left>=8 && link.ActualHeight>=31),"padded links without reveal outlines");
        Check(links.Length==3 && links.All(link=>link.ActualWidth>0 && link.NavigateUri.Scheme=="https")
            && links[0].NavigateUri.AbsoluteUri==Release.Latest && links[1].NavigateUri.AbsoluteUri==Dashboard.NewIssue
            && links[2].NavigateUri.AbsoluteUri==Dashboard.Repository,"GitHub support links");
        Check(!Automatic && full.CheckUpdate!.IsEnabled && full.InstallUpdate!.Visibility==Visibility.Collapsed,"manual update by default");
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
        string assetName="ControllerHelper-0.0.10-Setup.exe";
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
        var logs=new[]{"helper.log","helper.log.old","setup.log","setup.log.old"};
        var original=string.Join("\n",Enumerable.Range(1,610).Select(n=>$"{n} event"))+
            "\nWarning D:\\Games\\Aurora\\Game.exe\nHID\\VID_054C&PID_0DF2\\TESTSERIAL\nlast-event";
        foreach(var name in logs)File.WriteAllText(Path.Combine(fixture,name),original);
        var data=full.Snapshot(true,true);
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
            Check(summary.Contains("### ControllerHelper") && summary.Contains("HidHide") && !summary.Contains("按下") && !summary.Contains("event"),"public issue summary");
            var ops=ReadZip(zip,"logs/operations.log");
            using var entry=System.Text.Json.JsonDocument.Parse(ops.TrimEnd().Split('\n').Last());
            var row=entry.RootElement;
            Check(row.GetProperty("Received").GetDateTimeOffset()==stamp && row.GetProperty("Submitted").GetDateTimeOffset()==stamp.AddTicks(3333)
                && row.GetProperty("Mapped").GetString()!.Contains("A 按下") && row.GetProperty("Raw").GetString()!.Contains("× 叉"),"input and submission timestamps in debug log");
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
        Check(Edited.Xbox && compact.Profiles.SelectedIndex==1 && full.Profiles.SelectedIndex==1,"profile sync");
        var renameDialog=full.RenameDialog(out var nameInput);
        var renameShown=renameDialog.ShowAsync();
        nameInput.Text="极光远征";
        await Capture(renameDialog,"rename");
        renameDialog.Hide();await renameShown;
        Check(Edited.Name=="" && nameInput.MaxLength==Profile.MaxNameLength && full.Rename.Visibility==Visibility.Visible,"cancel rename");
        var beforeRename=full.MappingTiles;
        RenameProfile("  极光远征  ");
        Check(full.BoundApp.Text=="Game.exe" && ToolTipService.GetToolTip(full.BoundApp) as string==path,"binding shows executable and path after rename");
        Check(Edited.Title=="极光远征" && full.ProfileTitle.Text==Edited.Title && compact.Profiles.SelectedItem as string==Edited.Title &&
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
        Check(Edited.Title=="Game.exe" && Edited.Exe==path,"empty name restores file name");
        Config.Profiles[0].Name="";Reload(index);
        full.Navigate(3);
        await Task.Delay(80);
        full.motor!.Value=57;
        Check(Edited.Rumble==57,"feedback page sets rumble");
        full.motor.Value=21;
        Check(Edited.Rumble==21,"feedback page adjusts rumble");
        Check(Edited.Rumble==21 && Config.Profiles[0].Rumble==80,"independent values");
        Check(compact.Lifetime.SelectedIndex==1 && Edited.WhileRunning==true,"default process lifetime");
        full.Lifetime.SelectedIndex=0;
        Check(Edited.WhileRunning==false && compact.Lifetime.SelectedIndex==0,"lifetime sync");
        compact.Lifetime.SelectedIndex=1;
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
        full.Saved.Text="已保存";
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
        Mode(OutputMode.Direct);TogglePause();Check(Paused && !Edited.Xbox,"pause");TogglePause();
        SetManage(true);
        Check(compact.Direct.IsEnabled && full.Direct.IsEnabled && !Edited.Virtual && compact.QuickAuto.IsEnabled,"direct available under takeover");
        static ScrollViewer? FindMenuScroll(DependencyObject node){
            if(node is ScrollViewer scroll)return scroll;
            for(int i=0;i<Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(node);i++){
                if(FindMenuScroll(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(node,i)) is {} found)return found;
            }
            return null;
        }
        void Click(Button button){
            var peer=new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(button);
            ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer).Invoke();
        }
        full.Navigate(Dashboard.OutputPage);await Task.Delay(150);
        Click(full.MoreModes);await Task.Delay(220);
        Check(full.KeysMode.IsLoaded && full.KeysMode.ActualHeight>0,"other modes menu");
        var keyboardPeer=new Microsoft.UI.Xaml.Automation.Peers.MenuFlyoutItemAutomationPeer(full.KeysMode);
        ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)keyboardPeer).Invoke();
        await Task.Delay(180);
        Check(Edited.Mode==OutputMode.Keyboard && full.Tab==0 && full.MappingTiles?.Children.Count==25 && full.MappingLayer==null,"keyboard mapping from full panel menu");
        var source=(Grid)full.MappingTiles!.Children[1];
        var keyButton=(Button)source.Children[2];
        var pick=(Flyout)keyButton.Flyout;
        pick.ShowAt(keyButton);await Task.Delay(260);
        var keyGrid=(Grid)pick.Content;
        Check(keyGrid.Children.Count==KeyboardOutput.Labels.Count && keyGrid.ActualWidth>=390,"keyboard palette layout");
        await Capture(keyGrid,"keyboard-keys-dark");
        Click(keyGrid.Children.Cast<Button>().Single(x=>(int)x.Tag==32));await Task.Delay(210);
        Check(Edited.KeyboardKeys[1]==32 && Edited.Keys[1]==1 && Config.Profiles[0].KeyboardKeys[1]==0,"assign one keyboard key independently");
        active=Edited;
        full.Render(Demo with{Mode=OutputMode.Keyboard,Note="键盘 · 等待前台"},"");
        Check(!full.OutputReady,"keyboard waiting for focus");
        full.Saved.Text="已保存";
        await Capture(full,"keyboard-dark");
        full.Navigate(1);
        var checkKeys=Demo with{Mode=OutputMode.Keyboard,Note="键盘",Raw=Demo.Raw!.Value with{Bits=3<<14,LT=1,RT=255}};
        full.Render(checkKeys,"");
        Check(full.AxisView is {Live:true} keyGraph && keyGraph.TriggerReadout(0).EndsWith("松开") &&
            keyGraph.TriggerReadout(1).EndsWith("触发"),"keyboard preview uses digital threshold");
        await Capture(full,"keyboard-axes-dark");
        full.Render(checkKeys with{Raw=null},"");
        Check(!full.AxisView!.Live,"disconnect clears preview");
        Click(full.PauseFull);await Task.Delay(90);
        full.Render(checkKeys,"");
        Check(!full.AxisView!.Live,"pause ignores stale frames");
        Check(!full.OutputReady && full.State.Text=="已暂停","stale frame cannot override pause");
        full.Navigate(0);
        Check(Paused && Edited.Mode==OutputMode.Keyboard && (string)compact.Pause.Content=="恢复","pause preserves keyboard mode");
        full.Navigate(Dashboard.OutputPage);await Task.Delay(140);
        Click(full.Direct);await Task.Delay(110);
        Check(Paused && Edited.Mode==OutputMode.Direct,"editing does not resume paused output");
        Save();
        await Capture(full,"binding-dark");
        var bound=full.BoundApp;
        Check(bound.ActualWidth>0 && bound.ActualHeight>0 && !bound.IsTextTrimmed && bound.Text=="Game.exe" &&
            RightOf(bound)<full.Bind.TransformToVisual(full).TransformPoint(default).X && full.Lifetime.ActualHeight>0 &&
            Math.Abs(RightOf(full.Lifetime)-RightOf(full.Remove))<1,
            $"binding visible beside button {bound.Text} width={bound.ActualWidth} trimmed={bound.IsTextTrimmed} right={RightOf(bound)} bind={full.Bind.TransformToVisual(full).TransformPoint(default).X} lifetime={RightOf(full.Lifetime)} remove={RightOf(full.Remove)}");
        TogglePause();
        Check(Manage && !Edited.Effective(true,false).Managed && Edited.KeyboardKeys[1]==32,"direct takes precedence, keeps key bindings");
        var direct=new Status(Note:"直连"){Released=true};
        compact.Render(direct,"");full.Render(direct,"");
        await Capture(compact,"direct-dark");
        active=Config.Profiles[0];
        full.Navigate(Dashboard.OverviewPage);
        full.Render(Demo with{Note="XInput · 已连接",Mode=OutputMode.XInput,Xbox=true},"");
        Check(full.LiveProfile.Text==active.Title && full.EditProfile.Visibility==Visibility.Visible &&
            full.ProfileTitle.Text==Edited.Title && full.OutputModel.Text=="Xbox 360" && full.OverviewMode.SelectedIndex==1,"overview distinguishes active output and edited game");
        await Capture(full,"overview-game-dark");
        full.Navigate(4);Tick();
        full.Render(Demo with{Note="XInput · 全局接管",Mode=OutputMode.XInput,Xbox=true,Managed=true,Name=Edited.Title},"");
        full.Saved.Text="已保存";
        await Capture(full,"takeover-dark");
        SetManage(false);
        Check(full.Direct.IsEnabled && !Edited.Virtual && compact.QuickAuto.IsEnabled,"restore direct");
        var picker=new GamePicker(Config,path){XamlRoot=compact.XamlRoot,RequestedTheme=compact.RequestedTheme};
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
            Check(sample.Resolve(found.Exe,null,RunningPath)==selected,"live game exact binding");
            Check(sample.Resolve("",null,RunningPath)==selected,"live background startup");
            selected.WhileRunning=null;
            Check(sample.Resolve("",selected,RunningPath)==sample.Profiles[0],"return to global");
            sample.KeepRunning=true;
            Check(sample.Resolve("",selected,RunningPath)==selected,"live game background retention");
        }
        picker.Populate([new(path,"极光远征",true,true),new(@"E:\Library\Orbit\Game.exe","Orbit",true,false),
            new(@"E:\Games\Rally.exe","山地拉力",true,false),new(path,"",false,true),new(@"C:\Games\Launcher.exe","",false,false)]);
        void CheckSearch(GamePicker dialog,string label){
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
        var shown=picker.ShowAsync();await Task.Delay(300);
        CheckSearch(picker,"quick");
        Check(picker.Rows.Items.Count==3,"window filtering");
        picker.Rows.SelectedIndex=0;
        Check(picker.SelectedPath==path,"recent process first");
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
        var wide=new GamePicker(Config){XamlRoot=full.XamlRoot,RequestedTheme=ElementTheme.Light};
        wide.Populate([]);
        var wideShown=wide.ShowAsync();await Task.Delay(350);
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
            panel.UsePad();
            panel.FocusItem(panel.Bind);
            Check(ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(panel.XamlRoot),panel.Bind),"pad reaches visible binding button");
            panel.PadPress(1);await Task.Delay(360);
            var game=panel.ActivePicker;
            Check(Busy && game!=null,"pad opens binding dialog");
            game!.Populate([new(path,"极光远征",true,true),new(@"E:\Library\Orbit\Game.exe","Orbit",true,false)]);
            panel.PadPress(5);await Task.Delay(140);
            Check(game.Rows.SelectedIndex==0 && !game.Accepted,"picker takes focus from toolbar");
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
            Check(ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(panel.XamlRoot),panel.Bind),"picker restores trigger focus");
            panel.ExitPad();
        }
        Check(Config.Bind(path.ToUpperInvariant())==1 && Edited.Rumble==21,"binding reuse");
        const string secondary=@"E:\Library\Extra\Online.exe";
        Click(full.Bind);await Task.Delay(450);
        var addApp=full.ActivePicker!;
        addApp.Populate([new(secondary,"Online",true,false)]);
        addApp.Rows.SelectedIndex=0;
        addApp.PadPress(5);await Task.Delay(90);
        addApp.PadPress(1);await Task.Delay(470);
        Check(!Busy && Config.Profiles.Count==2 && index==1 && Edited.Includes(secondary) && full.ExtraBindings.Children.Count==1,"picker adds to existing profile");
        Check(!DebugReport.SettingsSnapshot(this).Contains("Online.exe"),"report hides secondary path");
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
        full.PadPress(6);full.PadPress(1);await Task.Delay(450);
        Check(!Busy && !Manual && Config.Profiles.Count==total-1 && index==0 && HasFocus(full.Bind) && !full.DeleteSelection.IsEnabled,"delete profile, protect global and restore focus");
        full.ExitPad();
        log.WriteLine("PASS smoke complete");
    }
}