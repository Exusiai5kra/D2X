using System;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace D2X;

public partial class App
{
    Window? menuWindow;
    TrayMenu? trayMenu;
    bool menuVisible,menuClosing,deferMenuPicture;
    void LoadDeferredPicture(){
        if(!deferMenuPicture)return;
        deferMenuPicture=false;
        if(Look.Picture.Length>0)_=LoadPicture(Look.Picture,false);
    }
    (string Title,OutputMode Mode,bool Paused,bool Dark,string Font,bool HighContrast)? menuState;

    const int DWMWA_WINDOW_CORNER_PREFERENCE=33,DWMWCP_ROUND=2,DWMWA_BORDER_COLOR=34;
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(nint hwnd,int attribute,ref int value,int size);

    static int TrayBorderColor(bool night){
        // DWM uses an opaque COLORREF, not the translucent ARGB brush used by XAML.
        var edge=ProtocolTheme.CapsuleBorder(night);
        var color=ProtocolTheme.Mix(ProtocolTheme.CapsuleSurface(night),edge,edge.A/255d);
        return color.R | color.G<<8 | color.B<<16;
    }
    void ApplyTrayChrome(){
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,22000))return;
        var hwnd=Handle(menuWindow!);
        int corner=DWMWCP_ROUND;
        int edge=trayMenu!.HighContrast?-1:TrayBorderColor(dark); // DWMWA_COLOR_DEFAULT
        // On desktops without these attributes the opaque, titleless menu still works.
        DwmSetWindowAttribute(hwnd,DWMWA_WINDOW_CORNER_PREFERENCE,ref corner,sizeof(int));
        int result=DwmSetWindowAttribute(hwnd,DWMWA_BORDER_COLOR,ref edge,sizeof(int));
#if D2X_CHECKS
        trayBorder=(hwnd,edge,result);
#endif
    }

    void RefreshTrayMenu(){
        if(!menuVisible || menuClosing)return;
        var profile=active??Config.Profiles[0];
        var next=(profile.Title,profile.Mode,Paused,dark,Look.Font,trayMenu!.HighContrast);
        if(next==menuState)return;
        menuState=next;
        trayMenu!.Paint(profile.Title,profile.Mode,Paused,dark,
            Look.Font==""?FontFamily.XamlAutoFontFamily:new FontFamily(Look.Font));
        ApplyTrayChrome();
    }
    internal static RectInt32 MenuBounds(RectInt32 area,int x,int y,double dpi,int frameWidth=0,int frameHeight=0){
        int w=Math.Min(area.Width,(int)Math.Ceiling(TrayMenu.MenuWidth*dpi)+frameWidth);
        int h=Math.Min(area.Height,(int)Math.Ceiling(TrayMenu.MenuHeight*dpi)+frameHeight);
        int left=x+w<=area.X+area.Width?x:x-w;
        int top=y-h>=area.Y?y-h:y;
        return new(Math.Clamp(left,area.X,area.X+area.Width-w),Math.Clamp(top,area.Y,area.Y+area.Height-h),w,h);
    }
    void CreateTrayMenu(){
        var menu=new TrayMenu(id=>DismissTrayMenu(id),()=>DismissTrayMenu());
        var window=new Window{Title="D2X",Content=menu};
        try{
            var app=window.AppWindow;
            TrySetShownInSwitchers(app,false);
            var presenter=(OverlappedPresenter)app.Presenter;
            presenter.IsResizable=presenter.IsMaximizable=presenter.IsMinimizable=false;
            presenter.SetBorderAndTitleBar(true,false);
            presenter.IsAlwaysOnTop=!Offscreen;
            app.Closing+=(_,e)=>{if(!quitting){e.Cancel=true;DismissTrayMenu();}};
            window.Activated+=(_,e)=>MenuActivation(e.WindowActivationState);
            menuWindow=window;trayMenu=menu;
        }catch{window.Close();throw;}
    }
    void MenuActivation(WindowActivationState state){
        if(state==WindowActivationState.Deactivated)DismissTrayMenu();
    }
    void ShowTrayMenu(TrayMenuRequest request){
        if(quitting)return;
        if(request.Deadline!=0 && Environment.TickCount64>=request.Deadline){SyncPresentation();return;}
        try{
            if(menuWindow==null)CreateTrayMenu();
            var host=menuWindow!.AppWindow;
            var area=DisplayArea.GetFromPoint(new(request.X,request.Y),DisplayAreaFallback.Nearest).WorkArea;
            if(!host.IsVisible && !Offscreen)host.Move(new(area.X+2,area.Y+2));
            var size=host.Size;
            var client=host.ClientSize;
            var bounds=MenuBounds(area,request.X,request.Y,Shell.WindowScale(menuWindow),
                Math.Max(0,size.Width-client.Width),Math.Max(0,size.Height-client.Height));
            if(Offscreen)bounds=new(-22000,-22000,bounds.Width,bounds.Height);
            host.MoveAndResize(bounds);
            idleExitAt=0;idleClosing=false;
            menuClosing=false;menuVisible=true;menuState=null;
            RefreshTrayMenu();
            trayMenu!.Animate(true);
            host.Show(!Offscreen);
            if(!Offscreen){
                Shell.SetForegroundWindow(Handle(menuWindow));
                menuWindow.Activate();
                trayMenu!.FocusFirst();
            }
            UpdatePadRouting();
            daemon?.TrayMenuResult(request,true);
        }catch(Exception e){
            Log.Write("托盘菜单不可用："+e.Message);
            trayMenu?.Stop();
            menuVisible=menuClosing=false;
            menuWindow?.AppWindow.Hide();
            if(DaemonConnected)daemon!.TrayMenuResult(request,false);
            else if(!Testing)shell?.NativeMenu(request.X,request.Y);
            SyncPresentation();
        }
    }
    void DismissTrayMenu(int command=0){
        if(!menuVisible || menuClosing || quitting)return;
        menuClosing=true;
        trayMenu!.Animate(false,()=>{
            menuVisible=menuClosing=false;
            menuWindow!.AppWindow.Hide();
            if(command==4){QuitAll();return;}
            if(command!=0){
                if(WheelOpen)CloseWheel();
                TrayAction(command);
            }
            if(!quitting)SyncPresentation();
        });
    }
}
