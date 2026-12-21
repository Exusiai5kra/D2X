using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace D2X;

public sealed partial class Dashboard
{
    void ScrollOverclock(int delta){
        if(!CanBoost)return;
        heroOrb?.ScrollBoost(delta,LiveScheme,app.ClockState);
    }
    bool CanBoost=>Presenting && Tab==OverviewPage && !app.Paused && !app.Busy && !app.WheelOpen &&
        !QuickSchemeOpen && !app.ClockBusy && (editor || Map==null);
    void ConfirmOverclock(bool enable){
        if(!CanBoost || app.ClockState.Active==enable)return;
        if(app.ClockState.DeviceId==null){
            Feedback(app.ClockState.Message);
            app.RefreshOverclock();
            return;
        }
        ChangeClock(enable,origin:heroOrb);
    }
    internal void ToggleAutomation(){
        if(!app.Busy && !app.WheelOpen && !QuickSchemeOpen){
            if(App.GalleryMode){
                previewAuto=!previewAuto;heroOrb?.ShowAuto(previewAuto);
            }else app.SetAutomaticProfiles(!app.AutomaticProfiles);
        }
    }
    bool previewAuto=true,previewApps=true;
    internal MenuFlyout ManualAddMenu(Button anchor){
        var menu=new MenuFlyout{ShouldConstrainToRootBounds=true};
        var add=new MenuFlyoutItem{Text="手动添加应用",Icon=new FontIcon{Glyph="\uE710"}};
        add.Click+=async (_,_)=>{
            if(!editor)SetQuickSchemeOpen(false);
            await Guard(()=>Pick(true,editor?anchor:QuickSchemeToggle));
        };
        menu.Items.Add(add);
        menu.Opening+=(_,_)=>{activePlanMenu=menu;StyleProfileMenu(menu,anchor);};
        menu.Closed+=(_,_)=>{if(activePlanMenu==menu)activePlanMenu=null;};
        return menu;
    }
    bool FloatingApps=>App.GalleryMode?previewApps:app.General.FloatingApps;
    internal void ShowOrbOptions(){
        if(app.Busy || heroOrb==null)return;
        try{
            if(App.GalleryMode)previewApps=!previewApps;
            else app.SaveGeneral(app.General with{FloatingApps=!FloatingApps});
            app.full?.UpdateProcessSky(app.full.Presenting && app.full.Tab==OverviewPage);
            PulseRadar();
        }catch(Exception){Feedback("无法保存浮动应用设置，请检查配置目录权限");}
    }
    async void PulseRadar(){
        if(!ProtocolVisual.Motion || access.HighContrast || !radarPlaying)return;
        var ring=new Microsoft.UI.Xaml.Shapes.Ellipse{Width=radarDiameter,Height=radarDiameter,StrokeThickness=3,
            Stroke=new SolidColorBrush(ProtocolVisual.Tone(LiveMode))};
        RadarHost.Children.Add(ring);
        var v=ElementCompositionPreview.GetElementVisual(ring);
        v.CenterPoint=new((float)radarDiameter/2,(float)radarDiameter/2,0);
        using var scale=v.Compositor.CreateVector3KeyFrameAnimation();
        using var fade=v.Compositor.CreateScalarKeyFrameAnimation();
        using var ease=MotionEase(v.Compositor);
        scale.InsertKeyFrame(0,new(.42f,.42f,1));scale.InsertKeyFrame(1,new(1,1,1),ease);
        fade.InsertKeyFrame(0,0);fade.InsertKeyFrame(.16f,.58f);fade.InsertKeyFrame(1,0,ease);
        scale.Duration=fade.Duration=TimeSpan.FromMilliseconds(580);
        v.StartAnimation("Scale",scale);v.StartAnimation("Opacity",fade);
        await Task.Delay(610);
        if(ring.Parent==RadarHost)RadarHost.Children.Remove(ring);
    }
    // "at" is the press-time origin, never the last constrained cursor sample.
    internal static double SpringEdge(double at,double delta,double end,bool bounded,double bandWidth=42){
        end=Math.Max(0,end);
        if(end==0 && bounded)return 0;
        double band=Math.Min(bandWidth,end*.5);
        if(band<=0 || delta==0)return bounded?Math.Clamp(at,0,end):at+delta;
        double free=delta<0?at:end-at;
        double distance=Math.Abs(delta);
        double normal=Math.Min(distance,Math.Max(0,free-band));
        double start=Math.Clamp(free-normal,0,band);
        double push=distance-normal;
        double soft=start*(1-Math.Exp(-push/band));
        // Profile labels can be deliberately pulled out of the window to delete.
        double travel=normal+(bounded?soft:.52*push+.48*soft);
        double next=at+Math.CopySign(travel,delta);
        return bounded?Math.Clamp(next,0,end):next;
    }

