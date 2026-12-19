using System;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Windows.Graphics;
using Windows.UI;

namespace D2X;

internal sealed partial class Shell
{
    [StructLayout(LayoutKind.Sequential)]
    struct MouseDevice { public ushort Page,Usage; public uint Flags; public nint Window; }
    [StructLayout(LayoutKind.Sequential)]
    struct TrayId { public uint Size;public nint Window;public uint Id;public Guid Guid; }
    [StructLayout(LayoutKind.Sequential)]
    struct BoundsPx { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Explicit,Size=48)]
    struct MouseInput {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(28)] public ushort Buttons;
        [FieldOffset(30)] public short Delta;
    }
    [DllImport("user32.dll")] static extern bool RegisterRawInputDevices(in MouseDevice device,uint count,uint size);
    [DllImport("user32.dll")] static extern uint GetRawInputData(nint input,uint command,out MouseInput mouse,ref uint size,uint header);
    [DllImport("shell32.dll")] static extern int Shell_NotifyIconGetRect(in TrayId id,out BoundsPx bounds);
    [DllImport("user32.dll")] static extern nint WindowFromPoint(PointInt32 pt);
    [DllImport("user32.dll")] static extern nint GetAncestor(nint hwnd,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(nint hwnd,System.Text.StringBuilder buffer,int size);
    internal Action<int,PointInt32>? Scrolled;
    DispatcherQueueTimer? leave;
    bool listening;
    bool OverTray(out PointInt32 p){
        var id=new TrayId{Size=(uint)Marshal.SizeOf<TrayId>(),Window=data.hwnd,Id=data.id};
        if(!GetCursorPos(out p) || Shell_NotifyIconGetRect(in id,out var box)!=0 ||
           p.X<box.Left || p.X>=box.Right || p.Y<box.Top || p.Y>=box.Bottom)return false;
        var cls=new System.Text.StringBuilder(96);
        GetClassName(GetAncestor(WindowFromPoint(p),2),cls,cls.Capacity);
        return cls.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "NotifyIconOverflowWindow" or "TopLevelWindowForOverflowXamlIsland";
    }
    // Explorer sends hover but doesn't forward wheel deltas. Only subscribe
    // while our notification icon is hovered, without swallowing mouse input.
    void WatchTray(bool on){
        if(listening==on || App.Testing || on && (Scrolled==null || !OverTray(out _)))return;
        var mouse=new MouseDevice{Page=1,Usage=2,Flags=on?0x100u:1u,Window=on?data.hwnd:0};
        if(!RegisterRawInputDevices(in mouse,1,(uint)Marshal.SizeOf<MouseDevice>()))return;
        listening=on;
        if(!on){leave?.Stop();return;}
        if(leave==null){
            leave=DispatcherQueue.GetForCurrentThread().CreateTimer();
            leave.Interval=TimeSpan.FromMilliseconds(180);
            leave.Tick+=(_,_)=>{if(!OverTray(out _))WatchTray(false);};
        }
        leave.Start();
    }
    void TrayInput(nint handle){
        uint length=48;
        if(GetRawInputData(handle,0x10000003,out var packet,ref length,24)!=48 ||
            packet.Type!=0 || (packet.Buttons&0x400)==0 || packet.Delta==0)return;
        if(OverTray(out var point))Scrolled?.Invoke(packet.Delta,point);
        else WatchTray(false);
    }
}

