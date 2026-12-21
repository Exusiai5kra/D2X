using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;

namespace D2X;

internal sealed class DaemonShell : IDisposable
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
    [StructLayout(LayoutKind.Sequential)] struct Point { public int X,Y; }
    [StructLayout(LayoutKind.Sequential)] struct Msg { public nint Hwnd; public uint Message; public nint WParam,LParam; public uint Time; public Point Pt; }
    [StructLayout(LayoutKind.Sequential)] struct MouseDevice { public ushort Page,Usage; public uint Flags; public nint Window; }
    [StructLayout(LayoutKind.Sequential)] struct TrayId { public uint Size; public nint Window; public uint Id; public Guid Guid; }
    [StructLayout(LayoutKind.Sequential)] struct BoundsPx { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Explicit,Size=48)]
    struct MouseInput {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(28)] public ushort Buttons;
        [FieldOffset(30)] public short Delta;
    }

    delegate nint Hook(nint hwnd,uint msg,nint w,nint l,nuint id,nuint data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern nint CreateWindowExW(uint ex,string cls,string title,uint style,int x,int y,int w,int h,nint parent,nint menu,nint module,nint param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")] static extern int GetMessageW(out Msg msg,nint hwnd,uint min,uint max);
    [DllImport("user32.dll")] static extern bool TranslateMessage(in Msg msg);
    [DllImport("user32.dll")] static extern nint DispatchMessageW(in Msg msg);
    [DllImport("user32.dll")] static extern void PostQuitMessage(int exitCode);
    [DllImport("user32.dll")] static extern bool PostMessageW(nint hwnd,uint msg,nint w,nint l);
    [DllImport("user32.dll")] static extern nuint SetTimer(nint hwnd,nuint id,uint elapse,nint proc);
    [DllImport("user32.dll")] static extern bool KillTimer(nint hwnd,nuint id);
    [DllImport("comctl32.dll")] static extern bool SetWindowSubclass(nint h,Hook hook,nuint id,nuint data);
    [DllImport("comctl32.dll")] static extern bool RemoveWindowSubclass(nint h,Hook hook,nuint id);
    [DllImport("comctl32.dll")] static extern nint DefSubclassProc(nint h,uint m,nint w,nint l);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern bool Shell_NotifyIcon(uint action,ref Notice data);
    [DllImport("shell32.dll")] static extern int Shell_NotifyIconGetRect(in TrayId id,out BoundsPx bounds);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern nint LoadImage(nint h,string path,int type,int x,int y,uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterWindowMessage(string msg);
    [DllImport("user32.dll")] static extern nint CreatePopupMenu();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool AppendMenu(nint h,uint flags,nuint id,string label);
    [DllImport("user32.dll")] static extern uint TrackPopupMenu(nint menu,uint flags,int x,int y,int reserved,nint hwnd,nint rect);
    [DllImport("user32.dll")] static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] internal static extern bool AllowSetForegroundWindow(int processId);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(nint value);
    [DllImport("user32.dll")] static extern nint WindowFromPoint(Point pt);
    [DllImport("user32.dll")] static extern nint GetAncestor(nint hwnd,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(nint hwnd,System.Text.StringBuilder buffer,int size);
    [DllImport("user32.dll")] static extern bool RegisterRawInputDevices(in MouseDevice device,uint count,uint size);
    [DllImport("user32.dll")] static extern uint GetRawInputData(nint input,uint command,out MouseInput mouse,ref uint size,uint header);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] internal static extern int MessageBox(nint h,string text,string title,uint flags);

    const uint WmTimer=0x0113,WmInput=0x00FF,WmHotkey=0x0312,WmAppAction=0x8042;
    const nuint TimerTick=1,TimerLeave=2;

    readonly nint hwnd;
    readonly Hook hook;
    readonly Action<int> dispatch;
    internal Action<int,int>? MenuRequested;
    internal void NativeMenu(int x,int y){
        var menu=CreatePopupMenu();
        try{
            AppendMenu(menu,0,1,"快捷面板");AppendMenu(menu,0,2,"完整面板");
            AppendMenu(menu,0,3,"暂停 / 恢复");AppendMenu(menu,0x800,0,"");AppendMenu(menu,0,4,"退出 D2X");
            var owner=hwnd;
            SetForegroundWindow(owner);
            var command=TrackPopupMenu(menu,0x102,x,y,0,owner,0);
            if(command!=0)dispatch((int)command);
        }finally{DestroyMenu(menu);}
    }
    readonly Action onTick;
    readonly uint recreated=RegisterWindowMessage("TaskbarCreated");
    readonly ConcurrentQueue<Action> actions=new();
    readonly int mainThreadId=Environment.CurrentManagedThreadId;
    readonly int[] ids=new int[Shortcut.Count];
    Notice data;
    bool listening,leaveActive,disposed;
    int tickMs=250,trayPixels;
    long retryTrayAt;
    string? trayState;

    public bool HasTray {get;private set;}
    internal string? TrayState=>trayState;
    internal nint Handle=>hwnd;
    internal Action<int,int,int>? Scrolled;

    internal static string Icon=>Path.Combine(AppContext.BaseDirectory,"controller.ico");
    internal static string TrayPath(string state)=>Path.Combine(AppContext.BaseDirectory,"tray",state+".ico");

    internal DaemonShell(Action<int> onCommand,Action tick){
        try{SetProcessDpiAwarenessContext(-4);}catch{}
        dispatch=onCommand;
        onTick=tick;
        hook=Process;
        hwnd=CreateWindowExW(0,"STATIC","D2X.Daemon.Shell",0,0,0,0,0,0,0,0,0);
        if(hwnd==0)throw new InvalidOperationException("托盘窗口初始化失败");
        if(!SetWindowSubclass(hwnd,hook,1,0)){
            DestroyWindow(hwnd);
            throw new InvalidOperationException("托盘窗口初始化失败");
        }
        int pixels=Math.Max(16,(int)Math.Round(16*GetDpiForWindow(hwnd)/96d));
        data=new(){size=Marshal.SizeOf<Notice>(),hwnd=hwnd,id=1,flags=7,message=0x8041,
            icon=LoadImage(0,Icon,1,pixels,pixels,0x10),tip="D2X",info="",title=""};
        HasTray=Shell_NotifyIcon(0,ref data);
        SetTimer(hwnd,TimerTick,(uint)tickMs,0);
    }

    internal void SetTickRate(int ms){
        if(disposed || ms==tickMs)return;
        tickMs=ms;
        SetTimer(hwnd,TimerTick,(uint)ms,0);
    }

    internal void Post(Action action){
        if(disposed)return;
        actions.Enqueue(action);
        PostMessageW(hwnd,WmAppAction,0,0);
    }

    internal void Invoke(Action action){
        if(Environment.CurrentManagedThreadId==mainThreadId)action();
        else Post(action);
    }

    internal void RunLoop(){
        while(GetMessageW(out var msg,0,0,0)>0){
            TranslateMessage(in msg);
            DispatchMessageW(in msg);
        }
    }

    internal void PostQuit(){
        if(disposed)return;
        if(Environment.CurrentManagedThreadId==mainThreadId)PostQuitMessage(0);
        else Post(()=>PostQuitMessage(0));
    }

    internal bool Bound(int slot)=>ids[slot]!=0;

    internal bool Assign(int slot,Shortcut value,Action save){
        int old=ids[slot],first=1509+2*slot;
        int next=old==first?first+1:first;
        if(value==default)next=0;
        else if(!Native.RegisterHotKey(data.hwnd,next,value.Modifiers|0x4000,value.Key))return false;
        try{save();}
        catch{
            if(next!=0)Native.UnregisterHotKey(data.hwnd,next);
            throw;
        }
        ids[slot]=next;
        if(old!=0)Native.UnregisterHotKey(data.hwnd,old);
        return true;
    }

    public void Notify(string text){
        if(!HasTray)return;
        var notice=data;
        notice.flags=0x10;notice.title="D2X · 更新";notice.info=text;notice.infoFlags=1;
        Shell_NotifyIcon(1,ref notice);
    }

    public void SetTrayIcon(string state){
        if(Environment.TickCount64<retryTrayAt)return;
        if(!HasTray && !(HasTray=Shell_NotifyIcon(0,ref data))){retryTrayAt=Environment.TickCount64+1500;return;}
        int pixels=Math.Max(16,(int)Math.Round(16*GetDpiForWindow(data.hwnd)/96d));
        if(trayState==state && trayPixels==pixels)return;
        nint icon=LoadImage(0,TrayPath(state),1,pixels,pixels,0x10);
        if(icon==0){retryTrayAt=Environment.TickCount64+1500;return;}
        var update=data;
        update.flags=2; // NIF_ICON
        update.icon=icon;
        if(!Shell_NotifyIcon(1,ref update)){
            update.flags=data.flags;
            if(!Shell_NotifyIcon(0,ref update)){
                DestroyIcon(icon);
                trayState=null;
                retryTrayAt=Environment.TickCount64+1500;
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
        if(!HasTray)return;
        if(text.Length>120)text=text[..120];
        if(data.tip==text)return;
        data.tip=text;
        var tip=data;
        tip.flags=4;
        if(!Shell_NotifyIcon(1,ref tip))trayState=null;
    }

    bool OverTray(out Point p){
        var id=new TrayId{Size=(uint)Marshal.SizeOf<TrayId>(),Window=data.hwnd,Id=data.id};
        if(!GetCursorPos(out p) || Shell_NotifyIconGetRect(in id,out var box)!=0 ||
           p.X<box.Left || p.X>=box.Right || p.Y<box.Top || p.Y>=box.Bottom)return false;
        var cls=new System.Text.StringBuilder(96);
        GetClassName(GetAncestor(WindowFromPoint(p),2),cls,cls.Capacity);
        return cls.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "NotifyIconOverflowWindow" or "TopLevelWindowForOverflowXamlIsland";
    }

    void WatchTray(bool on){
        if(listening==on || on && (Scrolled==null || !OverTray(out _)))return;
        var mouse=new MouseDevice{Page=1,Usage=2,Flags=on?0x100u:1u,Window=on?data.hwnd:0};
        if(!RegisterRawInputDevices(in mouse,1,(uint)Marshal.SizeOf<MouseDevice>()))return;
        listening=on;
        if(!on){
            if(leaveActive){KillTimer(hwnd,TimerLeave);leaveActive=false;}
            return;
        }
        if(!leaveActive){SetTimer(hwnd,TimerLeave,180,0);leaveActive=true;}
    }

    void TrayInput(nint handle){
        uint length=48;
        if(GetRawInputData(handle,0x10000003,out var packet,ref length,24)!=48 ||
            packet.Type!=0 || (packet.Buttons&0x400)==0 || packet.Delta==0)return;
        if(OverTray(out var point))Scrolled?.Invoke(packet.Delta,point.X,point.Y);
        else WatchTray(false);
    }

    nint Process(nint h,uint msg,nint w,nint l,nuint id,nuint ctx){
        if(msg==WmAppAction){
            while(actions.TryDequeue(out var action)){
                try{action();}
                catch(Exception ex){Log.Write("DaemonShell: "+ex);}
            }
            return 0;
        }
        if(msg==WmTimer){
            if((nuint)w==TimerTick)onTick();
            else if((nuint)w==TimerLeave && !OverTray(out _))WatchTray(false);
            return 0;
        }
        if(msg==WmInput && listening)TrayInput(l);
        if(msg==recreated){
            WatchTray(false);
            trayState=null;retryTrayAt=0;
            HasTray=Shell_NotifyIcon(0,ref data) || Shell_NotifyIcon(1,ref data);
        }
        if(msg==WmHotkey && w!=0){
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

    public void Dispose(){
        if(disposed)return;
        disposed=true;MenuRequested=null;
        WatchTray(false);
        KillTimer(hwnd,TimerTick);
        Scrolled=null;
        foreach(int id in ids)if(id!=0)Native.UnregisterHotKey(data.hwnd,id);
        Shell_NotifyIcon(2,ref data);
        RemoveWindowSubclass(data.hwnd,hook,1);
        if(data.icon!=0)DestroyIcon(data.icon);
        data.icon=0;
        DestroyWindow(hwnd);
    }
}
