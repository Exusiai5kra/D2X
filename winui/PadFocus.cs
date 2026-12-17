using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace ControllerHelper;

public sealed partial class Dashboard
{
    internal bool UsingPad {get;private set;}
    Slider? adjusting;
    double originalValue;
    Point? lastPointer;

    Control? ringOwner;
    void SetRingOwner(Control? next){
        if(ringOwner==next)return;
        if(ringOwner!=null)ringOwner.UseSystemFocusVisuals=true;
        ringOwner=next is {UseSystemFocusVisuals:true} && !access.HighContrast?next:null;
        if(ringOwner!=null)ringOwner.UseSystemFocusVisuals=false;
    }
    void ConnectPadFeedback(){
        Root.AddHandler(PointerPressedEvent,new PointerEventHandler((_,_)=>ExitPad()),true);
        Root.AddHandler(PointerWheelChangedEvent,new PointerEventHandler((_,_)=>ExitPad()),true);
        Root.AddHandler(KeyDownEvent,new KeyEventHandler((_,_)=>ExitPad()),true);
        Root.AddHandler(PointerMovedEvent,new PointerEventHandler((_,e)=>{
            var now=e.GetCurrentPoint(Root).Position;
            if(lastPointer is {} old && (Math.Abs(old.X-now.X)>1 || Math.Abs(old.Y-now.Y)>1))ExitPad();
            lastPointer=now;
        }),true);
        Unloaded+=(_,_)=>ExitPad();
        Root.GotFocus+=(_,_)=>RefreshRing();
        Root.SizeChanged+=(_,_)=>RefreshRing();
        foreach(var pane in new[]{Scroll,QuickScroll,DeviceScroll,RailScroll})pane.ViewChanged+=(_,_)=>{
            if(UsingPad){RefreshRing();QueueRingRefresh();}
        };
    }
    internal void UsePad(){
        if(UsingPad)return;
        UsingPad=true;lastPointer=null;RefreshRing();
    }
    internal void ExitPad(){
        if(!UsingPad)return;
        EndCursor();
        UsingPad=false;adjusting=null;HideRing();
        if(pendingRing){CompositionTarget.Rendering-=AfterScroll;pendingRing=false;}
    }
    internal void FocusItem(Control item){
        if(cursorActive && item!=cursorTarget)EndCursor();
        if(UsingPad)SetRingOwner(item);
        if(!item.Focus(UsingPad?FocusState.Programmatic:FocusState.Keyboard)){RefreshRing();return;}
        if(UsingPad && ContainerOf(item) is {} pane && (pane==Scroll || pane==DeviceScroll || pane==QuickScroll)){
            var view=BoundsOf(pane);
            var r=InViewport(item,pane,view);
            double delta=r.Top<view.Top+6?r.Top-view.Top-6:r.Bottom>view.Bottom-6?r.Bottom-view.Bottom+6:0;
            if(delta!=0)pane.ChangeView(null,Math.Clamp(pane.VerticalOffset+delta,0,pane.ScrollableHeight),null,true);
        }else item.StartBringIntoView(new BringIntoViewOptions{AnimationDesired=false});
        RefreshRing();
        QueueRingRefresh();
    }
    bool pendingRing;
    void QueueRingRefresh(){
        if(!UsingPad || pendingRing)return;
        // ViewChanged can precede the compositor applying the scroll offset.
        pendingRing=true;
        CompositionTarget.Rendering+=AfterScroll;
    }
    void AfterScroll(object? sender,object args){
        CompositionTarget.Rendering-=AfterScroll;
        pendingRing=false;
        RefreshRing();
    }
    Rect BoundsOf(FrameworkElement item)=>item.TransformToVisual(Root).TransformBounds(new(0,0,item.ActualWidth,item.ActualHeight));
    // WinUI may still report the old visual transform while it commits a scroll.
    // Controls in our three scrollers are laid out in an unzoomed StackPanel.
    static Rect InViewport(FrameworkElement item,ScrollViewer pane,Rect view){
        var content=(FrameworkElement)pane.Content;
        var r=item.TransformToVisual(content).TransformBounds(new(0,0,item.ActualWidth,item.ActualHeight));
        return new(view.X+content.Margin.Left+r.X-pane.HorizontalOffset,
            view.Y+content.Margin.Top+r.Y-pane.VerticalOffset,r.Width,r.Height);
    }
    static ScrollViewer? ContainerOf(DependencyObject item){
        for(var parent=VisualTreeHelper.GetParent(item);parent!=null;parent=VisualTreeHelper.GetParent(parent))
            if(parent is ScrollViewer pane)return pane;
        return null;
    }
    Rect drawnRing,ringStart,ringTarget;
    long ringTime;
    bool movingRing;
    void StopRing(){
        if(!movingRing)return;
        CompositionTarget.Rendering-=AnimateRing;
        movingRing=false;
    }
    void HideRing(){
        SetRingOwner(null);
        StopRing();
        PadRing.Visibility=RingHalo.Visibility=Visibility.Collapsed;
    }
    double radiusStart=8,radiusTarget=8;
    void DrawRing(Rect r,double radius){
        RingHalo.Visibility=access.HighContrast?Visibility.Collapsed:Visibility.Visible;
        if(RingHalo.Visibility==Visibility.Visible){
            if(PadRing.CornerRadius.TopLeft!=radius || RingHalo.Width!=r.Width || RingHalo.Height!=r.Height ||
                ((Border)RingHalo.Children[0]).BorderBrush!=PadRing.BorderBrush){
                foreach(Border band in RingHalo.Children){
                    band.BorderBrush=PadRing.BorderBrush;
                    band.CornerRadius=new(radius+band.BorderThickness.Left);
                }
                RingHalo.Width=r.Width;RingHalo.Height=r.Height;
            }
            Canvas.SetLeft(RingHalo,r.X);Canvas.SetTop(RingHalo,r.Y);
        }
        PadRing.CornerRadius=new(radius);
        ((Border)PadRing.Child).CornerRadius=new(Math.Max(0,radius-3));
        drawnRing=r;
        Canvas.SetLeft(PadRing,r.X);Canvas.SetTop(PadRing,r.Y);
        PadRing.Width=r.Width;PadRing.Height=r.Height;
    }
    void AnimateRing(object? sender,object args){
        double t=System.Diagnostics.Stopwatch.GetElapsedTime(ringTime).TotalMilliseconds/145;
        if(t>=1){DrawRing(ringTarget,radiusTarget);StopRing();return;}
        double ease=1-(1-t)*(1-t)*(1-t);
        double Lerp(double a,double b)=>a+(b-a)*ease;
        DrawRing(new(Lerp(ringStart.X,ringTarget.X),Lerp(ringStart.Y,ringTarget.Y),
            Lerp(ringStart.Width,ringTarget.Width),Lerp(ringStart.Height,ringTarget.Height)),Lerp(radiusStart,radiusTarget));
    }
    void RefreshRing(){
        if(!UsingPad || XamlRoot==null)return;
        if(cursorActive && !app.Busy && Map?.Listening!=true){RefreshCursor();return;}
        if(app.Busy || Map?.Listening==true || FocusManager.GetFocusedElement(XamlRoot) is not Control {IsLoaded:true} c ||
           c.ActualWidth<1 || c.ActualHeight<1 || !PadControls(Root).Contains(c)){HideRing();return;}
        var r=BoundsOf(c);
        if(ContainerOf(c) is {} parent){
            var view=BoundsOf(parent);
            if(parent==Scroll || parent==QuickScroll || parent==DeviceScroll){
                r=InViewport(c,parent,view);
                // During a focus-driven scroll keep the outline headed toward
                // the nearest visible edge until ViewChanged supplies the offset.
                if(r.Height<=view.Height)r.Y=Math.Clamp(r.Y,view.Top,view.Bottom-r.Height);
            }
            r.Intersect(view);
        }
        if(r.Width<1 || r.Height<1){HideRing();return;}
        SetRingOwner(c);
        PadRing.BorderThickness=new(adjusting==c?4:3);
        var target=new Rect(r.Left-3,r.Top-3,r.Width+6,r.Height+6);
        MoveOutline(target,8);
    }
    void MoveOutline(Rect target,double radius){
        if(PadRing.Visibility!=Visibility.Visible || !UiSettings.AnimationsEnabled || access.HighContrast){
            StopRing();
            DrawRing(ringTarget=target,radiusTarget=radius);
            PadRing.Visibility=Visibility.Visible;
            return;
        }
        if(ringTarget.Equals(target) && radiusTarget==radius)return;
        radiusStart=PadRing.CornerRadius.TopLeft;
        radiusTarget=radius;
        // Changing focus is synchronous. Retarget just the outline from the
        // last rendered frame so rapid repeats never queue or snap backwards.
        ringStart=drawnRing;
        ringTarget=target;
        ringTime=System.Diagnostics.Stopwatch.GetTimestamp();
        if(movingRing)return;
        movingRing=true;
        CompositionTarget.Rendering+=AnimateRing;
    }

