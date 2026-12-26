using System;
using System.Numerics;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Windowing;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Graphics;

namespace D2X;

// The compositor can fill newly exposed window pixels even before XAML
// presents its next frame. Match the host background on both themes.
sealed partial class PanelBackdrop : SystemBackdrop
{
    Windows.UI.Composition.Compositor? compositor;
    Windows.UI.Composition.CompositionColorBrush? brush;
    Windows.UI.Color color=Windows.UI.Color.FromArgb(255,32,32,32);
    internal bool Connected=>brush!=null && brush.Color==color;
    internal void Update(Windows.UI.Color next){
        color=next;
        if(brush!=null)brush.Color=next;
    }
    protected override void OnTargetConnected(Microsoft.UI.Composition.ICompositionSupportsSystemBackdrop target,XamlRoot root){
        base.OnTargetConnected(target,root);
        root.Content.DispatcherQueue.EnsureSystemDispatcherQueue();
        compositor=new Windows.UI.Composition.Compositor();
        brush=compositor.CreateColorBrush(color);
        target.SystemBackdrop=brush;
    }
    // This brush has no Mica/Acrylic controller. Its color is driven by Update,
    // not by the default system controller when a popup changes theme.
    protected override void OnDefaultSystemBackdropConfigurationChanged(
        Microsoft.UI.Composition.ICompositionSupportsSystemBackdrop target,XamlRoot root){
        if(brush!=null)brush.Color=color;
    }
    protected override void OnTargetDisconnected(Microsoft.UI.Composition.ICompositionSupportsSystemBackdrop target){
        target.SystemBackdrop=null;
        brush?.Dispose();
        brush=null;
        compositor?.Dispose();
        compositor=null;
        base.OnTargetDisconnected(target);
    }
}

public partial class App
{
    PanelBackdrop? lazyPanelBackdrop;
    PanelBackdrop panelBackdrop=>lazyPanelBackdrop??=new();
    const int FadeOutMs=60,TransparentHoldMs=8,FadeInMs=96;
    MorphWindow? morph;
    long morphRetryAt;
#if D2X_CHECKS
    static readonly bool probeRequested=Array.IndexOf(Environment.GetCommandLineArgs(),"--morph-probe")>=0;
    static bool ProbeMorph=>Testing && probeRequested;
#else
    static bool ProbeMorph=>false;
#endif
    static bool Offscreen=>Testing && !ProbeMorph;
    int targetTab,transitionId;
    bool staged,resized,capturingQuick,shrinking,returnPad;
    int skippedPanelTicks,completedFades,stageCount;
    bool stagedAtSize;
    string panelOrder="";
    long outTime,layoutTime;
    Control? resizeFocus,resizeSourceFocus;
    Dashboard? resizeSourcePanel;
    internal int NativeResizes {get;private set;}
    RectInt32 endBounds;
    (int width,int height) miniSize=(426,530),largeSize=(930,582);
    internal bool Expanding{get;private set;}
    internal bool StagingPanel=>capturingQuick;
    internal Task ExpandQuick(int tab,bool pad)=>Transition(false,tab,pad);
    internal Task CollapseFull(bool pad)=>Transition(true,Dashboard.OverviewPage,pad);

