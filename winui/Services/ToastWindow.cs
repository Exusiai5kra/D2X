using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Content;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Windows.Graphics;

namespace D2X;

// A transparent XAML brush alone cannot remove the host's redirection bitmap
// or non-client frame. Create the popup without either, before the first show.
internal sealed class ToastWindow : IDisposable
{
    const uint Popup=0x80000000,NoRedirectionBitmap=0x00200000,NoActivate=0x08000000,
        ToolWindow=0x80,Transparent=0x20,Topmost=8;
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern nint CreateWindowExW(uint ex,string cls,string title,uint style,int x,int y,int w,int h,nint parent,nint menu,nint module,nint param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")] static extern bool ShowWindow(nint hwnd,int cmd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll",SetLastError=true)] static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int w,int h,uint flags);

    nint hwnd;
    readonly DesktopWindowXamlSource island;
    RectInt32 workArea;
    internal nint Handle=>hwnd;
    internal UIElement Content=>island.Content;
    internal bool Visible=>hwnd!=0 && IsWindowVisible(hwnd);

    internal ToastWindow(UIElement content){
        uint flags=NoRedirectionBitmap|NoActivate|ToolWindow|Transparent|(App.Testing?0u:Topmost);
        hwnd=CreateWindowExW(flags,"STATIC","",Popup,-30000,-30000,1,1,0,0,0,0);
        if(hwnd==0)throw new Win32Exception(Marshal.GetLastWin32Error());
        try{
            island=new DesktopWindowXamlSource();
            island.Initialize(Win32Interop.GetWindowIdFromWindow(hwnd));
            island.SiteBridge.ResizePolicy=ContentSizePolicy.ResizeContentToParentWindow;
            island.Content=content;
            var clear=new PanelBackdrop();
            clear.Update(Windows.UI.Color.FromArgb(0,0,0,0));
            island.SystemBackdrop=clear;
            island.SiteBridge.Show();
        }catch{Dispose();throw;}
    }
    internal bool NeedsPlacement(RectInt32 area)=>!Visible || area!=workArea;
    internal void Hide()=>ShowWindow(hwnd,0);
    internal void Show(RectInt32 area){
        Hide();
        void Place(int x,int y,int w,int h){
            // SWP_NOACTIVATE | SWP_NOZORDER | SWP_NOOWNERZORDER
            if(!SetWindowPos(hwnd,0,x,y,w,h,0x214))throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        Place(App.Testing?-30000:area.X+8,App.Testing?-30000:area.Y+8,1,1);
        double scale=GetDpiForWindow(hwnd)/96d;
        int w=(int)Math.Ceiling(304*scale),h=(int)Math.Ceiling(96*scale);
        var point=App.ToastPoint(area,w,h,(int)Math.Round(-10*scale));
        Place(App.Testing?-30000:point.X,App.Testing?-30000:point.Y,w,h);
        workArea=area;
        ShowWindow(hwnd,4); // SW_SHOWNOACTIVATE
    }
    public void Dispose(){
        if(hwnd==0)return;
        try{island?.Dispose();}
        finally{DestroyWindow(hwnd);hwnd=0;}
    }
}
