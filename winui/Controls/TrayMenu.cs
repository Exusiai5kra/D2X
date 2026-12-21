using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.System;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace D2X;

// Shared by the popup and the Gallery. Only the host can execute a command.
internal sealed partial class TrayMenu : Grid
{
    // Client size only. The desktop host adds its native non-client frame.
    internal const int MenuWidth=246,MenuHeight=230;
    const int PreviewInset=16;
    const double Lift=6;
    readonly AccessibilitySettings access=new();
    readonly UISettings system=new();
    readonly TranslateTransform pose=new(){Y=Lift};
    readonly StackPanel body=new(){Opacity=0,IsHitTestVisible=false};
    readonly Border? previewCard;
    internal bool HighContrast=>access.HighContrast;
    readonly Ellipse dot=new(){Width=9,Height=9};
    readonly TextBlock heading=new(){FontSize=13,TextTrimming=TextTrimming.CharacterEllipsis,MaxLines=1,
        VerticalAlignment=VerticalAlignment.Center,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold};
    readonly Border divider=new(){Height=1,Margin=new(10,5,10,5)};
    readonly FontIcon[] icons=new FontIcon[4];
    readonly TextBlock[] labels=new TextBlock[4];
    readonly Button[] buttons=new Button[4];
    readonly Action dismiss;
    bool dark,opening;
    long started;
    double fromY,fromOpacity;
    Action? completed;
    internal TrayMenu(Action<int> choose,Action dismiss,bool preview=false){
        this.dismiss=dismiss;
        body.RenderTransform=pose;
        if(preview){
            Width=MenuWidth+2*PreviewInset;Height=MenuHeight+2*PreviewInset;
            Padding=new(PreviewInset);
            previewCard=new Border{CornerRadius=new(14),BorderThickness=new(1),Padding=new(6),Child=body};
            Children.Add(previewCard);
        }else{
            // Stretch the opaque root to the actual client, including fractional DPI rounding.
            Padding=new(7);
            Children.Add(body);
        }
        var header=new Grid{Height=42,ColumnSpacing=10,Padding=new(13,0,10,0)};
        header.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        header.ColumnDefinitions.Add(new());
        Grid.SetColumn(heading,1);header.Children.Add(dot);header.Children.Add(heading);
        body.Children.Add(header);
        string[] names=["快捷面板","完整面板","暂停转换","退出 D2X"];
        string[] glyphs=["\uE8A7","\uE740","\uE769","\uE7E8"];
        for(int i=0;i<4;i++){
            int index=i;
            if(i==3)body.Children.Add(divider);
            var icon=icons[i]=new FontIcon{FontFamily=new FontFamily("Segoe Fluent Icons"),FontSize=16,Glyph=glyphs[i],Width=20};
            var label=labels[i]=new TextBlock{Text=names[i],FontSize=14,VerticalAlignment=VerticalAlignment.Center};
            var button=buttons[i]=new Button{
                Style=(Style)Application.Current.Resources["SubtleButtonStyle"],
                HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Left,
                Height=40,Padding=new(10,0,10,0),CornerRadius=new(9),BorderThickness=new(0),
                Content=new StackPanel{Orientation=Orientation.Horizontal,Spacing=12,Children={icon,label}}
            };
            button.Click+=(_,_)=>choose(index+1);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button,names[i]);
            body.Children.Add(button);
        }
        buttons[3].PointerEntered+=(_,_)=>Warn(true);
        buttons[3].PointerExited+=(_,_)=>Warn(false);

