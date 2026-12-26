using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI.Composition;
using Windows.Storage.Streams;

namespace D2X;

internal sealed partial class MorphWindow
{
    [StructLayout(LayoutKind.Sequential)] struct Point {internal int X,Y;}
    [DllImport("user32.dll")] static extern bool ClientToScreen(nint hwnd,ref Point origin);
    MorphGraphics? graphics;
    SpriteVisual content=null!;
    readonly List<Picture> pictures=new();
    internal int TextureCount=>pictures.Count;
    internal string SceneInfo {get;private set;}="";
    internal bool PixelAligned {get;private set;}
    internal bool Textured {get;private set;}
    internal long UploadBytes {get;private set;}
    internal readonly record struct Image(IBuffer Pixels,int Width,int Height,Vector2 Position,Vector2 Client=default){
        internal Vector2 Size=>new(Width,Height);
    }
    sealed class Picture : IDisposable {
        internal readonly CompositionDrawingSurface Surface;
        internal readonly CompositionSurfaceBrush Brush;
        internal readonly SpriteVisual View;
        internal Picture(Compositor compositor,CompositionDrawingSurface surface,Image image){
            Surface=surface;
            try{
                Brush=compositor.CreateSurfaceBrush(surface);
                Brush.Stretch=CompositionStretch.Uniform;
                View=compositor.CreateSpriteVisual();
                View.Brush=Brush;
                View.Size=image.Size;
                View.Offset=new(image.Position,0);
            }catch{Dispose();throw;}
        }
        public void Dispose(){View?.Dispose();Brush?.Dispose();Surface.Dispose();}
    }
    internal Vector2 ClientOrigin(){
        Point p=default;
        if(!ClientToScreen(panel,ref p))throw new InvalidOperationException("无法定位面板客户区");
        var frame=Frame(panel);
        return new(p.X-frame.Left-1,p.Y-frame.Top-1);
    }
    Picture Place(Image image){
        graphics??=new(compositor);
        var surface=graphics.Upload(image.Pixels,image.Width,image.Height);
        var picture=new Picture(compositor,surface,image);
        pictures.Add(picture);
        UploadBytes+=image.Pixels.Length;
        return picture;
    }
    void Cover(Image image){
        Textured=false;UploadBytes=0;
        PixelAligned=image.Size==image.Client;
        SceneInfo=$"from={image.Size}";
        content.Children.InsertAtTop(Place(image).View);
    }
    void ReleasePictures(){
        if(pictures.Count==0)return;
        try{content.Children.RemoveAll();}
        finally{
            foreach(var p in pictures)p.Dispose();
            pictures.Clear();
        }
    }
    // The cover is already the entire source, including its background, orb and controls.
    // Fade it out at original resolution, resize the opaque card, then reveal the destination.
    internal void Prepare(Image destination){
        Place(destination);
        PixelAligned&=destination.Size==destination.Client;
        SceneInfo+=$" to={destination.Size} card={startSize}->{endSize}";
    }
    internal const float OutEnd=.27f,InStart=.64f;
    void AnimateScene(){
        using var ease=compositor.CreateCubicBezierEasingFunction(new(.3f,0),new(.6f,1));
        using var fade=compositor.CreateScalarKeyFrameAnimation();
        fade.Duration=TimeSpan.FromMilliseconds(Duration);
        fade.InsertKeyFrame(0,1);
        fade.InsertKeyFrame(OutEnd,0,ease);
        fade.InsertKeyFrame(1,0);
        pictures[0].View.StartAnimation("Opacity",fade);
        using var reveal=compositor.CreateScalarKeyFrameAnimation();
        reveal.Duration=fade.Duration;
        reveal.InsertKeyFrame(0,0);
        reveal.InsertKeyFrame(InStart,0);
        reveal.InsertKeyFrame(1,1,ease);
        var target=pictures[1].View;
        target.Opacity=0;
        target.StartAnimation("Opacity",reveal);
        content.Children.InsertAtTop(target);
        Textured=true;
    }
}

public partial class App
{
    async Task<MorphWindow.Image> CapturePanel(){
        var window=panelWindow??throw new InvalidOperationException("面板窗口未创建");
        var scene=panelScene??throw new InvalidOperationException("面板场景未创建");
        var size=window.AppWindow.ClientSize;
        var origin=morph!.ClientOrigin();
        var bitmap=new RenderTargetBitmap();
        await bitmap.RenderAsync(scene);
        var image=new MorphWindow.Image(await bitmap.GetPixelsAsync(),bitmap.PixelWidth,bitmap.PixelHeight,origin);
        if(Math.Abs(image.Width-size.Width)>1 || Math.Abs(image.Height-size.Height)>1)
            throw new InvalidOperationException($"面板截图与客户区尺寸不一致: {image.Size} / {size.Width}x{size.Height}");
        return image with{Client=new(size.Width,size.Height)};
    }
}
