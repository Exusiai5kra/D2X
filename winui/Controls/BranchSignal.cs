using System;
using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace D2X;

public sealed partial class Dashboard
{
    Guid? lastLitProfileId;
    OutputMode lastLitMode;
    internal PlanCallout? Signal {get;private set;}
    long signalStart;
    internal int SignalStarts {get;private set;}
#if D2X_CHECKS
    internal double? SmokeSignalTime;
#endif
    Guid? appearingId;
    bool convertDash;
    void StartSignal(PlanCallout branch,bool creating=false,bool fromDash=false){
        if(branch==editingLine || branch==removingLine)return;
        StopSignal();
        Signal=branch;convertDash=fromDash;
        appearingId=creating?(branch.Tag as Profile)?.LayoutId:null;
        SignalStarts++;
        signalStart=Stopwatch.GetTimestamp();
        branch.LightSignal(app.Dark);
        branch.SampleSignal(0);
        CompositionTarget.Rendering+=SignalFrame;
    }
    internal void StopSignal(PlanCallout? owner=null){
        if(Signal==null || owner!=null && Signal!=owner)return;
        CompositionTarget.Rendering-=SignalFrame;
        Signal.ClearSignal();
        Signal=null;appearingId=null;convertDash=false;
    }
    void SignalFrame(object? sender,object args){
        var branch=Signal;
        if(branch==null)return;
        double ms=Stopwatch.GetElapsedTime(signalStart).TotalMilliseconds;
#if D2X_CHECKS
        if(App.Testing && SmokeSignalTime is double t)ms=t;
#endif
        if(ms>=BranchLight.TotalMs || !Presenting || !branch.IsLoaded || Tab!=OverviewPage || grabbed!=null ||
            app.Expanding || !ProtocolVisual.Motion || (branch.Tag as Profile)?.LayoutId!=(appearingId??LiveScheme.LayoutId)){
            StopSignal();return;
        }
        branch.SampleSignal(ms);
    }

