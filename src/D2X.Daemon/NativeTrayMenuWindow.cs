using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace D2X;

// Opaque Win32 + DWM rounded popup menu for instant tray right-click without launching D2X.UI.exe.
internal sealed class NativeTrayMenuWindow : IDisposable
{
    const uint WsPopup=0x80000000,WsClipChildren=0x02000000;
    const uint WsExToolWindow=0x00000080,WsExTopmost=0x00000008;
    const uint WmDestroy=0x0002,WmActivate=0x0006,WmSetFocus=0x0007,WmKillFocus=0x0008,
        WmPaint=0x000F,WmClose=0x0010,WmEraseBkgnd=0x0014,WmSysColorChange=0x0015,WmShowWindow=0x0018,
        WmSettingChange=0x001A,WmCancelMode=0x001F,WmKeyDown=0x0100,
        WmMouseMove=0x0200,WmLButtonDown=0x0201,WmLButtonUp=0x0202,
        WmDpiChanged=0x02E0,WmThemeChanged=0x031A,WmMouseLeave=0x02A3;
    const int VkReturn=0x0D,VkEscape=0x1B,VkSpace=0x20,VkUp=0x26,VkDown=0x28;
    const int DwmwaUseImmersiveDarkMode=20,DwmwaWindowCornerPreference=33,DwmwaBorderColor=34,DwmwcpRound=2;
    const int PixelFormat32bppPARGB=0xE200B;
    const uint Srccopy=0x00CC0020;

