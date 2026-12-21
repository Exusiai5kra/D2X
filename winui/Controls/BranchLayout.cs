using System;
using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace D2X;

public sealed partial class Dashboard
{
    // Keep the icon strip separate from the measured label and its drag capture.
    PlanCallout? commandLine;
    const double CommandSize=24;
    readonly FocusLight revealCommands=new();
    readonly Grid commandStrip=new();
    bool commandsOnLeft;
    readonly FontIcon renameInk=new(),deleteInk=new();
    internal Button RenameLine {get;}=new();
    internal Button DeleteLine {get;}=new();
    int commandRevision,deleteRevision;
    Profile? pendingDelete;
    internal bool DeleteArmed=>pendingDelete!=null;
    PlanCallout? editingLine;
    internal readonly TextBox LineName=new(){
        Height=ControlMetrics.CommandHeight,MinHeight=0,MinWidth=0,Padding=new(12,9,12,7),CornerRadius=new(ControlMetrics.Radius),
        FontSize=15,MaxLength=Profile.MaxNameLength,VerticalContentAlignment=VerticalAlignment.Center,
        AcceptsReturn=false,Visibility=Visibility.Collapsed
    };
    void EditLine(PlanCallout line,Profile profile){
        HideLineCommands();
        StopSignal(line);
        editingLine=line;
        line.CaptionText.Opacity=0;
        LineName.Text=profile.Name;
        if(profile.Name=="" && profile.Title.Length<=Profile.MaxNameLength)LineName.Text=profile.Title;
        LineName.PlaceholderText=profile.DefaultTitle;
        LineName.FontWeight=line.CaptionText.FontWeight;
        LineName.TextAlignment=line.Right?TextAlignment.Right:TextAlignment.Left;
        PositionName(line);
        LineName.Visibility=Visibility.Visible;
        LineName.UpdateLayout();
        LineName.Focus(FocusState.Programmatic);
        LineName.SelectAll();
    }
    void PositionName(PlanCallout line){
        if(editingLine!=line)return;
        double width=Math.Min(RouteLinks.ActualWidth,Math.Max(154,line.ActualWidth+28));
        LineName.Width=width;
        double x=Canvas.GetLeft(line);
        if(line.Right)x+=line.ActualWidth-width+28;
        Canvas.SetLeft(LineName,Math.Clamp(x,0,Math.Max(0,RouteLinks.ActualWidth-width)));
        Canvas.SetTop(LineName,Math.Max(0,Canvas.GetTop(line)+(line.ActualHeight-LineName.Height)/2));
    }
    void FinishName(bool save,bool restoreFocus){
        if(editingLine is not {} line)return;
        editingLine=null;
        line.CaptionText.Opacity=1;
        LineName.Visibility=Visibility.Collapsed;
        if(save && line.Tag is Profile profile && LineName.Text.Trim()!=profile.Title)
            app.RenameProfile(string.Concat(LineName.Text.Where(c=>!char.IsControl(c))),profile);
        if(restoreFocus && line.IsLoaded)FocusItem(line);
    }
    void DisarmDelete(){
        if(pendingDelete==null)return;
        deleteRevision++;
        pendingDelete=null;
        ((FontIcon)DeleteLine.Content).ClearValue(IconElement.ForegroundProperty);
        Describe(DeleteLine,"删除方案");
    }
    PlanCallout? removingLine;
    async System.Threading.Tasks.Task ErasePlan(PlanCallout line,Profile plan){
        var config=app.Config;
        StopSignal(line);
        alignTimer?.Stop();
        removingLine=line;
        try{
            long start=Stopwatch.GetTimestamp();
            while(ProtocolVisual.Motion && Presenting && line.IsLoaded && Tab==OverviewPage && ReferenceEquals(line.Tag,plan)){
                double t=Math.Min(1,Stopwatch.GetElapsedTime(start).TotalMilliseconds/320);
                line.EraseFromCenter(t*t*(3-2*t));
                if(t>=1)break;
                await System.Threading.Tasks.Task.Delay(12);
            }
        }finally{
            removingLine=null;
            line.RestoreBranch();
        }
        if(ReferenceEquals(config,app.Config))DropPlan(plan);
    }
    async void RequestDelete(PlanCallout line,Profile plan){
        if(plan.Global)return;
        if(ReferenceEquals(pendingDelete,plan)){
            HideLineCommands();
            await Guard(()=>ErasePlan(line,plan));
            return;
        }
        pendingDelete=plan;
        int revision=++deleteRevision;
        revealCommands.Stop();PaintCommands(1);
        ((FontIcon)DeleteLine.Content).Foreground=new SolidColorBrush(app.Dark?
            Color.FromArgb(255,255,86,89):Color.FromArgb(255,207,25,40));
        Describe(DeleteLine,"再按一次删除");
        await System.Threading.Tasks.Task.Delay(3200);
        if(revision==deleteRevision)DisarmDelete();
    }
    void InitLineCommands(){
        commandStrip.Background=new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        for(int i=0;i<2;i++)commandStrip.ColumnDefinitions.Add(new(){Width=new GridLength(CommandSize)});
        void Add(Button b,string label,string glyph,bool delete){
            b.Style=(Style)Application.Current.Resources["SubtleButtonStyle"];
            b.Content=new FontIcon{Glyph=glyph,FontSize=12};
            // Button templates clip their content: draw the travelling glyphs
            // above both slots, then return to native hover/disabled rendering.
            var ink=delete?deleteInk:renameInk;
            ink.Glyph=glyph;ink.FontSize=12;
            ink.IsHitTestVisible=false;
            ink.VerticalAlignment=VerticalAlignment.Center;
            ink.Width=CommandSize;
            ink.RenderTransform=new TranslateTransform();
            commandStrip.Children.Add(ink);
            b.Width=b.Height=CommandSize;b.MinWidth=b.MinHeight=0;b.Padding=new(0);
            b.BorderThickness=new(0);b.CornerRadius=new(8);b.UseSystemFocusVisuals=false;
            Describe(b,label);
            b.Click+=(_,_)=>{
                if(commandLine is not {Tag:Profile plan} line || app.Busy)return;
                if(App.GalleryMode){HideLineCommands();GallerySelect?.Invoke(plan);return;}
                if(delete)RequestDelete(line,plan);
                else EditLine(line,plan);
            };
            commandStrip.Children.Insert(0,b);
        }
        Add(RenameLine,"重命名","\uE70F",false);
        Add(DeleteLine,"删除方案","\uE74D",true);
        commandStrip.Visibility=Visibility.Collapsed;
        commandStrip.Unloaded+=(_,_)=>HideLineCommands();
        commandStrip.PointerEntered+=(_,_)=>commandRevision++;
        commandStrip.PointerExited+=(_,_)=>{if(!UsingPad)DisarmDelete();DelayHideCommands();};
        commandStrip.LostFocus+=(_,_)=>DelayHideCommands();
        LineCommands.Children.Add(commandStrip);
        LineCommands.Children.Add(LineName);
        AutomationProperties.SetName(LineName,"方案名称");
        LineName.KeyDown+=(_,e)=>{
            if(e.Key is Windows.System.VirtualKey.Enter or Windows.System.VirtualKey.Escape){
                e.Handled=true;FinishName(e.Key==Windows.System.VirtualKey.Enter,true);
            }
        };
        LineName.LostFocus+=(_,_)=>{
            if(LineName.FocusState==FocusState.Unfocused)FinishName(true,false);
        };
        DeleteLine.LostFocus+=(_,_)=>{
            if(DeleteLine.FocusState==FocusState.Unfocused)DisarmDelete();
        };
        DeleteLine.PointerExited+=(_,_)=>{if(!UsingPad)DisarmDelete();};
        PanelLayers.AddHandler(PointerPressedEvent,new PointerEventHandler((_,e)=>{
            if(pendingDelete==null && editingLine==null)return;
            for(var el=e.OriginalSource as DependencyObject;el!=null;el=VisualTreeHelper.GetParent(el))
                if(el==DeleteLine || el==LineName)return;
            DisarmDelete();
            FinishName(true,false);
        }),true);
    }
    void PositionCommands(PlanCallout line){
        if(commandLine!=line)return;
        double left=Canvas.GetLeft(line);
        // Follow the visible label, not its future slot during a cross-column move.
        commandsOnLeft=left+line.ActualWidth/2>VanishingPoint.X;
        int near=commandsOnLeft?1:0;
        Grid.SetColumn(RenameLine,near);Grid.SetColumn(renameInk,near);
        Grid.SetColumn(DeleteLine,1-near);Grid.SetColumn(deleteInk,1-near);
        double x=commandsOnLeft?left+5-2*CommandSize:left+line.ActualWidth-5;
        Canvas.SetLeft(commandStrip,Math.Clamp(x,0,Math.Max(0,RouteLinks.ActualWidth-2*CommandSize)));
        Canvas.SetTop(commandStrip,Math.Max(0,Canvas.GetTop(line)+(line.ActualHeight-CommandSize)/2));
    }
    internal double RenameReveal=>renameInk.Opacity;
    internal double DeleteReveal=>deleteInk.Opacity;
    internal double DeleteOffset=>((TranslateTransform)deleteInk.RenderTransform).X;
    void PaintCommands(double progress){
        static void Reveal(Button button,FontIcon ink,double t,double travel){
            bool done=t>=1;
            ((FontIcon)button.Content).Opacity=done?1:0;
            ink.Visibility=done?Visibility.Collapsed:Visibility.Visible;
            ink.Opacity=button.IsEnabled?t:t*.4;
            ((TranslateTransform)ink.RenderTransform).X=(t-1)*travel;
        }
        int inward=commandsOnLeft?-1:1;
        Reveal(RenameLine,renameInk,Math.Min(1,progress*1.18),inward*10);
        Reveal(DeleteLine,deleteInk,Math.Max(0,(progress-.14)/.86),inward*(CommandSize-3));
    }
    // A stationary mouse can remain over a different plan indefinitely.
    // Clear only pointer feedback; commands opened with triangle own their focus.
    bool LineCommandFocused=>commandLine!=null &&
        (RenameLine.FocusState!=FocusState.Unfocused || DeleteLine.FocusState!=FocusState.Unfocused);
    void ClearPlanHover(){
        if(!editor || Tab!=OverviewPage)return;
        foreach(PlanCallout line in RouteLinks.Children)
            if(line.PointerHot)line.SetHover(false);
        if(commandLine!=null && !LineCommandFocused)HideLineCommands();
    }
    internal void ShowLineCommands(PlanCallout line,bool pad){
        if(editingLine!=null)return;
        if(!pad && pendingDelete!=null && commandLine!=line)HideLineCommands();
        if(!pad && LineCommandFocused)return;
        if(line.Tag is not Profile plan || grabbed!=null || app.Busy || Tab!=OverviewPage)return;
        commandRevision++;
        bool opening=commandLine!=line;
        if(opening)DisarmDelete();
        commandLine=line;
        DeleteLine.IsEnabled=!plan.Global;
        PositionCommands(line);
        commandStrip.Visibility=Visibility.Visible;
        if(opening){
            revealCommands.Stop();
            renameInk.Foreground=RenameLine.Foreground;
            deleteInk.Foreground=DeleteLine.Foreground;
            PaintCommands(0);
            revealCommands.Fade(0,1,210,PaintCommands,!Presenting);
        }
        if(pad){commandStrip.UpdateLayout();FocusItem(RenameLine);}
    }
    async void DelayHideCommands(){
        int token=++commandRevision;
        await System.Threading.Tasks.Task.Delay(180);
        if(token==commandRevision && RenameLine.FocusState==FocusState.Unfocused && DeleteLine.FocusState==FocusState.Unfocused)
            HideLineCommands();
    }
    void HideLineCommands(){
        DisarmDelete();
        revealCommands.Stop();
        commandRevision++;commandLine=null;commandStrip.Visibility=Visibility.Collapsed;
    }
    // All coordinates are relative to Sky.
    internal sealed partial class PlanCallout : Button
    {
        readonly Dashboard panel;
        readonly TextBlock title=new(){TextTrimming=TextTrimming.CharacterEllipsis,FontSize=15};
        internal readonly Canvas Art=new(){IsHitTestVisible=false};
        readonly Canvas litLayer=new(){IsHitTestVisible=false};
        // Only soft light can travel between physical pixels. Keep glyphs and
        // the crisp .95 / 1.55 stroke out of the animated visual subtree.
        readonly Canvas softLight=new(){IsHitTestVisible=false};
        internal TextBlock CaptionText=>title;
        readonly Polyline grayBase=new(){StrokeLineJoin=PenLineJoin.Round,StrokeEndLineCap=PenLineCap.Round,
            StrokeStartLineCap=PenLineCap.Round,StrokeThickness=.95,Visibility=Visibility.Collapsed,
            Points=new PointCollection{new(),new(),new()}};
        readonly LinearGradientBrush grayDepth=new();
        readonly Ellipse halo=new(){Height=48};
        readonly Polyline[] lines=new Polyline[6];
        double lastSpan,lastUnit,lastGraySpan,lastDrawOpacity=1;
        readonly Storyboard idle=new(){AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever};
        readonly LinearGradientBrush depth=new(),bloom=new();
        Brush? restTitleBrush;
        Color activeTextColor,inactiveTextColor;
        readonly SolidColorBrush signalTitleBrush=new();
        readonly RectangleGeometry litClip=new();
        internal int Slot;
        internal bool Right;
        internal string Key="";
        internal Point Target,Current;
        internal Point? ReleasedAt;
        internal bool Straight;
        internal void StartAlignment(){
            if(!Placed || !panel.CanSlide)return;
            // The visible top-left anchor includes any unfinished drag or nudge.
            var start=new Point(Canvas.GetLeft(this),Canvas.GetTop(this));
            yieldLight.Stop();
            yieldY=yieldTarget=0;
            Lane=0;
            TravelMs=0;
            Straight=true;
            ReleasedAt=start;
        }
        // Keep the chosen lane through retargets, even if the user reverses mid-crossing.
        internal int Lane;
        internal double TravelMs;
        internal Point Tip,Elbow;
        internal double PreferredY;
        internal bool Placed;
        bool running,hovered,floating;
        uint? pointer;
        (string Name,OutputMode? Mode,bool Active,bool Contrast,bool Dark) style;
        internal Color? TextInk=>(title.Foreground as SolidColorBrush)?.Color;
        internal Color LineInk=>depth.GradientStops[0].Color;
        internal Color GlowInk=>bloom.GradientStops[0].Color;
        public PlanCallout(Dashboard parent,int index){
            panel=parent;
            Slot=index;
            Template=(ControlTemplate)Application.Current.Resources["BranchLabelOnly"];
            Padding=new(9,4,9,4);
            UseSystemFocusVisuals=false;
            CornerRadius=new(0);
            BorderThickness=new(0);
            MinWidth=MinHeight=0;
            UseLayoutRounding=true;
            title.UseLayoutRounding=true;
            Content=title;
            ElementCompositionPreview.SetIsTranslationEnabled(softLight,true);
            ManipulationMode=ManipulationModes.None;
            Art.Children.Add(grayBase);
            Art.Children.Add(litLayer);
            litLayer.Children.Add(softLight);
            for(int i=0;i<lines.Length;i++){
                var path=lines[i]=new(){StrokeLineJoin=PenLineJoin.Round,StrokeEndLineCap=PenLineCap.Round,
                    StrokeStartLineCap=PenLineCap.Round,StrokeThickness=24-i*4,Opacity=i==5?1:(.018+i*.018)*.42};
                path.Points=new PointCollection{new(),new(),new()};
                (i==lines.Length-1?litLayer:softLight).Children.Add(path);
            }
            softLight.Children.Add(halo);
            SizeChanged+=(_,e)=>{
                if(!Placed)return;
                // A new name, active weight or a narrower layout can change the
                // right-anchored label width. Ease its leading edge, not the text scale.
                if(e.PreviousSize.Width>0 && Math.Abs(e.NewSize.Width-e.PreviousSize.Width)>1 &&
                   Current.X>panel.VanishingPoint.X && panel.CanSlide && panel.grabbed!=this && ReleasedAt==null){
                    ReleasedAt=new(Canvas.GetLeft(this),Canvas.GetTop(this));
                    panel.StartBranchMotion();
                }
                PositionLabel();
            };
            var duration=TimeSpan.FromSeconds(2.4+.17*index);
            var breathe=new DoubleAnimation{From=.73,To=1,Duration=duration,EasingFunction=new SineEase{EasingMode=EasingMode.EaseInOut}};
            Storyboard.SetTarget(breathe,Art);
            Storyboard.SetTargetProperty(breathe,"Opacity");
            idle.Children.Add(breathe);
            Loaded+=(_,_)=>{
                if(observedRoot!=null)observedRoot.Changed-=OnScaleChanged;
                observedRoot=XamlRoot;
                if(observedRoot!=null)observedRoot.Changed+=OnScaleChanged;
                Animate(panel.Presenting && panel.Tab==OverviewPage);
            };
            Unloaded+=(_,_)=>{
                if(observedRoot!=null)observedRoot.Changed-=OnScaleChanged;
                observedRoot=null;
                yieldLight.Stop();yieldY=yieldTarget=0;
                if(panel.commandLine==this)panel.HideLineCommands();
                if(panel.editingLine==this)panel.FinishName(false,false);
                panel.StopSignal(this);Animate(false);Cancel();
            };
            PointerEntered+=(_,_)=>SetHover(true);
            PointerExited+=(_,_)=>SetHover(false);
            PointerMoved+=(_,_)=>{
                if(!hovered && pointer==null && panel.grabbed==null && !panel.LineCommandFocused)SetHover(true);
            };
            GotFocus+=(_,_)=>{Hold();RefreshHover();};
            LostFocus+=(_,_)=>{Hold();RefreshHover();};
            Click+=(_,_)=>SelectPlan();

        }
        XamlRoot? observedRoot;
        void OnScaleChanged(XamlRoot sender,XamlRootChangedEventArgs args){
            if(Placed)PositionLabel();
        }
        double PixelScale=>XamlRoot?.RasterizationScale is double s and >0?s:1;
        double Snap(double value)=>Math.Round(value*PixelScale)/PixelScale;
        void SyncFloat(){
            bool active=running && style.Active && !style.Contrast && !(hovered || pointer!=null || FocusState!=FocusState.Unfocused);
            if(active==floating)return;
            floating=active;
            var visual=ElementCompositionPreview.GetElementVisual(softLight);
            if(!active){
                visual.StopAnimation("Translation.Y");
                visual.Properties.InsertVector3("Translation",Vector3.Zero);
                return;
            }
            var c=visual.Compositor;
            using var bob=c.CreateScalarKeyFrameAnimation();
            using var ease=c.CreateCubicBezierEasingFunction(new(.37f,0),new(.63f,1));
            bob.Duration=TimeSpan.FromSeconds((2.4+.17*Slot)*2);
            bob.IterationBehavior=AnimationIterationBehavior.Forever;
            bob.InsertKeyFrame(0f,-1.4f);
            bob.InsertKeyFrame(.5f,1.4f,ease);
            bob.InsertKeyFrame(1f,-1.4f,ease);
            visual.StartAnimation("Translation.Y",bob);
        }
        internal void Animate(bool show){
            bool play=show && panel.Presenting && panel.Tab==OverviewPage && IsLoaded && ProtocolVisual.Motion;
            if(!show && padLit)SetPadLight(false);
            if(!show && hovered)SetHover(false,true);
            if(!show){hoverFade.Stop();hoverLayer.Opacity=0;}
            if(play==running)return;
            running=play;
            if(play){idle.Begin();Hold();RefreshHover();}else{idle.Stop();SyncFloat();}
        }
        readonly Canvas hoverLayer=new(){Opacity=0,IsHitTestVisible=false};
        readonly Ellipse hoverHalo=new(){Height=54};
        readonly LinearGradientBrush hoverBrush=new();
        readonly FocusLight hoverFade=new();
        internal bool PointerHot=>hovered;
        internal double HoverLight=>hoverLayer.Opacity;
        internal void SetHover(bool value,bool instant=false){
            hovered=value;
            if(value && IsLoaded)panel.ShowLineCommands(this,false);
            else if(panel.commandLine==this)panel.DelayHideCommands();
            Hold();
            RefreshHover(instant);
        }
        bool padLit;
        internal void SetPadLight(bool value){
            if(padLit==value)return;
            padLit=value;
            Hold();
            RefreshHover();
        }
        bool FocusLit=>padLit || !panel.UsingPad && FocusState==FocusState.Keyboard;
        void RefreshHover(bool instant=false){
            bool show=(hovered || FocusLit) && !style.Contrast && !HasSignal;
            if(show && hoverLayer.Children.Count==0){
                // A WinUI PointCollection can only belong to one Polyline.
                foreach(var (width,strength) in new[]{(22,.018),(15,.026),(10,.04),(6,.055),(3,.085)})
                    hoverLayer.Children.Add(new Polyline{Points=new PointCollection{new(),new(),new()},Stroke=hoverBrush,StrokeThickness=width,
                        StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,Opacity=strength});
                hoverLayer.Children.Add(hoverHalo);
                Art.Children.Insert(0,hoverLayer);
                PositionHover();
                SyncHoverGeometry();
            }
            if(hoverLayer.Children.Count==0)return;
            if(show){
                var color=style.Dark?ProtocolTheme.Mix(LineInk,Microsoft.UI.Colors.White,.24):LineInk;
                hoverBrush.GradientStops.Clear();
                foreach(var (at,a) in new[]{(0d,255),(.68,225),(1d,75)})
                    hoverBrush.GradientStops.Add(new(){Offset=at,Color=ProtocolVisual.Tint(color,(byte)a)});
                var light=new RadialGradientBrush{Center=new(.5,.5),GradientOrigin=new(.5,.5),RadiusX=.5,RadiusY=.5};
                foreach(var (at,a) in new[]{(0d,53),(.5,29),(1d,0)})
                    light.GradientStops.Add(new(){Offset=at,Color=ProtocolVisual.Tint(color,(byte)a)});
                hoverHalo.Fill=light;
            }
            double to=show?(FocusLit?.96:style.Dark?.82:.54):0;
            hoverFade.Fade(hoverLayer.Opacity,to,show?(FocusLit?215:300):175,
                value=>hoverLayer.Opacity=value,instant || !IsLoaded || !panel.Presenting);
        }
        void SyncHoverGeometry(){
            for(int i=0;i<hoverLayer.Children.Count-1;i++){
                var points=((Polyline)hoverLayer.Children[i]).Points;
                points[0]=lines[^1].Points[0];points[1]=Elbow;points[2]=Tip;
            }
        }
        void PositionHover(){
            if(hoverLayer.Children.Count==0)return;
            hoverHalo.Width=halo.Width;
            Canvas.SetLeft(hoverHalo,Canvas.GetLeft(halo));
            Canvas.SetTop(hoverHalo,Canvas.GetTop(halo)-3);
        }
        void Hold(){
            title.TextDecorations=style.Contrast && FocusLit
                ?Windows.UI.Text.TextDecorations.Underline:Windows.UI.Text.TextDecorations.None;
            if(!running){SyncFloat();return;}
            if(hovered || pointer!=null || FocusState!=FocusState.Unfocused)idle.Pause();
            else idle.Resume();
            SyncFloat();
        }
        async void SelectPlan(){
            if(panel.GallerySelect!=null){panel.GallerySelect(Tag as Profile);return;}
            if(panel.app.Busy || panel.grabbed!=null)return;
            if(Tag is Profile p){
                panel.ActivateScheme(p);
            }else if(QuickPath is {} path){
                await panel.Guard(()=>panel.QuickBind(path));
            }else await panel.Guard(()=>panel.Pick(true,this));
        }
        protected override void OnPointerPressed(PointerRoutedEventArgs e){
            var point=e.GetCurrentPoint(panel.RouteLinks);
            if(!point.Properties.IsLeftButtonPressed){base.OnPointerPressed(e);return;}
            e.Handled=true;
            if(panel.app.Busy || panel.grabbed!=null || !CapturePointer(e.Pointer))return;
            pointer=e.Pointer.PointerId;
            Hold();
            panel.BeginBranchDrag(this,point.Position);
        }
        protected override void OnPointerMoved(PointerRoutedEventArgs e){
            if(pointer!=e.Pointer.PointerId){base.OnPointerMoved(e);return;}
            e.Handled=true;
            panel.MoveBranch(e.GetCurrentPoint(panel.RouteLinks).Position);
        }
        protected override void OnPointerReleased(PointerRoutedEventArgs e){
            if(pointer!=e.Pointer.PointerId){base.OnPointerReleased(e);return;}
            e.Handled=true;
            panel.MoveBranch(e.GetCurrentPoint(panel.RouteLinks).Position);
            var local=e.GetCurrentPoint(this).Position;
            var point=e.GetCurrentPoint(panel.PanelLayers).Position;
            var remove=panel.DroppedOutside(this,point);
            bool click=panel.EndBranchDrag(!remove) && new Rect(0,0,ActualWidth,ActualHeight).Contains(local);
            pointer=null;
            ReleasePointerCapture(e.Pointer);
            Hold();
            if(remove && Tag is Profile plan)panel.DropPlan(plan);
            else if(click)SelectPlan();
        }
        protected override void OnPointerCaptureLost(PointerRoutedEventArgs e){
            if(pointer==e.Pointer.PointerId)Cancel();
            base.OnPointerCaptureLost(e);
        }
        protected override void OnPointerCanceled(PointerRoutedEventArgs e){
            if(pointer==e.Pointer.PointerId)Cancel();
            base.OnPointerCanceled(e);
        }
        internal void Cancel(){
            pointer=null;
            if(panel.grabbed==this)panel.EndBranchDrag(false);
            ReleasePointerCaptures();
            Hold();
        }
        internal string? QuickPath {get;private set;}
        internal bool IsNew=>Tag==null && QuickPath==null;
        internal void Bind(Profile? profile,bool active,bool contrast,bool dark,string? quickPath=null,bool mergeActive=false){
            bool sameProfile=ReferenceEquals(Tag,profile) || (Tag is Profile oldP && profile!=null && oldP.LayoutId==profile.LayoutId);
            if(!sameProfile || QuickPath!=quickPath){
                if(panel.grabbed==this)Cancel();
                if(panel.removingLine==this)RestoreBranch();
                if(panel.Signal==this)panel.StopSignal();
                if(panel.commandLine==this)panel.HideLineCommands();
                if(panel.editingLine==this)panel.FinishName(false,false);
                lastSpan=lastGraySpan=-1;
            }
            Tag=profile;
            QuickPath=quickPath;
            bool quick=quickPath!=null;
            Key=quick?"fullscreen":profile==null?"add":ProfileKey(profile);
            string name=profile?.Title??(quick?(mergeActive?"加入当前 ＋ ":"快捷添加 ＋ ")+ApplicationNames.For(quickPath!):"＋ 新建方案");
            var key=(name,profile?.Mode,active,contrast,dark);
            AutomationProperties.SetHelpText(this,quick?key.Item1:"");
            if(style==key)return;
            style=key;
            SyncFloat();
            title.Text=style.Name;
            title.FontWeight=active?Microsoft.UI.Text.FontWeights.Bold:Microsoft.UI.Text.FontWeights.Normal;
            var mode=style.Mode.GetValueOrDefault();
            inactiveTextColor=dark?ProtocolTheme.Rgb(170,170,174):ProtocolTheme.Rgb(108,109,114);
            activeTextColor=ProtocolTheme.Label(mode,dark);
            var text=active?activeTextColor:inactiveTextColor;
            var gray=dark?ProtocolTheme.Rgb(148,148,148):ProtocolTheme.Rgb(137,139,145);
            var line=active?ProtocolVisual.Tone(mode):gray;
            var glow=ProtocolTheme.Glow(line,dark);
            var ink=contrast?Foreground:new SolidColorBrush(text);
            restTitleBrush=ink;
            title.Foreground=ink;
            depth.GradientStops.Clear();
            bloom.GradientStops.Clear();
            grayDepth.GradientStops.Clear();
            foreach(var (at,a) in new[]{(0d,255),(.65,245),(.86,178),(1d,44)}){
                depth.GradientStops.Add(new(){Offset=at,Color=ProtocolVisual.Tint(line,(byte)a)});
                bloom.GradientStops.Add(new(){Offset=at,Color=ProtocolVisual.Tint(glow,(byte)(dark?a:a*.52))});
                grayDepth.GradientStops.Add(new(){Offset=at,Color=ProtocolVisual.Tint(gray,(byte)a)});
            }
            grayBase.Stroke=contrast?ink:grayDepth;
            var light=new RadialGradientBrush{Center=new(.5,.5),GradientOrigin=new(.5,.5),RadiusX=.5,RadiusY=.5};
            light.GradientStops.Add(new(){Offset=0,Color=ProtocolVisual.Tint(glow,dark?(byte)32:(byte)16)});
            light.GradientStops.Add(new(){Offset=.55,Color=ProtocolVisual.Tint(glow,dark?(byte)13:(byte)6)});
            light.GradientStops.Add(new(){Offset=1,Color=ProtocolVisual.Tint(glow,0)});
            halo.Fill=light;
            halo.Visibility=active && !contrast?Visibility.Visible:Visibility.Collapsed;
            foreach(var band in lines){
                band.Visibility=band==lines[^1]?Visibility.Visible:halo.Visibility;
                band.Stroke=contrast?ink:band==lines[^1]?depth:bloom;
            }
            lines[^1].StrokeThickness=active?1.55:.95;
            RefreshHover(true);
            AutomationProperties.SetName(this,style.Name);
            AutomationProperties.SetItemStatus(this,active?"生效中":"");
            if(!quick)AutomationProperties.SetHelpText(this,profile==null?"新建方案":
                ProtocolTheme.OutputFullName(profile.Mode)+" · 悬停或按 △ 管理，拖动调整位置，中键或 L2 就近整理");
        }
        readonly FocusLight yieldLight=new();
        double yieldY,yieldTarget;
        internal Rect RestText{
            get{var r=TextBounds(this);return new(r.X,r.Y-yieldY,r.Width,r.Height);}
        }
        internal void Nudge(double amount){
            if(!Placed || !IsLoaded || Straight)return;
            double limit=Math.Max(0,panel.Sky.ActualHeight-ActualHeight);
            amount=Math.Clamp(amount,-Math.Max(0,Current.Y-32),Math.Max(0,limit-Current.Y+32));
            if(Math.Abs(yieldTarget-amount)<.1 && (amount!=0 || yieldTarget==0))return;
            yieldTarget=amount;
            yieldLight.Stop();
            yieldLight.Fade(yieldY,amount,amount==0?190:95,v=>{yieldY=v;Draw(Current);});
        }
        double Detour(double x,double y){
            if(Lane==0)return y;
            var field=panel.Field();
            double left=x,right=x+ActualWidth;
            double top=y,bottom=y;
            foreach(var face in new[]{field.Input,field.Output}){
                if(face.Radius<=0)continue;
                // Clear the whole face before the leading text edge reaches it.
                double dx=Math.Abs(face.Center.X-Math.Clamp(face.Center.X,left,right));
                double u=Math.Clamp((face.Radius+106-dx)/100,0,1);
                double mix=u*u*(3-2*u);
                top=Math.Min(top,y+(face.Center.Y-face.Radius-ActualHeight-8-y)*mix);
                bottom=Math.Max(bottom,y+(face.Center.Y+face.Radius+8-y)*mix);
            }
            return Math.Clamp(Lane<0?top:bottom,0,Math.Max(0,panel.Sky.ActualHeight-ActualHeight));
        }
        void PositionLabel(){
            double center=panel.VanishingPoint.X;
            double side=Math.Clamp((Current.X-center)/panel.InnerRadius,-1,1);
            double x=Current.X-ActualWidth*.5-side*(ActualWidth*.5-4);
            double y=Current.Y-32+yieldY;
            if(panel.grabbed==this && panel.dragging){
                x=panel.dragLabel.X;y=panel.dragLabel.Y;
            }
            if(ReleasedAt is Point release){
                var pos=Straight || Lane!=0?release:panel.AvoidOrb(this,release,false);
                x=pos.X;y=pos.Y;
            }
            y=Detour(x,y);
            Canvas.SetLeft(this,Snap(x));
            Canvas.SetTop(this,Snap(y));
            panel.PositionCommands(this);
            panel.PositionName(this);
            halo.Width=ActualWidth+42;
            Canvas.SetLeft(halo,x-21);
            Canvas.SetTop(halo,y-10);
            PositionSignalHalo();
            PositionHover();
        }
        internal void Draw(Point pos){
            Placed=true;
            Current=pos;
            var center=panel.VanishingPoint;
            double ElbowRadius(double distance)=>Math.Min(distance*.77,panel.InnerRadius+Math.Clamp(distance*.18,32,70));
            double reach=Math.Abs(Target.X-center.X);
            double room=Math.Max(26,reach-ElbowRadius(reach)+4);
            if(panel.grabbed!=this || !panel.dragging){
                MaxWidth=room;
                title.MaxWidth=room-18;
            }
            PositionLabel();
            // The line follows the drawn label, independently of the pending drop slot.
            if(Lane!=0){
                // The horizontal stroke retracts at the centre; keep its end level
                // with the travelling caption on both sides without flipping its X.
                pos=new(pos.X,Canvas.GetTop(this)+32);
            }else if(yieldY!=0 || ReleasedAt!=null || (panel.grabbed==this && panel.dragging)){
                double middle=Canvas.GetLeft(this)+ActualWidth*.5;
                pos=new(middle+Math.Sign(middle-center.X)*(ActualWidth*.5-4),Canvas.GetTop(this)+32);
            }
            double sign=pos.X<center.X?-1:1;
            double outer=Math.Abs(pos.X-center.X);
            double elbow=ElbowRadius(outer);
            Elbow=new(center.X+sign*elbow,pos.Y);
            double dy=pos.Y-center.Y;
            double factor=panel.InnerRadius/Math.Max(1,Math.Sqrt(elbow*elbow+dy*dy));
            Tip=new(center.X+sign*elbow*factor,center.Y+dy*factor);
            hoverBrush.StartPoint=grayDepth.StartPoint=bloom.StartPoint=depth.StartPoint=new(sign<0?0:1,.5);
            hoverBrush.EndPoint=grayDepth.EndPoint=bloom.EndPoint=depth.EndPoint=new(sign<0?1:0,.5);
            // Retract into the icon before extending out on the opposite side.
            bool overCenter=panel.grabbed==this && panel.dragging &&
                Math.Abs(panel.pressLabel.X+panel.lastSample.X-panel.pressOrigin.X+ActualWidth*.5-center.X)<panel.InnerRadius;
            double opacity=overCenter?0:Math.Clamp((outer-panel.InnerRadius-25)/44,0,1);
            lastDrawOpacity=opacity;
            Art.Visibility=opacity<=0?Visibility.Collapsed:Visibility.Visible;
            if(opacity<=0){if(panel.Signal==this)TraceSignal(pos);return;}
            for(int i=0;i<lines.Length;i++){
                var band=lines[i];
                if(band.Visibility!=Visibility.Visible)continue;
                band.Opacity=opacity*(i==5?1:(.018+i*.018)*.42);
                var points=band.Points;
                points[0]=pos;points[1]=Elbow;points[2]=Tip;
            }
            SyncHoverGeometry();
            double unit=lines[^1].StrokeThickness;
            double span=Math.Max(1,outer-elbow-21);
            // WinUI can drop the rendered stroke when its live dash array is mutated.
            if(Math.Abs(span-lastSpan)>.5 || Math.Abs(unit-lastUnit)>.001 || lines[^1].StrokeDashArray==null){
                lines[^1].StrokeDashArray=QuickPath!=null?new DoubleCollection{4,5}:new DoubleCollection{span/unit,4/unit,5/unit,4/unit,500/unit,1};
                lastSpan=span;lastUnit=unit;
            }
            SyncGrayStroke(pos,span,opacity);
            if(panel.Signal==this)TraceSignal(pos);
        }
        void SyncGrayStroke(Point pos,double span,double opacity){
            var points=grayBase.Points;
            points[0]=pos;points[1]=Elbow;points[2]=Tip;
            if(panel.Signal==this && panel.convertDash)return;
            grayBase.Opacity=opacity;
            const double grayUnit=.95;
            if(Math.Abs(span-lastGraySpan)>.5 || grayBase.StrokeDashArray==null){
                grayBase.StrokeDashArray=new DoubleCollection{span/grayUnit,4/grayUnit,5/grayUnit,4/grayUnit,500/grayUnit,1};
                lastGraySpan=span;
            }
        }
    }