    internal sealed partial class PlanCallout
    {
        // Transient art only. The dashed stroke and the hit-tested button stay intact.
        readonly Canvas signalArt=new(){IsHitTestVisible=false};
        readonly Ellipse flashHalo=new(){Height=48};
        readonly Polyline[] rays=new Polyline[7];
        internal double Progress {get;private set;}
        internal double Lit {get;private set;}
        internal double Pulse {get;private set;}
        internal Point Head=>rays[0].Points[2];
        internal bool HasSignal=>litLayer.Children.Contains(signalArt);
        internal bool HasSignalClip=>litLayer.Clip!=null;
        internal Polyline FineStroke=>lines[^1];
        internal void LightSignal(bool dark){
            var signalInk=panel.appearingId!=null && Tag is Profile p?ProtocolVisual.Tone(p.Mode):LineInk;
            var color=ProtocolTheme.Glow(signalInk,dark);
            if(signalArt.Children.Count==0){
                foreach(var (i,width) in new[]{(0,26d),(1,21d),(2,16d),(3,12d),(4,8d),(5,5d),(6,1.9)}){
                    var ray=rays[i]=new Polyline{StrokeThickness=width,StrokeLineJoin=PenLineJoin.Round,
                        StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
                        Points=new PointCollection{new(),new(),new()}};
                    signalArt.Children.Add(ray);
                }
                signalArt.Children.Add(flashHalo);
            }
            for(int i=0;i<rays.Length;i++){
                bool core=i==rays.Length-1;
                var tone=core && dark?ProtocolTheme.Mix(color,Microsoft.UI.Colors.White,.48):core?signalInk:color;
                int a=i switch{0=>3,1=>5,2=>8,3=>11,4=>16,5=>22,_=>220};
                rays[i].Stroke=new SolidColorBrush(ProtocolVisual.Tint(tone,(byte)(a*(dark || core?1:.63))));
            }
            var light=new RadialGradientBrush{Center=new(.5,.5),GradientOrigin=new(.5,.5),RadiusX=.5,RadiusY=.5};
            foreach(var (at,a) in new[]{(0d,54),(.55,22),(1d,0)})
                light.GradientStops.Add(new(){Offset=at,Color=ProtocolVisual.Tint(color,(byte)(dark?a:a*.55))});
            flashHalo.Fill=light;
            if(panel.convertDash){
                grayBase.StrokeDashArray=new DoubleCollection{4,5};
                lastGraySpan=-1;
            }
            grayBase.Opacity=lastDrawOpacity;
            grayBase.Visibility=Visibility.Visible;
            if(!litLayer.Children.Contains(signalArt))litLayer.Children.Add(signalArt);
            RefreshHover(true);
            signalTitleBrush.Color=inactiveTextColor;
            title.Foreground=signalTitleBrush;
            PositionSignalHalo();
        }
        void PositionSignalHalo(){
            if(panel.Signal!=this)return;
            flashHalo.Width=halo.Width;
            Canvas.SetLeft(flashHalo,Canvas.GetLeft(halo));
            Canvas.SetTop(flashHalo,Canvas.GetTop(halo));
        }
        internal void ClearSignal(){
            litLayer.Children.Remove(signalArt);
            litLayer.Clip=null;
            litLayer.Opacity=1;
            halo.Opacity=1;
            grayBase.Visibility=Visibility.Collapsed;
            grayBase.Clip=null;
            title.Opacity=1;
            if(restTitleBrush!=null)title.Foreground=restTitleBrush;
            Progress=Lit=Pulse=0;
            if(hovered || FocusLit)RefreshHover();
        }
        internal void SampleSignal(double ms){
            var sample=BranchLight.At(ms);
            Progress=sample.advance;
            Lit=sample.lit;
            Pulse=sample.flash;
            grayBase.Opacity=(panel.appearingId==null || panel.convertDash) && sample.advance<1?lastDrawOpacity:0;
            litLayer.Opacity=sample.lit;
            signalArt.Opacity=sample.flash;
            halo.Opacity=sample.textMix;
            flashHalo.Opacity=sample.textMix*sample.flash;
            signalTitleBrush.Color=sample.advance<1
                ?ProtocolTheme.Mix(inactiveTextColor,activeTextColor,sample.textMix)
                :ProtocolVisual.Tint(activeTextColor,(byte)Math.Round(255*sample.lit));
            if(panel.appearingId!=null){
                if(!panel.convertDash)grayBase.Visibility=Visibility.Collapsed;
                title.Opacity=sample.textMix;
            }
            TraceSignal(Current);
        }
        Point AlongBranch(Point end,double progress,out bool firstLeg){
            static double Length(Point a,Point b)=>Math.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Y-b.Y)*(a.Y-b.Y));
            static Point Along(Point a,Point b,double ratio)=>new(a.X+(b.X-a.X)*ratio,a.Y+(b.Y-a.Y)*ratio);
            double inner=Length(Tip,Elbow),outer=Length(Elbow,end);
            double distance=(inner+outer)*progress;
            firstLeg=distance<inner;
            return firstLeg?Along(Tip,Elbow,distance/inner):Along(Elbow,end,outer>0?(distance-inner)/outer:1);
        }
        internal void EraseFromCenter(double t){
            var head=AlongBranch(Current,Math.Min(1,t/.92),out _);
            double outer=Current.X+(Current.X<Tip.X?-38:38);
            // Clip the complete stack, including the hover light and all dash layers.
            var clip=Art.Clip as RectangleGeometry??new RectangleGeometry();
            clip.Rect=new(Math.Min(head.X,outer),-64,Math.Abs(outer-head.X),panel.Sky.ActualHeight+128);
            Art.Clip=clip;
            title.Opacity=1-Math.Clamp((t-.62)/.38,0,1);
            Art.Opacity=1-Math.Clamp((t-.84)/.16,0,1);
        }
        internal void RestoreBranch(){
            Art.Clip=null;Art.Opacity=title.Opacity=1;
        }
        void TraceSignal(Point end){
            var head=AlongBranch(end,Progress,out bool firstLeg);
            foreach(var ray in rays){
                var points=ray.Points;
                points[0]=Tip;
                points[1]=firstLeg?head:Elbow;
                points[2]=head;
            }
            if(Progress<1){
                bool leftSide=end.X<Tip.X;
                double left=leftSide?head.X:Tip.X-36;
                double right=leftSide?Tip.X+36:head.X;
                double top=Math.Min(Tip.Y,Math.Min(Elbow.Y,end.Y))-64;
                double bottom=Math.Max(Tip.Y,Math.Max(Elbow.Y,end.Y))+64;
                litClip.Rect=new(left,top,Math.Max(0,right-left),Math.Max(1,bottom-top));
                litLayer.Clip=litClip;
                if(panel.convertDash){
                    var front=leftSide?head.X-1:head.X+1;
                    var outside=leftSide?end.X-4:end.X+4;
                    grayBase.Clip=new RectangleGeometry{Rect=new(Math.Min(front,outside),top,Math.Abs(front-outside),Math.Max(1,bottom-top))};
                }
            }else litLayer.Clip=null;
        }
    }
}
