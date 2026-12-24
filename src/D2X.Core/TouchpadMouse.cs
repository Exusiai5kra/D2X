using System;

namespace D2X;

// Pure report processing. Neither the mapper nor its preview/simulation can inject input.
internal readonly record struct TouchDelta(int X=0,int Y=0,int Wheel=0,int Horizontal=0,int Zoom=0,
    byte Buttons=0,byte Click=0);

internal sealed class TouchpadMouse
{
    enum Phase { Idle, Pointer, Pair, Scroll, Zoom, Lifting, Drag, Ignore }
    readonly record struct Point(int Id,int X,int Y){
        internal double Distance(Point other)=>Math.Sqrt((X-other.X)*(X-other.X)+(Y-other.Y)*(Y-other.Y));
    }
    Phase phase;
    Point last,other,start,second;
    bool tap,pressed,drag,scrolling;
    double age,repeat,guard,travel,travel2,zoom;
    double vx,vy,carryX,carryY,still;

    void Stop()=>vx=vy=carryX=carryY=still=0;
    public void Reset(){
        phase=Phase.Idle;
        tap=pressed=drag=scrolling=false;
        age=repeat=guard=travel=travel2=zoom=0;
        Stop();
    }
    static int Take(ref double carry,double value){
        carry+=value;
        int pixels=(int)carry;
        carry-=pixels;
        return pixels;
    }
    TouchDelta Motion(double x,double y,bool wheel,byte buttons=0){
        int dx=Take(ref carryX,x),dy=Take(ref carryY,y);
        return wheel?new(Wheel:dy,Horizontal:dx):new(dx,dy,Buttons:buttons);
    }
    TouchDelta Track(double x,double y,double dt,bool wheel,bool coast,byte buttons=0){
        scrolling=wheel;
        if(coast){
            double k=1-Math.Exp(-dt/.024);
            vx+=(x/dt-vx)*k;vy+=(y/dt-vy)*k;
            still=x==0 && y==0?still+dt:0;
            if(still>=.045)vx=vy=0;
        }else vx=vy=0;
        return Motion(x,y,wheel,buttons);
    }
    TouchDelta Coast(Profile p,double dt,bool first){
        if(p.TouchInertia==0 || (vx==0 && vy==0)){Stop();return default;}
        double speed=Math.Sqrt(vx*vx+vy*vy);
        if(speed<(first?115:9)){Stop();return default;}
        double strength=p.TouchInertia*.01,tau=.035+.25*strength;
        if(first){
            double scale=Math.Min(1,2800/speed)*Math.Sqrt(strength);
            vx*=scale;vy*=scale;
        }
        double decay=Math.Exp(-dt/tau);
        var delta=Motion(vx*tau*(1-decay),vy*tau*(1-decay),scrolling);
        vx*=decay;vy*=decay;
        return delta;
    }