    void LayoutPanels(){
        if(panelWindow==null || panelHost==null || (Expanding || capturingQuick) && !staged || panelHost.ActualWidth<1)return;
        var view=CurrentPanel;
        view.Width=panelHost.ActualWidth;
        view.Height=panelHost.ActualHeight;
        Canvas.SetLeft(view,0);Canvas.SetTop(view,0);
    }
    void SizeLimits(bool small){
        var host=EnsurePanelWindow();
        var presenter=(OverlappedPresenter)host.AppWindow.Presenter;
        var scale=Shell.WindowScale(host);
        presenter.PreferredMinimumWidth=(int)((small?410:820)*scale);
        presenter.PreferredMinimumHeight=(int)((small?512:545)*scale);
    }
    void RememberSize(){
        if(panelWindow==null)return;
        var host=panelWindow.AppWindow;
        if(!placed || !host.IsVisible || host.Presenter is not OverlappedPresenter {State:OverlappedPresenterState.Restored})return;
        var scale=Shell.WindowScale(panelWindow);
        var size=host.Size;
        var current=((int)Math.Round(size.Width/scale),(int)Math.Round(size.Height/scale));
        if(smallLayout)miniSize=current;else largeSize=current;
    }
    void SetLayout(bool small,bool sync=true){
        var window=EnsurePanelWindow();
        var target=small?EnsureCompact():EnsureFull();
        if(smallLayout!=small){
            var old=ActivePanel;
            if(old!=null){
                old.ExitPad();
                old.heroOrb?.Dismiss();
                if(old==full){
                    full.SetKeyPreview(false);
                    if(full.TestingAxes)full.SetAxisTest(false,false);
                }else if(old==compact){
                    compact.ResetShade();compact.CloseBindings();
                }
            }
            smallLayout=small;
            if(padPanel==old)padPanel=target;
            if(requestedPanel==old)requestedPanel=target;
        }
        if(compact!=null)compact.Visibility=small?Visibility.Visible:Visibility.Collapsed;
        if(full!=null)full.Visibility=small?Visibility.Collapsed:Visibility.Visible;
        var host=window.AppWindow;
        if(!Testing)TrySetShownInSwitchers(host,!small);

        var presenter=(OverlappedPresenter)host.Presenter;
        if(morph?.Running!=true)presenter.IsAlwaysOnTop=raisedForPad || small && compact?.Pin.IsChecked==true;
        SizeLimits(small);
        SharedSurface.MinVeil=small?0:.55;
        SharedSurface.UpdateVeil(Look,BackgroundPhoto);
        LayoutPanels();
        if(!small && !capturingQuick)full?.PrepareEditor();
        if(sync)SyncPresentation();
    }
    void ShowLayout(bool small){
        CancelThemeReveal();FinishExpansion();
        var window=EnsurePanelWindow();
        var host=window.AppWindow;
        var presenter=(OverlappedPresenter)host.Presenter;
        if(presenter.State==OverlappedPresenterState.Minimized)presenter.Restore();
        if(!placed || smallLayout!=small || small && !host.IsVisible){
            RememberSize();
            if(presenter.State==OverlappedPresenterState.Maximized)presenter.Restore();
            SizeLimits(true);
            var size=small?miniSize:largeSize;
            Shell.Place(window,size.width,size.height,true,Offscreen,host.IsVisible?window:null);
            placed=true;
        }
        nextInfo=Testing?0:Environment.TickCount64+3000;
        SetLayout(small,sync:false);
        host.Show(!Testing);
        SyncPresentation();
        if(!Offscreen){Shell.SetForegroundWindow(Handle(window));window.Activate();}
        if(!small)EnsureFull().PrepareEditor();
        panelHost!.UpdateLayout();
        LayoutPanels();
        CurrentPanel.UpdateLayout();
    }
    async Task Transition(bool back,int tab,bool pad){
        if(panelWindow==null || Busy || capturingQuick || quitting || switching || Expanding || smallLayout==back)return;
        var host=panelWindow.AppWindow;
        if(!host.IsVisible)return;
        int id=++transitionId;
        capturingQuick=true;
        try{
            RememberSize();
            shrinking=back;returnPad=pad;targetTab=tab;
            var target=back?EnsureCompact():EnsureFull();
            resizeSourcePanel=pad && tab==Dashboard.OverviewPage?ActivePanel:null;
            resizeSourceFocus=resizeSourcePanel?.XamlRoot!=null
                ?Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(resizeSourcePanel.XamlRoot) as Control:null;
            resizeFocus=resizeSourcePanel?.MatchingFocus(target,resizeSourceFocus);
            ActivePanel?.ExitPad();
            full?.StopSignal();
            full?.FinishSheetMotion();
            panelHost!.IsHitTestVisible=false;
            staged=resized=stagedAtSize=false;
            skippedPanelTicks=completedFades=stageCount=NativeResizes=0;
            panelOrder="";
            outTime=layoutTime=0;
            Expanding=true;
        }finally{capturingQuick=false;}
        bool animate=ProtocolVisual.Motion;
        long start=Environment.TickCount64;
        try{
            var size=shrinking?miniSize:largeSize;
            endBounds=Shell.Bounds(panelWindow,size.width,size.height,true,Offscreen,panelWindow);
            bool textured=false;
            if(animate && !Offscreen && start>=morphRetryAt && PanelActive){
                try{
                    morph??=new MorphWindow(Handle(panelWindow));
                    var cover=await CapturePanel().WaitAsync(TimeSpan.FromMilliseconds(800));
                    if(id!=transitionId)return;
                    bool shown=await morph.Present(endBounds,(float)Shell.WindowScale(panelWindow),dark,cover);
                    if(id!=transitionId)return;
                    if(shown){
                        textured=true;
                        if(host.Presenter is OverlappedPresenter {State:OverlappedPresenterState.Maximized} presenter){
                            presenter.Restore();
                            morph.RestoredTarget(endBounds);
                        }
                    }else morph.Hide();
                }catch(Exception ex){
                    if(id!=transitionId)return;
                    textured=false;
                    morph?.Dispose();morph=null;
                    morphRetryAt=Environment.TickCount64+5000;
                    if(ProbeMorph)throw;
                    Log.Write("透明过渡不可用："+ex);
                }
            }
            if(animate && !textured){
                await AnimatePanel(false,id);
                if(id!=transitionId)return;
            }
            outTime=Environment.TickCount64-start;
            SharedSurface.MinVeil=shrinking?0:.55;
            SharedSurface.UpdateVeil(Look,BackgroundPhoto);
            ResizeOnce();
            if(!HostSized())await WaitForPanelSize(id);
            if(id!=transitionId)return;
            if(!HostSized())throw new TimeoutException("面板与目标客户区尺寸不一致");
            StageTarget();
            layoutTime=Environment.TickCount64-start-outTime;
            if(textured){
                var target=await CapturePanel().WaitAsync(TimeSpan.FromMilliseconds(800));
                if(id!=transitionId)return;
                morph!.Prepare(target);
                await morph.Play();
                if(id!=transitionId)return;
                morph.Hide();
            }else if(animate)await AnimatePanel(true,id);
        }catch(Exception e){
            if(id!=transitionId)return;
            if(Testing){panelOrder+=" failed: "+e.Message;throw;}
            if(morph?.Running==true){
                morphRetryAt=Environment.TickCount64+5000;
                morph.Dispose();morph=null;
            }
            Log.Write("面板切换："+e.Message);
        }finally{
            if(id==transitionId)FinishExpansion();
        }
    }

