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
    internal bool UsingPad {get;private set;}
    Slider? adjusting;
    double originalValue;

    Control? ringOwner;
    void SetRingOwner(Control? next){
        if(ringOwner==next)return;
        if(ringOwner!=null && ringOwner is not Microsoft.UI.Xaml.Controls.Primitives.ButtonBase)
            ringOwner.UseSystemFocusVisuals=true;
        ringOwner=next is {UseSystemFocusVisuals:true} && !access.HighContrast?next:null;
        if(ringOwner!=null)ringOwner.UseSystemFocusVisuals=false;
    }
    Grid PadScope=>Map?.Card is {} floating?floating:QuickSchemeOpen?QuickSchemeShade:PanelLayers;
    bool IsPageScroller(ScrollViewer pane)=>pane==Map?.Card?.View || pane==HomeScroll || pane==Scroll || pane==DeviceScroll || pane==QuickScroll || pane==ShadeScroll;
    bool InView(Control control,ScrollViewer pane){
        var view=BoundsOf(pane);
        var rect=InViewport(control,pane,view);
        return rect.Bottom<=view.Bottom+1 && rect.Top>=view.Top-1;
    }
    void TrackScrolledFocus(ScrollViewer pane){
        if(!UsingPad || cursorActive || app.Busy || adjusting!=null || XamlRoot==null ||
            Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(XamlRoot) is not Control current ||
            ContainerOf(current)!=pane || InView(current,pane))return;
        var view=BoundsOf(pane);
        var origin=InViewport(current,pane,view);
        var next=PadControls(pane).Where(item=>item.IsLoaded && item.ActualHeight>0 &&
            ContainerOf(item)==pane && InView(item,pane))
            .OrderBy(item=>{
                var r=InViewport(item,pane,view);
                return Math.Abs(r.Y-origin.Y)+.1*Math.Abs(r.X-origin.X);
            }).FirstOrDefault();
        if(next!=null)next.Focus(FocusState.Programmatic);
    }
    void ConnectPadFeedback(){
        PanelLayers.AddHandler(PointerPressedEvent,new PointerEventHandler((_,_)=>app.UsePointer(this)),true);
        PanelLayers.AddHandler(PointerWheelChangedEvent,new PointerEventHandler((_,_)=>app.UsePointer(this)),true);
        PanelLayers.AddHandler(KeyDownEvent,new KeyEventHandler((_,_)=>app.UsePointer(this)),true);
        // Games can warp the pointer every frame. Only explicit mouse or
        // keyboard actions take control back from the gamepad.
        Unloaded+=(_,_)=>ExitPad();
        ControlMetrics.FocusWithin(PanelLayers);
        PanelLayers.GotFocus+=(_,_)=>RefreshRing();
        Root.SizeChanged+=(_,_)=>RefreshRing();
        foreach(var pane in new[]{Scroll,QuickScroll,DeviceScroll,HomeScroll,ShadeScroll})if(pane!=null)pane.ViewChanged+=(_,e)=>{
            if(UsingPad){
                if(!e.IsIntermediate && pane==lastStickPane)TrackScrolledFocus(pane);
                RefreshRing();QueueRingRefresh();
            }
        };
    }
    bool restoringFocus;
    Control? settledFocus;
    internal bool RingMoving=>movingRing;
    internal Control? MatchingFocus(Dashboard other,Control? fromOverride=null){
        var from=fromOverride??(XamlRoot!=null?FocusManager.GetFocusedElement(XamlRoot) as Control:null);
        if(from==null)return null;
        if(editor && from==ManageDevice)return other.QuickAuto;
        if(from==AdminRestart)return other.AdminRestart;
        if(from==AdminDismiss)return other.AdminDismiss;
        if(from==Theme)return other.Theme;
        if(from==Preferences)return other.Preferences;
        if(from==MoreActions)return other.MoreActions;
        if(from==(editor?Quick:Full))return other.editor?other.Quick:other.Full;
        if(from==HomeRumble)return other.editor?other.ManageDevice:other.HomeRumble;
        if(from==HomeMic)return other.editor?other.ManageDevice:other.HomeMic.IsEnabled?other.HomeMic:other.HomeRumble;
        if(editor && TryAddRoute is {} add && from==add)return other.Bind;
        if(!editor && from==Bind)return other.TryAddRoute;
        if(!editor && from==QuickAuto)return other.ManageDevice;
        if(from==(editor?SectionLink(OutputPage):QuickSchemeToggle) || editor && from==ToolStandby)
            return other.editor?other.ToolStandby:other.QuickSchemeToggle;
        if(from==(editor?SectionLink(0):QuickMap))return other.editor?other.ToolStandby:other.QuickMap;
        return null;
    }
    internal void RestorePanelFocus(Control? target){
        // Ignore GotFocus from WinUI's automatic fallback while hiding the old layout.
        restoringFocus=true;
        try{
            ExitPad();
            HideRing();
            UsingPad=true;
            if(editor)UpdateToolsBar(true);
            if(target is {IsEnabled:true} && (target.IsLoaded || target.XamlRoot!=null) && PadControls(PanelLayers).Contains(target))FocusItem(target);
            else FocusHome();
            UpdateLayout();
        }finally{restoringFocus=false;}
        // A late SizeChanged can still move the very same control by a few
        // pixels after the native resize. Snap until focus actually changes.
        settledFocus=FocusManager.GetFocusedElement(XamlRoot) as Control;
        RefreshRing();
    }
    internal void UsePad(){
        if(UsingPad)return;
        UsingPad=true;
        if(editor){dockOpen=false;UpdateToolsBar(true);}
        RefreshRing();
    }
    internal void ExitPad(){
        if(!UsingPad)return;
        PadDrag(PadInput.DragCancel);
        EndCursor();
        UsingPad=false;adjusting=null;settledFocus=null;HideRing();
        if(pendingRing){CompositionTarget.Rendering-=AfterScroll;pendingRing=false;}
        if(editor)UpdateToolsBar();
    }
    internal void FocusItem(Control item){
        lastStickPane=null;
        if(UsingPad && QuickSchemeOpen && !PadControls(QuickSchemeShade).Contains(item))item=QuickSchemeCollapse;
        if(editor && Tab==OverviewPage && links.Values.Contains(item) && !ToolsExpanded){
            padTools=true;UpdateToolsBar(true);UpdateLayout();
        }
        if(editor && Tab==OverviewPage && padTools && !links.Values.Contains(item)){
            padTools=false;UpdateToolsBar();
        }
        if(cursorActive && item!=cursorTarget)EndCursor();
        if(UsingPad)SetRingOwner(item);
        if(!item.Focus(FocusState.Programmatic)){RefreshRing();return;}
        if(UsingPad && ContainerOf(item) is {} pane && IsPageScroller(pane)){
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
    internal static ScrollViewer? ContainerOf(DependencyObject item){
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
    Control? lightOwner;
    bool LightInsteadOfRing(Control? next){
        if(lightOwner!=next){

            if(lightOwner is PlanCallout previous)previous.SetPadLight(false);
            if(lightOwner is AppLabel oldApp && cursorActive && !oldApp.Held)oldApp.Light(false);
            if(next is AppLabel newApp && cursorActive)newApp.Light(true);
            if(lightOwner is PageSlider slider)slider.SetPadGlow(false);
            lightOwner=null;
        }
        if(next is PlanCallout plan)plan.SetPadLight(true);
        else if(next is not AppLabel && (next is not PageSlider track || access.HighContrast || !track.SetPadGlow(true,adjusting==track)))return false;
        lightOwner=next;
        StopRing();
        PadRing.Visibility=RingHalo.Visibility=Visibility.Collapsed;
        return true;
    }
    void HideRing(){
        LightInsteadOfRing(null);
        SetRingOwner(null);
        StopRing();
        PadRing.Visibility=RingHalo.Visibility=Visibility.Collapsed;
    }
    double radiusStart=8,radiusTarget=8;
    double outlineAmount,outlineFrom,outlineGoal;
    readonly SolidColorBrush ringFill=new();
    void RingStyle(bool free){
        outlineGoal=free || access.HighContrast?1:0;
    }
    void PaintRing(double amount){
        outlineAmount=amount;
        double edge=access.HighContrast?3:2*amount;
        PadRing.BorderThickness=new(edge);
        ((Border)PadRing.Child).Opacity=amount;
        if(amount<1 && PadRing.BorderBrush is SolidColorBrush brush){
            ringFill.Color=ProtocolVisual.Tint(brush.Color,(byte)Math.Round(255*(1-amount)));
            PadRing.Background=ringFill;
        }else PadRing.Background=null;
        double opacity=adjusting!=null?.29:.19;
        PadRing.Opacity=opacity+(1-opacity)*amount*amount;
        foreach(Border band in RingHalo.Children){
            double spread=-band.Margin.Left;
            band.Background=amount<1?ringFill:null;
            band.BorderThickness=new(spread*amount);
            band.Opacity=.17*Math.Exp(-spread/6)*amount+.06*Math.Exp(-spread/7)*(1-amount);
        }
    }
    void DrawRing(Rect r,double radius){
        RingHalo.Visibility=access.HighContrast?Visibility.Collapsed:Visibility.Visible;
        if(RingHalo.Visibility==Visibility.Visible){
            foreach(Border band in RingHalo.Children){
                band.BorderBrush=PadRing.BorderBrush;
                band.CornerRadius=new(radius-band.Margin.Left);
            }
            RingHalo.Width=r.Width;RingHalo.Height=r.Height;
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
        if(t>=1){PaintRing(outlineGoal);DrawRing(ringTarget,radiusTarget);StopRing();return;}
        double ease=1-(1-t)*(1-t)*(1-t);
        double Lerp(double a,double b)=>a+(b-a)*ease;
        if(outlineFrom!=outlineGoal)PaintRing(Lerp(outlineFrom,outlineGoal));
        DrawRing(new(Lerp(ringStart.X,ringTarget.X),Lerp(ringStart.Y,ringTarget.Y),
            Lerp(ringStart.Width,ringTarget.Width),Lerp(ringStart.Height,ringTarget.Height)),Lerp(radiusStart,radiusTarget));
    }
    // The ToggleSwitch includes a 40px touch target and sometimes a caption.
    // Follow the painted track, not the invisible target or label.
    static double FitFocus(Control c,ref Rect box){
        if(c is ToggleSwitch toggle){
            if(toggle.FindName("SwitchKnobBounds") is FrameworkElement track && track.ActualWidth>0){
                var rect=track.TransformToVisual(c).TransformBounds(new(0,0,track.ActualWidth,track.ActualHeight));
                box=new(box.X+rect.X,box.Y+rect.Y,rect.Width,rect.Height);
            }else{
                double h=Math.Min(20,box.Height);
                box=new(box.X,box.Y+(box.Height-h)/2,Math.Min(40,box.Width),h);
            }
            return box.Height/2;
        }
        return Math.Clamp(c.CornerRadius.TopLeft,0,Math.Min(box.Width,box.Height)/2);
    }
    void RefreshRing(){
        if(restoringFocus || app.Expanding || !UsingPad || XamlRoot==null)return;
        if(cursorActive && !app.Busy && Map?.Listening!=true){RefreshCursor();return;}
        if(app.Busy || Map?.Listening==true || FocusManager.GetFocusedElement(XamlRoot) is not Control {IsLoaded:true} c ||
           c.ActualWidth<1 || c.ActualHeight<1 || !PadControls(PadScope).Contains(c)){HideRing();return;}
        SetRingOwner(c);
        if(LightInsteadOfRing(c))return;
        var r=BoundsOf(c);
        if(ContainerOf(c) is {} parent){
            var view=BoundsOf(parent);
            if(IsPageScroller(parent))r=InViewport(c,parent,view);
            r.Intersect(view);
        }
        if(r.Width<1 || r.Height<1){HideRing();return;}
        if(c!=settledFocus)settledFocus=null;
        RingStyle(false);
        double radius=FitFocus(c,ref r);
        MoveOutline(r,radius);
    }
    bool trackingDock;
    void MoveOutline(Rect target,double radius){
        if(!cursorActive && (SheetMoving || settledFocus!=null || trackingDock) || PadRing.Visibility!=Visibility.Visible || !UiSettings.AnimationsEnabled || access.HighContrast){
            StopRing();
            PaintRing(outlineGoal);
            DrawRing(ringTarget=target,radiusTarget=radius);
            PadRing.Visibility=Visibility.Visible;
            return;
        }
        if(ringTarget.Equals(target) && radiusTarget==radius){
            if(!movingRing)PaintRing(outlineGoal);
            if(outlineAmount==outlineGoal || movingRing)return;
        }
        outlineFrom=outlineAmount;
        if(outlineFrom==outlineGoal)PaintRing(outlineGoal);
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
        if(direction==5 && from.Parent==SettingsTabs){FocusItem(rows[0]);return true;}
        if(direction==4 && PadControls(FooterRow).Contains(from)){FocusItem(rows[^1]);return true;}
        return false;
    }
    static double Overlap(Rect a,Rect b,bool vertical)=>vertical?
        Math.Min(a.Right,b.Right)-Math.Max(a.Left,b.Left):
        Math.Min(a.Bottom,b.Bottom)-Math.Max(a.Top,b.Top);

    // Scroll content owns its own navigation, even when the next row lies
    // outside the viewport. Crossing a gutter requires a visible aligned target.
    DependencyObject Region(Control item){
        if(item==ToolStandby)return DockTools;
        if(item.Parent==SettingsTabs)return SettingsTabs;
        for(DependencyObject? p=item;p!=null;p=VisualTreeHelper.GetParent(p)){
            if(p==Map?.Card?.View || p==DockTools || p==planTools || p==HomeScroll)return p;
            if(p==Scroll || p==DeviceScroll || p==QuickScroll ||
                p==FooterRow || p==CaptionRow || p==Editor || p==QuickEditor)return p;
        }
        return Root;
    }
    void MovePad(Control from,int direction){
        if(HasIsland){
            if(from==AdminRestart || from==AdminDismiss){
                if(direction==5)FocusHome();
                else if(direction==4)FocusItem(editor?MinimizePanel:Pin);
                else FocusItem(direction==6 && adminMode!=null?AdminRestart:AdminDismiss);
                return;
            }
            if(direction==4 && (editor && Tab==OverviewPage && from==ManageDevice || !editor && from==QuickSchemeToggle) ||
               direction==6 && (from==MinimizePanel || from==Pin)){
                FocusItem(adminMode!=null?AdminRestart:AdminDismiss);return;
            }
        }
        if(!editor && QuickSchemeOpen){
            var items=PadControls(QuickSchemeShade).ToArray();
            int pos=Array.IndexOf(items,from);
            if(items.Length>0){
                int step=direction is 4 or 6?-1:1;
                FocusItem(items[Math.Clamp((pos<0?0:pos)+step,0,items.Length-1)]);
            }
            return;
        }
        if(!editor && Map==null){
            if(from==Bind || from==QuickMap){
                if(direction==4)FocusItem(QuickSchemeToggle);
                if(direction==5)FocusItem(HomeRumble);
                if(direction==6)FocusItem(Bind);
                if(direction==7)FocusItem(QuickMap);
                return;
            }
            if(from==HomeRumble || from==HomeMic){
                if(direction==4)FocusItem(from==HomeMic?HomeRumble:Bind);
                if(direction==5)FocusItem(from==HomeRumble && HomeMic.IsEnabled?HomeMic:Theme);
                return;
            }

            if(Region(from)==FooterRow && direction==4){FocusItem(HomeMic.IsEnabled?HomeMic:HomeRumble);return;}
            if(from==QuickSchemeToggle && direction is 4 or 7){FocusItem(Pin);return;}
            if(from==QuickSchemeToggle && direction==5){FocusHome();return;}
            if(from==Pin || from==Hide){
                if(direction==5)FocusItem(QuickSchemeToggle);
                if(direction==6)FocusItem(from==Pin?QuickSchemeToggle:Pin);
                if(direction==7)FocusItem(Hide);
                return;
            }
        }
        if(editor && Tab!=OverviewPage){
            if(direction==4 && (from.Parent==SettingsTabs || from==BackToProfile || from==PreviewKeys)){
                FocusItem(from==BackToProfile?MinimizePanel:BackToProfile);return;
            }
            if(from==BackToProfile && direction==5){FocusHome();return;}
            if(preferences && direction==4 && Region(from)==DockTools){
                FocusItem(PadControls(Page).LastOrDefault()??SettingsTabs.SelectedItem);return;
            }
        }
        if(editor && from==Quick){
            if(direction==6)FocusItem(preferences?Preferences:Tab==OverviewPage?ManageDevice:ToolStandby);
            if(direction==4){if(preferences)FocusHome();else FocusItem(ToolsEntry);}
            return;
        }
        if(editor){
            if(from==MinimizePanel || from==MaximizePanel || from==ClosePanel){
                if(direction==5)FocusHome();
                else if(direction==6 && from!=MinimizePanel)FocusItem(from==ClosePanel?MaximizePanel:MinimizePanel);
                else if(direction==7 && from!=ClosePanel)FocusItem(from==MinimizePanel?MaximizePanel:ClosePanel);
                return;
            }
            if(Region(from)==DockTools || Region(from)==planTools){
                var items=PadControls(Dock).ToArray();
                int index=Array.IndexOf(items,from);
                if(direction==4){
                    if(Tab==OverviewPage)FocusItem(ManageDevice);
                    else FocusHome();
                }else if(direction==5)FocusHome();
                else if(direction is 6 or 7){
                    int next=index+(direction==6?-1:1);
                    if(next>=0 && next<items.Length)FocusItem(items[next]);
                    else if(next==items.Length)FocusItem(Tab==OverviewPage?ManageDevice:Quick);
                }
                return;
            }
        }
        if(MoveGeneral(from,direction))return;
        if(editor && Tab==JournalPage && Journal!=null){
            if(from==PreviewKeys && direction==5){FocusItem((Control)Journal.Commands.Children[0]);return;}
            if(Journal.Commands.Children.Contains(from)){
                if(direction==4 && PreviewKeys.IsEnabled){FocusItem(PreviewKeys);return;}
                if(direction==5){FocusItem(SectionLink(OverviewPage));return;}
            }
        }
        if(editor && Tab==OverviewPage){

            if((from is AppLabel || from==ManageDevice && direction==6) &&
               ProcessSky.Children.OfType<AppLabel>().Any(b=>b.IsTabStop)){
                var apps=ProcessSky.Children.OfType<AppLabel>().Where(b=>b.IsTabStop)
                    .OrderBy(b=>Canvas.GetTop(b)).ThenBy(b=>Canvas.GetLeft(b)).ToList();
                if(from==ManageDevice){FocusItem(apps[^1]);return;}
                if(from is AppLabel label){
                    int i=apps.IndexOf(label)+(direction is 4 or 6?-1:1);
                    if(i<0)FocusItem(ActiveLink);
                    else if(i>=apps.Count)FocusItem(ManageDevice);
                    else FocusItem(apps[i]);
                    return;
                }
            }
            if(from==ManageDevice){
                if(direction==5)FocusItem(ToolsEntry);
                if(direction==4)FocusItem(ActiveLink);
                if(direction==6)FocusItem(ToolsEntry);
                if(direction==7)FocusItem(Quick);
                return;
            }
            if(from is PlanCallout line){
                var others=RouteLinks.Children.OfType<PlanCallout>().Where(b=>b!=line && b.Placed && b.IsEnabled && b.IsTabStop);
                var next=others.Where(b=>direction switch{
                    4=>b.Right==line.Right && b.Target.Y<line.Target.Y,
                    5=>b.Right==line.Right && b.Target.Y>line.Target.Y,
                    6=>line.Right && !b.Right,
                    7=>!line.Right && b.Right,
                    _=>false
                }).MinBy(b=>Math.Abs(b.Target.Y-line.Target.Y));
                if(next!=null){FocusItem(next);return;}
                if(direction==4){FocusItem(MinimizePanel);return;}
                // The last row exits directly to the footer. At an outer edge,
                // offer a nearby floating application, even between aligned rows.
                if(direction==5){FocusItem(ManageDevice);return;}
                var nearby=ProcessSky.Children.OfType<AppLabel>()
                    .Where(b=>b.IsTabStop && b.IsHitTestVisible && b.IsEnabled && b.IsLoaded &&
                        (Canvas.GetLeft(b)+b.ActualWidth/2>VanishingPoint.X)==line.Right)
                    .MinBy(b=>Math.Abs(Canvas.GetTop(b)+b.ActualHeight/2-(Canvas.GetTop(line)+line.ActualHeight/2)));
                FocusItem((Control?)nearby??ManageDevice);
                return;
            }
        }

        var origin=BoundsOf(from);
        var region=Region(from);
        bool vertical=direction is 4 or 5;
        bool detail=Map?.Detail==true;
        bool grid=detail && Map!.Choosing && from is Button tile && Map.Options.Contains(tile);
        Control? local=null,across=null;
        double localScore=double.PositiveInfinity,acrossScore=double.PositiveInfinity;
        foreach(var candidate in PadControls(PadScope)){
            if(candidate==from || !candidate.IsLoaded || candidate.ActualWidth<=0 || candidate.ActualHeight<=0)continue;
            if(detail && candidate!=Map!.BackButton && (candidate is not Button b ||
                !Map.Options.Contains(b) && !Map.Actions.Contains(b)))continue;
            if(grid && candidate==Map!.BackButton)continue;
            var other=Region(candidate);
            var rect=BoundsOf(candidate);
            bool same=region==other;
            if(!same){
                if(from.Parent==SettingsTabs && !vertical)continue;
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
        if(editor && !detail && (region==Scroll || region==DeviceScroll) && direction==4){
            FocusItem(preferences?SettingsTabs.SelectedItem:BackToProfile);
            return;
        }
        if(editor && direction==6 && !detail && (region==Scroll || region==DeviceScroll)){FocusItem(preferences?SettingsTabs.SelectedItem:SectionLink(SelectedTool));return;}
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
