using System;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using Windows.System;
using static D2X.WindowChrome;

namespace D2X;

public partial class App
{
    // DWMWA_BORDER_COLOR is a setter attribute; record the real call, not a second write.
    (nint Hwnd,int Color,int Result) trayBorder;
    [DllImport("dwmapi.dll")]
    static extern int DwmGetWindowAttribute(nint hwnd,int attribute,out int value,int size);

    async Task CheckTrayMenu(bool night,Action<bool,string> check){
        var area=new RectInt32(-3840,-800,1920,960);
        foreach(var p in new[]{new PointInt32(-3840,-801),new PointInt32(-1921,162)}){
            var r=MenuBounds(area,p.X,p.Y,1.75,4,3);
            check(r.Width==435 && r.Height==406,"tray sizing includes frame at 175% DPI");
            check(r.X>=area.X && r.Y>=area.Y && r.X+r.Width<=area.X+area.Width &&
                r.Y+r.Height<=area.Y+area.Height,"tray menu fits secondary display "+p);
        }
        void Open()=>ShowTrayMenu(new TrayMenuRequest(30,50,0));
        Open();await Task.Delay(340);
        var view=trayMenu!;
        var host=menuWindow!.AppWindow;
        check(menuVisible && host.IsVisible && !host.IsShownInSwitchers && view.Pose.Opacity==1,
            "tray menu shown outside task switcher");
        check(host.Presenter is OverlappedPresenter {HasBorder:true,HasTitleBar:false} &&
            menuWindow.SystemBackdrop==null,"native titleless frame, no transparent backdrop");
        var size=host.ClientSize;
        double dpi=Shell.WindowScale(menuWindow);
        check(view.StationaryRoot,$"stationary root transform: {view.RenderTransform?.GetType().Name??"none"}");
        check(view.OpaqueRoot,$"opaque square root with no shadow or border: {view.Background}, opacity={view.Opacity}, margin={view.Margin}, border={view.BorderThickness}, corner={view.CornerRadius.TopLeft}, shadow={view.Shadow}");
        check(view.Pose.Y==0 &&
            Math.Abs(view.ActualWidth*dpi-size.Width)<=1 && Math.Abs(view.ActualHeight*dpi-size.Height)<=1 &&
            Math.Abs(size.Width-246*dpi)<=1 && Math.Abs(size.Height-230*dpi)<=1,
            $"opaque menu fills client {size.Width}x{size.Height} at {dpi}, view={view.ActualWidth}x{view.ActualHeight}");
        if(OperatingSystem.IsWindowsVersionAtLeast(10,0,22000)){
            var hwnd=Handle(menuWindow);
            int result=DwmGetWindowAttribute(hwnd,DWMWA_WINDOW_CORNER_PREFERENCE,out int corner,sizeof(int));
            check(result==0 && corner==DWMWCP_ROUND,$"DWM round preference {corner} hr={result}");
            int hr=DwmGetWindowAttribute(hwnd,DWMWA_USE_IMMERSIVE_DARK_MODE,out int mode,sizeof(int));
            check(hr==0 && (mode!=0)==night,"DWM tray dark mode "+night);
            // #303034 + white at 42/255, or white + black at 30/255, packed as BGR.
            int expected=view.HighContrast?-1:night?0x555252:0xE1E1E1;
            check(trayBorder==(hwnd,expected,0),$"DWM border {trayBorder.Color:X8} hr={trayBorder.Result}");
        }
        check(view.HighContrast || view.Matches(night,Paused),"tray menu capsule, status and pause label "+night);
        await Capture(view,"tray-menu"+(night?"-dark":""),40,(pixels,w,h)=>{
            var bg=((Microsoft.UI.Xaml.Media.SolidColorBrush)view.Background).Color;
            bool matches=true;
            for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                if(x!=0 && y!=0 && x!=w-1 && y!=h-1)continue;
                int index=(y*w+x)*4;
                matches&=pixels[index+3]==255 && pixels[index+2]==bg.R && pixels[index+1]==bg.G && pixels[index]==bg.B;
            }
            check(matches,"all four XAML edges use the opaque menu surface");
        });
        check(view.DismissKey(VirtualKey.Escape),"tray menu consumes Esc");
        await Task.Delay(235);
        check(!menuVisible && !host.IsVisible && view.OpaqueRoot && view.Pose==(6d,0d),"Esc hides tray menu, only content moves");
        Open();
        if(ProtocolVisual.Motion){
            for(int i=0;i<45 && view.Pose.Opacity==0;i++)await Task.Delay(6);
            var before=view.Pose;
            MenuActivation(WindowActivationState.Deactivated);
            check(before==view.Pose && before.Opacity>0 && before.Opacity<1 && before.Y>0 && before.Y<6 &&
                view.OpaqueRoot,"tray dismiss starts at current content opacity and offset over opaque surface");
            await Task.Delay(30);
            before=view.Pose;
            Open();
            check(before==view.Pose && view.OpaqueRoot,"tray reopen continues from current exit frame");
        }
        await Task.Delay(300);
        MenuActivation(WindowActivationState.Deactivated);
        await Task.Delay(240);
        check(!host.IsVisible && !menuVisible,"tray menu deactivation hides popup");
        bool wasPaused=Paused;
        Open();await Task.Delay(285);
        var peer=Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(view.Item(2));
        ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer.GetPattern(
            Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke)).Invoke();
        await Task.Delay(270);
        check(!menuVisible && !host.IsVisible && Paused!=wasPaused,"pause command dismisses menu and toggles conversion");
        Open();await Task.Delay(290);
        check(new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast || view.Matches(night,!wasPaused),
            "reopening menu refreshes pause and resume");
        DismissTrayMenu(3);await Task.Delay(245);
        check(!host.IsVisible && Paused==wasPaused,"menu restores conversion");
    }
}