        PreviewKeyDown+=(_,e)=>{
            if(DismissKey(e.Key)){e.Handled=true;return;}
            if(e.Key is not (VirtualKey.Up or VirtualKey.Down))return;
            int i=Array.FindIndex(buttons,b=>b.FocusState!=FocusState.Unfocused);
            buttons[(i+(e.Key==VirtualKey.Down?1:3))%4].Focus(FocusState.Keyboard);
            e.Handled=true;
        };
        Unloaded+=(_,_)=>Stop();
    }
    internal bool DismissKey(VirtualKey key){
        if(key!=VirtualKey.Escape)return false;
        dismiss();return true;
    }
    internal void FocusFirst()=>buttons[0].Focus(FocusState.Programmatic);
    void Warn(bool hover){
        if(!access.HighContrast && hover)
            buttons[3].Foreground=new SolidColorBrush(dark?ProtocolTheme.DS4Hi:ProtocolTheme.DS4DarkText);
        else buttons[3].ClearValue(Control.ForegroundProperty);
    }
    internal void Paint(string name,OutputMode mode,bool paused,bool night,FontFamily font){
        dark=night;
        RequestedTheme=night?ElementTheme.Dark:ElementTheme.Light;
        bool high=access.HighContrast;
        var ink=system.GetColorValue(UIColorType.Foreground);
        var edge=new SolidColorBrush(high?ink:ProtocolTheme.CapsuleBorder(night));
        var surface=new SolidColorBrush(high?system.GetColorValue(UIColorType.Background):ProtocolTheme.CapsuleSurface(night));
        divider.Background=edge;
        if(previewCard!=null){
            previewCard.Background=surface;
            previewCard.BorderBrush=edge;
            previewCard.Shadow=high?null:new ThemeShadow();
            previewCard.Translation=new(0,0,high?0:16);
        }else Background=surface;
        dot.Fill=new SolidColorBrush(high?ink:paused?ProtocolTheme.MutedGray:ProtocolTheme.Label(mode,night));
        heading.Text=paused?"已暂停":name+" · "+(mode==OutputMode.Direct?"直连":mode==OutputMode.Keyboard?"键盘":mode.ToString());
        heading.FontFamily=font;
        heading.Foreground=new SolidColorBrush(high?ink:night?Microsoft.UI.Colors.White:ProtocolTheme.DeepInk);
        icons[2].Glyph=paused?"\uE768":"\uE769";
        labels[2].Text=paused?"恢复运行":"暂停转换";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(buttons[2],labels[2].Text);
        foreach(var label in labels)label.FontFamily=font;
        Warn(false);
    }

    internal void Animate(bool show,Action? done=null){
        Stop();
        opening=show;completed=done;
        fromY=pose.Y;fromOpacity=body.Opacity;
        body.IsHitTestVisible=show;
        if(!ProtocolVisual.Motion || (show?fromOpacity==1:fromOpacity==0)){Finish();return;}
        started=System.Diagnostics.Stopwatch.GetTimestamp();
        CompositionTarget.Rendering+=Frame;
    }
    void Frame(object? sender,object args){
        double t=System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds/(opening?200:130);
        if(t>=1){Finish();return;}
        double u=1-t;
        double fade=1-u*u;
        pose.Y=fromY+((opening?0:Lift)-fromY)*fade;
        body.Opacity=fromOpacity+((opening?1:0)-fromOpacity)*fade;
    }
    internal void Stop(){
        CompositionTarget.Rendering-=Frame;
        completed=null;
    }
    void Finish(){
        var done=completed;Stop();
        body.Opacity=opening?1:0;
        pose.Y=opening?0:Lift;
        done?.Invoke();
    }
#if D2X_CHECKS
    internal (double Y,double Opacity) Pose=>(pose.Y,body.Opacity);
    internal bool OpaqueRoot=>previewCard==null && Background is SolidColorBrush {Color.A:255,Opacity:1} &&
        Opacity==1 && Margin==new Thickness(0) && BorderThickness==new Thickness(0) &&
        CornerRadius.TopLeft==0 && Shadow==null && StationaryRoot && body.RenderTransform==pose;
    // WinUI can expose an identity transform even when no local value was set.
    internal bool StationaryRoot=>RenderTransform is not {} transform ||
        transform.TransformPoint(new(0,0))==new Windows.Foundation.Point(0,0) &&
        transform.TransformPoint(new(1,0))==new Windows.Foundation.Point(1,0) &&
        transform.TransformPoint(new(0,1))==new Windows.Foundation.Point(0,1);
    internal Button Item(int i)=>buttons[i];
    internal bool Matches(bool night,bool paused)=>(previewCard!=null?
        previewCard.BorderBrush is SolidColorBrush edge && edge.Color==ProtocolTheme.CapsuleBorder(night) &&
        previewCard.CornerRadius.TopLeft==14 && previewCard.BorderThickness==new Thickness(1):OpaqueRoot) &&
        (previewCard?.Background??Background) is SolidColorBrush bg && bg.Color==ProtocolTheme.CapsuleSurface(night) &&
        labels[2].Text==(paused?"恢复运行":"暂停转换") && heading.Text.Length>0 && !heading.IsTextTrimmed;
#endif
}
