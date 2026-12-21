using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace D2X;

// The WinUI windows share a tray endpoint on the quick window's HWND.
internal sealed partial class Shell : IDisposable
{
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Notice {
        public int size;
        public nint hwnd;
        public uint id,flags,message;
        public nint icon;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string tip;
        public uint state,mask;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)] public string info;
        public uint version;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] public string title;
        public uint infoFlags;
        public Guid guid;
        public nint balloon;
    }
    delegate nint Hook(nint hwnd,uint msg,nint w,nint l,nuint id,nuint data);
    [DllImport("comctl32.dll")] static extern bool SetWindowSubclass(nint h,Hook hook,nuint id,nuint data);
    [DllImport("comctl32.dll")] static extern bool RemoveWindowSubclass(nint h,Hook hook,nuint id);
    [DllImport("comctl32.dll")] static extern nint DefSubclassProc(nint h,uint m,nint w,nint l);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern bool Shell_NotifyIcon(uint action,ref Notice data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern nint LoadImage(nint h,string path,int type,int x,int y,uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterWindowMessage(string msg);
    [DllImport("user32.dll")] static extern nint CreatePopupMenu();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool AppendMenu(nint h,uint flags,nuint id,string label);
    [DllImport("user32.dll")] static extern uint TrackPopupMenu(nint menu,uint flags,int x,int y,int reserved,nint hwnd,nint rect);
    [DllImport("user32.dll")] static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] internal static extern bool GetCursorPos(out PointInt32 point);
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
    internal readonly record struct FocusTarget(nint Window,int Pid,uint Thread){
        internal static FocusTarget Capture(){
            var hwnd=Native.GetForegroundWindow();
            var thread=Native.GetWindowThreadProcessId(hwnd,out var pid);
            return thread==0?default:new(hwnd,pid,thread);
        }
        internal bool CanReturn(nint panel,nint foreground,int pid,uint thread,bool visible)=>
            Window!=0 && Window!=panel && foreground==panel && visible && Pid==pid && Thread==thread;
        internal void Restore(nint panel){
            if(Window==0)return;
            var thread=Native.GetWindowThreadProcessId(Window,out var pid);
            if(CanReturn(panel,Native.GetForegroundWindow(),pid,thread,IsWindowVisible(Window)))SetForegroundWindow(Window);
        }
    }
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] internal static extern int MessageBox(nint h,string text,string title,uint flags);
    // Work in screen pixels. XAML-relative pointer positions move with the window.
    internal static PointInt32 DragTo(PointInt32 origin,PointInt32 start,PointInt32 now)=>
        new(origin.X+(now.X-start.X),origin.Y+(now.Y-start.Y));
    readonly Hook hook;
    readonly Action<int> dispatch;
    internal Action<int,int>? MenuRequested;
    internal void NativeMenu(int x,int y){
        var menu=CreatePopupMenu();
        try{
            AppendMenu(menu,0,1,"快捷面板");AppendMenu(menu,0,2,"完整面板");
            AppendMenu(menu,0,3,"暂停 / 恢复");AppendMenu(menu,0x800,0,"");AppendMenu(menu,0,4,"退出 D2X");
            var owner=data.hwnd;
            SetForegroundWindow(owner);
            var command=TrackPopupMenu(menu,0x102,x,y,0,owner,0);
            if(command!=0)dispatch((int)command);
        }finally{DestroyMenu(menu);}
    }
    readonly uint recreated=RegisterWindowMessage("TaskbarCreated");
    Notice data;
    public bool HasTray {get;private set;}
    internal string? TrayState=>trayState;
    internal static string TrayPath(string state)=>Path.Combine(AppContext.BaseDirectory,"tray",state+".ico");
    long retryTrayAt;
    void RetryTray(){
        retryTrayAt=Environment.TickCount64+1500;
    }
    readonly int[] ids=new int[Shortcut.Count];
    internal bool Bound(int slot)=>ids[slot]!=0;
    internal bool Assign(int slot,Shortcut value,Action save){
        int old=ids[slot],first=1509+2*slot;
        int next=old==first?first+1:first;
        // Keep the previous registration until both Windows and the file accept the change.
        if(value==default)next=0;
        else if(!App.Testing && !Native.RegisterHotKey(data.hwnd,next,value.Modifiers|0x4000,value.Key))return false;
        try{save();}
        catch{
            if(next!=0 && !App.Testing)Native.UnregisterHotKey(data.hwnd,next);
            throw;
        }
        ids[slot]=next;
        if(old!=0 && !App.Testing)Native.UnregisterHotKey(data.hwnd,old);
        return true;
    }
    public Shell(nint hwnd,Action<int> action){
        hook=Process;
        dispatch=action;
        if(!SetWindowSubclass(hwnd,hook,1,0))throw new InvalidOperationException("托盘窗口初始化失败");
        int pixels=(int)Math.Round(16*GetDpiForWindow(hwnd)/96d);
        data=new(){size=Marshal.SizeOf<Notice>(),hwnd=hwnd,id=1,flags=7,message=0x8041,
            icon=LoadImage(0,Icon,1,pixels,pixels,0x10),tip="D2X",info="",title=""};
        HasTray=Shell_NotifyIcon(0,ref data);
    }
    public static string Icon=>Path.Combine(AppContext.BaseDirectory,"controller.ico");
    public void Notify(string text){
        if(!HasTray || App.Testing)return;
        var notice=data;
        notice.flags=0x10;notice.title="D2X · 更新";notice.info=text;notice.infoFlags=1;
        Shell_NotifyIcon(1,ref notice);
    }
    string? trayState;
    int trayPixels;
    public void SetTrayIcon(string state){
        if(Environment.TickCount64<retryTrayAt)return;
        if(!HasTray && !(HasTray=Shell_NotifyIcon(0,ref data))){RetryTray();return;}
        int pixels=Math.Max(16,(int)Math.Round(16*GetDpiForWindow(data.hwnd)/96d));
        if(trayState==state && trayPixels==pixels)return;
        nint icon=LoadImage(0,TrayPath(state),1,pixels,pixels,0x10);
        if(icon==0){RetryTray();return;}
        var update=data;
        update.flags=2; // NIF_ICON
        update.icon=icon;
        if(!Shell_NotifyIcon(1,ref update)){
            // The shell may have lost the entry during an Explorer restart.
            update.flags=data.flags;
            if(!Shell_NotifyIcon(0,ref update)){
                DestroyIcon(icon);
                trayState=null;
                RetryTray();
                return;
            }
        }
        nint previous=data.icon;
        data.icon=icon;
        trayState=state;
        trayPixels=pixels;
        if(previous!=0)DestroyIcon(previous);
    }
    public void Tip(string text){
        if(text.Length>120)text=text[..120];
        if(data.tip==text)return;
        data.tip=text;
        var tip=data;
        tip.flags=4; // NIF_TIP only, leave the last icon in place.
        if(!Shell_NotifyIcon(1,ref tip))trayState=null;
    }
    nint Process(nint h,uint msg,nint w,nint l,nuint id,nuint ctx){
        if(msg==0xff && listening)TrayInput(l);
        if(msg==recreated){
            WatchTray(false);
            trayState=null;retryTrayAt=0;
            HasTray=Shell_NotifyIcon(0,ref data) || Shell_NotifyIcon(1,ref data);
        }
        if(msg==0x0312 && w!=0){
            int slot=Array.IndexOf(ids,(int)w);
            if(slot>=0){dispatch(100+slot);return 0;}
        }
        if(msg==data.message && w==1){
            if(l==0x200)WatchTray(true);
            if(l==0x202)dispatch(0);
            if(l==0x205){
                GetCursorPos(out var point);
                if(MenuRequested is {} show)show(point.X,point.Y);
                else NativeMenu(point.X,point.Y);
            }
            return 0;
        }
        return DefSubclassProc(h,msg,w,l);
    }
    internal static PointInt32 Corner(RectInt32 work,int width,int height)=>
        new(work.X+work.Width-width-12,work.Y+work.Height-height-12);
    internal static double WindowScale(Window window)=>GetDpiForWindow(App.Handle(window))/96d;
    public static void Place(Window window,int width,int height,bool corner,bool test,Window? anchor=null){
        window.AppWindow.MoveAndResize(Bounds(window,width,height,corner,test,anchor));
    }
    internal static RectInt32 Bounds(Window window,int width,int height,bool corner,bool test,Window? anchor=null){
        var app=window.AppWindow;
        var hwnd=WinRT.Interop.WindowNative.GetWindowHandle(window);
        GetCursorPos(out var point);
        var a=anchor!=null && !test?DisplayArea.GetFromWindowId(anchor.AppWindow.Id,DisplayAreaFallback.Primary).WorkArea:
            DisplayArea.GetFromPoint(point,DisplayAreaFallback.Primary).WorkArea;
        if(!test && !app.IsVisible)app.Move(new(a.X+5,a.Y+5));
        double scale=GetDpiForWindow(hwnd)/96d;
        int w=Math.Min(a.Width-16,(int)Math.Ceiling(width*scale));
        int h=Math.Min(a.Height-16,(int)Math.Ceiling(height*scale));
        var origin=corner?Corner(a,w,h):new PointInt32(a.X+(a.Width-w)/2,a.Y+(a.Height-h)/2);
        if(anchor!=null && !test){
            var pos=anchor.AppWindow.Position;
            var size=anchor.AppWindow.Size;
            origin=new PointInt32(Math.Clamp(pos.X+size.Width-w,a.X,a.X+a.Width-w),
                Math.Clamp(pos.Y+size.Height-h,a.Y,a.Y+a.Height-h));
        }
        return new(test?-22000:origin.X,test?-22000:origin.Y,w,h);
    }
    bool disposed;
    public void Dispose(){
        if(disposed)return;
        disposed=true;MenuRequested=null;
        WatchTray(false);
        leave?.Stop();Scrolled=null;
        foreach(int id in ids)if(id!=0 && !App.Testing)Native.UnregisterHotKey(data.hwnd,id);
        Shell_NotifyIcon(2,ref data);
        RemoveWindowSubclass(data.hwnd,hook,1);
        if(data.icon!=0)DestroyIcon(data.icon);
        data.icon=0;
    }
}