    // Distances are measured between text bounds, not the transparent hit boxes.
    internal static Point LabelPush(Rect source,Rect other,bool large){
        double dx=other.X+other.Width*.5-source.X-source.Width*.5;
        double dy=other.Y+other.Height*.5-source.Y-source.Height*.5;
        double rx=(source.Width+other.Width)*.5+(large?34:19);
        double ry=(source.Height+other.Height)*.5+(large?39:23);
        double x=dx/rx,y=dy/ry,d=Math.Sqrt(x*x+y*y);
        if(d>=1)return default;
        double force=(large?40:17)*(1-d)*(1-d);
        if(d<.001)return new(0,force);
        return new(force*x/d,force*y/d);
    }

    static Rect TextBounds(FrameworkElement item){
        var caption=item is PlanCallout line?line.CaptionText:(TextBlock)((AppLabel)item).Content;
        double w=Math.Max(1,caption.ActualWidth),h=Math.Max(1,caption.ActualHeight);
        return new(Canvas.GetLeft(item)+(item.ActualWidth-w)*.5,Canvas.GetTop(item)+(item.ActualHeight-h)*.5,w,h);
    }
    readonly record struct Face(Point Center,double Radius){
        internal double Clearance(Rect text){
            double x=Center.X-Math.Clamp(Center.X,text.Left,text.Right);
            double y=Center.Y-Math.Clamp(Center.Y,text.Top,text.Bottom);
            return Math.Sqrt(x*x+y*y)-Radius;
        }
    }
    readonly record struct OrbField(Face Input,Face Output){
        internal double Clearance(Rect text)=>Math.Min(Input.Clearance(text),Output.Clearance(text));
    }
    OrbField Field(){
        if(heroOrb is not {IsLoaded:true} orb || !Sky.IsLoaded)return new(new(default,-100),new(default,-100));
        var transform=orb.TransformToVisual(Sky);
        double scale=Math.Abs(transform.TransformPoint(new(1,0)).X-transform.TransformPoint(default).X);
        return new(new(transform.TransformPoint(orb.InputCenter),orb.Exchange<.5?scale*orb.FaceRadius*Math.Max(1,orb.InputScale):-100),
                   new(transform.TransformPoint(orb.OutputCenter),scale*orb.FaceRadius*Math.Max(1+orb.Exchange*.48,orb.OutputScale)));
    }
    internal double OrbClearance(FrameworkElement item)=>Field().Clearance(TextBounds(item));
    // Project the text rectangle, not its center, outside the union of both faces.
    // The pointer target is never modified: leaving the obstacle restores the grab.
    Point AvoidOrb(FrameworkElement item,Point target,bool bounded){
        var field=Field();
        var text=TextBounds(item);
        var here=new Point(Canvas.GetLeft(item),Canvas.GetTop(item));
        double tx=text.X-here.X,ty=text.Y-here.Y;
        double mx=Math.Max(0,Sky.ActualWidth-item.ActualWidth),my=Math.Max(0,Sky.ActualHeight-item.ActualHeight);
        Point Limit(Point p)=>bounded?new(Math.Clamp(p.X,0,mx),Math.Clamp(p.Y,0,my)):p;
        double Gap(Point p)=>field.Clearance(new(p.X+tx,p.Y+ty,text.Width,text.Height));
        const double gap=6;
        target=Limit(target);
        if(Gap(target)>=gap)return target;
        // Entering from outside: stay on the approached arc, even at its exact
        // center. A cursor that emerges on the other side is free again.
        here=Limit(here);
        if(Gap(here)>=gap){
            var outside=here;
            var inside=target;
            for(int i=0;i<16;i++){
                var mid=new Point((outside.X+inside.X)*.5,(outside.Y+inside.Y)*.5);
                if(Gap(mid)>=gap)outside=mid;else inside=mid;
            }
            return outside;
        }
        // The circle itself moved or grew underneath a stationary label.
        // At a fixed height each expanded circle excludes one horizontal interval.
        double left=target.X,right=target.X;
        void Exclude(Face face){
            double y=target.Y+ty;
            double dy=face.Center.Y-Math.Clamp(face.Center.Y,y,y+text.Height);
            double radius=face.Radius+gap+1;
            if(radius<=Math.Abs(dy))return;
            double dx=Math.Sqrt(radius*radius-dy*dy);
            double a=face.Center.X-dx-text.Width-tx,b=face.Center.X+dx-tx;
            if(a>right || b<left)return;
            left=Math.Min(left,a);right=Math.Max(right,b);
        }
        Exclude(field.Input);Exclude(field.Output);Exclude(field.Input);
        var l=Limit(new(left,target.Y));var r=Limit(new(right,target.Y));
        return Gap(l)>=gap && (Gap(r)<gap || target.X-l.X<r.X-target.X)?l:r;
    }
    void PushLabels(FrameworkElement source){
        var box=TextBounds(source);
        bool large=source is PlanCallout;
        foreach(AppLabel other in ProcessSky.Children){
            if(other==source || !other.IsHitTestVisible || other.Held)continue;
            var push=LabelPush(box,other.RestText,large);
            other.Nudge(push);
        }
        if(!large){
            foreach(PlanCallout line in RouteLinks.Children){
                if(!line.Placed || line==editingLine || line==commandLine || line==grabbed)continue;
                var push=LabelPush(box,line.RestText,false);
                double dy=Math.Abs(push.Y)<.1?Math.Sign(line.RestText.Y-box.Y)*Math.Abs(push.X)*.35:push.Y*.5;
                line.Nudge(dy);
            }
        }
    }
    void ReleaseLabels(){
        foreach(AppLabel label in ProcessSky.Children)label.Nudge(default);
        foreach(PlanCallout line in RouteLinks.Children)line.Nudge(0);
    }
    bool reflowQueued;
    void ReflowApps(){
        if(reflowQueued || !processRunning || ProcessSky.Children.Count==0)return;
        // Run after the viewbox got its new scale, not on each hover/bounce frame.
        reflowQueued=DispatcherQueue.TryEnqueue(()=>{
            reflowQueued=false;
            if(!processRunning || !Sky.IsLoaded)return;
            foreach(AppLabel item in ProcessSky.Children){
                if(item.InMotion || !item.IsHitTestVisible)continue;
                double x=Canvas.GetLeft(item),y=Canvas.GetTop(item);
                if(x<0 || y<0 || x+item.Width>ProcessSky.ActualWidth || y+item.Height>ProcessSky.ActualHeight ||
                   OrbClearance(item)<14)SettleLabel(item,false);
            }
        });
    }
    void SettleLabel(AppLabel item,bool release=true){
        if(release)ReleaseLabels();
        if(!item.IsLoaded || item.Parent!=ProcessSky)return;
        var box=item.RestText;
        double left=Canvas.GetLeft(item),top=Canvas.GetTop(item);
        double maxX=Math.Max(0,ProcessSky.ActualWidth-item.Width),maxY=Math.Max(0,ProcessSky.ActualHeight-item.Height);
        var obstacles=RouteLinks.Children.OfType<PlanCallout>().Where(b=>b.Placed).Select(b=>b.RestText)
            .Concat(ProcessSky.Children.OfType<AppLabel>().Where(b=>b!=item).Select(b=>b.RestText)).ToList();
        var field=Field();
        bool Fits(double x,double y){
            double tx=box.X+x-left,ty=box.Y+y-top;
            if(field.Clearance(new(tx,ty,box.Width,box.Height))<15)return false;
            foreach(var r in obstacles)
                if(tx<r.Right+9 && tx+box.Width>r.Left-9 && ty<r.Bottom+8 && ty+box.Height>r.Top-8)return false;
            return true;
        }
        double startX=Math.Clamp(left,0,maxX),startY=Math.Clamp(top,0,maxY);
        if(Fits(startX,startY)){
            if(startX!=left || startY!=top)item.SettleAt(startX,startY);
            return;
        }
        // A short local search only on release, not a solver on every frame.
        for(double radius=8;radius<=Math.Max(Sky.ActualWidth,Sky.ActualHeight);radius+=8){
            for(int i=0;i<16;i++){
                double x=Math.Clamp(startX+radius*Math.Sin(i*Math.PI/8),0,maxX);
                double y=Math.Clamp(startY+radius*Math.Cos(i*Math.PI/8),0,maxY);
                if(Fits(x,y)){item.SettleAt(x,y);return;}
            }
        }
    }
    internal sealed partial class AppLabel : Button
    {
        readonly Canvas area;
        readonly Dashboard panel;
        readonly FocusLight shift=new();
        Point offset,goal;
        internal Rect RestText{
            get{var r=TextBounds(this);return new(r.X-offset.X,r.Y-offset.Y,r.Width,r.Height);}
        }
        internal void Nudge(Point next){
            if(goal==next || InMotion)return;
            goal=next;
            var from=offset;
            shift.Stop();
            shift.Fade(0,1,next==default?195:92,t=>{
                double x=Canvas.GetLeft(this)-offset.X,y=Canvas.GetTop(this)-offset.Y;
                double u=SpringEdge(x,from.X+(next.X-from.X)*t,area.ActualWidth-Width,true);
                double v=SpringEdge(y,from.Y+(next.Y-from.Y)*t,area.ActualHeight-Height,true);
                var pos=panel.AvoidOrb(this,new(u,v),true);
                offset=new(pos.X-x,pos.Y-y);
                Canvas.SetLeft(this,pos.X);Canvas.SetTop(this,pos.Y);
            });
        }
        internal void SettleAt(double x,double y){
            TakePosition();
            double left=Canvas.GetLeft(this),top=Canvas.GetTop(this);
            shift.Fade(0,1,180,t=>{
                var pos=panel.AvoidOrb(this,new(left+(x-left)*t,top+(y-top)*t),true);
                Canvas.SetLeft(this,pos.X);Canvas.SetTop(this,pos.Y);
            });
        }
        void TakePosition(){
            shift.Stop();offset=goal=default;
        }
        void PlaceFrom(Point start,double dx,double dy,double band){
            double x=SpringEdge(start.X,dx,area.ActualWidth-Width,true,band);
            double y=SpringEdge(start.Y,dy,area.ActualHeight-Height,true,band);
            var pos=panel.AvoidOrb(this,new(x,y),true);
            Canvas.SetLeft(this,pos.X);Canvas.SetTop(this,pos.Y);
            panel.PushLabels(this);
        }
        uint? pointer;
        Point origin,pressLabel,velocity;
        long lastMove;
        readonly FocusLight coast=new();
        bool gliding;
        void StopGlide(){
            coast.Stop();
            if(gliding){gliding=false;panel.ReleaseLabels();}
        }
        internal void Glide(Point speed){
            StopGlide();
            if(!ProtocolVisual.Motion || speed.X*speed.X+speed.Y*speed.Y<.001){panel.SettleLabel(this);return;}
            var start=new Point(Canvas.GetLeft(this),Canvas.GetTop(this));
            double dx=Math.Clamp(speed.X*80,-96,96),dy=Math.Clamp(speed.Y*80,-96,96);
            gliding=true;
            coast.Fade(0,1,280,t=>{
                double part=1-Math.Pow(1-Math.Sqrt(t),3);
                PlaceFrom(start,dx*part,dy*part,42);
                if(t>=1){gliding=false;panel.SettleLabel(this);}
            });
        }
        bool moved;
        bool hover;
        internal bool InMotion=>gliding || pointer!=null;
        // WinUI retains its last focused button while the stick is over empty space.
        // Don't let this stale focus keep the label glowing or freeze rotation.
        internal bool Held=>InMotion || hover || FocusState!=FocusState.Unfocused &&
            (!panel.cursorActive || panel.cursorTarget==this);
        internal string Path="";
        internal int Zone;
        readonly FocusLight light=new();
        readonly FocusLight fade=new();
        internal void FadeTo(double alpha,int ms){
            fade.Fade(Opacity,alpha,ms,v=>Opacity=v);
        }
        internal AppLabel(Dashboard panel,string label){
            this.panel=panel;
            area=panel.ProcessSky;
            Content=new TextBlock{Text=label,FontSize=12,TextTrimming=TextTrimming.CharacterEllipsis};
            var text=(TextBlock)Content;
            text.Measure(new Size(104,28));
            Width=Math.Clamp(Math.Ceiling(text.DesiredSize.Width)+10,28,112);
            Height=26;MinHeight=MinWidth=0;Padding=new(4,0,4,0);IsTabStop=true;
            Template=(ControlTemplate)Application.Current.Resources["BranchLabelOnly"];
            BorderThickness=new(0);UseSystemFocusVisuals=false;
            ManipulationMode=ManipulationModes.None;
            Unloaded+=(_,_)=>{fade.Stop();light.Stop();shift.Stop();StopGlide();};
            PointerEntered+=(_,_)=>{hover=true;Light(true);};
            PointerExited+=(_,_)=>{hover=false;if(!Held)Light(false);};
            GotFocus+=(_,_)=>{StopGlide();TakePosition();Light(true);};
            LostFocus+=(_,_)=>{if(!hover && pointer==null)Light(false);};
        }
        internal void Light(bool on){
            if(!IsHitTestVisible)return;
            FadeTo(on?1:.38,300);
            var existing=ElementCompositionPreview.GetElementChildVisual(this);
            if(on && existing==null){
                var mask=((TextBlock)Content).GetAlphaMask();
                var visual=ElementCompositionPreview.GetElementVisual(this);
                var glow=visual.Compositor.CreateDropShadow();
                glow.Mask=mask;glow.BlurRadius=9;glow.Opacity=.94f;
                glow.Color=ActualTheme==ElementTheme.Dark?Microsoft.UI.Colors.White:ProtocolTheme.Rgb(78,128,204);
                var sprite=visual.Compositor.CreateSpriteVisual();
                var label=(TextBlock)Content;
                sprite.Size=new((float)label.ActualWidth,(float)label.ActualHeight);
                var p=label.TransformToVisual(this).TransformPoint(default);
                sprite.Offset=new((float)p.X,(float)p.Y,0);
                sprite.Shadow=glow;
                sprite.Opacity=0;
                ElementCompositionPreview.SetElementChildVisual(this,sprite);
                existing=sprite;
            }
            if(existing!=null)light.Fade(existing.Opacity,on?1:0,300,value=>{
                existing.Opacity=(float)value;
                if(value==0 && !on)ElementCompositionPreview.SetElementChildVisual(this,null);
            });
        }
        protected override void OnPointerPressed(PointerRoutedEventArgs e){
            var p=e.GetCurrentPoint(area);
            if(!p.Properties.IsLeftButtonPressed || pointer!=null || !CapturePointer(e.Pointer))return;
            pointer=e.Pointer.PointerId;
            BeginMove(p.Position);
            e.Handled=true;Light(true);
        }
        internal void BeginMove(Point p){
            origin=p;pressLabel=new(Canvas.GetLeft(this),Canvas.GetTop(this));
            TakePosition();
            StopGlide();velocity=default;lastMove=Environment.TickCount64;
            moved=false;
        }
        protected override void OnPointerMoved(PointerRoutedEventArgs e){
            if(pointer!=e.Pointer.PointerId)return;
            DragTo(e.GetCurrentPoint(area).Position);
            if(moved)e.Handled=true;
        }
        internal void DragTo(Point p){
            double dx=p.X-origin.X,dy=p.Y-origin.Y;
            if(!moved && dx*dx+dy*dy<16)return;
            moved=true;
            long now=Environment.TickCount64;
            double dt=Math.Clamp(now-lastMove,8,120);
            lastMove=now;
            double x=Canvas.GetLeft(this),y=Canvas.GetTop(this);
            PlaceFrom(pressLabel,dx,dy,10);
            velocity=new(.4*velocity.X+.6*(Canvas.GetLeft(this)-x)/dt,
                         .4*velocity.Y+.6*(Canvas.GetTop(this)-y)/dt);
        }
        protected override void OnPointerReleased(PointerRoutedEventArgs e){
            if(pointer!=e.Pointer.PointerId)return;
            bool click=!moved && new Rect(0,0,Width,Height).Contains(e.GetCurrentPoint(this).Position);
            pointer=null;ReleasePointerCapture(e.Pointer);e.Handled=true;
            if(click)((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)
                new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(this)).Invoke();
            else{
                Light(hover);
                double factor=Math.Exp(-(Environment.TickCount64-lastMove)/42d);
                Glide(new(velocity.X*factor,velocity.Y*factor));
            }
        }
        protected override void OnPointerCaptureLost(PointerRoutedEventArgs e){
            if(pointer==e.Pointer.PointerId){pointer=null;Light(false);panel.SettleLabel(this);}
            base.OnPointerCaptureLost(e);
        }
    }

