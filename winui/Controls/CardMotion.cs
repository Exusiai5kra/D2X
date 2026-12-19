using System;
using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace D2X;

// A single reversible timeline for both card sizes. Preserve glyph proportions;
// use the host's RenderTransformOrigin to point back to the opener.
internal sealed class CardMotion
{
    readonly CompositeTransform transform=new();
    DispatcherQueueTimer? deadline;
    FrameworkElement? card;
    Action<double>? draw;
    Action? finished;
    long started;
    double from,to,duration;
    internal double Progress {get;private set;}
    internal bool Moving=>card!=null;
    internal int Frames {get;private set;}

    internal void Run(FrameworkElement view,bool open,Action<double> frame,Action complete){
        from=Moving?Progress:open?0:1;
        to=open?1:0;
        card=view;draw=frame;finished=complete;
        view.Visibility=Visibility.Visible;
        view.RenderTransform=transform;
        Frames=0;
        if(!ProtocolVisual.Motion || Math.Abs(to-from)<.01){Finish();return;}
        duration=(open?215:174)*Math.Max(.32,Math.Abs(to-from));
        started=Stopwatch.GetTimestamp();
        if(deadline==null){
            deadline=view.DispatcherQueue.CreateTimer();
            deadline.IsRepeating=false;
            deadline.Tick+=Expired;
            CompositionTarget.Rendering+=Render;
        }
        deadline.Stop();
        deadline.Interval=TimeSpan.FromMilliseconds(duration+45);
        deadline.Start();
        Draw(from);
    }
    void Expired(DispatcherQueueTimer sender,object args){
        if(sender==deadline)Finish();
    }
    void Render(object? sender,object args){
        double t=Stopwatch.GetElapsedTime(started).TotalMilliseconds/duration;
        if(t>=1 || card?.IsLoaded!=true){Finish();return;}
        double ease=to>0?1-Math.Pow(1-t,3):t*t*(3-2*t);
        Draw(from+(to-from)*ease);
    }
    void Draw(double k){
        Frames++;
        Progress=k;
        transform.ScaleX=transform.ScaleY=.925+.075*k;
        transform.TranslateY=(card!.RenderTransformOrigin.Y==0?-9:13)*(1-k);
        card.Opacity=k;
        draw!(k);
    }
    internal void Finish(){
        if(card==null)return;
        if(deadline!=null){
            CompositionTarget.Rendering-=Render;
            deadline.Stop();deadline.Tick-=Expired;deadline=null;
        }
        Draw(to);
        card.Visibility=to==0?Visibility.Collapsed:Visibility.Visible;
        card.RenderTransform=null;
        card.Opacity=1;
        card=null;
        var callback=finished;
        draw=null;finished=null;
        callback?.Invoke();
    }
}
