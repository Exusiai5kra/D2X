using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace D2X;

public sealed partial class Dashboard
{
    const double CursorRadius=13, ReleaseGap=16;
    Point cursorPoint;
    Control? cursorTarget;
    bool cursorActive;
    long sampleTime,repeatAt;
    int stickDirection=-1;
    internal Control? Magnet=>cursorTarget;
    internal Point CursorPoint=>cursorPoint;

    bool freeCursor;
    long squareAt;
    Button? squareTap;

    void StartCursor(){
        UsePad();
        if(!cursorActive){
            cursorActive=true;
            var start=lightOwner!=null?BoundsOf(lightOwner):ringTarget;
            cursorPoint=lightOwner!=null || PadRing.Visibility==Visibility.Visible
                ?new(start.X+start.Width/2,start.Y+start.Height/2)
                :new(Root.ActualWidth/2,Root.ActualHeight/2);
        }
    }
    internal void SquareCursor(bool down,long now){
        if(!down){
            if(!freeCursor)return;
            var tap=squareTap;
            freeCursor=false;squareTap=null;
            // A stationary tap belongs to the focused row even during a scroll animation.
            if(tap!=null && now-squareAt<230 && ReferenceEquals(tap,FocusManager.GetFocusedElement(XamlRoot)) &&
               tap.IsEnabled && CursorBounds(tap,out _)){
                EndCursor();
                PadPress(0);
            }else RefreshCursor();
            return;
        }
        if(DraggingWithPad || freeCursor || XamlRoot==null || app.Busy || TestingAxes || adjusting!=null ||
            Map?.Listening==true || PadDialog!=null ||
            VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).Any(p=>p.IsOpen && p.IsLightDismissEnabled))return;
        squareAt=now;
        if(app.General.Buttons[Shortcut.Free]==app.General.Buttons[Shortcut.Listen] &&
           FocusManager.GetFocusedElement(XamlRoot) is Button b && (!cursorActive || cursorTarget==b) &&
           (Tab==OutputPage && ProfileRows.Children.Contains(b) ||
            Map is {Detail:false} list && list.Direction.SelectedIndex==0 && list.Rows.Contains(b)))squareTap=b;
        StartCursor();
        freeCursor=true;
        cursorTarget=null;
        RefreshCursor();
    }
    internal void CancelFreeCursor(){
        if(!freeCursor)return;
        EndCursor();
        RefreshRing();
    }
    void ActivateAtCursor(){
        squareTap=null;
        foreach(var c in PadControls(PadScope)){
            if(!CursorBounds(c,out var box) || !box.Contains(cursorPoint))continue;
            if(c is Slider or ComboBox)EndCursor();
            if(c.Focus(FocusState.Programmatic))Activate(c);
            return;
        }
    }
    void EndCursor(){
        freeCursor=false;
        squareTap=null;
        cursorActive=false;
        cursorTarget=null;
        sampleTime=0;
        stickDirection=-1;
    }

    internal void PadStick(int x,int y,long now){
        if(DragStick(x,y,now))return;
        if(!PadInput.Deflected(x,y)){
            sampleTime=0;stickDirection=-1;
            return;
        }
        if(XamlRoot==null || TestingAxes || app.Busy || editingLine!=null || Map?.Listening==true ||
            Root.ActualWidth<32 || Root.ActualHeight<32)return;
        ClearPlanHover();
        // Treat the two inline commands as a menu, not as a hidden cursor
        // still moving underneath the buttons.
        if(adjusting!=null || LineCommandFocused ||
            VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).Any(p=>p.IsOpen && p.IsLightDismissEnabled)){
            EndCursorIfActive();
            if(Math.Max(Math.Abs(x),Math.Abs(y))<65){stickDirection=-1;return;}
            int key=Math.Abs(x)>Math.Abs(y)?(x<0?6:7):(y<0?4:5);
            if(stickDirection!=key || now>=repeatAt){
                repeatAt=now+(stickDirection==key?105:380);
                stickDirection=key;
                PadPress(key);
            }
            return;
        }
        StartCursor();
        if(freeCursor)squareTap=null;
        double dt=sampleTime==0?8:Math.Clamp(now-sampleTime,0,32);
        sampleTime=now;
        double magnitude=Math.Sqrt(x*x+y*y);
        double speed=Math.Pow(Math.Min(1,(magnitude-24)/103),1.55)*.96;
        double step=dt*speed/magnitude;
        if(cursorTarget!=null && cursorTarget is not (PlanCallout or AppLabel) && CursorBounds(cursorTarget,out var box)){
            // Only resist crossing the rim. The hidden contact point must be
            // able to travel the full width of long buttons and sliders.
            double gap=Gap(cursorPoint,box);
            if(Gap(new(cursorPoint.X+x*step,cursorPoint.Y+y*step),box)>gap)
                step*=.46;
        }
        cursorPoint=new(Math.Clamp(cursorPoint.X+x*step,15,Root.ActualWidth-15),
            Math.Clamp(cursorPoint.Y+y*step,15,Root.ActualHeight-15));
        ScrollAtEdge(y,dt);
        RefreshCursor();
    }

    void EndCursorIfActive(){
        if(cursorActive){EndCursor();RefreshRing();}
    }

    long scrollTime;
    double scrollGoal;
    ScrollViewer? scrollPane,lastStickPane;
    internal void PadScroll(int y,long now){
        if(Math.Abs(y)<=PadInput.ScrollDeadZone || XamlRoot==null || app.Busy || TestingAxes ||
           adjusting!=null || Map?.Listening==true || PadDialog!=null ||
           VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).Any(p=>p.IsOpen && p.IsLightDismissEnabled)){
            scrollPane=null;
            return;
        }
        bool Available(ScrollViewer? pane){
            if(pane==null || !pane.IsLoaded || pane.ScrollableHeight<=0 || pane.ActualHeight<1)return false;
            for(DependencyObject? item=pane;item!=null;item=VisualTreeHelper.GetParent(item))
                if(item is UIElement u && u.Visibility!=Visibility.Visible)return false;
            return true;
        }
        var main=editor?(Tab==OverviewPage?HomeScroll:Tab==JournalPage && Journal!=null?Journal.Viewport:Scroll):QuickScroll;
        var pane=Map?.Card is {} floating?floating.View:QuickSchemeOpen?(Available(ShadeScroll)?ShadeScroll:null):Available(main)?main:Available(DeviceScroll)?DeviceScroll:null;
        if(pane==null)return;
        if(freeCursor)squareTap=null;
        // Accumulate subpixel steps even while the compositor still reports the old offset.
        bool fresh=pane!=scrollPane || now-scrollTime>64;
        double dt=fresh?8:Math.Clamp(now-scrollTime,0,32);
        if(fresh)scrollGoal=pane.VerticalOffset;
        scrollTime=now;
        lastStickPane=scrollPane=pane;
        double amount=Math.Min(1,(Math.Abs(y)-PadInput.ScrollDeadZone)/(127d-PadInput.ScrollDeadZone));
        double delta=Math.Sign(y)*dt*(.09*amount+.98*amount*amount);
        scrollGoal=Math.Clamp(scrollGoal+delta,0,pane.ScrollableHeight);
        pane.ChangeView(null,scrollGoal,null,true);
    }

    void ScrollAtEdge(int y,double dt){
        if(Math.Abs(y)<50)return;
        foreach(var pane in Map?.Card is {} floating?new[]{floating.View}:QuickSchemeOpen?new[]{ShadeScroll}:new[]{Scroll,DeviceScroll,QuickScroll,HomeScroll}){
            if(pane==null || pane.ScrollableHeight<=0 || !pane.IsLoaded || pane.ActualHeight<1 || pane.Visibility!=Visibility.Visible)continue;
            var view=BoundsOf(pane);
            if(cursorPoint.X<view.Left || cursorPoint.X>view.Right)continue;
            double edge=y>0?view.Bottom-cursorPoint.Y:cursorPoint.Y-view.Top;
            if(edge< -24 || edge>30)continue;
            double target=Math.Clamp(pane.VerticalOffset+dt*y*.005,0,pane.ScrollableHeight);
            if(target!=pane.VerticalOffset)pane.ChangeView(null,target,null,true);
            break;
        }
    }

    static double Gap(Point p,Rect box){
        double x=Math.Max(0,Math.Max(box.Left-p.X,p.X-box.Right));
        double y=Math.Max(0,Math.Max(box.Top-p.Y,p.Y-box.Bottom));
        return Math.Sqrt(x*x+y*y);
    }

    bool CursorBounds(Control c,out Rect box){
        box=default;
        if(!c.IsLoaded || !c.IsEnabled || !c.IsTabStop || c.ActualWidth<1 || c.ActualHeight<1)return false;
        if(QuickSchemeOpen && (QuickSchemeShade==null || !PadControls(QuickSchemeShade).Contains(c)))return false;
        for(DependencyObject? item=c;item!=null && item!=Root;item=VisualTreeHelper.GetParent(item))
            if(item is UIElement u && (u.Visibility!=Visibility.Visible || !u.IsHitTestVisible))return false;
        box=BoundsOf(c);
        if(ContainerOf(c) is {} pane)box.Intersect(BoundsOf(pane));
        box.Intersect(new(0,0,Root.ActualWidth,Root.ActualHeight));
        return box.Width>=6 && box.Height>=6;
    }

    static double ReleaseDistance(Control target)=>target is PlanCallout or AppLabel?7:ReleaseGap;
    void RefreshCursor(){
        if(!cursorActive)return;
        Rect bounds=default;
        // Labels have no moving outline to show progress along the text.
        // Shorten the invisible travel and release as soon as the stick clears it.
        if(!freeCursor && (cursorTarget==null || !CursorBounds(cursorTarget,out bounds) || Gap(cursorPoint,bounds)>ReleaseDistance(cursorTarget))){
            cursorTarget=null;
            double nearest=10;
            foreach(var c in PadControls(PadScope)){
                if(!CursorBounds(c,out var box))continue;
                double gap=Gap(cursorPoint,box);
                if(gap>=nearest || c is PlanCallout or AppLabel && gap>=5)continue;
                nearest=gap;cursorTarget=c;bounds=box;
                if(gap==0)break;
            }
            if(cursorTarget!=null)SetRingOwner(cursorTarget);
            if(cursorTarget is {} target && !ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot),target) &&
               !target.Focus(FocusState.Programmatic))cursorTarget=null;
        }
        if(LightInsteadOfRing(cursorTarget))return;
        if(cursorTarget!=null){
            RingStyle(false);
            double radius=FitFocus(cursorTarget,ref bounds);
            MoveOutline(bounds,radius);
        }else{
            SetRingOwner(FocusManager.GetFocusedElement(XamlRoot) as Control);
            RingStyle(true);
            var circle=new Rect(cursorPoint.X-CursorRadius,cursorPoint.Y-CursorRadius,2*CursorRadius,2*CursorRadius);
            // A detaching outline shrinks once. Subsequent samples move the
            // destination without restarting that transition every frame.
            if(radiusTarget!=CursorRadius || ringTarget.Width!=circle.Width || PadRing.Visibility!=Visibility.Visible || !movingRing && outlineAmount!=outlineGoal)
                MoveOutline(circle,CursorRadius);
            else{
                ringTarget=circle;
                if(!movingRing)DrawRing(circle,CursorRadius);
            }
        }
    }
}
