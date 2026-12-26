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
    ToastWindow? routeToast;
    DispatcherQueueTimer? toastTimer;
    TextBlock? toastLabel;
    Ellipse? toastDot;
    CompositeTransform? toastTransform;
    Border? toastFace;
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
        ShowRouteToast(cursor,mode);
    }
    internal void ShowRouteToast(PointInt32 cursor,OutputMode mode){
        toastLabel??=new(){VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,FontSize=14};
        toastDot??=new(){Width=10,Height=10,VerticalAlignment=VerticalAlignment.Center};
        toastTransform??=new();
        toastFace??=new(){Height=42,MinWidth=208,Padding=new(22,0,22,0),CornerRadius=new(21),
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,BorderThickness=new(1),
            RenderTransformOrigin=new(.5,.5)};
        toastLabel.Text=(Paused?"已暂停 · ":"输出 · ")+Dashboard.OutputName(mode);
        toastDot.Fill=new SolidColorBrush(ProtocolTheme.Symbol(ProtocolVisual.Tone(mode),dark));
        toastLabel.Foreground=new SolidColorBrush(dark?Microsoft.UI.Colors.White:ProtocolTheme.Rgb(32,32,34));
        toastFace.Background=new SolidColorBrush(ProtocolTheme.CapsuleSurface(dark));
        toastFace.BorderBrush=new SolidColorBrush(ProtocolTheme.CapsuleBorder(dark));
        if(routeToast==null){
            toastFace.RenderTransform=toastTransform;
            if(toastFace.Child==null)toastFace.Child=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,
                Spacing=10,Children={toastDot,toastLabel}};
            var root=new Grid{Background=new SolidColorBrush(Microsoft.UI.Colors.Transparent),Children={toastFace}};
            try{routeToast=new ToastWindow(root);}
            catch(Exception ex){
                root.Children.Remove(toastFace);
                if(Testing)throw;
                Log.Write("输出提示窗口创建失败 "+ex.Message);
                return;
            }
            toastTimer=DispatcherQueue.GetForCurrentThread().CreateTimer();
            toastTimer.IsRepeating=false;
            toastTimer.Interval=TimeSpan.FromMilliseconds(1350);
            toastTimer.Tick+=(_,_)=>AnimateToast(false);
        }
        var area=DisplayArea.GetFromPoint(cursor,DisplayAreaFallback.Nearest).WorkArea;
        bool fresh=routeToast.NeedsPlacement(area);
        if(fresh){
            toastFace.Opacity=0;
            try{routeToast.Show(area);}
            catch(System.ComponentModel.Win32Exception ex){
                if(Testing)throw;
                Log.Write("输出提示定位失败 "+ex.Message);
                return;
            }
        }
        // Continuous scrolling updates one visible capsule; reverse a dismissal in place.
        if(fresh || toastClosing)AnimateToast(true,fresh);
        toastTimer!.Stop();toastTimer.Start();
    }
    void AnimateToast(bool opening,bool fresh=false){
        if(routeToast==null || toastFace==null || toastTransform==null)return;
        double y=fresh?24:toastTransform.TranslateY,scale=fresh?.82:toastTransform.ScaleX;
        double opacity=fresh?0:toastFace.Opacity;
        toastMotion?.Stop();toastMotion=null;
        toastClosing=!opening;
        void Settle(){
            toastMotion=null;
            if(!opening)routeToast.Hide();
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
