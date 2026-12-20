using System;
using System.IO;
using System.Runtime.InteropServices;

namespace D2X;

internal static class FullscreenApp
{
    [StructLayout(LayoutKind.Sequential)]
    struct Point { public int X,Y; }
    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct Monitor { public int Size; public Rect Bounds,Work; public uint Flags; }
    delegate bool Visit(nint window,nint data);
    [DllImport("user32.dll")] static extern bool EnumWindows(Visit visit,nint data);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] static extern nint GetWindow(nint hwnd,uint command);
    // Same visible, unowned top-level window test as Process.MainWindowHandle,
    // but enumerate the desktop once, not once per process.
    internal static System.Collections.Generic.HashSet<int> WindowOwners(){
        var owners=new System.Collections.Generic.HashSet<int>();
        EnumWindows((window,_)=>{
            if(IsWindowVisible(window) && GetWindow(window,4)==0 &&
               Native.GetWindowThreadProcessId(window,out int pid)!=0 && pid!=Environment.ProcessId)
                owners.Add(pid);
            return true;
        },0);
        return owners;
    }
    [DllImport("user32.dll")] static extern bool IsZoomed(nint hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] static extern bool GetClientRect(nint hwnd,out Rect rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(nint hwnd,ref Point pt);
    [DllImport("user32.dll")] static extern nint MonitorFromWindow(nint hwnd,uint flags);
    [DllImport("user32.dll",EntryPoint="GetMonitorInfoW")] static extern bool GetMonitorInfo(nint monitor,ref Monitor info);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int GetWindowLong(nint hwnd,int index);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint hwnd,int attribute,out int value,int size);

    // Client bounds exclude regular maximized window chrome and resize borders.
    internal static bool Covers(int x,int y,int width,int height,int left,int top,int right,int bottom)=>
        width>0 && height>0 && Math.Abs(x-left)<=2 && Math.Abs(y-top)<=2 &&
        Math.Abs(x+width-right)<=2 && Math.Abs(y+height-bottom)<=2;
    internal static bool Eligible(string path)=>Profile.ValidApp(path) && !Settings.IsOverlay(path) &&
        Path.GetFileName(path).ToLowerInvariant() is not ("explorer.exe" or "shellexperiencehost.exe" or
        "startmenuexperiencehost.exe" or "applicationframehost.exe" or "textinputhost.exe" or "searchhost.exe" or
        "d2x.exe" or "d2x.ui.exe" or "lockapp.exe" or "dwm.exe");
    internal static bool WindowStyle(int extended,int style,bool zoomed)=>
        (extended&0x080000a0)==0 && (!zoomed || (style&0x00c40000)==0);
    internal static string Find(){
        string result="";
        // EnumWindows follows Z order, including a fullscreen game behind our panel.
        EnumWindows((window,_)=>{
            if(!IsWindowVisible(window) || IsIconic(window) ||
                Native.GetWindowThreadProcessId(window,out int pid)==0 || pid==Environment.ProcessId ||
                !WindowStyle(GetWindowLong(window,-20),GetWindowLong(window,-16),IsZoomed(window)) || !GetClientRect(window,out var rect))return true;
            var origin=new Point();
            var monitor=new Monitor{Size=Marshal.SizeOf<Monitor>()};
            if(!ClientToScreen(window,ref origin) || !GetMonitorInfo(MonitorFromWindow(window,0),ref monitor))return true;
            var b=monitor.Bounds;
            if(!Covers(origin.X,origin.Y,rect.Right,rect.Bottom,b.Left,b.Top,b.Right,b.Bottom) ||
                DwmGetWindowAttribute(window,14,out int cloaked,4)==0 && cloaked!=0)return true;
            var path=Native.ImagePath(pid);
            if(!Eligible(path))return true;
            result=path;
            return false;
        },0);
        return result;
    }
}
