using System;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.Graphics;
using Windows.UI;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using WinRT;

namespace D2X;

// One unowned, non-activating surface. An owned popup can be cloaked along
// with its owner. No background GDI bitmap or HWND moves during the animation.
internal sealed partial class MorphWindow : IDisposable
{
    [ComImport, Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICompositorDesktopInterop {
        [PreserveSig] int CreateDesktopWindowTarget(nint window,int topmost,out nint result);
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect {public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern nint CreateWindowExW(uint ex,string cls,string title,uint style,int x,int y,int w,int h,nint parent,nint menu,nint module,nint param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(nint h);
    [DllImport("user32.dll")] static extern nint MonitorFromWindow(nint hwnd,uint flags);
    [DllImport("user32.dll")] static extern bool ShowWindow(nint h,int cmd);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint h,nint after,int x,int y,int w,int height,uint flags);
    [DllImport("user32.dll")] static extern nint GetWindow(nint h,int cmd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint h,out Rect r);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int Style(nint h,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongW")] static extern int SetStyle(nint h,int index,int style);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(nint h,uint color,byte alpha,uint flags);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint h,int key,ref int value,int bytes);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint h,int key,out int value,int bytes);
    [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")] static extern int Bounds(nint h,int key,out Rect value,int bytes);
    [DllImport("dwmapi.dll")] internal static extern int DwmFlush();
    const int Cloak=13,Cloaked=14,Layered=0x80000;
    const uint Flags=0x00200000|0x80|0x08000000|0x20;
    internal const int Duration=310;
    readonly nint panel;
    nint hwnd;
    readonly Compositor compositor;
    readonly DesktopWindowTarget target;
    readonly ContainerVisual root;
    readonly SpriteVisual layer;
    readonly DropShadow shadow;
    readonly CompositionRoundedRectangleGeometry outline,inside;
    readonly CompositionColorBrush stroke,fill;
    bool cloaked,layered;
    int revision;
    Vector3 from,to;
    Vector2 startSize,endSize;
    internal bool Running=>cloaked || layered;
    internal bool Visible=>hwnd!=0 && IsWindowVisible(hwnd);
    internal bool CloakedNow=>DwmGetWindowAttribute(panel,Cloaked,out int status,4)==0 && (status&1)!=0;
    internal string Trace(){
        GetWindowRect(hwnd,out var rect);
        return $"morph={rect.Left},{rect.Top},{rect.Right},{rect.Bottom} above={GetWindow(panel,3)==hwnd} active={Native.GetForegroundWindow()==panel} ex={Style(hwnd,-20):x} cloaked={DwmGetWindowAttribute(hwnd,Cloaked,out int flags,4)}:{flags} layer={layer.Size} initial={from} final={to}";
    }
    internal bool Completed {get;private set;}
    internal string Method {get;private set;}="";
    internal Rect Expected {get;private set;}
    internal static Rect Frame(nint h){
        Marshal.ThrowExceptionForHR(Bounds(h,9,out var frame,16));
        return frame;
    }
    internal MorphWindow(nint panel){
        this.panel=panel;
        hwnd=CreateWindowExW(Flags,"STATIC","",0x80000000,0,0,1,1,0,0,0,0);
        if(hwnd==0)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        try{
            int off=1;
            DwmSetWindowAttribute(hwnd,33,ref off,4); // No DWM rounding on the transparent host.
            compositor=new Compositor();
            var interop=compositor.As<ICompositorDesktopInterop>();
            Marshal.ThrowExceptionForHR(interop.CreateDesktopWindowTarget(hwnd,1,out var ptr));
            try{target=MarshalInspectable<DesktopWindowTarget>.FromAbi(ptr)!;}
            finally{Marshal.Release(ptr);}
            root=compositor.CreateContainerVisual();
            target.Root=root;
            layer=compositor.CreateSpriteVisual();
            root.Children.InsertAtTop(layer);
            shadow=compositor.CreateDropShadow();
            shadow.SourcePolicy=CompositionDropShadowSourcePolicy.InheritFromVisualContent;
            layer.Shadow=shadow;
            stroke=compositor.CreateColorBrush();
            fill=compositor.CreateColorBrush();
            CompositionRoundedRectangleGeometry Face(CompositionBrush brush,int inset){
                var sprite=compositor.CreateSpriteVisual();
                sprite.Brush=brush;
                using var follow=compositor.CreateExpressionAnimation(inset==0?"card.Size":"card.Size - Vector2(2, 2)");
                follow.SetReferenceParameter("card",layer);
                sprite.StartAnimation("Size",follow);
                sprite.Offset=new(inset,inset,0);
                var round=compositor.CreateRoundedRectangleGeometry();
                sprite.Clip=compositor.CreateGeometricClip(round);
                round.StartAnimation("Size",follow);
                if(inset==1)content=sprite;
                layer.Children.InsertAtTop(sprite);
                return round;
            }
            outline=Face(stroke,0);
            inside=Face(fill,1);
        }catch{Dispose();throw;}
    }
    internal void Hide(){
        ++revision;
        if(cloaked){
            int off=0;
            for(int attempt=0;attempt<3 && cloaked;attempt++){
                if(DwmSetWindowAttribute(panel,Cloak,ref off,4)>=0 || !CloakedNow)cloaked=false;
            }
            if(cloaked)Log.Write("DWM 未解除面板隐藏，将在结束过渡时重试");
        }
        if(layered){
            SetLayeredWindowAttributes(panel,0,255,2);
            SetStyle(panel,-20,Style(panel,-20)&~Layered);
            layered=false;
        }
        if(hwnd!=0 && IsWindowVisible(hwnd)){
            DwmFlush();
            ShowWindow(hwnd,0);
        }
        ReleasePictures();
    }
    void Conceal(){
        int on=1;
        if(DwmSetWindowAttribute(panel,Cloak,ref on,4)>=0){
            cloaked=true;
            if(CloakedNow){Method="cloak";return;}
            int off=0;DwmSetWindowAttribute(panel,Cloak,ref off,4);
            cloaked=false;
        }
        int style=Style(panel,-20);
        if((style&Layered)==0){
            SetStyle(panel,-20,style|Layered);
            layered=true;
            if(SetLayeredWindowAttributes(panel,0,0,2)){Method="layered";return;}
        }
        throw new InvalidOperationException("无法临时隐藏面板");
    }
    internal async Task<bool> Present(RectInt32 end,float dpi,bool dark,Image image){
        int token=++revision;
        Completed=false;
        Method="";
        if(!GetWindowRect(panel,out var outer) || MonitorFromWindow(panel,0)==0)return false;
        var a=Frame(panel);
        var edges=new Rect{Left=a.Left-outer.Left,Top=a.Top-outer.Top,
            Right=outer.Right-a.Right,Bottom=outer.Bottom-a.Bottom};
        var b=Expected=new Rect{Left=end.X+edges.Left,Top=end.Y+edges.Top,
            Right=end.X+end.Width-edges.Right,Bottom=end.Y+end.Height-edges.Bottom};
        int pad=(int)Math.Ceiling(32*dpi);
        int x=Math.Min(a.Left,b.Left)-pad,y=Math.Min(a.Top,b.Top)-pad;
        int width=Math.Max(a.Right,b.Right)-x+pad,height=Math.Max(a.Bottom,b.Bottom)-y+pad;
        if(width<1 || height<1 || a.Right<=a.Left || a.Bottom<=a.Top)return false;
        from=new(a.Left-x,a.Top-y,0);to=new(b.Left-x,b.Top-y,0);
        startSize=new(a.Right-a.Left,a.Bottom-a.Top);endSize=new(b.Right-b.Left,b.Bottom-b.Top);
        root.Size=new(width,height);
        layer.StopAnimation("Offset");layer.StopAnimation("Size");
        layer.Offset=from;layer.Size=startSize;
        outline.CornerRadius=new(8*dpi);inside.CornerRadius=new(8*dpi-1);
        shadow.BlurRadius=20*dpi;shadow.Offset=new(0,5*dpi,0);
        shadow.Opacity=dark?.36f:.22f;
        // Preblend the one-physical-pixel stroke against the opaque face.
        byte edge=dark?(byte)72:(byte)213,tone=dark?(byte)32:(byte)243;
        stroke.Color=Color.FromArgb(255,edge,edge,edge);
        fill.Color=Color.FromArgb(255,tone,tone,tone);
        Cover(image);
        var above=GetWindow(panel,3); // GW_HWNDPREV
        if(above==hwnd)above=GetWindow(hwnd,3);
        if((Style(panel,-20)&8)!=0)above=-1;
        else{
            if((Style(hwnd,-20)&8)!=0)SetWindowPos(hwnd,-2,0,0,0,0,0x13);
            if(above!=0 && (Style(above,-20)&8)!=0)above=0;
        }
        if(!SetWindowPos(hwnd,above,x,y,width,height,0x10|0x200))return false;
        // Commit the initial pose while hidden, before reusing the previous surface.
        await compositor.RequestCommitAsync().AsTask().WaitAsync(TimeSpan.FromMilliseconds(150));
        if(token!=revision)return false;
        if(!SetWindowPos(hwnd,0,0,0,0,0,0x57))return false; // SHOW, NOACTIVATE, NOZORDER, NOMOVE, NOSIZE
        DwmFlush();
        if(token!=revision)return false;
        Conceal();
        return true;
    }
    // After a maximized Restore, use the real non-maximized frame insets.
    internal void RestoredTarget(RectInt32 end){
        if(!GetWindowRect(panel,out var outer))return;
        var a=Frame(panel);
        var b=Expected=new Rect{Left=end.X+a.Left-outer.Left,Top=end.Y+a.Top-outer.Top,
            Right=end.X+end.Width+a.Right-outer.Right,Bottom=end.Y+end.Height+a.Bottom-outer.Bottom};
        GetWindowRect(hwnd,out var host);
        to=new(b.Left-host.Left,b.Top-host.Top,0);
        endSize=new(b.Right-b.Left,b.Bottom-b.Top);
    }
    internal async Task Play(){
        int token=revision;
        using var batch=compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        using var offset=compositor.CreateVector3KeyFrameAnimation();
        using var size=compositor.CreateVector2KeyFrameAnimation();
        using var easing=compositor.CreateCubicBezierEasingFunction(new(.20f,0),new(0,1));
        offset.Duration=size.Duration=TimeSpan.FromMilliseconds(Duration);
        offset.InsertKeyFrame(0,from);offset.InsertKeyFrame(OutEnd,from);
        offset.InsertKeyFrame(InStart,to,easing);offset.InsertKeyFrame(1,to);
        size.InsertKeyFrame(0,startSize);size.InsertKeyFrame(OutEnd,startSize);
        size.InsertKeyFrame(InStart,endSize,easing);size.InsertKeyFrame(1,endSize);
        var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        batch.Completed+=(_,_)=>done.TrySetResult(true);
        AnimateScene();
        layer.StartAnimation("Offset",offset);
        layer.StartAnimation("Size",size);
        batch.End();
        _=compositor.RequestCommitAsync();
        await Task.WhenAny(done.Task,Task.Delay(Duration+450));
        if(token==revision)Completed=done.Task.IsCompletedSuccessfully;
    }
    public void Dispose(){
        Hide();
        try{graphics?.Dispose();target?.Dispose();compositor?.Dispose();}
        finally{if(hwnd!=0){DestroyWindow(hwnd);hwnd=0;}}
    }
}
