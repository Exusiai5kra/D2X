using System;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace D2X;

// The client paints an opaque rectangle. DWM owns the frame, clipping and shadow.
internal static class WindowChrome
{
    internal const int DWMWA_WINDOW_CORNER_PREFERENCE=33,DWMWCP_ROUND=2,DWMWA_BORDER_COLOR=34,
        DWMWA_USE_IMMERSIVE_DARK_MODE=20,DWMWA_COLOR_DEFAULT=-1;
    static readonly AccessibilitySettings access=new();
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(nint hwnd,int attribute,ref int value,int size);

    internal static (nint Hwnd,int Color,int Result) ApplyRoundedBorderless(Window window,bool dark,
        Color? surface=null,Color? stroke=null,bool nativeTitle=false){
        if(!nativeTitle && window.AppWindow.Presenter is OverlappedPresenter p && (!p.HasBorder || p.HasTitleBar))
            p.SetBorderAndTitleBar(true,false);
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,22000))return default;
        var hwnd=App.Handle(window);
        int Set(int attribute,int value)=>DwmSetWindowAttribute(hwnd,attribute,ref value,sizeof(int));
        Set(DWMWA_WINDOW_CORNER_PREFERENCE,DWMWCP_ROUND);
        Set(DWMWA_USE_IMMERSIVE_DARK_MODE,dark?1:0);
        var edge=stroke??ProtocolTheme.CardBorder(dark);
        var color=ProtocolTheme.Mix(surface??ProtocolTheme.SurfaceBase(dark),edge,edge.A/255d);
        int border=access.HighContrast?DWMWA_COLOR_DEFAULT:color.R | color.G<<8 | color.B<<16;
        return (hwnd,border,Set(DWMWA_BORDER_COLOR,border));
    }
}
