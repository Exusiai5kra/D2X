using System;
using System.Linq;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;

namespace D2X;

public sealed partial class Dashboard
{
    internal Button ActiveLink=>RouteLinks.Children.OfType<Button>().FirstOrDefault(b=>ReferenceEquals(b.Tag,LiveScheme))??SectionLink(OverviewPage);
    internal string ActiveName=>ActiveLink.Tag is Profile p?p.Title:"";
    readonly Storyboard radarMotion=new();
    double radarDiameter;
    bool radarPlaying;
    Grid RadarHost=>editor?Radar:MiniRadar;
    internal bool RadarOverclockTint {get;private set;}
    static Color RadarColor(bool active,byte alpha)=>active?Color.FromArgb(alpha,184,132,238):Color.FromArgb(alpha,151,151,151);
    readonly BoostTint boostTint=new();
    bool boostHome;
    void PaintBoostBackdrop(bool dark)=>boostTint.Render(BoostBackdrop,app.ClockState.Active,dark,access.HighContrast,boostHome);
    internal void TintRadar(bool active){
        heroOrb?.CheckBoostContext(LiveScheme,app.ClockState);
        PaintBoostBackdrop(app.Dark);
        if(RadarOverclockTint==active)return;
        RadarOverclockTint=active;
        foreach(Ellipse ring in RadarHost.Children)
            foreach(var stop in ((LinearGradientBrush)ring.Stroke).GradientStops)
                stop.Color=RadarColor(active,stop.Color.A);
    }
    internal double RadarPhase=>radarPlaying && RadarHost.Children.Count>0?((ScaleTransform)RadarHost.Children[0].RenderTransform).ScaleX:0;
    void UpdateRadar(bool visible){
        visible&=Presenting && (editor?Tab==OverviewPage:Map==null && !QuickSchemeOpen);
        boostHome=visible;
        if(!visible)heroOrb?.CancelBoost(true);
        PaintBoostBackdrop(app.Dark);
        double size=visible && ProtocolVisual.Motion && !access.HighContrast?(editor?Math.Floor(Sky.ActualHeight):MiniRadar.Width):0;
        if(editor){
            UpdateProcessSky(visible);
            if(!visible)StopBranches();
            foreach(PlanCallout label in RouteLinks.Children)label.Animate(visible);
        }
        // Keep a single reusable set of rings per layout. Stop (not pause)
        // the storyboard when hidden; never leave an offscreen clock running.
        if(size<1){
            if(radarPlaying)radarMotion.Stop();
            radarPlaying=false;
            RadarHost.Visibility=Visibility.Collapsed;
            return;
        }
        if(size==radarDiameter && radarPlaying)return;
        RadarHost.Visibility=Visibility.Visible;
        if(radarDiameter>0){
            if(size!=radarDiameter){
                for(int i=0;i<3;i++){
                    var ring=(Ellipse)RadarHost.Children[i];
                    ring.Width=ring.Height=size;
                }
                radarDiameter=size;
            }
            if(!radarPlaying)radarMotion.Begin();
            radarPlaying=true;
            return;
        }
        radarDiameter=size;
        radarPlaying=true;
        const double period=3.7;
        DoubleAnimationUsingKeyFrames Track(DependencyObject target,string property){
            var track=new DoubleAnimationUsingKeyFrames{Duration=TimeSpan.FromSeconds(period)};
            Storyboard.SetTarget(track,target);
            Storyboard.SetTargetProperty(track,property);
            radarMotion.Children.Add(track);
            return track;
        }
        for(int i=0;i<3;i++){
            var scale=new ScaleTransform();
            // Fade along the axis of the two faces, leaving the other arcs legible.
            var wash=new LinearGradientBrush{StartPoint=new(0,0),EndPoint=new(1,1)};
            foreach(var (at,alpha) in new[]{(0d,0),(.19,6),(.34,145),(.5,210),(.66,145),(.81,6),(1d,0)})
                wash.GradientStops.Add(new(){Offset=at,Color=RadarColor(RadarOverclockTint,(byte)alpha)});
            var wave=new Ellipse{Width=size,Height=size,Stroke=wash,StrokeThickness=1.6,
                RenderTransform=scale,RenderTransformOrigin=new(.5,.5)};
            if(!editor)wave.StrokeThickness=1.25;
            RadarHost.Children.Add(wave);
            var x=Track(scale,"ScaleX");var y=Track(scale,"ScaleY");var fade=Track(wave,"Opacity");
            double phase=i/3d;
            void Sample(double time,double t){
                var at=KeyTime.FromTimeSpan(TimeSpan.FromSeconds(time*period));
                double r=.39+.61*t;
                x.KeyFrames.Add(new LinearDoubleKeyFrame{KeyTime=at,Value=r});
                y.KeyFrames.Add(new LinearDoubleKeyFrame{KeyTime=at,Value=r});
                fade.KeyFrames.Add(new LinearDoubleKeyFrame{KeyTime=at,Value=Math.Min(1,t*5)*(1-t)*.63});
            }
            Sample(0,phase);
            if(i==0)Sample(.2,.2);
            else{
                Sample(1-phase-.0005,1);
                Sample(1-phase,0);
                Sample(1-phase+.2,.2);
            }
            Sample(1,i==0?1:phase);
        }
        radarMotion.RepeatBehavior=RepeatBehavior.Forever;
        radarMotion.Begin();
    }

