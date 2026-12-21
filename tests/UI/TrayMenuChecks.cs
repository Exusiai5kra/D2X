using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using Windows.System;

namespace D2X;

public partial class App
{
    async Task CheckTrayMenu(bool night,Action<bool,string> check){
        var area=new RectInt32(-3840,-800,1920,960);
        foreach(var p in new[]{new PointInt32(-3840,-801),new PointInt32(-1921,162)}){
            var r=MenuBounds(area,p.X,p.Y,1.75);
            check(r.X>=area.X && r.Y>=area.Y && r.X+r.Width<=area.X+area.Width &&
                r.Y+r.Height<=area.Y+area.Height,"tray menu fits secondary display "+p);
        }
        void Open()=>ShowTrayMenu(new TrayMenuRequest(30,50,0));
        Open();await Task.Delay(340);
        var view=trayMenu!;
        var host=menuWindow!.AppWindow;
        check(menuVisible && host.IsVisible && !host.IsShownInSwitchers && view.Pose.Opacity==1,
            "tray menu shown outside task switcher");
        check(new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast || view.Matches(night,Paused),
            "tray menu capsule, status and pause label "+night);
        await Capture(view,"tray-menu"+(night?"-dark":""),40);
        check(view.DismissKey(VirtualKey.Escape),"tray menu consumes Esc");
        await Task.Delay(235);
        check(!menuVisible && !host.IsVisible,"Esc hides tray menu");
        Open();
        if(ProtocolVisual.Motion){
            for(int i=0;i<45 && view.Pose.Opacity==0;i++)await Task.Delay(6);
            var before=view.Pose;
            MenuActivation(WindowActivationState.Deactivated);
            check(before==view.Pose && before.Opacity>0 && before.Opacity<1,"tray dismiss starts at current opacity, scale and offset");
            await Task.Delay(30);
            before=view.Pose;
            Open();
            check(before==view.Pose,"tray reopen continues from current exit frame");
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