    [StructLayout(LayoutKind.Sequential)] struct Point { public int X,Y; }
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MonitorInfo { public int Size; public Rect Monitor,Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] struct RectF { public float X,Y,Width,Height; }
    [StructLayout(LayoutKind.Sequential)] struct GdiplusStartupInput { public uint Version; public nint DebugEventCallback; public int SuppressBackgroundThread,SuppressExternalCodecs; }
    [StructLayout(LayoutKind.Sequential)] struct HighContrastInfo { public uint Size,Flags; public nint DefaultScheme; }
    [StructLayout(LayoutKind.Sequential)] struct TrackMouseEventInfo { public uint Size,Flags; public nint Hwnd; public uint HoverTime; }
    [StructLayout(LayoutKind.Sequential)] struct PaintStruct {
        public nint Hdc;
        public int Erase;
        public Rect Paint;
        public int Restore,IncUpdate;
        public long R1,R2,R3,R4;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct WndClassEx {
        public uint Size,Style;
        public nint WndProc;
        public int ClsExtra,WndExtra;
        public nint Instance,Icon,Cursor,Background;
        public string? MenuName;
        public string ClassName;
        public nint IconSm;
    }

    delegate nint WndProcDelegate(nint hwnd,uint msg,nint w,nint l);
    delegate nint SubclassProc(nint hwnd,uint msg,nint w,nint l,nuint id,nuint data);

    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern nint GetModuleHandleW(string? name);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern ushort RegisterClassExW(in WndClassEx wc);
    [DllImport("user32.dll")] static extern nint DefWindowProcW(nint hwnd,uint msg,nint w,nint l);
    [DllImport("user32.dll")] static extern nint LoadCursorW(nint instance,nint cursorName);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern nint CreateWindowExW(uint ex,string cls,string title,uint style,int x,int y,int w,int h,nint parent,nint menu,nint module,nint param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")] static extern bool ShowWindow(nint hwnd,int cmd);
    [DllImport("user32.dll")] static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point pt);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] static extern nint SetFocus(nint hwnd);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")] static extern nint MonitorFromPoint(Point pt,uint flags);
    [DllImport("user32.dll",EntryPoint="GetMonitorInfoW")] static extern bool GetMonitorInfo(nint monitor,ref MonitorInfo info);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint hwnd,out Rect rect);
    [DllImport("user32.dll")] static extern bool GetClientRect(nint hwnd,out Rect rect);
    [DllImport("user32.dll")] static extern bool InvalidateRect(nint hwnd,nint rect,bool erase);
    [DllImport("user32.dll")] static extern bool UpdateWindow(nint hwnd);
    [DllImport("user32.dll")] static extern nint BeginPaint(nint hwnd,out PaintStruct ps);
    [DllImport("user32.dll")] static extern bool EndPaint(nint hwnd,in PaintStruct ps);
    [DllImport("user32.dll")] static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(nint hwnd,nint dc);
    [DllImport("user32.dll")] static extern uint GetSysColor(int index);
    [DllImport("user32.dll")] static extern bool SystemParametersInfoW(uint action,uint param,ref HighContrastInfo info,uint flags);
    [DllImport("user32.dll")] static extern bool TrackMouseEvent(ref TrackMouseEventInfo info);
    [DllImport("comctl32.dll")] static extern bool SetWindowSubclass(nint h,SubclassProc proc,nuint id,nuint data);
    [DllImport("comctl32.dll")] static extern bool RemoveWindowSubclass(nint h,SubclassProc proc,nuint id);
    [DllImport("comctl32.dll")] static extern nint DefSubclassProc(nint h,uint m,nint w,nint l);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint hwnd,int attribute,ref int value,int size);

    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateDIBSection(nint dc,int[] bmi,uint usage,out nint bits,nint section,uint offset);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc,nint obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] static extern bool BitBlt(nint hdcDest,int xDest,int yDest,int w,int h,nint hdcSrc,int xSrc,int ySrc,uint rop);

    [DllImport("gdiplus.dll")] static extern int GdiplusStartup(out nuint token,ref GdiplusStartupInput input,nint output);
    [DllImport("gdiplus.dll")] static extern void GdiplusShutdown(nuint token);
    [DllImport("gdiplus.dll")] static extern int GdipCreateBitmapFromScan0(int width,int height,int stride,int format,nint scan0,out nint bitmap);
    [DllImport("gdiplus.dll")] static extern int GdipGetImageGraphicsContext(nint image,out nint graphics);
    [DllImport("gdiplus.dll")] static extern int GdipDisposeImage(nint image);
    [DllImport("gdiplus.dll")] static extern int GdipDeleteGraphics(nint graphics);
    [DllImport("gdiplus.dll")] static extern int GdipSetSmoothingMode(nint graphics,int mode);
    [DllImport("gdiplus.dll")] static extern int GdipSetTextRenderingHint(nint graphics,int hint);
    [DllImport("gdiplus.dll")] static extern int GdipCreatePath(int brushMode,out nint path);
    [DllImport("gdiplus.dll")] static extern int GdipDeletePath(nint path);
    [DllImport("gdiplus.dll")] static extern int GdipAddPathArc(nint path,float x,float y,float w,float h,float startAngle,float sweepAngle);
    [DllImport("gdiplus.dll")] static extern int GdipClosePathFigure(nint path);
    [DllImport("gdiplus.dll")] static extern int GdipCreateSolidFill(uint color,out nint brush);
    [DllImport("gdiplus.dll")] static extern int GdipDeleteBrush(nint brush);
    [DllImport("gdiplus.dll")] static extern int GdipFillRectangle(nint graphics,nint brush,float x,float y,float w,float h);
    [DllImport("gdiplus.dll")] static extern int GdipFillPath(nint graphics,nint brush,nint path);
    [DllImport("gdiplus.dll")] static extern int GdipFillEllipse(nint graphics,nint brush,float x,float y,float w,float h);
    [DllImport("gdiplus.dll",CharSet=CharSet.Unicode)] static extern int GdipCreateFontFamilyFromName(string name,nint collection,out nint family);
    [DllImport("gdiplus.dll")] static extern int GdipDeleteFontFamily(nint family);
    [DllImport("gdiplus.dll")] static extern int GdipCreateFont(nint family,float emSize,int style,int unit,out nint font);
    [DllImport("gdiplus.dll")] static extern int GdipDeleteFont(nint font);
    [DllImport("gdiplus.dll")] static extern int GdipCreateStringFormat(int attr,int lang,out nint format);
    [DllImport("gdiplus.dll")] static extern int GdipDeleteStringFormat(nint format);
    [DllImport("gdiplus.dll")] static extern int GdipSetStringFormatAlign(nint format,int align);
    [DllImport("gdiplus.dll")] static extern int GdipSetStringFormatLineAlign(nint format,int align);
    [DllImport("gdiplus.dll")] static extern int GdipSetStringFormatTrimming(nint format,int trimming);
    [DllImport("gdiplus.dll")] static extern int GdipSetStringFormatFlags(nint format,int flags);
    [DllImport("gdiplus.dll",CharSet=CharSet.Unicode)] static extern int GdipDrawString(nint graphics,string text,int length,nint font,ref RectF rect,nint format,nint brush);

    const string WindowClassName="D2X.NativeTrayMenu";
    static readonly WndProcDelegate BaseWndProc=DefWindowProcW;
    static readonly nint ClassInstance=GetModuleHandleW(null);
    static readonly ushort RegisteredClass=RegisterMenuClass();

    static ushort RegisterMenuClass(){
        var wc=new WndClassEx{
            Size=(uint)Marshal.SizeOf<WndClassEx>(),
            WndProc=Marshal.GetFunctionPointerForDelegate(BaseWndProc),
            Instance=ClassInstance,
            Cursor=LoadCursorW(0,32512), // IDC_ARROW
            ClassName=WindowClassName
        };
        ushort atom=RegisterClassExW(in wc);
        if(atom==0)throw new Win32Exception(Marshal.GetLastWin32Error());
        return atom;
    }

    readonly Action<int> onCommand;
    readonly Action? onHidden;
    readonly SubclassProc proc;
    nint hwnd;
    nuint gdipToken;
    int bmpW,bmpH;
    nint memDc,dib,oldBmp,dibBits;

    string currentTitle="全局默认";
    OutputMode currentMode=OutputMode.Direct;
    bool currentPaused,currentDark;
    string currentFont="";
    int hoverIndex=-1,pressedIndex=-1,focusIndex=-1;
    bool keyboardFocusVisible,trackingMouse,showingGuard;

    internal bool Visible=>hwnd!=0 && IsWindowVisible(hwnd);
    internal long LastDeactivatedAt {get;private set;}
    internal int LastDeactivateX {get;private set;}
    internal int LastDeactivateY {get;private set;}
    internal int LastOpenX {get;private set;}
    internal int LastOpenY {get;private set;}

    internal NativeTrayMenuWindow(Action<int> onCommand,Action? onHidden=null){
        _ = RegisteredClass;
        this.onCommand=onCommand;
        this.onHidden=onHidden;
        var input=new GdiplusStartupInput{Version=1};
        if(GdiplusStartup(out gdipToken,ref input,0)!=0)gdipToken=0;
        proc=WndProc;
        EnsureWindow();
    }

    void EnsureWindow(){
        if(hwnd!=0 && IsWindow(hwnd))return;
        hwnd=0;
        uint style=WsPopup|WsClipChildren;
        uint exStyle=WsExToolWindow|WsExTopmost;
        hwnd=CreateWindowExW(exStyle,WindowClassName,"D2X",style,-30000,-30000,1,1,0,0,ClassInstance,0);
        if(hwnd==0)throw new Win32Exception(Marshal.GetLastWin32Error());
        SetWindowSubclass(hwnd,proc,1,0);
    }

    static bool IsHighContrast(){
        var hc=new HighContrastInfo{Size=(uint)Marshal.SizeOf<HighContrastInfo>()};
        return SystemParametersInfoW(0x0042,hc.Size,ref hc,0) && (hc.Flags&1)!=0;
    }

    void ApplyDwm(bool dark,bool highContrast){
        if(hwnd==0 || !OperatingSystem.IsWindowsVersionAtLeast(10,0,22000))return;
        int darkVal=TrayMenuLayout.DwmDarkModeValue(dark,highContrast);
        int round=DwmwcpRound;
        int border=unchecked((int)TrayMenuLayout.DwmBorderColorRef(dark,highContrast));
        DwmSetWindowAttribute(hwnd,DwmwaWindowCornerPreference,ref round,sizeof(int));
        DwmSetWindowAttribute(hwnd,DwmwaUseImmersiveDarkMode,ref darkVal,sizeof(int));
        DwmSetWindowAttribute(hwnd,DwmwaBorderColor,ref border,sizeof(int));
    }

    double CurrentScale()=>hwnd==0?1.0:Math.Max(1.0,GetDpiForWindow(hwnd)/96d);

    internal void Show(int cursorX,int cursorY,string profileTitle,OutputMode mode,bool paused,bool dark,string fontName){
        EnsureWindow();
        if(hwnd==0)return;
        currentTitle=string.IsNullOrWhiteSpace(profileTitle)?"全局默认":profileTitle;
        currentMode=mode;
        currentPaused=paused;
        currentDark=dark;
        currentFont=fontName??"";
        hoverIndex=-1;
        pressedIndex=-1;
        focusIndex=0;
        keyboardFocusVisible=false;

        var monitor=MonitorFromPoint(new Point{X=cursorX,Y=cursorY},2); // MONITOR_DEFAULTTONEAREST
        var info=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};
        if(!GetMonitorInfo(monitor,ref info))return;
        var work=info.Work;

        showingGuard=true;
        try{
            // Move onto target monitor (hidden) so GetDpiForWindow picks up the monitor DPI.
            SetWindowPos(hwnd,0,work.Left+2,work.Top+2,1,1,0x0014); // SWP_NOACTIVATE | SWP_NOZORDER
            double scale=CurrentScale();
            int frameW=0,frameH=0;
            if(GetWindowRect(hwnd,out var wr) && GetClientRect(hwnd,out var cr)){
                frameW=Math.Max(0,(wr.Right-wr.Left)-(cr.Right-cr.Left));
                frameH=Math.Max(0,(wr.Bottom-wr.Top)-(cr.Bottom-cr.Top));
            }
            var bounds=TrayMenuLayout.ComputeBounds(work.Left,work.Top,work.Right-work.Left,work.Bottom-work.Top,
                cursorX,cursorY,scale,frameW,frameH);
            int clientW=Math.Max(1,bounds.Width-frameW);
            int clientH=Math.Max(1,bounds.Height-frameH);
            bool hc=IsHighContrast();
            ApplyDwm(dark,hc);
            Render(clientW,clientH,(float)scale,hc);
            LastOpenX=cursorX;
            LastOpenY=cursorY;
            SetWindowPos(hwnd,-1 /* HWND_TOPMOST */,bounds.X,bounds.Y,bounds.Width,bounds.Height,0x0240); // SWP_SHOWWINDOW | SWP_NOOWNERZORDER
            ShowWindow(hwnd,5); // SW_SHOW
            SetForegroundWindow(hwnd);
            SetFocus(hwnd);
            InvalidateRect(hwnd,0,false);
            UpdateWindow(hwnd);
        }finally{
            showingGuard=false;
        }
    }

    internal void Refresh(string profileTitle,OutputMode mode,bool paused,bool dark,string fontName){
        currentTitle=string.IsNullOrWhiteSpace(profileTitle)?"全局默认":profileTitle;
        currentMode=mode;
        currentPaused=paused;
        currentDark=dark;
        currentFont=fontName??"";
        if(!Visible)return;
        bool hc=IsHighContrast();
        ApplyDwm(dark,hc);
        double scale=CurrentScale();
        int clientW=bmpW>0?bmpW:(int)Math.Ceiling(TrayMenuLayout.MenuWidth*scale);
        int clientH=bmpH>0?bmpH:(int)Math.Ceiling(TrayMenuLayout.MenuHeight*scale);
        Render(clientW,clientH,(float)scale,hc);
        Redraw();
    }

    internal void Hide(bool fromDeactivate=false){
        bool wasVisible=Visible;
        trackingMouse=false;
        hoverIndex=-1;
        pressedIndex=-1;
        keyboardFocusVisible=false;
        if(fromDeactivate){
            LastDeactivatedAt=Environment.TickCount64;
            if(GetCursorPos(out var pt)){LastDeactivateX=pt.X;LastDeactivateY=pt.Y;}
        }
        if(wasVisible)ShowWindow(hwnd,0); // SW_HIDE
        ReleaseSurface();
        if(wasVisible)onHidden?.Invoke();
    }

    void Redraw(){
        if(hwnd==0 || !IsWindowVisible(hwnd))return;
        InvalidateRect(hwnd,0,false);
        UpdateWindow(hwnd);
    }

    void ActivateItem(int index){
        Hide();
        onCommand(index+1);
    }

    nint WndProc(nint h,uint msg,nint w,nint l,nuint id,nuint ctx){
        switch(msg){
            case WmEraseBkgnd:
                return 1;
            case WmPaint:{
                nint hdc=BeginPaint(h,out var ps);
                try{
                    if(dibBits==0 || memDc==0){
                        if(GetClientRect(h,out var cr) && cr.Right>cr.Left && cr.Bottom>cr.Top){
                            Render(cr.Right-cr.Left,cr.Bottom-cr.Top,(float)CurrentScale(),IsHighContrast());
                        }
                    }
                    if(memDc!=0 && bmpW>0 && bmpH>0){
                        BitBlt(hdc,0,0,bmpW,bmpH,memDc,0,0,Srccopy);
                    }
                }finally{EndPaint(h,in ps);}
                return 0;
            }
            case WmClose:
                Hide();
                return 0;
            case WmShowWindow:
                if(w==0)ReleaseSurface();
                break;
            case WmActivate:
                if(!showingGuard && ((uint)w&0xFFFF)==0)Hide(fromDeactivate:true);
                return 0;
            case WmKillFocus:
            case WmCancelMode:
                if(!showingGuard)Hide(fromDeactivate:true);
                return 0;
            case WmSetFocus:
                return 0;
            case WmMouseMove:{
                if(!trackingMouse){
                    var tme=new TrackMouseEventInfo{Size=(uint)Marshal.SizeOf<TrackMouseEventInfo>(),Flags=2 /* TME_LEAVE */,Hwnd=h};
                    trackingMouse=TrackMouseEvent(ref tme);
                }
                int x=unchecked((short)(l&0xFFFF));
                int y=unchecked((short)((l>>16)&0xFFFF));
                if(((long)w&1)==0)pressedIndex=-1;
                int hit=TrayMenuLayout.HitTestItem(x,y,CurrentScale());
                if(hit!=hoverIndex){
                    hoverIndex=hit;
                    keyboardFocusVisible=false;
                    if(Visible){
                        Render(bmpW,bmpH,(float)CurrentScale(),IsHighContrast());
                        Redraw();
                    }
                }
                return 0;
            }
            case WmMouseLeave:
                trackingMouse=false;
                if(hoverIndex!=-1 || pressedIndex!=-1){
                    hoverIndex=-1;
                    pressedIndex=-1;
                    if(Visible){
                        Render(bmpW,bmpH,(float)CurrentScale(),IsHighContrast());
                        Redraw();
                    }
                }
                return 0;
            case WmLButtonDown:{
                int x=unchecked((short)(l&0xFFFF));
                int y=unchecked((short)((l>>16)&0xFFFF));
                int hit=TrayMenuLayout.HitTestItem(x,y,CurrentScale());
                pressedIndex=hit;
                if(hit>=0)focusIndex=hit;
                if(Visible){
                    Render(bmpW,bmpH,(float)CurrentScale(),IsHighContrast());
                    Redraw();
                }
                return 0;
            }
            case WmLButtonUp:{
                int x=unchecked((short)(l&0xFFFF));
                int y=unchecked((short)((l>>16)&0xFFFF));
                int hit=TrayMenuLayout.HitTestItem(x,y,CurrentScale());
                int down=pressedIndex;
                pressedIndex=-1;
                if(hit>=0 && hit==down){
                    ActivateItem(hit);
                    return 0;
                }
                if(Visible){
                    Render(bmpW,bmpH,(float)CurrentScale(),IsHighContrast());
                    Redraw();
                }
                return 0;
            }
            case WmKeyDown:{
                int vk=(int)w;
                if(vk==VkEscape){
                    Hide();
                    return 0;
                }
                if(vk is VkUp or VkDown){
                    focusIndex=focusIndex<0?(vk==VkDown?0:3):(focusIndex+(vk==VkDown?1:3))%4;
                    keyboardFocusVisible=true;
                    if(Visible){
                        Render(bmpW,bmpH,(float)CurrentScale(),IsHighContrast());
                        Redraw();
                    }
                    return 0;
                }
                if(vk is VkReturn or VkSpace){
                    int target=focusIndex>=0?focusIndex:hoverIndex;
                    if(target>=0)ActivateItem(target);
                    return 0;
                }
                return 0;
            }
            case WmDpiChanged:{
                double scale=Math.Max(1.0,((uint)w&0xFFFF)/96d);
                var suggested=Marshal.PtrToStructure<Rect>(l);
                SetWindowPos(h,0,suggested.Left,suggested.Top,suggested.Right-suggested.Left,suggested.Bottom-suggested.Top,0x0014);
                if(Visible && GetClientRect(h,out var cr) && cr.Right>cr.Left && cr.Bottom>cr.Top){
                    Render(cr.Right-cr.Left,cr.Bottom-cr.Top,(float)scale,IsHighContrast());
                    Redraw();
                }
                return 0;
            }
            case WmSettingChange:
            case WmThemeChanged:
            case WmSysColorChange:
                if(Visible)Refresh(currentTitle,currentMode,currentPaused,currentDark,currentFont);
                return 0;
            case WmDestroy:
                ReleaseSurface();
                RemoveWindowSubclass(h,proc,1);
                if(hwnd==h)hwnd=0;
                break;
        }
        return DefSubclassProc(h,msg,w,l);
    }

    void EnsureSurface(int w,int h){
        if(w<=0 || h<=0)return;
        if(memDc!=0 && bmpW==w && bmpH==h)return;
        ReleaseSurface();
        var screen=GetDC(0);
        try{
            memDc=CreateCompatibleDC(screen);
            dib=CreateDIBSection(screen,[40,w,-h,0x200001,0,0,0,0,0,0,0],0,out dibBits,0,0);
            if(dib!=0)oldBmp=SelectObject(memDc,dib);
            bmpW=w;bmpH=h;
        }finally{ReleaseDC(0,screen);}
    }

    void ReleaseSurface(){
        if(memDc!=0){
            if(oldBmp!=0){SelectObject(memDc,oldBmp);oldBmp=0;}
            if(dib!=0){DeleteObject(dib);dib=0;dibBits=0;}
            DeleteDC(memDc);memDc=0;
        }
        bmpW=bmpH=0;
    }

    void Render(int w,int h,float scale,bool highContrast){
        if(w<=0 || h<=0)return;
        EnsureSurface(w,h);
        if(dibBits==0 || gdipToken==0)return;
        if(GdipCreateBitmapFromScan0(w,h,w*4,PixelFormat32bppPARGB,dibBits,out nint bmp)!=0)return;
        try{
            if(GdipGetImageGraphicsContext(bmp,out nint g)!=0)return;
            try{
                GdipSetSmoothingMode(g,4); // AntiAlias
                GdipSetTextRenderingHint(g,4); // AntiAliasGridFit

                uint bgArgb=highContrast?TrayMenuLayout.ColorRefToArgb(GetSysColor(5 /* COLOR_WINDOW */)):ProtocolColors.CapsuleSurface(currentDark).ToArgb();
                uint hcInk=highContrast?TrayMenuLayout.ColorRefToArgb(GetSysColor(8 /* COLOR_WINDOWTEXT */)):0;
                uint hcHiBg=highContrast?TrayMenuLayout.ColorRefToArgb(GetSysColor(13 /* COLOR_HIGHLIGHT */)):0;
                uint hcHiInk=highContrast?TrayMenuLayout.ColorRefToArgb(GetSysColor(14 /* COLOR_HIGHLIGHTTEXT */)):0;
                uint dividerArgb=highContrast?hcInk:ProtocolColors.CapsuleBorder(currentDark).ToArgb();
                uint dotArgb=highContrast?hcInk:TrayMenuLayout.DotColor(currentMode,currentPaused,currentDark).ToArgb();
                uint headerInkArgb=highContrast?hcInk:TrayMenuLayout.HeaderInk(currentDark).ToArgb();
                uint itemInkArgb=highContrast?hcInk:ProtocolColors.CapsuleInk(currentDark).ToArgb();
                uint exitHoverArgb=highContrast?hcHiInk:TrayMenuLayout.ExitHoverInk(currentDark).ToArgb();

                if(GdipCreateSolidFill(bgArgb,out nint bgBrush)==0){
                    GdipFillRectangle(g,bgBrush,0,0,w,h);
                    GdipDeleteBrush(bgBrush);
                }

                string familyName=string.IsNullOrWhiteSpace(currentFont)?"Microsoft YaHei UI":currentFont;
                if(GdipCreateFontFamilyFromName(familyName,0,out nint textFamily)!=0 &&
                   GdipCreateFontFamilyFromName("Microsoft YaHei UI",0,out textFamily)!=0 &&
                   GdipCreateFontFamilyFromName("Segoe UI",0,out textFamily)!=0)return;
                try{
                    nint iconFamily=0;
                    if(GdipCreateFontFamilyFromName("Segoe Fluent Icons",0,out iconFamily)!=0)
                        GdipCreateFontFamilyFromName("Segoe MDL2 Assets",0,out iconFamily);
                    try{
                        float pad=TrayMenuLayout.Padding*scale;
                        float headerH=TrayMenuLayout.HeaderHeight*scale;
                        float itemH=TrayMenuLayout.ItemHeight*scale;
                        float divBand=TrayMenuLayout.DividerHeight*scale;
                        float contentW=w-pad*2f;

                        // Header dot (9x9 DIP) and title
                        float dotD=9f*scale;
                        float dotX=pad+13f*scale;
                        float dotY=pad+(headerH-dotD)/2f;
                        if(GdipCreateSolidFill(dotArgb,out nint dotBrush)==0){
                            GdipFillEllipse(g,dotBrush,dotX,dotY,dotD,dotD);
                            GdipDeleteBrush(dotBrush);
                        }

                        string headerText=TrayMenuLayout.FormatHeader(currentTitle,currentMode,currentPaused);
                        if(GdipCreateStringFormat(0,0,out nint textFmt)==0){
                            try{
                                GdipSetStringFormatAlign(textFmt,0); // Near
                                GdipSetStringFormatLineAlign(textFmt,1); // Center
                                GdipSetStringFormatTrimming(textFmt,3); // EllipsisCharacter
                                GdipSetStringFormatFlags(textFmt,0x1000); // NoWrap

                                if(GdipCreateFont(textFamily,13f*scale,1 /* Bold/SemiBold */,2,out nint headerFont)==0 ||
                                   GdipCreateFont(textFamily,13f*scale,0,2,out headerFont)==0){
                                    try{
                                        if(GdipCreateSolidFill(headerInkArgb,out nint hBrush)==0){
                                            float tx=dotX+dotD+10f*scale;
                                            var hRect=new RectF{X=tx,Y=pad,Width=Math.Max(0,w-pad-10f*scale-tx),Height=headerH};
                                            GdipDrawString(g,headerText,headerText.Length,headerFont,ref hRect,textFmt,hBrush);
                                            GdipDeleteBrush(hBrush);
                                        }
                                    }finally{GdipDeleteFont(headerFont);}
                                }

                                if(GdipCreateFont(textFamily,14f*scale,0,2,out nint itemFont)==0){
                                    try{
                                        nint iconFont=0;
                                        if(iconFamily!=0)GdipCreateFont(iconFamily,16f*scale,0,2,out iconFont);
                                        nint iconFmt=0;
                                        GdipCreateStringFormat(0,0,out iconFmt);
                                        if(iconFmt!=0){
                                            GdipSetStringFormatAlign(iconFmt,1);
                                            GdipSetStringFormatLineAlign(iconFmt,1);
                                        }
                                        try{
                                            float top=pad+headerH;
                                            for(int i=0;i<4;i++){
                                                if(i==3){
                                                    float divY=top+5f*scale;
                                                    float divH=Math.Max(1f,1f*scale);
                                                    if(GdipCreateSolidFill(dividerArgb,out nint divBrush)==0){
                                                        GdipFillRectangle(g,divBrush,pad+10f*scale,divY,Math.Max(0,contentW-20f*scale),divH);
                                                        GdipDeleteBrush(divBrush);
                                                    }
                                                    top+=divBand;
                                                }
                                                bool highlighted=i==hoverIndex || (keyboardFocusVisible && i==focusIndex);
                                                bool pressed=i==pressedIndex && i==hoverIndex;
                                                if(highlighted || pressed){
                                                    uint fill=highContrast
                                                        ?hcHiBg
                                                        :pressed
                                                            ?(currentDark?0x18FFFFFFu:0x10000000u)
                                                            :(currentDark?0x10FFFFFFu:0x0A000000u);
                                                    FillRoundRect(g,pad,top,contentW,itemH,TrayMenuLayout.CornerRadius*scale,fill);
                                                }
                                                uint ink=(highlighted || pressed)
                                                    ?(highContrast?hcHiInk:(i==3?exitHoverArgb:itemInkArgb))
                                                    :itemInkArgb;
                                                if(GdipCreateSolidFill(ink,out nint iBrush)==0){
                                                    float iconX=pad+10f*scale;
                                                    float iconW=20f*scale;
                                                    if(iconFont!=0 && iconFmt!=0){
                                                        string glyph=TrayMenuLayout.ItemGlyph(i,currentPaused);
                                                        var iRect=new RectF{X=iconX,Y=top,Width=iconW,Height=itemH};
                                                        GdipDrawString(g,glyph,glyph.Length,iconFont,ref iRect,iconFmt,iBrush);
                                                    }
                                                    string label=TrayMenuLayout.ItemLabel(i,currentPaused);
                                                    float labelX=iconX+iconW+12f*scale;
                                                    var lRect=new RectF{X=labelX,Y=top,Width=Math.Max(0,pad+contentW-10f*scale-labelX),Height=itemH};
                                                    GdipDrawString(g,label,label.Length,itemFont,ref lRect,textFmt,iBrush);
                                                    GdipDeleteBrush(iBrush);
                                                }
                                                top+=itemH;
                                            }
                                        }finally{
                                            if(iconFmt!=0)GdipDeleteStringFormat(iconFmt);
                                            if(iconFont!=0)GdipDeleteFont(iconFont);
                                        }
                                    }finally{GdipDeleteFont(itemFont);}
                                }
                            }finally{GdipDeleteStringFormat(textFmt);}
                        }
                    }finally{if(iconFamily!=0)GdipDeleteFontFamily(iconFamily);}
                }finally{GdipDeleteFontFamily(textFamily);}
            }finally{GdipDeleteGraphics(g);}
        }finally{GdipDisposeImage(bmp);}
    }

    static nint CreateRoundRectPath(float x,float y,float w,float h,float r){
        float d=r*2f;
        if(d<=0 || GdipCreatePath(0,out nint path)!=0)return 0;
        GdipAddPathArc(path,x,y,d,d,180,90);
        GdipAddPathArc(path,x+w-d,y,d,d,270,90);
        GdipAddPathArc(path,x+w-d,y+h-d,d,d,0,90);
        GdipAddPathArc(path,x,y+h-d,d,d,90,90);
        GdipClosePathFigure(path);
        return path;
    }

    static void FillRoundRect(nint g,float x,float y,float w,float h,float r,uint argb){
        nint path=CreateRoundRectPath(x,y,w,h,r);
        if(path==0)return;
        try{
            if(GdipCreateSolidFill(argb,out nint brush)==0){
                GdipFillPath(g,brush,path);
                GdipDeleteBrush(brush);
            }
        }finally{GdipDeletePath(path);}
    }

    public void Dispose(){
        if(hwnd!=0){
            RemoveWindowSubclass(hwnd,proc,1);
            DestroyWindow(hwnd);
            hwnd=0;
        }
        ReleaseSurface();
        if(gdipToken!=0){GdiplusShutdown(gdipToken);gdipToken=0;}
    }
}
