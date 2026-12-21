using System;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.System;
using Windows.UI;

namespace D2X;

public partial class App
{
    Window? wheelWindow;
    OutputWheel? wheelView;
    Profile? wheelTarget;
    long wheelDeadline;
    int wheelIndex,wheelLevel;
    bool wheelCancelling;
    string? wheelOffer;
    bool CanBindFromWheel(string path)=>FullscreenApp.Eligible(path) && Config.Owner(path)<0;
    void RefreshWheelOffer(){
        if(wheelOffer==FullscreenPath)return;
        wheelOffer=FullscreenPath;
        wheelView!.OfferMerge(wheelTarget is {Global:false} && CanBindFromWheel(wheelOffer));
    }
    internal bool WheelOpen=>wheelTarget!=null;
    internal void OpenWheel(){
        if(WheelOpen){CloseWheel();return;}
        if(Paused || Busy || quitting || GameBarFocused || full?.TestingAxes==true || full?.TestingKeys==true || padPanel?.Map?.Listening==true)return;
        if(wheelWindow==null){
            wheelView=new OutputWheel(WheelCommand);
            wheelWindow=new Window{Title="D2X · 输出轮盘",Content=wheelView};
            var window=wheelWindow.AppWindow;
            TrySetShownInSwitchers(window,false);
            var presenter=(OverlappedPresenter)window.Presenter;
            presenter.IsResizable=presenter.IsMinimizable=presenter.IsMaximizable=false;
            presenter.IsAlwaysOnTop=!Testing;
            window.Closing+=(_,e)=>{if(!quitting){e.Cancel=true;CloseWheel();}};
        }
        wheelTarget=active??Config.Profiles[0];
        wheelIndex=Array.IndexOf(WheelGesture.Modes,wheelTarget.Mode);
        wheelLevel=wheelTarget.Rumble;
        wheelCancelling=false;
        wheelOffer=null;
        RefreshWheelOffer();
        wheelView!.BeginSelection(CurrentStatus.Model,wheelTarget.Mode);
        wheelView.ApplyTheme(dark,wheelWindow);
        var font=Look.Font==""?FontFamily.XamlAutoFontFamily:new FontFamily(Look.Font);
        wheelView.ApplyFont(compact?.FontFamily??full?.FontFamily??font);
        UpdateWheel();
        UpdatePadRouting();
        Shell.Place(wheelWindow,OutputWheel.WindowWidth,OutputWheel.WindowHeight,false,Testing);
        if(!Testing){
            if(DaemonConnected)daemon!.RefreshFullscreen();
            else _=RefreshFullscreen();
        }
        wheelWindow.AppWindow.Show(false);
        wheelView.Orbit(true);
    }
    void CloseWheel(){
        if(!WheelOpen)return;
        CloseRumblePreview();
        wheelTarget=null;
        wheelView?.Hold(0);
        wheelView?.Orbit(false);
        wheelWindow!.AppWindow.Hide();
        UpdatePadRouting();
        SyncPresentation();
    }
    void UpdateWheel(){
        wheelDeadline=Environment.TickCount64+15000;
        SetRumblePreview(wheelLevel);
        wheelView!.Display(wheelTarget!.Title,wheelIndex,wheelLevel);
    }
    bool WheelValid()=>!Paused && !Busy && !GameBarFocused &&
        ReferenceEquals(wheelTarget,active??Config.Profiles[0]) && Config.Profiles.Exists(p=>ReferenceEquals(p,wheelTarget));
    void CheckWheel(long now,Status status){
        if(!WheelOpen)return;
        if(now>=wheelDeadline || !WheelValid() || status.OverlayInput)CloseWheel();
        else RefreshWheelOffer();
    }
    void WheelCommand(int command){
        if(wheelTarget is not {} target)return;
        if(!WheelValid() || command==WheelGesture.Cancel){CloseWheel();return;}
        if((command&WheelGesture.HoldMask)!=0){
            wheelDeadline=Environment.TickCount64+15000;
            wheelCancelling|=(command&4)!=0;
            wheelView!.Hold(command&255);
            if(wheelCancelling)wheelView.Hint.Text="松开取消 · 不保存本次调整";
            return;
        }
        if(wheelCancelling)return;
        if((command&WheelGesture.Aim)!=0){
            wheelDeadline=Environment.TickCount64+15000;
            wheelView!.PointTo((command&4095)/600d);
            return;
        }
        var modes=WheelGesture.Modes;
        switch(command){
            case WheelGesture.OpenMini:
            case WheelGesture.OpenFull:
            case WheelGesture.QuickAdd:
            case WheelGesture.Confirm:
                var next=modes[wheelIndex];
                string path=FullscreenPath;
                CloseWheel();
                if(next!=target.Mode || target.Rumble!=wheelLevel)Mode(next,target,wheelLevel);
                if(command==WheelGesture.OpenMini)ShowWithPad(EnsureCompact());
                else if(command==WheelGesture.OpenFull)ShowWithPad(EnsureFull());
                else if(command==WheelGesture.QuickAdd)_=WheelAddAsync(path);
                return;
            case WheelGesture.Next:wheelIndex=(wheelIndex+1)%modes.Length;break;
            case WheelGesture.Prev:wheelIndex=(wheelIndex+modes.Length-1)%modes.Length;break;
            case WheelGesture.Louder:
            case WheelGesture.Quieter:
                wheelLevel=WheelGesture.Level(wheelLevel,command);
                break;
            case WheelGesture.TestLeft:
            case WheelGesture.TestRight:
            case WheelGesture.Test:
                wheelDeadline=Environment.TickCount64+15000;
                if(CurrentStatus.Raw==null || target.Mode==OutputMode.Direct || CurrentStatus.Released){
                    wheelView!.Hint.Text="试震需要已连接的映射手柄";
                    return;
                }
                TestRumble(WheelGesture.Motors(command));
                wheelView!.Hint.Text=OutputWheel.PulseLabel(command,wheelLevel);
                return;
            default:
                int i=command-WheelGesture.Select;
                if(i<0 || i>=modes.Length)return;
                wheelIndex=i;
                break;
        }
        UpdateWheel();
    }
    async System.Threading.Tasks.Task WheelAddAsync(string path){
        var dashboard=EnsureFull();
        if(CanBindFromWheel(path)){
            await dashboard.QuickBind(path);
            if(dirty)Save();
            return;
        }
        ShowFull();
        dashboard.Navigate(Dashboard.OverviewPage);
        if(General.PadNavigation)dashboard.UsePad();
        dashboard.UpdateLayout();
        await dashboard.PickFromWheel();
    }
}

