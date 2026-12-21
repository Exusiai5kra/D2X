using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace D2X;

public sealed partial class Dashboard
{
    internal OutputMode LiveMode=>LiveScheme.Mode;
    Profile LiveScheme=>app.Config.Profiles[LiveIndex];
    int LiveIndex{
        get{
            var profiles=app.Config.Profiles;
            if(app.active is {} live)
                for(int i=0;i<profiles.Count;i++)
                    if(ReferenceEquals(profiles[i],live))return i;
            return 0;
        }
    }
    internal void SchemeFeedback(int direction,bool sameOutput){
        if(heroOrb==null || !heroOrb.IsLoaded || app.Paused)return;
        if(sameOutput){
            heroOrb.BounceOutput();
            return;
        }
        heroOrb.Sweep(direction<0?-1:1);
        heroOrb.FireSignalPulse(false);
    }
    void ActivateScheme(Profile profile){
        int index=app.Config.Profiles.FindIndex(p=>ReferenceEquals(p,profile));
        if(index<0)return;
        app.UseProfile(profile);
        if(index!=app.index)app.Select(index);
    }
    void SelectLiveForEdit(){
        if((!editor || Tab==OverviewPage) && !ReferenceEquals(Edited,LiveScheme))app.Select(LiveIndex);
    }
    readonly FocusLight takeoverMotion=new();
    void StopTakeoverWave(){
        takeoverMotion.Stop();
        wavePhase=WavePhase.Idle;
        waveProgress=waveOpacity=0;
        TakeoverMask.Visibility=Visibility.Collapsed;
        TakeoverMask.Opacity=0;
        ReleaseWave.Data=null;
    }
    void StartTakeoverWave(bool enabling){
        if(!ProtocolVisual.Motion || !Presenting || !ManageDevice.IsLoaded || OutputActions.Visibility!=Visibility.Visible)return;
        var origin=ManageDevice.TransformToVisual(PanelLayers).TransformPoint(
            new(ManageDevice.ActualWidth/2,ManageDevice.ActualHeight/2));
        StartPanelWave(enabling,origin,PanelLayers,ProtocolTheme.XInput);
    }
    Grid? galleryWaveHost;
    internal void OverclockWave(bool enabling,DualCircleOrb orb){
        if(!ProtocolVisual.Motion || access.HighContrast || !orb.IsLoaded || !Presenting)return;
        var host=galleryWaveHost??PanelLayers;
        var point=orb.ClockOnOutput?orb.OutputCenter:orb.InputCenter;
        StartPanelWave(enabling,orb.TransformToVisual(host).TransformPoint(point),host,ProtocolTheme.DSE);
    }
    enum WavePhase { Idle, Expanding, FadingOut, ReleaseFadeIn, Releasing, Switching }
    WavePhase wavePhase;
    Windows.Foundation.Point waveOrigin;
    Windows.UI.Color waveColor;
    double waveRadius,waveProgress,waveOpacity,waveTint;

