using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace D2X;

// Native Win32/GDI+ layered capsule toast for instant tray-wheel feedback without launching D2X.UI.exe.
internal sealed class NativeToastWindow : IDisposable
{
    const uint Popup=0x80000000,Layered=0x00080000,NoActivate=0x08000000,
        ToolWindow=0x00000080,Transparent=0x00000020,Topmost=0x00000008;
    const uint WmTimer=0x0113;
    const nuint TimerHide=1,TimerAnim=2;
    const int PixelFormat32bppPARGB=0xE200B;

    [StructLayout(LayoutKind.Sequential)] struct Point { public int X,Y; }
    [StructLayout(LayoutKind.Sequential)] struct Size { public int Width,Height; }
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MonitorInfo { public int Size; public Rect Monitor,Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] struct BlendFunction { public byte BlendOp,BlendFlags,SourceConstantAlpha,AlphaFormat; }
    [StructLayout(LayoutKind.Sequential)] struct RectF { public float X,Y,Width,Height; }
    [StructLayout(LayoutKind.Sequential)] struct GdiplusStartupInput { public uint Version; public nint DebugEventCallback; public int SuppressBackgroundThread,SuppressExternalCodecs; }

    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern nint CreateWindowExW(uint ex,string cls,string title,uint style,int x,int y,int w,int h,nint parent,nint menu,nint module,nint param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")] static extern bool ShowWindow(nint hwnd,int cmd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")] static extern nint MonitorFromPoint(Point pt,uint flags);
    [DllImport("user32.dll",EntryPoint="GetMonitorInfoW")] static extern bool GetMonitorInfo(nint monitor,ref MonitorInfo info);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(nint hwnd,nint hdcDst,ref Point pptDst,ref Size psize,nint hdcSrc,ref Point pptSrc,uint crKey,ref BlendFunction pblend,uint dwFlags);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll")] static extern nuint SetTimer(nint hwnd,nuint id,uint elapse,nint proc);
    [DllImport("user32.dll")] static extern bool KillTimer(nint hwnd,nuint id);
    [DllImport("user32.dll")] static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(nint hwnd,nint dc);
    [DllImport("user32.dll")] static extern bool SystemParametersInfoW(uint action,uint param,out bool value,uint flags);

    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateDIBSection(nint dc,int[] bmi,uint usage,out nint bits,nint section,uint offset);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc,nint obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint obj);
    [DllImport("kernel32.dll",EntryPoint="RtlZeroMemory")] static extern void ZeroMemory(nint dest,nuint length);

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
    [DllImport("gdiplus.dll")] static extern int GdipCreatePen1(uint color,float width,int unit,out nint pen);
    [DllImport("gdiplus.dll")] static extern int GdipDeletePen(nint pen);
    [DllImport("gdiplus.dll")] static extern int GdipFillPath(nint graphics,nint brush,nint path);
    [DllImport("gdiplus.dll")] static extern int GdipDrawPath(nint graphics,nint pen,nint path);
    [DllImport("gdiplus.dll")] static extern int GdipFillEllipse(nint graphics,nint brush,float x,float y,float w,float h);
    [DllImport("gdiplus.dll",CharSet=CharSet.Unicode)] static extern int GdipCreateFontFamilyFromName(string name,nint collection,out nint family);
    [DllImport("gdiplus.dll")] static extern int GdipDeleteFontFamily(nint family);
    [DllImport("gdiplus.dll")] static extern int GdipCreateFont(nint family,float emSize,int style,int unit,out nint font);
    [DllImport("gdiplus.dll")] static extern int GdipDeleteFont(nint font);
    [DllImport("gdiplus.dll")] static extern int GdipCreateStringFormat(int attr,int lang,out nint format);
    [DllImport("gdiplus.dll")] static extern int GdipDeleteStringFormat(nint format);
    [DllImport("gdiplus.dll")] static extern int GdipSetStringFormatAlign(nint format,int align);
    [DllImport("gdiplus.dll")] static extern int GdipSetStringFormatLineAlign(nint format,int align);
    [DllImport("gdiplus.dll",CharSet=CharSet.Unicode)] static extern int GdipMeasureString(nint graphics,string text,int length,nint font,ref RectF rect,nint format,out RectF bounds,out int chars,out int lines);
    [DllImport("gdiplus.dll",CharSet=CharSet.Unicode)] static extern int GdipDrawString(nint graphics,string text,int length,nint font,ref RectF rect,nint format,nint brush);

    delegate nint SubclassProc(nint hwnd,uint msg,nint w,nint l,nuint id,nuint data);
    [DllImport("comctl32.dll")] static extern bool SetWindowSubclass(nint h,SubclassProc proc,nuint id,nuint data);
    [DllImport("comctl32.dll")] static extern bool RemoveWindowSubclass(nint h,SubclassProc proc,nuint id);
    [DllImport("comctl32.dll")] static extern nint DefSubclassProc(nint h,uint m,nint w,nint l);

    nint hwnd;
    nuint gdipToken;
    readonly SubclassProc proc;
    int bmpW,bmpH;
    nint memDc,dib,oldBmp,dibBits;
    Point targetPos;
    bool animOpening,animRunning;
    long animStart;
    double animFromY,animFromOpacity,currentY,currentOpacity;

    internal NativeToastWindow(){
        var input=new GdiplusStartupInput{Version=1};
        if(GdiplusStartup(out gdipToken,ref input,0)!=0)gdipToken=0;
        proc=WndProc;
        uint ex=Layered|NoActivate|ToolWindow|Transparent|Topmost;
        hwnd=CreateWindowExW(ex,"STATIC","",Popup,-30000,-30000,1,1,0,0,0,0);
        if(hwnd==0)throw new Win32Exception(Marshal.GetLastWin32Error());
        SetWindowSubclass(hwnd,proc,1,0);
    }

    static bool AnimationsEnabled()=>
        SystemParametersInfoW(0x1042,0,out bool enabled,0) && enabled; // SPI_GETCLIENTAREAANIMATION

    nint WndProc(nint h,uint msg,nint w,nint l,nuint id,nuint ctx){
        if(msg==WmTimer){
            if((nuint)w==TimerHide){
                KillTimer(hwnd,TimerHide);
                StartAnim(false);
            }else if((nuint)w==TimerAnim){
                StepAnim();
            }
            return 0;
        }
        return DefSubclassProc(h,msg,w,l);
    }

    internal void Show(int cursorX,int cursorY,string text,OutputMode mode,bool dark,string fontName){
        var monitor=MonitorFromPoint(new Point{X=cursorX,Y=cursorY},2); // MONITOR_DEFAULTTONEAREST
        var info=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};
        if(!GetMonitorInfo(monitor,ref info))return;
        var work=info.Work;
        // Move near target first so GetDpiForWindow picks up the monitor DPI.
        SetWindowPos(hwnd,0,work.Left+8,work.Top+8,1,1,0x0214);
        double scale=Math.Max(1.0,GetDpiForWindow(hwnd)/96d);
        int w=(int)Math.Ceiling(304*scale),h=(int)Math.Ceiling(96*scale);
        int gap=(int)Math.Round(-10*scale);
        targetPos=new Point{
            X=work.Left+(work.Right-work.Left-w)/2,
            Y=work.Top+(work.Bottom-work.Top)-h-gap
        };
        Render(w,h,(float)scale,text,mode,dark,fontName);

        bool visible=IsWindowVisible(hwnd);
        if(!visible){
            currentY=24*scale;
            currentOpacity=0;
            CommitLayered(0);
            ShowWindow(hwnd,4); // SW_SHOWNOACTIVATE
        }
        if(!visible || !animOpening){
            StartAnim(true);
        }else{
            CommitLayered((byte)Math.Round(currentOpacity*255));
        }
        KillTimer(hwnd,TimerHide);
        SetTimer(hwnd,TimerHide,1350,0);
    }

    void StartAnim(bool opening){
        animOpening=opening;
        if(!AnimationsEnabled()){
            animRunning=false;
            KillTimer(hwnd,TimerAnim);
            currentY=0;
            currentOpacity=opening?1:0;
            if(!opening)ShowWindow(hwnd,0);
            else CommitLayered(255);
            return;
        }
        animStart=Environment.TickCount64;
        animFromY=currentY;
        animFromOpacity=currentOpacity;
        animRunning=true;
        SetTimer(hwnd,TimerAnim,16,0);
        StepAnim();
    }

    void StepAnim(){
        if(!animRunning)return;
        double duration=animOpening?240d:185d;
        double t=Math.Clamp((Environment.TickCount64-animStart)/duration,0,1);
        double scale=Math.Max(1.0,GetDpiForWindow(hwnd)/96d);
        double targetY=animOpening?0:24*scale;
        double targetOpacity=animOpening?1:0;
        double easePos=animOpening?BackOut(t):QuadIn(t);
        double easeOp=animOpening?QuadOut(t):QuadIn(t);
        currentY=animFromY+(targetY-animFromY)*easePos;
        currentOpacity=Math.Clamp(animFromOpacity+(targetOpacity-animFromOpacity)*easeOp,0,1);
        if(t>=1){
            animRunning=false;
            KillTimer(hwnd,TimerAnim);
            currentY=animOpening?0:targetY;
            currentOpacity=targetOpacity;
            if(!animOpening){
                ShowWindow(hwnd,0);
                return;
            }
        }
        CommitLayered((byte)Math.Round(currentOpacity*255));
    }

    static double QuadOut(double t)=>1-(1-t)*(1-t);
    static double QuadIn(double t)=>t*t;
    static double BackOut(double t){
        const double s=0.38*2.7; // gentle overshoot matching XAML BackEase(Amplitude=0.38)
        double u=t-1;
        return 1+u*u*((s+1)*u+s);
    }

    void CommitLayered(byte alpha){
        if(memDc==0 || dibBits==0)return;
        var dst=new Point{X=targetPos.X,Y=targetPos.Y+(int)Math.Round(currentY)};
        var sz=new Size{Width=bmpW,Height=bmpH};
        var src=new Point{X=0,Y=0};
        var blend=new BlendFunction{BlendOp=0,BlendFlags=0,SourceConstantAlpha=alpha,AlphaFormat=1};
        UpdateLayeredWindow(hwnd,0,ref dst,ref sz,memDc,ref src,0,ref blend,2);
    }

    void EnsureSurface(int w,int h){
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

    void Render(int w,int h,float scale,string text,OutputMode mode,bool dark,string fontName){
        EnsureSurface(w,h);
        if(dibBits==0 || gdipToken==0)return;
        ZeroMemory(dibBits,(nuint)(w*h*4));
        if(GdipCreateBitmapFromScan0(w,h,w*4,PixelFormat32bppPARGB,dibBits,out nint bmp)!=0)return;
        try{
            if(GdipGetImageGraphicsContext(bmp,out nint g)!=0)return;
            try{
                GdipSetSmoothingMode(g,4); // AntiAlias
                GdipSetTextRenderingHint(g,4); // AntiAliasGridFit
                string familyName=string.IsNullOrWhiteSpace(fontName)?"Microsoft YaHei UI":fontName;
                if(GdipCreateFontFamilyFromName(familyName,0,out nint family)!=0 &&
                   GdipCreateFontFamilyFromName("Segoe UI",0,out family)!=0)return;
                try{
                    if(GdipCreateFont(family,14f*scale,0,2,out nint font)!=0)return;
                    try{
                        GdipCreateStringFormat(0,0,out nint fmt);
                        try{
                            GdipSetStringFormatAlign(fmt,0);
                            GdipSetStringFormatLineAlign(fmt,1);
                            var measureRect=new RectF{X=0,Y=0,Width=w,Height=h};
                            GdipMeasureString(g,text,text.Length,font,ref measureRect,fmt,out var textBounds,out _,out _);
                            float pillH=42f*scale;
                            float padX=22f*scale;
                            float dotD=10f*scale;
                            float spacing=10f*scale;
                            float pillW=Math.Max(208f*scale,padX*2+dotD+spacing+textBounds.Width+4f*scale);
                            pillW=Math.Min(pillW,w-16f*scale);
                            float px=(w-pillW)/2f;
                            float py=(h-pillH)/2f;
                            float radius=pillH/2f;

                            // Subtle drop shadow
                            for(int s=3;s>=1;s--){
                                float expand=s*1.5f*scale;
                                byte sAlpha=(byte)(dark?22/s:14/s);
                                uint sColor=((uint)sAlpha<<24);
                                FillRoundRect(g,px-expand*0.5f,py+s*1.5f*scale,pillW+expand,pillH+expand*0.6f,radius+expand*0.5f,sColor);
                            }

                            FillRoundRect(g,px,py,pillW,pillH,radius,ProtocolColors.CapsuleSurface(dark).ToArgb());
                            StrokeRoundRect(g,px,py,pillW,pillH,radius,1f*scale,ProtocolColors.CapsuleBorder(dark).ToArgb());

                            float contentW=dotD+spacing+textBounds.Width;
                            float cx=px+(pillW-contentW)/2f;
                            float dy=py+(pillH-dotD)/2f;
                            if(GdipCreateSolidFill(ProtocolColors.Symbol(mode,dark).ToArgb(),out nint dotBrush)==0){
                                GdipFillEllipse(g,dotBrush,cx,dy,dotD,dotD);
                                GdipDeleteBrush(dotBrush);
                            }
                            if(GdipCreateSolidFill(ProtocolColors.CapsuleInk(dark).ToArgb(),out nint textBrush)==0){
                                var textRect=new RectF{X=cx+dotD+spacing,Y=py,Width=textBounds.Width+8f*scale,Height=pillH};
                                GdipDrawString(g,text,text.Length,font,ref textRect,fmt,textBrush);
                                GdipDeleteBrush(textBrush);
                            }
                        }finally{if(fmt!=0)GdipDeleteStringFormat(fmt);}
                    }finally{GdipDeleteFont(font);}
                }finally{GdipDeleteFontFamily(family);}
            }finally{GdipDeleteGraphics(g);}
        }finally{GdipDisposeImage(bmp);}
    }

    static nint CreateRoundRectPath(float x,float y,float w,float h,float r){
        float d=r*2f;
        if(GdipCreatePath(0,out nint path)!=0)return 0;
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

    static void StrokeRoundRect(nint g,float x,float y,float w,float h,float r,float width,uint argb){
        nint path=CreateRoundRectPath(x+0.5f,y+0.5f,w-1f,h-1f,r-0.5f);
        if(path==0)return;
        try{
            if(GdipCreatePen1(argb,width,2,out nint pen)==0){
                GdipDrawPath(g,pen,path);
                GdipDeletePen(pen);
            }
        }finally{GdipDeletePath(path);}
    }

    public void Dispose(){
        if(hwnd!=0){
            KillTimer(hwnd,TimerHide);
            KillTimer(hwnd,TimerAnim);
            RemoveWindowSubclass(hwnd,proc,1);
            DestroyWindow(hwnd);
            hwnd=0;
        }
        ReleaseSurface();
        if(gdipToken!=0){GdiplusShutdown(gdipToken);gdipToken=0;}
    }
}