public sealed partial class Dashboard
{
    internal System.Threading.Tasks.Task PickFromWheel()=>Guard(()=>Pick(true,fullscreen:""));
}

internal sealed partial class OutputWheel : Grid
{
    const double StageHeight=396, CenterY=StageHeight/2;
    internal const int WindowWidth=832,WindowHeight=488;
    readonly Button[] buttons=new Button[WheelGesture.Modes.Length];
    readonly TextBlock profile=new(){FontSize=15,TextTrimming=TextTrimming.CharacterEllipsis,MaxWidth=330};
    readonly TextBlock selection=new(){FontSize=19,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold};
    readonly TextBlock level=new(){FontSize=13};
    readonly Grid gauge=new(){CornerRadius=new CornerRadius(66)};
    readonly Ellipse[] lights=new Ellipse[6];
    int hovered=-1;
    bool dark;
    internal Color? SelectionInk=>(selection.Foreground as SolidColorBrush)?.Color;
    internal Color LightPeak=>((RadialGradientBrush)lights[LitIndex].Fill).GradientStops[0].Color;
    internal int LitIndex {get;private set;}=-1;
    internal Color AimColor=>ProtocolVisual.Tone(WheelGesture.Modes[LitIndex],model);
    internal Button Tile(int index)=>buttons[index];
    static RadialGradientBrush Diffuse(Color tone,byte peak){
        var brush=new RadialGradientBrush{Center=new(.5,.5),GradientOrigin=new(.5,.5),RadiusX=.5,RadiusY=.5};
        foreach(double t in new[]{0,.16,.32,.48,.65,.82,1})
            brush.GradientStops.Add(new GradientStop{Offset=t,Color=ProtocolVisual.Tint(tone,(byte)Math.Round(peak*Math.Pow(1-t*t,3)))});
        return brush;
    }
    internal void PointTo(double position){
        hovered=-1;
        int nearest=(int)Math.Floor((position%6+6)%6+.5)%6;
        if(nearest!=LitIndex)Light(nearest);
    }
    void Light(int index){
        if(index<0)return;
        LitIndex=index;
        for(int i=0;i<buttons.Length;i++){
            bool active=i==index;
            var tile=buttons[i];
            tile.Scale=active?new(1.105f,1.105f,1):System.Numerics.Vector3.One;
            Color tone=ProtocolVisual.Tone(WheelGesture.Modes[i],model);
            var glow=lights[i];
            if(accessibility.HighContrast){
                glow.Opacity=0;
                tile.ClearValue(Control.BackgroundProperty);
                tile.ClearValue(Control.ForegroundProperty);
                tile.BorderThickness=new(active?3:1);
                tile.BorderBrush=tile.Foreground;
                continue;
            }
            Color surface=dark?Color.FromArgb(255,35,35,37):Color.FromArgb(255,250,250,251);
            Color fill=ProtocolTheme.Mix(surface,tone,active?(dark?.89:.85):(dark?.26:.22));
            tile.Background=new SolidColorBrush(fill);
            tile.Foreground=new SolidColorBrush(Dashboard.AccentInk(fill));
            tile.BorderThickness=new(0);
            glow.Fill=Diffuse(ProtocolTheme.Glow(tone,dark),dark?(byte)235:(byte)126);
            glow.Opacity=active?1:0;
        }
    }
    readonly Button confirm;
    readonly Action<int> wheelAction;
    readonly DualCircleOrb core=new(OrbSize.Core);
    internal void HandleMouseWheel(int delta){
        if(delta==0)return;
        wheelAction(delta>0?WheelGesture.Louder:WheelGesture.Quieter);
    }
    string? model;

