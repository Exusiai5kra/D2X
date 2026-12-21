using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace D2X;

internal sealed partial class DualCircleOrb
{
    readonly FocusLight boostFade=new();
    DispatcherTimer? boostTimer;
    TextBlock? boostText;
    Viewbox? boostBox;
    Profile? boostProfile;
    string? boostDevice;
    bool boostPress,boostActive;
    double boostLevel;
    internal bool BoostArmed=>boost.Pending!=BoostPending.None;
    internal string BoostCaption=>boostBox?.Visibility==Visibility.Visible?boostText!.Text:"";
    internal double BoostLevel=>boostLevel;
    internal bool BoostFacesRed=>OutputAccent==ProtocolTheme.Boost(dark) &&
        (ClockOnOutput || (inBodyPath.Fill as SolidColorBrush)?.Color==OutputAccent);
    internal bool BoostFits=>boostText is {IsTextTrimmed:false,ActualWidth:>0,ActualHeight:>0} &&
        boostBox is {ActualWidth:>0,ActualHeight:>0};
    string BoostHint=>!BoostArmed?"":boost.Pending==BoostPending.PendingEnable?
        " · 点击确认开启超频":" · 点击确认关闭超频";
    bool BoostFace(HitZone zone)=>zone==(ClockOnOutput?HitZone.Output:HitZone.Input);

    internal void CheckBoostContext(Profile profile,OverclockResult state){
        if(boostProfile!=null && (!ReferenceEquals(profile,boostProfile) || boostDevice!=state.DeviceId ||
            boostActive!=state.Active))CancelBoost();
    }

    internal void ScrollBoost(int delta,Profile profile,OverclockResult state){
        if(paused || waiting || !IsLoaded || delta==0 || pressedZone!=HitZone.None)return;
        CheckBoostContext(profile,state);
        boostProfile=profile;
        boostDevice=state.DeviceId;
        boostActive=state.Active;
        PulseOverclockTick();
        bool pending=BoostArmed;
        boost.Scroll(delta,state.Active,Environment.TickCount64);
        if(pending==BoostArmed)return;
        if(!BoostArmed){CancelBoost();return;}

        ClearAuto();
        StopSweep();
        ShowBoost();
        boostTimer??=CreateTimeout();
        boostTimer.Interval=TimeSpan.FromMilliseconds(BoostConfirmation.TimeoutMs);
        boostTimer.Start();
    }

