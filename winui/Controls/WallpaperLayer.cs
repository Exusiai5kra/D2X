using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;

namespace D2X;

// A Canvas keeps an oversized, offset wallpaper out of the window's desired size.
internal sealed class WallpaperLayer : Canvas
{
    readonly RectangleGeometry crop=new();
    WriteableBitmap? source;
    WriteableBitmap? tile;
    Window? host;
    internal int Mode {get;private set;}
    internal WallpaperLayer(){
        Clip=crop;
        SizeChanged+=(_,_)=>LayoutPhoto();
        Loaded+=(_,_)=>LayoutPhoto();
    }
    internal void Connect(Window window){
        host=window;
        window.AppWindow.Changed+=(_,e)=>{
            if(Mode is 3 or 4 or 5 && (e.DidPositionChange || e.DidSizeChange || e.DidVisibilityChange))LayoutPhoto();
        };
    }
    int lastVersion=-1;
    internal void Show(WriteableBitmap? bitmap,int mode,int version=0){
        if(ReferenceEquals(source,bitmap) && Mode==mode && lastVersion==version)return;
        lastVersion=version;
        source=bitmap;Mode=mode;
        // A blur update can reuse the same WriteableBitmap. Rebuild small tiles
        // on invalidation, but not during window moves or resizes.
        tile=mode==3 && bitmap!=null?RepeatSmall(bitmap):null;
        LayoutPhoto();
    }
    static WriteableBitmap RepeatSmall(WriteableBitmap bitmap){
        int width=bitmap.PixelWidth,height=bitmap.PixelHeight;
        if(width>=160 && height>=160)return bitmap;
        int w=width*((159+width)/width),h=height*((159+height)/height);
        var result=new WriteableBitmap(w,h);
        var pixels=bitmap.PixelBuffer.ToArray();
        var row=new byte[w*4];
        using var output=result.PixelBuffer.AsStream();
        for(int y=0;y<h;y++){
            for(int x=0;x<w;x+=width)Buffer.BlockCopy(pixels,y%height*width*4,row,x*4,width*4);
            output.Write(row);
        }
        result.Invalidate();
        return result;
    }
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] static extern bool ClientToScreen(nint hwnd,ref Windows.Graphics.PointInt32 point);
    internal static Rect Fit(double w,double h,double iw,double ih,int mode){
        if(mode==2)return new Rect(0,0,w,h);
        double k=mode switch{1=>Math.Min(w/iw,h/ih),4=>1,_=>Math.Max(w/iw,h/ih)};
        return new Rect((w-iw*k)/2,(h-ih*k)/2,iw*k,ih*k);
    }
    void LayoutPhoto(){
        double w=ActualWidth,h=ActualHeight;
        crop.Rect=new Rect(0,0,w,h);
        if(source==null || w<=0 || h<=0){Children.Clear();return;}
        var bitmap=tile??source;
        double iw=bitmap.PixelWidth,ih=bitmap.PixelHeight;
        if(Mode is 3 or 4 && XamlRoot is {} root){iw/=root.RasterizationScale;ih/=root.RasterizationScale;}
        int used=0;
        void Place(double x,double y,double width,double height){
            if(used==Children.Count)Children.Add(new Image{Stretch=Stretch.Fill});
            var photo=(Image)Children[used++];
            if(!ReferenceEquals(photo.Source,bitmap))photo.Source=bitmap;
            photo.Width=width;photo.Height=height;
            SetLeft(photo,x);SetTop(photo,y);
        }
        if(Mode==3){
            for(double y=0;y<h;y+=ih)
                for(double x=0;x<w;x+=iw)Place(x,y,iw,ih);
        }else{
            var frame=Fit(w,h,iw,ih,Mode);
            if(Mode==5 && host!=null && IsLoaded && XamlRoot!=null){
                var point=new Windows.Graphics.PointInt32();
                int vw=GetSystemMetrics(78),vh=GetSystemMetrics(79);
                if(vw>0 && vh>0 && ClientToScreen(App.Handle(host),ref point)){
                    var desktop=Fit(vw,vh,iw,ih,0);
                    double scale=XamlRoot.RasterizationScale;
                    var offset=TransformToVisual(null).TransformPoint(default);
                    frame=new Rect((desktop.X+GetSystemMetrics(76)-point.X)/scale-offset.X,
                        (desktop.Y+GetSystemMetrics(77)-point.Y)/scale-offset.Y,desktop.Width/scale,desktop.Height/scale);
                }
            }
            Place(frame.X,frame.Y,frame.Width,frame.Height);
        }
        while(Children.Count>used)Children.RemoveAt(Children.Count-1);
    }
}