    // Compare the facing edges. A wide row should lead to the next row,
    // while a tile should favour the neighbour in its own column.
    static double Distance(Rect a,Rect b,int direction){
        bool vertical=direction is 4 or 5;
        double along=direction switch{4=>a.Top-b.Bottom,5=>b.Top-a.Bottom,6=>a.Left-b.Right,_=>b.Left-a.Right};
        if(along < -3)return double.PositiveInfinity;
        double side=vertical?Math.Max(a.Left-b.Right,b.Left-a.Right):Math.Max(a.Top-b.Bottom,b.Top-a.Bottom);
        double offset=vertical?Math.Abs(a.Left+a.Right-b.Left-b.Right)/2:Math.Abs(a.Top+a.Bottom-b.Top-b.Bottom)/2;
        return Math.Max(0,along)+(side>0?36+side*2:0)+offset*.18;
    }
    // General is one column of rows. The right-aligned switches are far
    // from the first tab, so use row order even when the next row is offscreen.
    bool MoveGeneral(Control from,int direction){
        if(!editor || Tab!=7 || direction is not (4 or 5))return false;
        var rows=PadControls(Page).Where(c=>c.IsLoaded && c.ActualHeight>0).ToList();
        if(rows.Count==0)return false;
        int index=rows.IndexOf(from);
        if(index>=0){
            int next=index+(direction==4?-1:1);
            if(next<0)FocusItem(SettingsTabs.SelectedItem);
            else if(next<rows.Count)FocusItem(rows[next]);
            return true;
        }
        if(direction==5 && from is SelectorBarItem){FocusItem(rows[0]);return true;}
        if(direction==4 && PadControls(FooterRow).Contains(from)){FocusItem(rows[^1]);return true;}
        return false;
    }
    static double Overlap(Rect a,Rect b,bool vertical)=>vertical?
        Math.Min(a.Right,b.Right)-Math.Max(a.Left,b.Left):
        Math.Min(a.Bottom,b.Bottom)-Math.Max(a.Top,b.Top);