    DispatcherTimer CreateTimeout(){
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(BoostConfirmation.TimeoutMs)};
        timer.Tick+=(_,_)=>{
            if(boost.Expire(Environment.TickCount64))CancelBoost();
            else timer.Interval=TimeSpan.FromMilliseconds(16);
        };
        return timer;
    }

    void ConfirmBoost(){
        var enable=boost.Confirm(boostActive,Environment.TickCount64);
        CancelBoost();
        if(enable.HasValue)BoostConfirmed?.Invoke(enable.Value);
    }

    internal void CancelBoost(bool instant=false){
        boost.Cancel();
        boostProfile=null;
        boostDevice=null;
        boostTimer?.Stop();
        if(boostBox?.Visibility!=Visibility.Visible)return;
        RefreshCursorHint();
        UpdateAccessibilityLabel(ResolveState());
        boostFade.Fade(boostLevel,0,190,PaintBoost,instant || !MotionAllowed);
    }

    void ShowBoost(){
        // Limit the text box to the inscribed area, away from the other face's cutout.
        bool ring=ClockOnOutput;
        bool off=boost.Pending==BoostPending.PendingDisable;
        boostText??=new TextBlock{TextAlignment=TextAlignment.Center,FontSize=16,
            FontWeight=Microsoft.UI.Text.FontWeights.Bold,IsTextScaleFactorEnabled=false};
        boostBox??=new Viewbox{Child=boostText,IsHitTestVisible=false,Stretch=Stretch.Uniform,
            RenderTransformOrigin=new(.5,.5),RenderTransform=new ScaleTransform()};
        var parent=ring?outputFace:inputFace;
        if(boostBox.Parent!=parent){
            (boostBox.Parent as Canvas)?.Children.Remove(boostBox);
            parent.Children.Add(boostBox);
        }
        boostText.Text=off?"Boost\noff":ring?"Click to\nBoost":"Boost?";
        boostText.Foreground=AccessSettings.HighContrast?
            (Brush)Application.Current.Resources[ring?"SystemControlForegroundBaseHighBrush":"SystemControlBackgroundChromeMediumLowBrush"]:
            new SolidColorBrush(ring?(dark?Microsoft.UI.Colors.White:ProtocolTheme.Rgb(75,15,18)):Microsoft.UI.Colors.White);
        boostBox.Width=ring?44:off?35:45;
        boostBox.Height=ring?36:off?32:20;
        Canvas.SetLeft(boostBox,(ring?ox:ix-(off?7:4))-boostBox.Width/2);
        Canvas.SetTop(boostBox,(ring?oy:iy-7)-boostBox.Height/2);
        boostBox.Visibility=Visibility.Visible;
        UpdateAccessibilityLabel(ResolveState());
        RefreshCursorHint();
        boostBox.Opacity=boostLevel;
        boostFade.Fade(boostLevel,1,210,PaintBoost,!MotionAllowed);
    }

    void PaintBoost(double progress){
        boostLevel=progress;
        boostBox!.Opacity=progress;
        var pose=(ScaleTransform)boostBox.RenderTransform;
        pose.ScaleX=pose.ScaleY=.88+.12*progress;
        inGlyphFillPath!.Opacity=inGlyphStrokePath!.Opacity=(1-SmoothStep(3*swap))*(1-progress);
        if(!AccessSettings.HighContrast && outBodyPath.Fill==routeInk){
            var red=ProtocolTheme.Boost(dark);
            var input=ProtocolTheme.Mix(ProtocolTheme.InputColor(model,paused,waiting),red,progress);
            var output=ProtocolTheme.Mix(tintTo,red,progress);
            ((SolidColorBrush)inBodyPath.Fill).Color=input;
            foreach(var stop in strip)stop.Color=output;
            // WinUI caches the realized radial brush. Rebind it at the endpoints so that
            // the glow cannot retain the old hue after a pointer hover or interrupted fade.
            if(progress==0 || progress==1){
                inputGlow!.Fill=CreateGlow(input,dark);
                outputGlow!.Fill=CreateGlow(output,dark,ClockOnOutput);
            }else{
                TintGlow(inputGlow!.Fill,input);
                TintGlow(outputGlow!.Fill,output);
            }
        }
        if(progress==0)boostBox.Visibility=Visibility.Collapsed;
    }

    void TintGlow(Brush brush,Windows.UI.Color tone){
        if(brush is not RadialGradientBrush gradient)return;
        var tint=ProtocolTheme.Glow(tone,dark);
        foreach(var stop in gradient.GradientStops)stop.Color=ProtocolTheme.WithAlpha(tint,stop.Color.A);
    }
}

// Drive both the dashboard and Gallery with the same interruptible opacity curve.
internal sealed class BoostTint
{
    readonly FocusLight fade=new();
    readonly SolidColorBrush brush=new();
    double target;
    internal void Render(Border surface,bool enabled,bool dark,bool highContrast,bool visible){
        brush.Color=ProtocolTheme.Boost(dark);
        surface.Background=brush;
        double level=enabled && visible && !highContrast?ProtocolTheme.BoostOpacity(dark):0;
        // Normalize so the animation helper's small-delta shortcut never rounds away
        // the tail of a low-opacity fade when direction changes twice in quick succession.
        double from=surface.Opacity;
        if(!visible || highContrast || !ProtocolVisual.Motion || Math.Abs(from-level)<1e-7){
            fade.Stop();surface.Opacity=level;target=level;
            return;
        }
        if(target==level)return;
        target=level;
        fade.Stop();
        fade.Fade(0,1,level>0?420:380,t=>surface.Opacity=from+(level-from)*t);
    }
}
