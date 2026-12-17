using System;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.System;
using Windows.UI;

namespace ControllerHelper;

public partial class App
{
    Window? wheelWindow;
    OutputWheel? wheelView;
    Profile? wheelTarget;
    long wheelDeadline;
    int wheelIndex,wheelLevel;
    internal bool WheelOpen=>wheelTarget!=null;
    internal void OpenWheel(){
        if(WheelOpen){CloseWheel();return;}
        if(Paused || Busy || quitting || engine?.GameBarFocused==true || full.TestingAxes || padPanel?.Map?.Listening==true)return;
        if(wheelWindow==null){
            wheelView=new OutputWheel(WheelCommand);
            wheelWindow=new Window{Title="ControllerHelper · 输出轮盘",Content=wheelView};
            var window=wheelWindow.AppWindow;
            window.IsShownInSwitchers=false;
            var presenter=(OverlappedPresenter)window.Presenter;
            presenter.IsResizable=presenter.IsMinimizable=presenter.IsMaximizable=false;
            presenter.SetBorderAndTitleBar(true,false);
            presenter.IsAlwaysOnTop=!Testing;
            window.Closing+=(_,e)=>{if(!quitting){e.Cancel=true;CloseWheel();}};
        }
        wheelTarget=active??Config.Profiles[0];
        wheelIndex=Array.IndexOf(WheelGesture.Modes,wheelTarget.Mode);
        wheelLevel=wheelTarget.Rumble;
        wheelView!.BeginSelection(engine?.Current.Model,wheelTarget.Mode);
        wheelView.RequestedTheme=dark?ElementTheme.Dark:ElementTheme.Light;
        wheelView.ApplyFont(compact.FontFamily);
        UpdateWheel();
        UpdatePadRouting();
        Shell.Place(wheelWindow,464,398,false,Testing);
        wheelWindow.AppWindow.Show(false);
    }
    void CloseWheel(){
        if(!WheelOpen)return;
        engine?.Rumble.ClosePreview();
        wheelTarget=null;
        wheelWindow!.AppWindow.Hide();
        UpdatePadRouting();
    }
    void UpdateWheel(){
        wheelDeadline=Environment.TickCount64+15000;
        if(engine is {} device)device.Rumble.SetPreview(device.Desired,wheelLevel);
        wheelView!.Display(wheelTarget!.Title,wheelIndex,wheelLevel);
    }
    bool WheelValid()=>!Paused && !Busy && engine?.GameBarFocused!=true &&
        ReferenceEquals(wheelTarget,active??Config.Profiles[0]) && Config.Profiles.Exists(p=>ReferenceEquals(p,wheelTarget));
    void CheckWheel(long now,Status status){
        if(WheelOpen && (now>=wheelDeadline || !WheelValid() || status.OverlayInput))CloseWheel();
    }
    void WheelCommand(int command){
        if(wheelTarget is not {} target)return;
        if(!WheelValid() || command==WheelGesture.Cancel){CloseWheel();return;}
        var modes=WheelGesture.Modes;
        switch(command){
            case WheelGesture.Confirm:
                CloseWheel();
                var next=modes[wheelIndex];
                if(next==target.Mode && target.Rumble==wheelLevel)return;
                target.Rumble=wheelLevel;
                if(ReferenceEquals(target,Edited))Mode(next);
                else{
                    RememberMode(target,next);
                    target.Mode=next;
                    Change();
                }
                return;
            case WheelGesture.Next:wheelIndex=(wheelIndex+1)%modes.Length;break;
            case WheelGesture.Prev:wheelIndex=(wheelIndex+modes.Length-1)%modes.Length;break;
            case WheelGesture.Louder:wheelLevel=Math.Min(100,wheelLevel+5);break;
            case WheelGesture.Quieter:wheelLevel=Math.Max(0,wheelLevel-5);break;
            case WheelGesture.Test:
                wheelDeadline=Environment.TickCount64+15000;
                wheelView!.Hint.Text=Pulse();
                return;
            default:
                int i=command-WheelGesture.Select;
                if(i<0 || i>=modes.Length)return;
                wheelIndex=i;
                break;
        }
        UpdateWheel();
    }
}