    readonly ScaleTransform heightScale=new(){ScaleY=0};
    readonly SolidColorBrush fillBrush=new();
    readonly Storyboard orbit=new(){RepeatBehavior=RepeatBehavior.Forever};
    readonly RotateTransform outerRing=new();
    internal double OrbitAngle=>outerRing.Angle;
    internal float LitScale=>buttons[LitIndex].Scale.X;
    internal void Orbit(bool run){
        orbit.Stop();
        if(run && IsLoaded && ProtocolVisual.Motion && !accessibility.HighContrast)orbit.Begin();
    }
    readonly Storyboard levelMotion=new();
    readonly DoubleAnimation grow=new(){Duration=new Duration(TimeSpan.FromMilliseconds(95)),
        EasingFunction=new QuadraticEase{EasingMode=EasingMode.EaseOut}};
    readonly Windows.UI.ViewManagement.AccessibilitySettings accessibility=new();
    int selected=-1;
    internal double FillFraction {get;private set;}
    internal double VisibleFraction=>heightScale.ScaleY;
    internal Color FillColor=>fillBrush.Color;
    internal void BeginSelection(string? device,OutputMode active){
        selected=LitIndex=hovered=-1;model=device;
        Hold(0);
    }
    internal readonly TextBlock Hint=new(){FontSize=12,Opacity=.78,MaxWidth=412,TextTrimming=TextTrimming.CharacterEllipsis};
    static readonly string[] Names=["Xbox 360","DS4","DS5","直连","DSE","键盘"];
    internal OutputWheel(Action<int> command,bool illustration=false){
        ControlMetrics.FocusWithin(this);
        dark=ActualTheme==ElementTheme.Dark;
        var panel=new StackPanel{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,Spacing=6};
        // Scale the whole group together if the work area is narrower than the wheel.
        Children.Add(new Viewbox{Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly,Child=panel});
        var heading=new Grid{Width=WingSpan-2*ControlMetrics.Gap};
        profile.HorizontalAlignment=HorizontalAlignment.Left;
        profile.VerticalAlignment=VerticalAlignment.Center;
        heading.Children.Add(profile);
        var close=ControlMetrics.Command("取消");close.HorizontalAlignment=HorizontalAlignment.Right;
        close.Click+=(_,_)=>command(WheelGesture.Cancel);
        heading.Children.Add(close);
        if(!illustration)panel.Children.Add(heading);
        var stage=new Canvas{Width=404,Height=StageHeight,HorizontalAlignment=HorizontalAlignment.Center};
        var row=new Grid{Width=WingSpan,Height=StageHeight,Children={stage}};
        BuildWing(row,true);
        BuildWing(row,false);
        panel.Children.Add(row);
        void Put(FrameworkElement element,double x,double y){
            Canvas.SetLeft(element,x-element.Width/2);
            Canvas.SetTop(element,y-element.Height/2);
            stage.Children.Add(element);
        }
        foreach(double size in new[]{236d,152d}){
            var spin=size==236?outerRing:new RotateTransform();
            var ring=new Ellipse{Width=size,Height=size,StrokeThickness=1.7,Opacity=size==236?.60:.35,
                StrokeDashArray=new DoubleCollection{.15,3.8},StrokeDashCap=PenLineCap.Round,IsHitTestVisible=false,
                RenderTransform=spin,RenderTransformOrigin=new(.5,.5),Stroke=new SolidColorBrush(Color.FromArgb(255,131,143,157))};
            Put(ring,202,CenterY);
            var turn=new DoubleAnimation{From=0,To=size==236?360:-360,Duration=TimeSpan.FromSeconds(40)};
            Storyboard.SetTarget(turn,spin);Storyboard.SetTargetProperty(turn,"Angle");orbit.Children.Add(turn);
        }
        Loaded+=(_,_)=>Orbit(true);Unloaded+=(_,_)=>Orbit(false);
        if(illustration)ActualThemeChanged+=(_,_)=>PaintTheme(ActualTheme==ElementTheme.Dark);
        for(int i=0;i<buttons.Length;i++){
            int slot=i;
            var mode=WheelGesture.Modes[i];
            var glow=lights[i]=new Ellipse{Width=134,Height=134,IsHitTestVisible=false,Opacity=0};
            if(ProtocolVisual.Motion)glow.OpacityTransition=new ScalarTransition{Duration=TimeSpan.FromMilliseconds(120)};
            double angle=i*Math.PI/3;
            double x=202+Math.Sin(angle)*124,y=CenterY-Math.Cos(angle)*118;
            Put(glow,x,y);
            var button=buttons[i]=new Button{Content=ProtocolTheme.OutputShortName(mode),FontSize=13,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,
                Width=62,Height=62,MinWidth=0,Padding=new Thickness(0),CornerRadius=new CornerRadius(31),
                HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center};
            button.CenterPoint=new(31,31,0);
            button.UseSystemFocusVisuals=accessibility.HighContrast;
            if(ProtocolVisual.Motion)button.ScaleTransition=new Vector3Transition{Duration=TimeSpan.FromMilliseconds(155)};
            button.PointerEntered+=(_,_)=>{hovered=slot;Light(slot);};
            button.PointerExited+=(_,_)=>{if(hovered==slot){hovered=-1;Light(selected);}};
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button,ProtocolTheme.OutputFullName(mode));
            button.Click+=(_,_)=>{command(WheelGesture.Select+slot);command(WheelGesture.Confirm);};
            Put(button,x,y);
        }
        var center=new StackPanel{Spacing=2,HorizontalAlignment=HorizontalAlignment.Center};
        center.Children.Add(core);
        selection.HorizontalAlignment=level.HorizontalAlignment=HorizontalAlignment.Center;
        center.Children.Add(selection);
        center.Children.Add(level);
        gauge.Background=new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        gauge.Children.Add(new Border{Background=fillBrush,RenderTransform=heightScale,
            RenderTransformOrigin=new(0.5,1),IsHitTestVisible=false});
        Storyboard.SetTarget(grow,heightScale);
        Storyboard.SetTargetProperty(grow,"ScaleY");
        levelMotion.Children.Add(grow);
        center.VerticalAlignment=VerticalAlignment.Center;
        gauge.Children.Add(center);
        confirm=new Button{Content=gauge,Width=134,Height=134,Padding=new Thickness(0),
            HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch,
            CornerRadius=new CornerRadius(67)};
        confirm.Click+=(_,_)=>command(WheelGesture.Confirm);
        Put(confirm,202,CenterY);
        Hint.HorizontalAlignment=HorizontalAlignment.Center;
        if(!illustration)panel.Children.Add(Hint);
        Hint.MinHeight=18;
        PointerWheelChanged+=(_,e)=>{
            var props=e.GetCurrentPoint(this).Properties;
            if(props.IsHorizontalMouseWheel || props.MouseWheelDelta==0)return;
            HandleMouseWheel(props.MouseWheelDelta);
            e.Handled=true;
        };
        wheelAction=command;
        KeyDown+=(_,e)=>{
            int action=e.Key switch{
                VirtualKey.Escape=>WheelGesture.Cancel,VirtualKey.Enter=>WheelGesture.Confirm,
                VirtualKey.Right or VirtualKey.Down=>WheelGesture.Next,
                VirtualKey.Left or VirtualKey.Up=>WheelGesture.Prev,_=>0};
            if(action!=0){e.Handled=true;command(action);}
        };
    }
    internal void ApplyFont(FontFamily font){
        InterfaceFont.Apply(this,font);
    }
    internal void ApplyTheme(bool value,Window? window=null){
        if(window!=null)WindowChrome.ApplyRoundedBorderless(window,value);
        RequestedTheme=value?ElementTheme.Dark:ElementTheme.Light;
        Background=new SolidColorBrush(ProtocolTheme.SurfaceBase(value));
        PaintTheme(value);
    }
    void PaintTheme(bool value){
        dark=value;
        PaintWings();
        Light(LitIndex);
        if(selected>=0)PaintSelection(WheelGesture.Modes[selected]);
    }
    void PaintSelection(OutputMode mode){
        var tone=ProtocolVisual.Tone(mode,model);
        core.Update(model,mode,false,false,mode==OutputMode.Direct,dark:dark);
        fillBrush.Color=accessibility.HighContrast?Microsoft.UI.Colors.Transparent:ProtocolVisual.Tint(tone,dark?(byte)56:(byte)34);
        if(accessibility.HighContrast){
            selection.ClearValue(TextBlock.ForegroundProperty);
            confirm.ClearValue(Control.BorderBrushProperty);
        }else{
            selection.Foreground=new SolidColorBrush(ProtocolTheme.Label(mode,dark));
            confirm.BorderBrush=new SolidColorBrush(ProtocolVisual.Tint(tone,160));
        }
    }
    internal void Display(string title,int index,int rumble){
        profile.Text="输出轮盘 · "+title;
        selection.Text=Names[index];
        int percent=Math.Clamp(rumble,0,100);
        level.Text="震动 "+percent+"%";
        var mode=WheelGesture.Modes[index];
        if(selected!=index)PaintSelection(mode);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(confirm,"确认 "+selection.Text+" · "+level.Text);
        bool animate=selected>=0 && IsLoaded && ProtocolVisual.Motion;
        if(selected<0 || percent/100d!=FillFraction){
            double from=heightScale.ScaleY;
            levelMotion.Stop();
            FillFraction=heightScale.ScaleY=percent/100d;
            if(animate && Math.Abs(from-FillFraction)>.001){
                grow.From=from;
                grow.To=FillFraction;
                levelMotion.Begin();
            }
        }
        Hint.Text="";
        if(selected==index)return;
        PointTo(index);
        if(animate)ProtocolVisual.Pop(selection);
        selected=index;
    }
}
