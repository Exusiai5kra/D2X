using System;
using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace D2X;

// Centre the expanding row while the arrow rotates at its trailing edge.
internal sealed class ToolReveal
{
    readonly Grid host;
    readonly FontIcon arrow;
    readonly RotateTransform turn=new();
    readonly RectangleGeometry opening=new();
    readonly DispatcherQueueTimer deadline;
    double progress,from,to,width,ms;
    long start;
    bool playing;
    readonly Action<double> layout;
    internal ToolReveal(Grid host,FontIcon arrow,Action<double> layout){
        this.layout=layout;
        this.host=host;this.arrow=arrow;
        arrow.RenderTransformOrigin=new(.5,.5);
        arrow.RenderTransform=turn;
        deadline=host.DispatcherQueue.CreateTimer();
        deadline.IsRepeating=false;
        deadline.Tick+=(_,_)=>Finish();
        host.Unloaded+=(_,_)=>Finish();
    }
    internal void Show(bool expand,bool immediate=false){
        to=expand?1:0;
        host.IsHitTestVisible=expand;
        var row=(StackPanel)host.Children[0];
        row.Measure(new(double.PositiveInfinity,ControlMetrics.Icon));
        width=row.DesiredSize.Width;
        row.Width=width;row.HorizontalAlignment=HorizontalAlignment.Right;
        host.Visibility=Visibility.Visible;
        if(immediate || !ProtocolVisual.Motion || !arrow.IsLoaded || Math.Abs(to-progress)<.01){Finish();return;}
        if(!playing)CompositionTarget.Rendering+=Tick;
        playing=true;
        from=progress;
        start=Stopwatch.GetTimestamp();
        ms=(expand?225:185)*Math.Max(.32,Math.Abs(to-from));
        deadline.Stop();
        deadline.Interval=TimeSpan.FromMilliseconds(ms+60);
        deadline.Start();
        Draw(from);
    }
    void Tick(object? sender,object args){
        double t=Stopwatch.GetElapsedTime(start).TotalMilliseconds/ms;
        if(t>=1){Finish();return;}
        Draw(from+(to-from)*(t*t*(3-2*t)));
    }
    void Draw(double k){
        progress=k;
        turn.Angle=k*180;
        host.Width=(width+4)*k;
        layout(k);
        opening.Rect=new(0,0,host.Width,ControlMetrics.Icon);
        host.Clip=k>=1?null:opening;
    }
    void Finish(){
        if(playing){CompositionTarget.Rendering-=Tick;deadline.Stop();playing=false;}
        Draw(to);
        host.Visibility=to==1?Visibility.Visible:Visibility.Collapsed;
    }
}