public partial class App
{
    Window? routeToast;
    DispatcherQueueTimer? toastTimer;
    readonly TextBlock toastLabel=new(){VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,FontSize=14};
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int ToastStyle(nint hwnd,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongW")] static extern int ToastStyle(nint hwnd,int index,int style);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint hwnd,int key,ref int value,int bytes);
    readonly Ellipse toastDot=new(){Width=10,Height=10,VerticalAlignment=VerticalAlignment.Center};
    readonly CompositeTransform toastTransform=new();
    readonly Border toastFace=new(){Height=42,MinWidth=208,Padding=new(22,0,22,0),CornerRadius=new(21),
        HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,BorderThickness=new(1),
        RenderTransformOrigin=new(.5,.5)};
    Storyboard? toastMotion;
    bool toastClosing;
    internal static PointInt32 ToastPoint(RectInt32 area,int w,int h,int gap)=>
        new(area.X+(area.Width-w)/2,area.Y+area.Height-h-gap);
    int trayRemainder;
    long trayTime;
    internal void OnTrayScroll(int delta,PointInt32 cursor){
        if(quitting || Busy || Expanding || WheelOpen || delta==0)return;
        long now=Environment.TickCount64;
        if(now-trayTime>400 || Math.Sign(delta)!=Math.Sign(trayRemainder))trayRemainder=0;
        trayTime=now;
        trayRemainder+=delta;
        int step=trayRemainder/120;
        trayRemainder%=120;
        if(step==0)return;
        var profile=active??Config.Profiles[0];
        var modes=Dashboard.OverviewModes;
        int index=Array.IndexOf(modes,profile.Mode);
        var mode=modes[(index-step%modes.Length+modes.Length)%modes.Length];
        if(profile.Mode==mode)return;
        Mode(mode,profile);
        toastLabel.Text=(Paused?"已暂停 · ":"输出 · ")+Dashboard.OutputName(mode);
        toastDot.Fill=new SolidColorBrush(ProtocolTheme.Symbol(ProtocolVisual.Tone(mode),dark));
        toastLabel.Foreground=new SolidColorBrush(dark?Microsoft.UI.Colors.White:ProtocolTheme.Rgb(32,32,34));
        toastFace.Background=new SolidColorBrush(dark?ProtocolTheme.Rgb(48,48,52):Microsoft.UI.Colors.White);
        toastFace.BorderBrush=new SolidColorBrush(dark?Color.FromArgb(42,255,255,255):Color.FromArgb(30,0,0,0));
        if(routeToast==null){
            toastFace.RenderTransform=toastTransform;
            toastFace.Child=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,
                Spacing=10,Children={toastDot,toastLabel}};
            var clear=new PanelBackdrop();
            clear.Update(Color.FromArgb(0,0,0,0));
            routeToast=new Window{Title="D2X · 输出提示",Content=new Grid{Children={toastFace}},SystemBackdrop=clear};
            var host=routeToast.AppWindow;
            host.IsShownInSwitchers=false;
            var presenter=(OverlappedPresenter)host.Presenter;
            presenter.IsResizable=presenter.IsMinimizable=presenter.IsMaximizable=false;
            presenter.SetBorderAndTitleBar(false,false);
            presenter.IsAlwaysOnTop=!Testing;
            var hwnd=Handle(routeToast);
            ToastStyle(hwnd,-20,ToastStyle(hwnd,-20)|0x08000000|0x80|0x20);
            int noRound=1,noBorder=-2;
            DwmSetWindowAttribute(hwnd,33,ref noRound,4);
            DwmSetWindowAttribute(hwnd,34,ref noBorder,4);
            toastTimer=routeToast.DispatcherQueue.CreateTimer();
            toastTimer.IsRepeating=false;
            toastTimer.Interval=TimeSpan.FromMilliseconds(1350);
            toastTimer.Tick+=(_,_)=>AnimateToast(false);
        }
        var window=routeToast.AppWindow;
        var area=DisplayArea.GetFromPoint(cursor,DisplayAreaFallback.Nearest).WorkArea;
        bool fresh=!window.IsVisible || !Testing && DisplayArea.GetFromWindowId(window.Id,DisplayAreaFallback.Nearest).WorkArea!=area;
        if(fresh){
            window.Hide();
            window.Move(Testing?new(-30000,-30000):new(area.X+8,area.Y+8));
            double scale=Shell.WindowScale(routeToast);
            int w=(int)Math.Ceiling(304*scale),h=(int)Math.Ceiling(96*scale);
            var point=ToastPoint(area,w,h,(int)Math.Round(-10*scale));
            window.MoveAndResize(Testing?new(-30000,-30000,w,h):new(point.X,point.Y,w,h));
            toastFace.Opacity=0;
            window.Show(false);
        }
        // Continuous scrolling updates one visible capsule; reverse a dismissal in place.
        if(fresh || toastClosing)AnimateToast(true,fresh);
        toastTimer!.Stop();toastTimer.Start();
    }
    void AnimateToast(bool opening,bool fresh=false){
        if(routeToast==null)return;
        double y=fresh?24:toastTransform.TranslateY,scale=fresh?.82:toastTransform.ScaleX;
        double opacity=fresh?0:toastFace.Opacity;
        toastMotion?.Stop();toastMotion=null;
        toastClosing=!opening;
        void Settle(){
            toastMotion=null;
            if(!opening)routeToast.AppWindow.Hide();
            toastTransform.TranslateY=0;
            toastTransform.ScaleX=toastTransform.ScaleY=toastFace.Opacity=1;
        }
        if(!ProtocolVisual.Motion){Settle();return;}
        var motion=toastMotion=Dashboard.IslandAnimation(toastFace,toastTransform,opening,y,scale,opacity,24);
        motion.Completed+=(_,_)=>{
            if(toastMotion!=motion)return;
            motion.Stop();Settle();
        };
        motion.Begin();
    }
}