    internal TouchDelta Apply(Frame f,Profile p,double dt,bool mappedLeft=false,bool defaultClick=true){
        if(!p.TouchMouse){Reset();return default;}
        if(!(dt>0 && dt<=.05)){
            Reset();
            if(f.Contacts!=0)phase=Phase.Ignore;
            return default;
        }
        bool click=f.Held(17);
        bool physical=click && defaultClick;
        repeat=Math.Max(0,repeat-dt);
        guard=click && !pressed ? .06 : Math.Max(0,guard-dt);
        pressed=click;
        if(click || mappedLeft){tap=false;repeat=0;vx=vy=0;}
        byte held=(byte)(physical || drag?1:0);
        if(phase!=Phase.Idle)age+=dt;
        if(f.Contacts==0){
            bool first=phase!=Phase.Idle;
            byte pulse=0;
            if(tap && !click && !mappedLeft){
                if(phase==Phase.Pointer && p.TouchTapClick && age<.2 && travel<14){
                    pulse=1;repeat=.24;
                }else if(phase is Phase.Pair or Phase.Lifting && age<.22 && travel<14 && travel2<14)
                    pulse=2;
            }
            if(pulse!=0 || drag || click || mappedLeft || phase is Phase.Ignore or Phase.Zoom or Phase.Pair)Stop();
            drag=tap=false;phase=Phase.Idle;
            return Coast(p,dt,first) with{Buttons=(byte)(physical?1:0),Click=pulse};
        }
        var a=new Point(f.Finger,f.TouchX,f.TouchY);
        var b=new Point(f.Finger2,f.TouchX2,f.TouchY2);
        if(a.Id<0 || (phase!=Phase.Idle && b.Id==last.Id))(a,b)=(b,a);
        if(phase==Phase.Ignore)return new(Buttons:held);
        if(phase==Phase.Idle){
            Stop();scrolling=false;
            age=travel=travel2=zoom=0;
            last=start=a;other=new(-1,0,0);
            drag=p.TouchTapClick && repeat>0 && b.Id<0 && !click && !mappedLeft;
            repeat=0;
            tap=!drag && !click && !mappedLeft;
            phase=Phase.Pointer;
            if(drag)held=1;
        }
        bool dragging=drag || click || mappedLeft;
        if(dragging || !p.TouchTwoFingerGestures){
            if(phase is not (Phase.Pointer or Phase.Drag)){last=a;Stop();}
            if(dragging){phase=Phase.Drag;tap=false;}
            if(b.Id>=0){
                tap=false;
                // While dragging the incoming finger may start moving before the first lifts.
                if(dragging && other.Id==b.Id && a.Distance(last)<=2 && b.Distance(other)>2){
                    (a,b)=(b,a);last=other;
                }
                other=b;
            }else other=new(-1,0,0);
        }else if(phase==Phase.Drag){
            tap=false;Stop();last=a;phase=Phase.Pointer;
        }else if(phase==Phase.Lifting){
            // Suppress pointer jumps and spurious taps during staggered lift-off.
            if(b.Id>=0 || a.Id!=last.Id){phase=Phase.Ignore;Stop();return default;}
            travel+=a.Distance(last);last=a;
            still+=dt;
            if(still>=.045)Stop();
            return default;
        }else if(phase is Phase.Pair or Phase.Scroll or Phase.Zoom){
            if(b.Id<0){
                if(a.Id!=last.Id && a.Id!=other.Id){phase=Phase.Ignore;Stop();return default;}
                if(a.Id==other.Id){(travel,travel2)=(travel2,travel);last=other;}
                travel+=a.Distance(last);
                last=a;phase=Phase.Lifting;
                return default;
            }
            if(a.Id!=last.Id || b.Id!=other.Id){phase=Phase.Ignore;Stop();return default;}
            travel+=a.Distance(last);travel2+=b.Distance(other);
            double span=a.Distance(b);
            if(phase==Phase.Pair){
                int ax=a.X-start.X,ay=a.Y-start.Y,bx=b.X-second.X,by=b.Y-second.Y;
                int dot=ax*bx+ay*by;
                if(dot<0 && Math.Abs(span-start.Distance(second))>=18)phase=Phase.Zoom;
                else if(dot>0 && Math.Max(Math.Abs(ax+bx),Math.Abs(ay+by))>=16)phase=Phase.Scroll;
                else{last=a;other=b;return default;}
                last=start;other=second;tap=false;
            }
            double x=(a.X-last.X+b.X-other.X)*.5,y=(a.Y-last.Y+b.Y-other.Y)*.5;
            double spread=span-last.Distance(other);
            last=a;other=b;
            if(phase==Phase.Zoom){
                int steps=Take(ref zoom,spread/64);
                return new(Zoom:steps*120);
            }
            // Positive vertical wheel scrolls up; positive horizontal scrolls right.
            double scale=p.TouchNaturalScroll?1.5:-1.5;
            return Track(-x*scale,y*scale,dt,true,true);
        }else if(b.Id>=0){
            Stop();scrolling=false;
            if(last.Id==b.Id)(a,b)=(b,a);
            if(last.Id!=a.Id)tap=false;
            travel+=last.Distance(a);
            last=start=a;other=second=b;phase=Phase.Pair;
            return default;
        }
        if(last.Id!=a.Id){last=a;tap=false;Stop();return new(Buttons:held);}
        double dx=Math.Clamp(a.X-last.X,-100,100),dy=Math.Clamp(a.Y-last.Y,-100,100);
        travel+=a.Distance(last);last=a;
        if(guard>0 && Math.Abs(dx)<=5 && Math.Abs(dy)<=5)return new(Buttons:held);
        double speed=Math.Sqrt(dx*dx+dy*dy)/dt;
        double gain=p.TouchSensitivity*.01*(1+.35*Math.Clamp((speed-1800)/3500,0,1));
        return Track(dx*gain,dy*gain,dt,false,!dragging && b.Id<0,held);
    }
}