    // Use the same process eligibility and binding paths as the manual picker.
    // One process per zone, no buttons over the orb or the scheme labels.
    int processGeneration;
    bool processRunning;
    TaskCompletionSource<bool>? refreshSky;
    internal int ProcessScans {get;private set;}
    internal void RefreshProcessSky(){
        if(!processRunning)return;
        if(refreshSky?.TrySetResult(true)!=true)return;
        PulseRadar();
    }
    void UpdateProcessSky(bool visible){
        bool run=visible && FloatingApps && Sky.IsLoaded && Sky.ActualHeight>=156 && Sky.ActualWidth>300 && !access.HighContrast;
        if(run==processRunning)return;
        processRunning=run;
        refreshSky?.TrySetResult(false);
        refreshSky=null;
        int generation=++processGeneration;
        if(run)_=RotateProcesses(generation);
        else if(!visible || !ProtocolVisual.Motion)ProcessSky.Children.Clear();
        else _=RetireProcesses(generation);
    }
    async Task RetireProcesses(int generation){
        var old=ProcessSky.Children.OfType<AppLabel>().ToArray();
        foreach(var item in old){item.IsTabStop=false;item.IsHitTestVisible=false;item.FadeTo(0,320);}
        if(ProtocolVisual.Motion)await Task.Delay(340);
        if(processGeneration==generation)ProcessSky.Children.Clear();
    }
    async Task RotateProcesses(int generation){
        ProcessSky.Children.Clear();
        // Let the viewbox and label hit regions settle before the initial scan.
        await Task.Yield();
        var prior=new System.Collections.Generic.Dictionary<string,(int zone,double x,double y)>(StringComparer.OrdinalIgnoreCase);
        while(generation==processGeneration){
            var wake=refreshSky=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            try{
                string[] paths;
                if(App.Testing || App.GalleryMode)paths=[@"D:\Demo\星际轨道\Orbit.exe",@"D:\Demo\拉力赛\Rally.exe",@"D:\Demo\极光远征\Sample.exe",@"D:\Demo\创作工坊\Studio.exe"];
                else paths=await Task.Run(()=>GamePicker.ScanWindows());
                if(generation!=processGeneration)return;
                ProcessScans++;
                var available=paths.Where(p=>app.Config.Owner(p)<0 && FullscreenApp.Eligible(p) &&
                    !string.Equals(p,app.FullscreenPath,StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(prior.ContainsKey).ThenBy(_=>Random.Shared.Next()).ToList();
                // Manual refresh reconciles in place, including a pointer capture or pad focus.
                var occupied=new bool[4];
                foreach(var existing in ProcessSky.Children.OfType<AppLabel>().ToArray()){
                    int index=available.FindIndex(p=>string.Equals(p,existing.Path,StringComparison.OrdinalIgnoreCase));
                    if(index<0 && !existing.Held && existing.IsHitTestVisible){
                        ProcessSky.Children.Remove(existing);
                        continue;
                    }
                    if(index>=0)available.RemoveAt(index);
                    occupied[existing.Zone]=true;
                }
                foreach(int zone in Enumerable.Range(0,4).OrderBy(_=>Random.Shared.Next())){
                    if(occupied[zone])continue;
                    var path=available.FirstOrDefault(p=>prior.TryGetValue(p,out var pos) && pos.zone==zone)
                        ??available.FirstOrDefault(p=>!prior.ContainsKey(p));
                    if(path==null)continue;
                    double w=Sky.ActualWidth,h=Sky.ActualHeight,side=(w-OrbBox.ActualWidth)/2-16;
                    if(side<114 || h<156)break;
                    double left=zone%2==0?6:w-side,top=zone<2?6:h-42;
                    double right=left+Math.Max(0,side-122);
                    bool same=prior.TryGetValue(path,out var previous);
                    // Retain the last dragged location as well as the initial zone.
                    double x,y;
                    if(same){
                        double end=Math.Max(6,w-118);
                        double dx=Random.Shared.Next(9,35)*(Random.Shared.Next(2)==0?-1:1);
                        if(previous.x+dx<6 || previous.x+dx>end)dx=-dx;
                        x=Math.Clamp(previous.x+dx,6,end);
                        y=Math.Clamp(previous.y+Random.Shared.Next(-7,8),6,h-34);
                    }else{
                        x=left+Random.Shared.NextDouble()*(right-left);
                        y=top+Random.Shared.NextDouble()*8;
                    }
                    var box=new Rect(x,y-7,112,40);
                    if(Field().Clearance(box)<16)continue;
                    if(ProcessSky.Children.OfType<AppLabel>().Any(b=>Math.Abs(Canvas.GetLeft(b)-x)<114 && Math.Abs(Canvas.GetTop(b)-y)<32))continue;
                    if(RouteLinks.Children.OfType<PlanCallout>().Any(b=>{
                        var pos=b.TransformToVisual(Sky).TransformPoint(default);
                        return pos.Y<box.Bottom+8 && pos.Y+Math.Max(32,b.ActualHeight)>box.Top-6 &&
                            pos.X<box.Right && pos.X+b.ActualWidth>box.Left;
                    }))continue;
                    available.Remove(path);
                    var name=ApplicationNames.For(path);
                    var item=new AppLabel(this,name){Path=path,Zone=zone};
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item,"快捷绑定 "+name);
                    item.Click+=async (_,_)=>{
                        if(generation!=processGeneration || app.Busy || grabbed!=null || !item.IsHitTestVisible)return;
                        bool follow=UsingPad && item.FocusState!=FocusState.Unfocused;
                        item.IsTabStop=false;item.IsHitTestVisible=false;
                        item.FadeTo(0,490);
                        if(!App.GalleryMode && app.Config.Owner(path)<0)await Guard(()=>QuickBind(path));
                        if(follow && UsingPad && Tab==OverviewPage)
                            FocusItem(RouteLinks.Children.OfType<PlanCallout>().FirstOrDefault(b=>b.Tag is Profile p && p.Includes(path))??ActiveLink);
                        await Task.Delay(510);
                        if(item.Parent==ProcessSky)ProcessSky.Children.Remove(item);
                    };
                    Canvas.SetLeft(item,x+(112-item.Width)*.5);Canvas.SetTop(item,y);
                    ProcessSky.Children.Add(item);
                    item.Opacity=0;item.FadeTo(.38,560);
                }
            }catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex.Message);}
            using(var wait=new System.Threading.CancellationTokenSource()){
                var delay=Task.Delay(7200+Random.Shared.Next(2200),wait.Token);
                if(await Task.WhenAny(wake.Task,delay)!=delay)wait.Cancel();
            }
            while(generation==processGeneration && !wake.Task.IsCompleted && (app.Busy || grabbed!=null || Tab!=OverviewPage ||
                  ProcessSky.Children.OfType<AppLabel>().Any(b=>b.Held || !b.IsHitTestVisible)))await Task.WhenAny(wake.Task,Task.Delay(240));
            if(generation!=processGeneration)return;
            if(wake.Task.IsCompleted)continue;
            prior.Clear();
            foreach(var item in ProcessSky.Children.OfType<AppLabel>())
                prior[item.Path]=(item.Zone,Canvas.GetLeft(item)-(112-item.Width)*.5,Canvas.GetTop(item));
            if(generation==processGeneration)await RetireProcesses(generation);
        }
    }
    internal Task QuickBind(string path){
        if(!FullscreenApp.Eligible(path) || app.Config.Owner(path)>=0)return Task.CompletedTask;
        var quick=FullscreenRoute;
        bool fromDash=quick?.QuickPath==path;
        var (targetIndex,merged)=app.Config.QuickBind(path,LiveScheme);
        // Reload synchronously rebuilds the six visible slots. Publish the owner
        // and its geometry before that first refresh can discard the dashed row.
        recentBinding=app.Config.Profiles[targetIndex];
        if(!merged && fromDash && quick is {Placed:true})InheritOffer(quick,recentBinding);
        if(merged)FinishQuickMerge(targetIndex,path);
        else AddOrSelect(path,-1,targetIndex);
        SyncLinks();
        if(ProtocolVisual.Motion && !access.HighContrast &&
           RouteLinks.Children.OfType<PlanCallout>().FirstOrDefault(b=>b.Placed && b.Tag is Profile p &&
               p.LayoutId==recentBinding.LayoutId) is {} branch)
            StartSignal(branch,creating:!merged,fromDash:!merged && fromDash);
        return Task.CompletedTask;
    }

    void BindOutputViewport(Grid host){
        var clip=new RectangleGeometry();
        host.Clip=clip;
        host.SizeChanged+=(_,e)=>clip.Rect=new Rect(0,0,e.NewSize.Width,e.NewSize.Height);
    }
    int outputDirection,slideGeneration;
    OutputMode? requestedSlide;
    OutputMode? displayedOutput;
    internal int LastOutputSlide {get;private set;}
    void PresentOutput(TextBlock label,TextBlock previous,string value,OutputMode mode){
        var old=displayedOutput;
        displayedOutput=mode;
        if(label.Text==value){
            if(old!=mode)outputDirection=0;
            return;
        }
        int id=++slideGeneration;
        previous.Visibility=Visibility.Collapsed;
        string outgoing=label.Text;
        label.Text=value;
        int direction=requestedSlide==mode && outputDirection!=0?outputDirection:Math.Sign(Array.IndexOf(OverviewModes,mode)-Array.IndexOf(OverviewModes,old??mode));
        outputDirection=0;
        ElementCompositionPreview.SetIsTranslationEnabled(label,true);
        var front=ElementCompositionPreview.GetElementVisual(label);
        front.StopAnimation("Opacity");front.StopAnimation("Translation.X");
        front.Opacity=1;
        if(app.Paused || outgoing=="已暂停" || old==null || old==mode || !Presenting || !label.IsLoaded || !ProtocolVisual.Motion || access.HighContrast || app.Expanding)return;
        LastOutputSlide=direction;
        previous.FontSize=label.FontSize;
        previous.Text=outgoing;
        previous.Visibility=Visibility.Visible;
        // Both runs travel one full text width with a shared easing. Never paint
        // the same part of the viewport with two different glyphs at once.
        previous.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        label.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        float distance=(float)Math.Ceiling(Math.Max(label.DesiredSize.Width,previous.DesiredSize.Width)+10);
        foreach(var item in new[]{label,previous}){
            bool enter=item==label;
            ElementCompositionPreview.SetIsTranslationEnabled(item,true);
            var v=ElementCompositionPreview.GetElementVisual(item);
            using var ease=v.Compositor.CreateCubicBezierEasingFunction(new(.25f,0),new(.18f,1));
            using var fade=v.Compositor.CreateScalarKeyFrameAnimation();
            using var travel=v.Compositor.CreateScalarKeyFrameAnimation();
            travel.Duration=fade.Duration=TimeSpan.FromMilliseconds(285);
            travel.InsertKeyFrame(0,enter?direction*distance:0);travel.InsertKeyFrame(1,enter?0:-direction*distance,ease);
            fade.InsertKeyFrame(0,enter?0:1);
            fade.InsertKeyFrame(enter?.15f:.65f,enter?.05f:.04f,ease);
            fade.InsertKeyFrame(1,enter?1:0,ease);
            v.StartAnimation("Translation.X",travel);v.StartAnimation("Opacity",fade);
        }
        _=FinishSlide();
        async Task FinishSlide(){
            await Task.Delay(295);
            if(id==slideGeneration)previous.Visibility=Visibility.Collapsed;
        }
    }
}