    void StartPanelWave(bool enabling,Windows.Foundation.Point origin,Grid host,Windows.UI.Color color){
        double w=host.ActualWidth,h=host.ActualHeight;
        if(w<=0 || h<=0)return;
        takeoverMotion.Stop();
        if(wavePhase!=WavePhase.Idle){
            // Keep the current geometry on screen while handing off to another source.
            if(wavePhase==WavePhase.Switching || color!=waveColor ||
                Math.Abs(origin.X-waveOrigin.X)>1 || Math.Abs(origin.Y-waveOrigin.Y)>1){
                wavePhase=WavePhase.Switching;
                takeoverMotion.Fade(waveOpacity,0,110,value=>{
                    SetWaveLight(value);
                    if(value!=0)return;
                    wavePhase=WavePhase.Idle;
                    StartPanelWave(enabling,origin,host,color);
                });
            }else if(wavePhase==WavePhase.Expanding || wavePhase==WavePhase.Releasing)
                MoveWave(enabling,wavePhase==WavePhase.Releasing);
            else FadeWave(enabling);
            return;
        }
        waveOrigin=origin;waveColor=color;waveTint=app.Dark?.32:.26;
        ReleaseWave.Fill=TakeoverWave.Fill=new Microsoft.UI.Xaml.Media.SolidColorBrush(color);
        double x=Math.Max(origin.X,w-origin.X),y=Math.Max(origin.Y,h-origin.Y);
        waveRadius=Math.Sqrt(x*x+y*y)+2;
        TakeoverWave.Width=TakeoverWave.Height=waveRadius*2;
        Canvas.SetLeft(TakeoverWave,origin.X-waveRadius);
        Canvas.SetTop(TakeoverWave,origin.Y-waveRadius);
        TakeoverMask.Clip=new Microsoft.UI.Xaml.Media.RectangleGeometry{Rect=new(0,0,w,h)};
        TakeoverMask.Visibility=Visibility.Visible;
        TakeoverScale.ScaleX=TakeoverScale.ScaleY=waveProgress=0;
        SetWaveLight(enabling?waveTint:0);
        ReleaseWave.Data=enabling?null:OrbGeometry.FullCircle(origin.X,origin.Y,waveRadius);
        if(enabling)MoveWave(true,false);else FadeWave(false);
    }
    void SetWaveLight(double level)=>TakeoverMask.Opacity=waveOpacity=level;
    void FadeWave(bool enabling){
        wavePhase=enabling?WavePhase.FadingOut:WavePhase.ReleaseFadeIn;
        double target=enabling?0:waveTint;
        double start=waveOpacity;
        // Animate a normalized interval even when the remaining tint is below
        // FocusLight's snap threshold. The first frame must retain its alpha.
        takeoverMotion.Fade(0,1,Math.Max(65,(int)(440*Math.Abs(target-start)/waveTint)),t=>{
            SetWaveLight(t==1?target:start+(target-start)*t);
            if(t!=1)return;
            if(enabling){StopTakeoverWave();return;}
            waveProgress=0;
            TakeoverScale.ScaleX=TakeoverScale.ScaleY=0;
            ReleaseWave.Data=OrbGeometry.FullCircle(waveOrigin.X,waveOrigin.Y,waveRadius);
            MoveWave(false,true);
        });
    }
    void MoveWave(bool enabling,bool hole){
        wavePhase=hole?WavePhase.Releasing:WavePhase.Expanding;
        double target=enabling==hole?0:1;
        double start=waveProgress;
        takeoverMotion.Fade(0,1,Math.Max(70,(int)(415*Math.Abs(target-start))),t=>{
            double value=t==1?target:start+(target-start)*t;
            waveProgress=value;
            if(!hole)TakeoverScale.ScaleX=TakeoverScale.ScaleY=value;
            else ReleaseWave.Data=value==0?OrbGeometry.FullCircle(waveOrigin.X,waveOrigin.Y,waveRadius):
                OrbGeometry.CircleBand(waveOrigin.X,waveOrigin.Y,waveRadius,waveRadius*value);
            if(value!=target)return;
            if(enabling)FadeWave(true);else StopTakeoverWave();
        });
    }
#if D2X_CHECKS
    internal double WaveProgress=>waveProgress;
#endif
    void ToggleDeviceManagement(){
        bool enabling=!app.Manage;
        app.dismissedHide=null;
        app.hideSetupError=!app.Manage && !App.Testing?Takeover.UnavailableReason():"";
        if(app.hideSetupError==""){
            try{app.SetManage(!app.Manage);}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
                app.hideSetupError="无法保存 HidHide 设置 · 请检查目录写入权限";
            }
        }
        RefreshNotice(app.CurrentStatus);
        if(app.Manage==enabling && hideFailure==null)StartTakeoverWave(enabling);
    }
    void BuildHomeActions(){
        PanelLayers.SizeChanged+=(_,_)=>StopTakeoverWave();
        Unloaded+=(_,_)=>StopTakeoverWave();
        ManageDevice.Click+=async (_,_)=>await Guard(()=>{
            ToggleDeviceManagement();
            return Task.CompletedTask;
        });
    }
}