    Action? cancelPanelFade;
    async Task AnimateOffscreenPanel(bool entering,int id){
        // An occluded HWND can stop presenting between consecutive resizes.
        // Let XAML own the fade clock instead of waiting for a compositor batch.
        var motion=new Storyboard{Duration=TimeSpan.FromMilliseconds(entering?FadeInMs:FadeOutMs+TransparentHoldMs)};
        void Track(DependencyObject target,string property,double from,double to){
            var track=new DoubleAnimationUsingKeyFrames();
            track.KeyFrames.Add(new LinearDoubleKeyFrame{KeyTime=KeyTime.FromTimeSpan(TimeSpan.Zero),Value=from});
            track.KeyFrames.Add(new SplineDoubleKeyFrame{
                KeyTime=KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(entering?FadeInMs:FadeOutMs)),
                Value=to,KeySpline=new KeySpline{ControlPoint1=new(.18,.65),ControlPoint2=new(.28,1)}});
            Storyboard.SetTarget(track,target);
            Storyboard.SetTargetProperty(track,property);
            motion.Children.Add(track);
        }
        int end=entering?1:0;
        Track(panelContent!,"Opacity",1-end,end);
        var original=panelContent!.RenderTransform;
        if(entering){
            var scale=new ScaleTransform{CenterX=panelHost!.ActualWidth,CenterY=panelHost.ActualHeight};
            Track(scale,"ScaleX",.982,1);
            Track(scale,"ScaleY",.982,1);
            panelContent.RenderTransform=scale;
        }
        var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        motion.Completed+=(_,_)=>done.TrySetResult(panelContent.Opacity==end &&
            (!entering || panelContent.RenderTransform is ScaleTransform {ScaleX:1,ScaleY:1}));
        void Stop(){
            cancelPanelFade=null;
            motion.Stop();
            if(entering)panelContent.RenderTransform=original;
            done.TrySetCanceled();
        }
        cancelPanelFade=Stop;
        try{
            // Subscribe before Begin: a second fade can be queued while the
            // previous layout is still retiring in the occluded test window.
            // Keep XAML ticking; only Completed can satisfy the assertion.
            void RequestFrame(object? sender,object args){
                if(!done.Task.IsCompleted && id==transitionId)panelScene!.InvalidateArrange();
            }
            var deadline=Task.Delay(650);
            CompositionTarget.Rendering+=RequestFrame;
            try{
                motion.Begin();
                var repaint=new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
                while(id==transitionId && !done.Task.IsCompleted && !deadline.IsCompleted){
                    var draw=repaint.RenderAsync(panelScene!,16,16).AsTask();
                    if(await Task.WhenAny(done.Task,draw,deadline)!=draw)break;
                    await draw;
                    await Task.WhenAny(done.Task,Task.Delay(20),deadline);
                }
            }finally{CompositionTarget.Rendering-=RequestFrame;}
            var completed=await Task.WhenAny(done.Task,deadline);
            if(id!=transitionId)return;
            if(completed!=done.Task)throw new TimeoutException(entering?"inTimeout":"outTimeout");
            if(!await done.Task)throw new InvalidOperationException("面板动画未到达目标透明度或缩放比例");
            completedFades++;
            panelOrder+=entering?">inStoryboard":"outStoryboard";
        }finally{
            if(id==transitionId)Stop();
        }
        ElementCompositionPreview.GetElementVisual(panelContent).Opacity=end;
    }

    async Task AnimatePanel(bool entering,int id){
        if(Offscreen){await AnimateOffscreenPanel(entering,id);return;}
        // Flush the new layout before binding a batch to it.
        await ThemePaint();
        if(id!=transitionId)return;
        var v=ElementCompositionPreview.GetElementVisual(panelContent!);
        var c=v.Compositor;
        using var batch=c.CreateScopedBatch(CompositionBatchTypes.Animation);
        using var fade=c.CreateScalarKeyFrameAnimation();
        using var scale=c.CreateVector3KeyFrameAnimation();
        using var ease=c.CreateCubicBezierEasingFunction(new(.18f,.65f),new(.28f,1));
        // Keep zero opacity on the compositor timeline through batch completion.
        // A static XAML tree need not produce another frame callback afterwards.
        int duration=entering?FadeInMs:FadeOutMs+TransparentHoldMs;
        fade.Duration=TimeSpan.FromMilliseconds(duration);
        fade.InsertKeyFrame(0,entering?0:1);
        if(!entering)fade.InsertKeyFrame((float)FadeOutMs/duration,0,ease);
        fade.InsertKeyFrame(1,entering?1:0,ease);
        var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        batch.Completed+=(_,_)=>done.TrySetResult(true);
        v.StartAnimation("Opacity",fade);
        // Blend the photo/flow down to the same solid color as the GPU card.
        var surface=ElementCompositionPreview.GetElementVisual(SharedSurface);
        surface.StartAnimation("Opacity",fade);
        if(entering){
            v.CenterPoint=new((float)panelHost!.ActualWidth,(float)panelHost.ActualHeight,0);
            scale.Duration=fade.Duration;
            scale.InsertKeyFrame(0,new(.982f,.982f,1));
            scale.InsertKeyFrame(1,Vector3.One,ease);
            v.StartAnimation("Scale",scale);
        }
        batch.End();
        // Closing a picker can leave an occluded HWND without a frame to
        // submit this batch. Request it now, not after the fade has elapsed.
        _=c.RequestCommitAsync();
        var deadline=Task.Delay(Math.Max(duration+450,650));
        if(await Task.WhenAny(done.Task,Task.Delay(duration+75))!=done.Task && id==transitionId){
            // A single readback can finish before the compositor sends its
            // completion. Keep pumping only the stalled batch, with one
            // outstanding readback at most and the original hard deadline.
            var repaint=new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
            while(!done.Task.IsCompleted && !deadline.IsCompleted && id==transitionId){
                _=c.RequestCommitAsync();
                var draw=repaint.RenderAsync(panelScene!,16,16).AsTask();
                if(await Task.WhenAny(done.Task,draw,deadline)!=draw)break;
                if(draw.IsFaulted)_=draw.Exception;
                await Task.WhenAny(done.Task,Task.Delay(65),deadline);
            }
        }
        var completed=await Task.WhenAny(done.Task,deadline);
        if(id!=transitionId)return;
        // A late batch notification must not strand the window at its old size.
        // Still require both real notifications in smoke, independently of the fallback.
        if(completed==done.Task){
            completedFades++;
            if(Testing)panelOrder+=entering?">inBatch":"outBatch";
        }else if(Testing)panelOrder+=entering?">inTimeout":"outTimeout";
        else Log.Write(entering?"面板淡入回调超时":"面板淡出回调超时");
        v.StopAnimation("Opacity");
        v.Opacity=entering?1:0;
        surface.StopAnimation("Opacity");surface.Opacity=v.Opacity;
        if(entering){v.StopAnimation("Scale");v.Scale=Vector3.One;}
    }

    async Task WaitForPanelSize(int id){
        var ready=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Sized(object sender,SizeChangedEventArgs args){
            if(id==transitionId && HostSized())ready.TrySetResult(true);
        }
        panelHost!.SizeChanged+=Sized;
        try{
            if(!HostSized() && await Task.WhenAny(ready.Task,Task.Delay(240))!=ready.Task && id==transitionId)
                panelHost.UpdateLayout();
        }finally{panelHost.SizeChanged-=Sized;}
    }
    bool HostSized(){
        var host=panelWindow!.AppWindow;
        if(host.Size.Width!=endBounds.Width || host.Size.Height!=endBounds.Height)return false;
        var size=host.ClientSize;
        if(size.Width<=0 || size.Height<=0)return false;
        double scale=Shell.WindowScale(panelWindow);
        return Math.Abs(panelHost!.ActualWidth*scale-size.Width)<=2 &&
            Math.Abs(panelHost.ActualHeight*scale-size.Height)<=2;
    }
    void ResizeOnce(){
        if(resized)return;
        var host=panelWindow!.AppWindow;
        if(host.Presenter is OverlappedPresenter {State:OverlappedPresenterState.Maximized} presenter)presenter.Restore();
        SizeLimits(true);
        resized=true;
        if(host.Position.X==endBounds.X && host.Position.Y==endBounds.Y &&
            host.Size.Width==endBounds.Width && host.Size.Height==endBounds.Height)return;
        if(Testing){
            var opacity=ElementCompositionPreview.GetElementVisual(panelContent!).Opacity;
            panelOrder+=$">move({opacity})";
        }
        host.MoveAndResize(endBounds);
        NativeResizes++;
    }
    void StageTarget(){
        if(staged)return;
        staged=true;
        stagedAtSize=HostSized();
        stageCount++;
        if(Testing)panelOrder+=">stage";
        capturingQuick=true;
        try{
            SetLayout(shrinking);
            panelHost!.UpdateLayout();
            if(!shrinking){EnsureFull().Navigate(targetTab);full?.PrepareEditor();}
            compact?.Sync();
            CurrentPanel.Render(CurrentStatus,PanelAlert(CurrentStatus));
#if D2X_CHECKS
            if(ProbeMorph && !DaemonConnected && engine==null)CurrentPanel.Render(ProbeStatus,"");
#endif
            CurrentPanel.UpdateLayout();
            if(resizeFocus==null && resizeSourcePanel!=null && resizeSourceFocus!=null)
                resizeFocus=resizeSourcePanel.MatchingFocus(CurrentPanel,resizeSourceFocus);
            if(shrinking || targetTab==Dashboard.OverviewPage)CurrentPanel.heroOrb?.SettleForMorph();
        }finally{capturingQuick=false;}
    }
    void FinishExpansion(){
        if(!Expanding){
            if(!ProbeMorph){morph?.Dispose();morph=null;}else morph?.Hide();
            return;
        }
        ++transitionId;
        // Cancellation must never start a resize or stage an unsized layout.
        bool restoreFocus=returnPad && staged;
        var focus=resizeFocus;
        resizeFocus=null;
        resizeSourceFocus=null;
        resizeSourcePanel=null;
        try{
            if(!ProbeMorph){morph?.Dispose();morph=null;}else morph?.Hide();
            if(staged && panelWindow?.AppWindow.Presenter is OverlappedPresenter current)
                current.IsAlwaysOnTop=raisedForPad || smallLayout && compact?.Pin.IsChecked==true;
            if(!staged && resized && sharedSurface!=null){
                sharedSurface.MinVeil=smallLayout?0:.55;
                sharedSurface.UpdateVeil(Look,BackgroundPhoto);
                SizeLimits(smallLayout);
            }
        }finally{
            cancelPanelFade?.Invoke();
            if(panelContent!=null){
                var v=ElementCompositionPreview.GetElementVisual(panelContent);
                v.StopAnimation("Opacity");v.Opacity=1;
                v.StopAnimation("Scale");v.Scale=Vector3.One;v.CenterPoint=Vector3.Zero;
            }
            if(sharedSurface!=null){
                var surface=ElementCompositionPreview.GetElementVisual(sharedSurface);
                surface.StopAnimation("Opacity");surface.Opacity=1;
            }
            if(panelHost!=null)panelHost.IsHitTestVisible=true;
            Expanding=false;
            staged=false;
        }
        if(!stagedAtSize && resized)LayoutPanels();
        if(restoreFocus)CurrentPanel.RestorePanelFocus(focus);
        if(!Testing && !quitting){
            ReleaseInactiveDashboard();
            GC.Collect(2,GCCollectionMode.Optimized,false,true);
        }
        if(!quitting)OfferPermission(CurrentPanel);
    }
}