    // Scroll content owns its own navigation, even when the next row lies
    // outside the viewport. Crossing a gutter requires a visible aligned target.
    DependencyObject Region(Control item){
        if(item is SelectorBarItem)return SettingsTabs;
        for(DependencyObject? p=item;p!=null;p=VisualTreeHelper.GetParent(p)){
            if(p==Rail)return Rail;
            if(p==Scroll || p==DeviceScroll || p==QuickScroll ||
                p==FooterRow || p==CaptionRow || p==Editor || p==QuickEditor)return p;
        }
        return Root;
    }
    void MovePad(Control from,int direction){
        if(MoveGeneral(from,direction))return;
        if(editor && Tab==OverviewPage){
            if(from==Customize && direction==5){FocusHome();return;}
            if(LiveCard.Visibility==Visibility.Visible && SchemeCard.Visibility==Visibility.Visible &&
                Grid.GetRow(SchemeCard)==Grid.GetRow(LiveCard)+1){
                if(from==OverviewMode && direction==5){FocusItem(OverviewAuto);return;}
                if(from==OverviewAuto && direction==4){FocusItem(OverviewMode);return;}
            }
            if(from==OverviewAuto && direction==5 && AxisHost.Visibility==Visibility.Visible &&
                Grid.GetRow(AxisHost)==Grid.GetRow(SchemeCard)+1 && TestShortcut.IsEnabled){
                FocusItem(TestShortcut);return;
            }
            if(direction==4 && from==FirstCardControl()){FocusItem(Customize);return;}
        }
        if(editor && Region(from)==Rail && direction==7){FocusHome();return;}
        var origin=BoundsOf(from);
        var region=Region(from);
        bool vertical=direction is 4 or 5;
        bool detail=Map?.Detail==true && (region==QuickScroll || region==Scroll || from==MapBack);
        bool grid=detail && Map!.Choosing && from is Button tile && Map.Options.Contains(tile);
        Control? local=null,across=null;
        double localScore=double.PositiveInfinity,acrossScore=double.PositiveInfinity;
        foreach(var candidate in PadControls(Root)){
            if(candidate==from || !candidate.IsLoaded || candidate.ActualWidth<=0 || candidate.ActualHeight<=0)continue;
            if(detail && candidate!=Map!.BackButton && (candidate is not Button b ||
                !Map.Options.Contains(b) && !Map.Actions.Contains(b)))continue;
            if(grid && candidate==Map!.BackButton)continue;
            var other=Region(candidate);
            var rect=BoundsOf(candidate);
            bool same=region==other;
            if(!same){
                if(from is SelectorBarItem && !vertical)continue;
                if(other is ScrollViewer viewport){
                    rect.Intersect(BoundsOf(viewport));
                    if(rect.Width<1 || rect.Height<1)continue;
                }
                if(vertical && (region==DeviceScroll && other==Scroll ||
                    region==Scroll && other==DeviceScroll))continue;
            }
            double overlap=Overlap(origin,rect,vertical);
            // Do not wrap to a different row or jump diagonally out of a grid.
            if(overlap<1 && (!vertical || grid || !same))continue;
            double score=Distance(origin,rect,direction);
            if(same){
                if(score<localScore){localScore=score;local=candidate;}
            }else{
                double edge=vertical?Math.Min(origin.Width,rect.Width):Math.Min(origin.Height,rect.Height);
                if(overlap<edge*.5)continue;
                if(score<acrossScore){acrossScore=score;across=candidate;}
            }
        }
        if(local!=null){FocusItem(local);return;}
        if(!detail && region==Scroll && direction==4){
            FocusItem(preferences?SettingsTabs.SelectedItem:SectionLink(SchemePage));
            return;
        }
        if(editor && direction==6 && !detail && (region==Scroll || region==DeviceScroll)){FocusItem(SectionLink(SchemePage));return;}
        if(across!=null)FocusItem(across);
    }
    void BeginAdjust(Slider item){
        adjusting=item;
        originalValue=item.Value;
        RefreshRing();
    }
    bool Adjust(int key){
        var item=adjusting;
        if(item==null || !ReferenceEquals(item,FocusManager.GetFocusedElement(XamlRoot)) || !item.IsLoaded){
            adjusting=null;return false;
        }
        if(key is >=4 and <=7){
            int step=key is 4 or 6?-1:1;
            item.Value=Math.Clamp(item.Value+step*Math.Max(1,item.StepFrequency),item.Minimum,item.Maximum);
            return true;
        }
        if(key==2)item.Value=originalValue;
        adjusting=null;RefreshRing();
        return key is 1 or 2;
    }
}
