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
    void StartPanelWave(bool enabling,Windows.Foundation.Point origin,Grid host,Windows.UI.Color color){
        double w=host.ActualWidth,h=host.ActualHeight;
        if(w<=0 || h<=0)return;
        StopTakeoverWave();
        ReleaseWave.Fill=TakeoverWave.Fill=new Microsoft.UI.Xaml.Media.SolidColorBrush(color);
        double x=Math.Max(origin.X,w-origin.X),y=Math.Max(origin.Y,h-origin.Y);
        double radius=Math.Sqrt(x*x+y*y)+2;
        TakeoverWave.Width=TakeoverWave.Height=radius*2;
        Canvas.SetLeft(TakeoverWave,origin.X-radius);
        Canvas.SetTop(TakeoverWave,origin.Y-radius);
        TakeoverMask.Clip=new Microsoft.UI.Xaml.Media.RectangleGeometry{Rect=new(0,0,w,h)};
        TakeoverMask.Visibility=Visibility.Visible;
        double tint=app.Dark ? .32 : .26;
        TakeoverScale.ScaleX=TakeoverScale.ScaleY=0;
        if(!enabling){
            // Leave the live window visible through the growing hole, including
            // its wallpaper, animation and text. Never paint a solid background.
            TakeoverMask.Opacity=0;
            ReleaseWave.Data=OrbGeometry.FullCircle(origin.X,origin.Y,radius);
            takeoverMotion.Fade(0,tint,440,opacity=>{
                TakeoverMask.Opacity=opacity;
                if(opacity<tint)return;
                takeoverMotion.Fade(0,1,415,progress=>{
                    if(progress>=1){StopTakeoverWave();return;}
                    ReleaseWave.Data=OrbGeometry.CircleBand(origin.X,origin.Y,radius,radius*progress);
                });
            });
            return;
        }
        TakeoverMask.Opacity=tint;
        takeoverMotion.Fade(0,1,415,progress=>{
            TakeoverScale.ScaleX=TakeoverScale.ScaleY=progress;
            if(progress<1)return;
            // Fade only once the expanding disc covers the farthest corner.
            takeoverMotion.Fade(TakeoverMask.Opacity,0,440,opacity=>{
                TakeoverMask.Opacity=opacity;
                if(opacity==0)StopTakeoverWave();
            });
        });
    }
    void ToggleDeviceManagement(){
        StopTakeoverWave();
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