    internal Button? TryAddRoute=>RouteLinks?.Children.LastOrDefault() as Button;
    internal Button AddRoute=>TryAddRoute!;
    Profile? recentBinding;
    internal PlanCallout? FullscreenRoute=>RouteLinks?.Children.OfType<PlanCallout>().FirstOrDefault(b=>b.QuickPath!=null);
    void SyncLinks(bool recolor=false){
        if(!editor || RouteLinks==null || !recolor && Tab!=OverviewPage || RouteLinks.ActualWidth<=0 || Sky.ActualHeight<=0)return;
        var profiles=app.Config.Profiles;
        string path=app.FullscreenPath;
        bool offer=!App.GalleryMode && FullscreenApp.Eligible(path) && app.Config.Owner(path)<0;
        int real=Math.Min(6,profiles.Count);
        int count=real+(offer?2:1);
        var live=LiveScheme;
        if(recentBinding!=null)recentBinding=profiles.FirstOrDefault(p=>p.LayoutId==recentBinding.LayoutId);
        var displayed=profiles.Take(real).ToArray();
        if(LiveIndex>=real)displayed[^1]=live;
        if(recentBinding!=null && !displayed.Any(p=>p.LayoutId==recentBinding.LayoutId))
            displayed[displayed[^1].LayoutId==live.LayoutId?real-2:real-1]=recentBinding;
        // Staging establishes the baseline for the first click after expansion,
        // but the staged layout itself must not emit a pulse.
        bool home=Presenting && Tab==OverviewPage;
        bool visible=home && !app.Expanding && !app.StagingPanel && IsLoaded;
        bool changed=lastLitProfileId!=null && (lastLitProfileId!=live.LayoutId || lastLitMode!=live.Mode);
        if(!visible || changed || recolor || !ProtocolVisual.Motion)StopSignal();
        lastLitProfileId=home?live.LayoutId:null;
        lastLitMode=live.Mode;
        // Keep each line (including its instantaneous position, light, capture and
        // keyboard focus) attached to its owner when an earlier row disappears.
        var existing=RouteLinks.Children.Cast<PlanCallout>().ToArray();
        var desired=new PlanCallout[count];
        for(int i=0;i<count;i++){
            var profile=i<real?displayed[i]:null;
            string? quickPath=offer && i==real?path:null;
            var label=profile!=null
                ?existing.FirstOrDefault(b=>b.Tag is Profile p && p.LayoutId==profile.LayoutId)
                :existing.FirstOrDefault(b=>quickPath==null?b.IsNew:b.QuickPath!=null);
            // Converting the dashed offer inherits its displayed position.
            if(label==null && profile!=null && !offer)
                label=existing.FirstOrDefault(b=>b.QuickPath is {} exe && profile.Includes(exe));
            desired[i]=label??new PlanCallout(this,i);
        }
        if(offer || !desired.Contains(convertedOffer))convertedOffer=null;
        foreach(var old in existing){
            if(desired.Contains(old))continue;
            old.Cancel();
            RouteLinks.Children.Remove(old);
            RouteArt.Children.Remove(old.Art);
        }
        for(int i=0;i<count;i++){
            var label=desired[i];
            if(i>=RouteLinks.Children.Count || RouteLinks.Children[i]!=label){
                // Reorder peers, not the promoted line: Unloaded cancels its signal.
                if(label==convertedOffer && RouteLinks.Children.Contains(label)){
                    int at=RouteLinks.Children.IndexOf(label);
                    for(int n=i;n<at;n++){
                        var peer=(PlanCallout)RouteLinks.Children[i];
                        RouteLinks.Children.RemoveAt(i);
                        RouteArt.Children.Remove(peer.Art);
                        RouteLinks.Children.Add(peer);
                        RouteArt.Children.Add(peer.Art);
                    }
                }else{
                    if(RouteLinks.Children.Contains(label)){
                        RouteLinks.Children.Remove(label);
                        RouteArt.Children.Remove(label.Art);
                    }
                    RouteArt.Children.Insert(i,label.Art);
                    RouteLinks.Children.Insert(i,label);
                }
            }
            label.Slot=i;
            var profile=i<real?displayed[i]:null;
            label.Bind(profile,ReferenceEquals(profile,live),access.HighContrast,app.Dark,
                offer && i==real?path:null,mergeActive:!live.Global);
        }
        if(Tab==OverviewPage)ArrangeBranches();
        if(changed && visible && !recolor && grabbed==null && ProtocolVisual.Motion && !access.HighContrast &&
           ActiveLink is PlanCallout {Placed:true} branch)StartSignal(branch);
    }
}