internal sealed class OutputWheel : Grid
{
    readonly Button[] buttons=new Button[WheelGesture.Modes.Length];
    readonly TextBlock profile=new(){FontSize=15,TextTrimming=TextTrimming.CharacterEllipsis,MaxWidth=330};
    readonly TextBlock selection=new(){FontSize=19,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold};
    readonly TextBlock level=new(){FontSize=13};
    readonly Grid gauge=new(){CornerRadius=new CornerRadius(66)};
    readonly Line ray=new(){StrokeThickness=3,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
    readonly Button confirm;
    readonly DualCircleOrb core=new(OrbSize.Core);
    string? model;
    OutputMode current;
    readonly ScaleTransform heightScale=new(){ScaleY=0};
    readonly SolidColorBrush fillBrush=new();
    readonly Storyboard levelMotion=new();
    readonly DoubleAnimation grow=new(){Duration=new Duration(TimeSpan.FromMilliseconds(95)),
        EasingFunction=new QuadraticEase{EasingMode=EasingMode.EaseOut}};
    readonly Windows.UI.ViewManagement.AccessibilitySettings accessibility=new();
    int selected=-1;
    internal double FillFraction {get;private set;}
    internal double VisibleFraction=>heightScale.ScaleY;
    internal Color FillColor=>fillBrush.Color;
    internal void BeginSelection(string? device,OutputMode active){
        selected=-1;model=device;current=active;
    }
    internal readonly TextBlock Hint=new(){FontSize=12,Opacity=.78};
    static readonly string[] Names=["Xbox 360","DS4","DS5","直连","DSE","键盘"];
    internal OutputWheel(Action<int> command,bool illustration=false){
        if(!illustration)FollowTheme();
        var panel=new StackPanel{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,Spacing=6};
        Children.Add(panel);
        var heading=new Grid{Width=412};
        profile.VerticalAlignment=VerticalAlignment.Center;
        heading.Children.Add(profile);
        var close=new Button{Content="取消",HorizontalAlignment=HorizontalAlignment.Right};
        close.Click+=(_,_)=>command(WheelGesture.Cancel);
        heading.Children.Add(close);
        if(!illustration)panel.Children.Add(heading);
        var stage=new Canvas{Width=404,Height=304,HorizontalAlignment=HorizontalAlignment.Center};
        panel.Children.Add(stage);
        void Put(FrameworkElement element,double x,double y){
            Canvas.SetLeft(element,x-element.Width/2);
            Canvas.SetTop(element,y-element.Height/2);
            stage.Children.Add(element);
        }
        var ring=new Ellipse{Width=236,Height=236,StrokeThickness=1,Opacity=.38,
            Stroke=new SolidColorBrush(Color.FromArgb(255,131,143,157))};
        Put(ring,202,152);
        Put(new Ellipse{Width=152,Height=152,StrokeThickness=1,Opacity=.23,Stroke=ring.Stroke},202,152);
        stage.Children.Add(ray);
        for(int i=0;i<buttons.Length;i++){
            int slot=i;
            var mode=WheelGesture.Modes[i];
            var face=ProtocolVisual.Face(mode,ProtocolTheme.OutputShortName(mode),true);
            var button=buttons[i]=new Button{Content=face,Width=58,Height=58,MinWidth=0,Padding=new Thickness(0),CornerRadius=new CornerRadius(29)};
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button,ProtocolTheme.OutputFullName(mode));
            button.Click+=(_,_)=>{command(WheelGesture.Select+slot);command(WheelGesture.Confirm);};
            double angle=i*Math.PI/3;
            Put(button,202+Math.Sin(angle)*118,152-Math.Cos(angle)*118);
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
        Put(confirm,202,152);
        Hint.HorizontalAlignment=HorizontalAlignment.Center;
        if(!illustration)panel.Children.Add(Hint);
        Hint.MinHeight=18;
        PointerWheelChanged+=(_,e)=>{
            command(e.GetCurrentPoint(this).Properties.MouseWheelDelta<0?WheelGesture.Next:WheelGesture.Prev);
            e.Handled=true;
        };
        KeyDown+=(_,e)=>{
            int action=e.Key switch{
                VirtualKey.Escape=>WheelGesture.Cancel,VirtualKey.Enter=>WheelGesture.Confirm,
                VirtualKey.Right or VirtualKey.Down=>WheelGesture.Next,
                VirtualKey.Left or VirtualKey.Up=>WheelGesture.Prev,_=>0};
            if(action!=0){e.Handled=true;command(action);}
        };
    }
    internal void ApplyFont(FontFamily font){
        profile.FontFamily=selection.FontFamily=level.FontFamily=Hint.FontFamily=font;
    }
    void FollowTheme(){
        void Refresh()=>Background=new SolidColorBrush(ActualTheme==ElementTheme.Dark?
            Color.FromArgb(255,32,32,32):Color.FromArgb(255,245,245,245));
        ActualThemeChanged+=(_,_)=>Refresh();
        Refresh();
    }
    internal void Display(string title,int index,int rumble){
        profile.Text="输出轮盘   ·   "+title;
        selection.Text=Names[index];
        int percent=Math.Clamp(rumble,0,100);
        level.Text="震动 "+percent+"%";
        var mode=WheelGesture.Modes[index];
        var color=ProtocolVisual.Tone(mode,model);
        core.Update(model,mode,false,false,mode==OutputMode.Direct,dark:ActualTheme==ElementTheme.Dark);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(confirm,"确认 "+selection.Text+" · "+level.Text);
        fillBrush.Color=accessibility.HighContrast?Microsoft.UI.Colors.Transparent:ProtocolVisual.Tint(color,56);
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
        double angle=index*Math.PI/3;
        ray.X1=202+70*Math.Sin(angle);ray.Y1=152-70*Math.Cos(angle);
        ray.X2=202+86*Math.Sin(angle);ray.Y2=152-86*Math.Cos(angle);
        ray.Stroke=new SolidColorBrush(color);
        if(!accessibility.HighContrast)confirm.BorderBrush=new SolidColorBrush(ProtocolVisual.Tint(color,160));
        for(int i=0;i<buttons.Length;i++){
            var node=WheelGesture.Modes[i];
            ProtocolVisual.Select(buttons[i],node,i==index,animate,model);
            if(i!=index && current==node && !accessibility.HighContrast)
                buttons[i].BorderBrush=new SolidColorBrush(ProtocolVisual.Tint(ProtocolVisual.Tone(node,model),120));
        }
        if(animate)ProtocolVisual.Pop(selection);
        selected=index;
    }
}