    internal Point VanishingPoint=>new(RouteLinks.ActualWidth/2,Sky.ActualHeight/2);
    double InnerRadius=>OrbBox.Height*.47;
    PlanCallout? grabbed;
    Point pressOrigin,pressLabel,dragLabel;
    bool dragging,settling;
    long branchFrame,lastMotion;
    Point lastSample,velocity;
    bool dragRight;
    Microsoft.UI.Dispatching.DispatcherQueueTimer? alignTimer;
    internal bool AlignmentPending=>alignTimer?.IsRunning==true;
    void ScheduleAlignment(){
        if(alignTimer==null){
            alignTimer=DispatcherQueue.CreateTimer();
            alignTimer.Interval=TimeSpan.FromMilliseconds(3500);
            alignTimer.IsRepeating=false;
            alignTimer.Tick+=(_,_)=>AlignBranches();
        }
        alignTimer.Stop();
        alignTimer.Start();
    }
    static string ProfileKey(Profile p)=>p.Global?"global":p.Detached?"detached:"+p.LayoutId.ToString("N"):"game:"+p.Exe.ToUpperInvariant();
    PlanCallout? convertedOffer;
    void InheritOffer(PlanCallout offer,Profile profile){
        var center=VanishingPoint;
        if(center.X<=0 || Sky.ActualHeight<=0)return;
        convertedOffer=offer;
        var point=offer.Current;
        app.Look.Branches[ProfileKey(profile)]=BranchMath.NormalizeOffer(point.X,point.Y,center.X,Sky.ActualHeight);
        app.QueueBranchSave();
    }
    void PackBranches(PlanCallout[] all,bool save){
        var center=VanishingPoint;
        double reach=Math.Min(center.X-58,InnerRadius+268);
        int rightCount=all.Count(b=>b.Right);
        int rows=Math.Max(rightCount,all.Length-rightCount);
        if(rows==0)return;
        double top=34,bottom=Math.Max(top,Sky.ActualHeight-7);
        double gap=Math.Min(78,(bottom-top)/Math.Max(1,rows-1));
        double start=Math.Clamp(center.Y-gap*(rows-1)*.5,top,Math.Max(top,bottom-gap*(rows-1)));
        var slots=Enumerable.Range(0,rows).Select(i=>start+gap*i).ToArray();
        foreach(bool right in new[]{false,true}){
            // A promoted offer retains its leading slot even if the old global
            // profile had the same preferred Y and sorts first by profile index.
            var column=all.Where(b=>b.Right==right).OrderBy(b=>b.QuickPath==null && (right || b!=convertedOffer))
                .ThenBy(b=>b.IsNew).ThenBy(b=>b.Target.Y).ToArray();
            bool leading=column.FirstOrDefault() is {} first && (first.QuickPath!=null || first==convertedOffer);
            var chosen=right?Enumerable.Range(rows-column.Length,column.Length).ToArray():
                leading?Enumerable.Range(0,column.Length).ToArray():
                BranchMath.NearestBranchSlots(column.Select(b=>b.Target.Y).ToArray(),slots);
            for(int i=0;i<column.Length;i++){
                double y=slots[chosen[i]];
                column[i].Target=new(center.X+(right?reach:-reach),y);
                if(save)app.Look.Branches[column[i].Key]=new(right,reach/center.X,y/Sky.ActualHeight);
            }
        }
    }
    void AlignBranches(bool balance=false){
        convertedOffer=null;
        if(grabbed!=null || Tab!=OverviewPage || !IsLoaded || Sky.ActualHeight<=0 || RouteLinks.ActualWidth<=0)return;
        var all=RouteLinks.Children.Cast<PlanCallout>().ToArray();
        // Only a tidy operation assigns corners. During a drag both shortcuts
        // participate in the same free layout and collision handling as profiles.
        foreach(var item in all.Where(b=>b.Tag==null))item.Right=item.IsNew;
        int leftCount=all.Count(b=>!b.Right),rightCount=all.Length-leftCount;
        if((balance || Math.Max(leftCount,rightCount)>4) && Math.Abs(leftCount-rightCount)>1){
            bool crowded=rightCount>leftCount;
            int count=balance?Math.Abs(leftCount-rightCount)/2:Math.Max(leftCount,rightCount)-4;
            // Only move the surplus; never reset a user's left/right swaps.
            foreach(var b in all.Where(b=>!b.IsNew && b.QuickPath==null && b.Right==crowded).OrderByDescending(b=>b.Target.Y).Take(count))
                b.Right=!crowded;
        }
        PackBranches(all,true);
        foreach(var item in all)item.StartAlignment();
        app.QueueBranchSave();
        ArrangeBranches();
    }
    PlanCallout? padGrab;
    Point padPoint;
    long padSample;
    internal bool DraggingWithPad=>padGrab!=null;
    internal void PadDrag(int action){
        if(action!=PadInput.DragStart){
            if(padGrab!=null){
                velocity=default;
                EndBranchDrag(action==PadInput.DragEnd);
                RefreshRing();
            }
            return;
        }
        if(!editor || Tab!=OverviewPage || grabbed!=null || app.Busy ||
           XamlRoot==null || !UsingPad || freeCursor || !Presenting ||
           Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).Any(p=>p.IsOpen && p.IsLightDismissEnabled) ||
           Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(XamlRoot) is not PlanCallout line ||
           cursorActive && cursorTarget!=line || line.Parent!=RouteLinks || !line.Placed)return;
        EndCursor();
        padGrab=line;padSample=0;
        padPoint=new(Canvas.GetLeft(line)+line.ActualWidth/2,Canvas.GetTop(line)+line.ActualHeight/2);
        BeginBranchDrag(line,padPoint);
        RefreshRing();
    }
    bool DragStick(int x,int y,long now){
        if(padGrab is not {} line)return false;
        if(!PadInput.Deflected(x,y)){padSample=0;return true;}
        double dt=padSample==0?8:Math.Clamp(now-padSample,0,32);
        padSample=now;
        double magnitude=Math.Sqrt(x*x+y*y);
        double step=dt*.82*Math.Pow(Math.Min(1,(magnitude-24)/103),1.45)/magnitude;
        double w=line.ActualWidth/2,h=line.ActualHeight/2;
        padPoint=new(Math.Clamp(padPoint.X+x*step,w,Math.Max(w,RouteLinks.ActualWidth-w)),
            Math.Clamp(padPoint.Y+y*step,h,Math.Max(h,Sky.ActualHeight-h)));
        MoveBranch(padPoint);
        return true;
    }
    bool interruptedAlignment;
    readonly Dictionary<PlanCallout,(bool Right,Point Target)> dragAnchors=new();
    internal void BeginBranchDrag(PlanCallout label,Point p){
        StopSignal();
        HideLineCommands();
        interruptedAlignment=AlignmentPending;
        alignTimer?.Stop();
        velocity=default;
        lastMotion=Stopwatch.GetTimestamp();
        lastSample=p;
        grabbed=label;
        // Drag from the displayed packed grid, not stale or pre-alignment coordinates.
        foreach(PlanCallout branch in RouteLinks.Children)dragAnchors[branch]=(branch.Right,branch.Target);
        dragging=false;
        dragRight=label.Right;
        pressOrigin=p;
        pressLabel=dragLabel=new(Canvas.GetLeft(label),Canvas.GetTop(label));
    }
    internal void MoveBranch(Point p){
        if(grabbed is not {} label)return;
        double dx=p.X-pressOrigin.X,dy=p.Y-pressOrigin.Y;
        if(!dragging && dx*dx+dy*dy<36)return;
        if(!dragging){
            dragging=true;
            label.Straight=false;
            label.ReleasedAt=null;
            label.Lane=0;
            Canvas.SetZIndex(label,4);

        }
        long now=Stopwatch.GetTimestamp();
        double dt=Stopwatch.GetElapsedTime(lastMotion,now).TotalMilliseconds;
        if(p!=lastSample){
            bool bounded=padGrab!=null || App.GalleryMode;
            FrameworkElement area=bounded?RouteLinks:PanelLayers;
            var offset=RouteLinks.TransformToVisual(area).TransformPoint(default);
            var moved=new Point(
                SpringEdge(pressLabel.X+offset.X,dx,area.ActualWidth-label.ActualWidth,bounded,12)-offset.X,
                SpringEdge(pressLabel.Y+offset.Y,dy,area.ActualHeight-label.ActualHeight,bounded,12)-offset.Y);
            // Only the outer boundary resists a plan drag. The hand owns the centre.
            double weight=1-Math.Exp(-Math.Max(dt,5)/28);
            double Speed(double old,double delta)=>old+(Math.Clamp(delta/Math.Max(dt,8),-1.6,1.6)-old)*weight;
            velocity=new(Speed(velocity.X,moved.X-dragLabel.X),Speed(velocity.Y,moved.Y-dragLabel.Y));
            dragLabel=moved;
            lastSample=p;lastMotion=now;
        }
        double x=dragLabel.X+label.ActualWidth*.5;
        if(Math.Abs(x-VanishingPoint.X)>14)dragRight=x>VanishingPoint.X;
        ArrangeBranches();
        PushLabels(label);
    }
    internal void DropPlan(Profile plan)=>RemovePlan(plan,true);
    internal bool DroppedOutside(PlanCallout label,Point p)=>dragging && grabbed==label &&
        label.Tag is Profile {Global:false} && !App.GalleryMode && !app.Busy &&
        (p.X<0 || p.Y<0 || p.X>=PanelLayers.ActualWidth || p.Y>=PanelLayers.ActualHeight);
    internal bool EndBranchDrag(bool commit){
        if(grabbed is not {} label)return false;
        Canvas.SetZIndex(label,0);
        bool moved=dragging;
        Point released=new(Canvas.GetLeft(label),Canvas.GetTop(label));
        bool central=moved && (OrbClearance(label)<6 || Math.Abs(dragLabel.X+label.ActualWidth*.5-VanishingPoint.X)<InnerRadius);
        if(!moved || !commit){
            if(interruptedAlignment)ScheduleAlignment();
        }else{
            // Let a flick travel a short distance. Holding still before release cancels it.
            double inertia=ProtocolVisual.Motion && !central?46*Math.Exp(-Stopwatch.GetElapsedTime(lastMotion).TotalMilliseconds/40):0;
            dragLabel=new(dragLabel.X+Math.Clamp(velocity.X*inertia,-42,42),
                dragLabel.Y+Math.Clamp(velocity.Y*inertia,-30,30));
            if(!central)dragRight=dragLabel.X+label.ActualWidth*.5>VanishingPoint.X;
            ArrangeBranches();
        }
        grabbed=null;padGrab=null;
        dragAnchors.Clear();
        dragging=false;
        if(!moved)return commit;
        ReleaseLabels();
        if(central)label.StartAlignment();
        else if(ProtocolVisual.Motion)label.ReleasedAt=released;
        if(commit){
            convertedOffer=null;
            ScheduleAlignment();
            var center=VanishingPoint;
            foreach(PlanCallout b in RouteLinks.Children){
                app.Look.Branches[b.Key]=new(b.Right,Math.Abs(b.Target.X-center.X)/center.X,b.Target.Y/Sky.ActualHeight);
            }
            app.QueueBranchSave();
        }
        ArrangeBranches();
        return false;
    }
    internal void TidyBranches(){
        alignTimer?.Stop();
        AlignBranches(balance:true);
    }
    internal void ResetBranches(){
        convertedOffer=null;
        grabbed?.Cancel();
        alignTimer?.Stop();
        app.Look.Branches.Clear();
        app.QueueBranchSave();
        ArrangeBranches();
    }
    void StopBranches(){
        FinishName(false,false);
        HideLineCommands();
        StopSignal();
        lastLitProfileId=null;
        grabbed?.Cancel();
        alignTimer?.Stop();
        if(!settling)return;
        settling=false;
        CompositionTarget.Rendering-=SettleBranches;
    }
    bool CanSlide=>Presenting && IsLoaded && Tab==OverviewPage && !app.Expanding && !app.StagingPanel &&
        ProtocolVisual.Motion && !access.HighContrast;
    void ArrangeBranches(){
        if(Tab!=OverviewPage || Sky.ActualHeight<=0 || RouteLinks.ActualWidth<=0)return;
        var all=RouteLinks.Children.Cast<PlanCallout>().ToArray();
        var center=VanishingPoint;
        double top=34,bottom=Math.Max(top,Sky.ActualHeight-7);
        double far=Math.Max(1,center.X-10);
        double near=Math.Min(far,InnerRadius+145);
        var held=dragging?grabbed:null;
        foreach(var b in all){
            bool right=b.Slot%2!=0;
            int rows=(all.Length+(right?0:1))/2;
            double spacing=Math.Min(82,(bottom-top)/Math.Max(1,rows-1));
            double y=center.Y+(b.Slot/2-(rows-1)*.5)*spacing;
            double reach=Math.Min(far,InnerRadius+268);
            if(b.IsNew){right=true;y=bottom;}
            else if(b.QuickPath!=null){right=false;y=top;}
            if(app.Look.Branches.TryGetValue(b.Key,out var saved)){
                right=saved.Right;
                reach=saved.Reach*center.X;
                y=saved.Height*Sky.ActualHeight;
            }
            if(held!=null && dragAnchors.TryGetValue(b,out var anchor)){
                right=anchor.Right;
                reach=Math.Abs(anchor.Target.X-center.X);
                y=anchor.Target.Y;
            }
            if(b==held){
                right=dragRight;
                y=dragLabel.Y+32;
                reach=Math.Abs(dragLabel.X+b.ActualWidth*.5-center.X)+b.ActualWidth*.5-4;
            }
            b.Right=right;
            b.PreferredY=Math.Clamp(y,top,bottom);
            b.Target=new(center.X+(right?1:-1)*Math.Clamp(reach,near,far),b.PreferredY);
        }
        // When a column fills, transfer the nearest neighbour to the vacated side.
        foreach(bool right in new[]{false,true}){
            var column=all.Where(b=>b.Right==right).ToList();
            while(column.Count>4){
                var peer=column.Where(b=>b!=held && b!=convertedOffer && !b.IsNew && b.QuickPath==null).MinBy(b=>Math.Abs(b.PreferredY-(held?.PreferredY??center.Y)))!;
                peer.Right=!right;
                peer.Target=new(2*center.X-peer.Target.X,peer.Target.Y);
                column.Remove(peer);
            }
        }
        foreach(bool right in new[]{false,true}){
            var column=all.Where(b=>b.Right==right).OrderBy(b=>b.PreferredY).ToArray();
            int n=column.Length;
            if(n==0)continue;
            double gap=Math.Min(44,(bottom-top)/Math.Max(1,n-1));
            int pivot=Array.FindIndex(column,b=>b==held);
            bool adjacent=pivot>=0;
            if(pivot<0)pivot=(n-1)/2;
            void Place(int index,double min,double max){
                var b=column[index];
                double y=b.PreferredY;
                if(adjacent && index!=pivot){
                    double distance=Math.Abs(y-column[pivot].PreferredY);
                    double influence=Math.Max(0,1-distance/(gap*2.2));
                    y+=Math.Sign(index-pivot)*24*influence*influence;
                }
                b.Target=new(b.Target.X,Math.Clamp(y,min,Math.Max(min,max)));
            }
            Place(pivot,top+pivot*gap,bottom-(n-1-pivot)*gap);
            for(int i=pivot-1;i>=0;i--)Place(i,top+i*gap,column[i+1].Target.Y-gap);
            for(int i=pivot+1;i<n;i++)Place(i,column[i-1].Target.Y+gap,bottom-(n-1-i)*gap);
        }
        // Reflow old saved layouts too. Respect free placement until the idle timer
        // fires, and keep targets stable while dragging or coasting.
        if(held==null && !AlignmentPending && all.Length>0)PackBranches(all,false);
        bool smooth=CanSlide,move=false;
        foreach(var b in all){
            if(b==held){
                // Pointer and pad dragging must stay one-to-one.
                b.Draw(new(b.Target.X,b.PreferredY));
            }else if(!smooth || !b.Placed){
                b.Straight=false;b.ReleasedAt=null;b.Lane=0;
                b.Draw(b.Target);
            }else{
                if(!b.Straight && b.Lane==0 && (b.Current.X>center.X)!=b.Right && b.Current!=b.Target){
                    b.Lane=b.Right?1:-1;
                    b.TravelMs=0;
                }
                b.Draw(b.Current);
                move|=b.Current!=b.Target || b.ReleasedAt!=null;
            }
        }
        if(move)StartBranchMotion();
    }
    void StartBranchMotion(){
        if(settling)return;
        settling=true;
        branchFrame=Stopwatch.GetTimestamp();
        CompositionTarget.Rendering+=SettleBranches;
    }
    void SettleBranches(object? sender,object args){
        if(!Presenting || !IsLoaded || Tab!=OverviewPage){StopBranches();return;}
        long now=Stopwatch.GetTimestamp();
        // A delayed frame must not consume the entire journey. Re-targeting
        // starts at the last rendered point, without resetting the clock.
        double elapsed=Math.Min(32,Stopwatch.GetElapsedTime(branchFrame,now).TotalMilliseconds);
        bool animate=CanSlide;
        double step=animate?1-Math.Exp(-elapsed/(dragging?42:62)):1;
        branchFrame=now;
        bool moving=false;
        foreach(PlanCallout b in RouteLinks.Children){
            if(b==grabbed && dragging)continue;
            double dx=b.Target.X-b.Current.X,dy=b.Target.Y-b.Current.Y;
            double fraction=step;
            if(b.Straight || b.Lane!=0){
                // Apply the remaining fraction of a smoothstep, so even an 800 DIP
                // transfer starts gently and completes on an exact frame.
                static double Left(double t)=>(1-t)*(1-t)*(1+2*t);
                const double duration=360;
                double before=Left(b.TravelMs/duration);
                b.TravelMs=animate?Math.Min(duration,b.TravelMs+elapsed):duration;
                fraction=b.TravelMs>=duration?1:1-Left(b.TravelMs/duration)/before;
                if(fraction>=1 || (dx==0 && dy==0 && b.ReleasedAt==null))b.Lane=0;
            }
            if(b.ReleasedAt is Point release){
                double tx=b.Target.X+(b.Right?4-b.ActualWidth:-4),ty=b.Target.Y-32;
                double rx=tx-release.X,ry=ty-release.Y;
                if(rx*rx+ry*ry<.04 || fraction>=1){
                    b.ReleasedAt=null;
                    b.Straight=false;
                }
                else{
                    b.ReleasedAt=new(release.X+rx*fraction,release.Y+ry*fraction);
                    moving=true;
                }
                if(dx==0 && dy==0)b.Draw(b.Target);
            }
            if(dx==0 && dy==0)continue;
            if(dx*dx+dy*dy<.04 || fraction>=1){b.Lane=0;b.Draw(b.Target);}
            else{
                b.Draw(new(b.Current.X+dx*fraction,b.Current.Y+dy*fraction));
                moving=true;
            }
        }
        if(dragging && grabbed!=null)PushLabels(grabbed);
        if(UsingPad)RefreshRing();
        if(moving)return;
        settling=false;
        CompositionTarget.Rendering-=SettleBranches;
    }
}
