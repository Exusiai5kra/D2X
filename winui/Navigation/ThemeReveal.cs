using System;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Hosting;
using CompositionTarget=Microsoft.UI.Xaml.Media.CompositionTarget;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace D2X;

public partial class App
{
    bool switching;
    readonly Image themeCover=new(){Stretch=Stretch.Fill,IsHitTestVisible=false};
    const int ThemeRevealMs=420;
#if D2X_CHECKS
    bool irisRunning;
#endif
    Vector2 irisOrigin;
    int themeGeneration;
    Action? clearReveal;
    internal void CancelThemeReveal(){
        if(!switching)return;
        ++themeGeneration;
        clearReveal?.Invoke();
    }
    internal async Task SwitchTheme(bool value){
        if(switching || value==dark || Expanding || capturingQuick)return;
        var view=CurrentPanel;
        bool Visible()=>!quitting && CurrentPanel==view && PanelActive &&
            view.IsLoaded && view.Visibility==Visibility.Visible && panelHost.ActualWidth>0 && panelHost.ActualHeight>0;
        if(!Visible() || !ProtocolVisual.Motion){
            SetTheme(value);
            return;
        }
        int ticket=++themeGeneration;
        switching=true;
        var surface=ElementCompositionPreview.GetElementVisual(panelScene);
        var priorClip=surface.Clip;
        var compositor=surface.Compositor;
        using var iris=compositor.CreateEllipseGeometry();
        using var clip=compositor.CreateGeometricClip(iris);
        clearReveal=()=>{
            clearReveal=null;
#if D2X_CHECKS
            irisRunning=false;
#endif
            iris.StopAnimation(nameof(iris.Radius));
            surface.Clip=priorClip;
            if(panelHost.Children.Contains(themeCover))panelHost.Children.Remove(themeCover);
            themeCover.Source=null;
            switching=false;
        };
        try{
            var old=new RenderTargetBitmap();
            await old.RenderAsync(panelScene);
            if(ticket!=themeGeneration || quitting)return;
            if(!Visible()){SetTheme(value);return;}
            var button=view.Theme;
            var center=button.TransformToVisual(panelScene).TransformPoint(new(button.ActualWidth/2,button.ActualHeight/2));
            float width=(float)view.ActualWidth,height=(float)view.ActualHeight;
            irisOrigin=iris.Center=new((float)center.X,(float)center.Y);
            float reach=new Vector2(Math.Max(irisOrigin.X,width-irisOrigin.X),
                Math.Max(irisOrigin.Y,height-irisOrigin.Y)).Length()+2;
            // Freeze only the previous theme. Reveal the live controls above it.
            themeCover.Width=width;
            themeCover.Height=height;
            themeCover.Source=old;
            panelHost.Children.Insert(0,themeCover);
            await ThemePaint();
            if(ticket!=themeGeneration || quitting)return;
            if(!Visible()){SetTheme(value);return;}
            iris.Radius=Vector2.Zero;
            surface.Clip=clip;
            SetTheme(value);
            await ThemePaint();
            if(ticket!=themeGeneration || !Visible())return;
            using var radius=compositor.CreateVector2KeyFrameAnimation();
            using var easing=compositor.CreateCubicBezierEasingFunction(new(.26f,.07f),new(.19f,1));
            radius.InsertKeyFrame(0,Vector2.Zero);
            radius.InsertKeyFrame(1,new Vector2(reach),easing);
            radius.Duration=TimeSpan.FromMilliseconds(ThemeRevealMs);
            var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var batch=compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
            batch.Completed+=(_,_)=>done.TrySetResult(true);
            iris.StartAnimation(nameof(iris.Radius),radius);
            batch.End();
#if D2X_CHECKS
            irisRunning=true;
#endif
            await Task.WhenAny(done.Task,Task.Delay(ThemeRevealMs+150));
        }catch(Exception e){
            if(ticket!=themeGeneration)return;
            if(!quitting && value!=dark)SetTheme(value);
            if(Testing)throw;
            Log.Write("切换动画："+e.Message);
        }finally{
            if(ticket==themeGeneration)clearReveal?.Invoke();
        }
    }
    async Task ThemePaint(){
        panelHost.UpdateLayout();
        var ready=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int frames=0;
        void Paint(object? sender,object args){
            if(++frames==2)ready.TrySetResult(true);
        }
        CompositionTarget.Rendering+=Paint;
        try{await Task.WhenAny(ready.Task,Task.Delay(65));}
        finally{CompositionTarget.Rendering-=Paint;}
    }
}
