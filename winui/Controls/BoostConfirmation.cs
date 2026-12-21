using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace D2X;

internal sealed partial class DualCircleOrb
{
    readonly FocusLight boostFade=new();
    DispatcherTimer? boostTimer;
    Profile? boostProfile;
    string? boostDevice;
    bool boostPress,boostActive;
    double boostLevel;
    internal bool BoostArmed=>boost.Pending!=BoostPending.None;
    internal double BoostLevel=>boostLevel;
    internal bool BoostFacesRed=>OutputAccent==ProtocolTheme.Boost(dark) &&
        (ClockOnOutput || (inBodyPath.Fill as SolidColorBrush)?.Color==OutputAccent);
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
        // Confirm, expiry and a reverse scroll consume Pending before we get here.
        bool showing=boostTimer?.IsEnabled==true;
        boost.Cancel();
        boostProfile=null;
        boostDevice=null;
        boostTimer?.Stop();
        if(!showing && !(instant && boostLevel>0))return;
        RefreshCursorHint();
        UpdateAccessibilityLabel(ResolveState());
        boostFade.Fade(boostLevel,0,190,PaintBoost,instant || !MotionAllowed);
    }

    void ShowBoost(){
        UpdateAccessibilityLabel(ResolveState());
        RefreshCursorHint();
        boostFade.Fade(boostLevel,1,210,PaintBoost,!MotionAllowed);
    }

    void PaintBoost(double progress){
        boostLevel=progress;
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
    bool active;
    internal void Render(Border surface,bool enabled,bool dark,bool highContrast,bool visible){
        bool changed=active!=enabled;
        active=enabled;
        brush.Color=ProtocolTheme.Boost(dark);
        surface.Background=brush;
        if(!visible || highContrast || !ProtocolVisual.Motion){
            fade.Stop();
            surface.Opacity=0;
            return;
        }
        // Layout, theme and device refreshes must not replay a completed pulse.
        if(!changed)return;
        fade.Stop();
        double from=surface.Opacity;
        if(!enabled){
            if(from>0)FadeOut(surface,from);
            return;
        }
        double peak=ProtocolTheme.BoostOpacity(dark);
        fade.Fade(0,1,260,t=>{
            surface.Opacity=from+(peak-from)*t;
            if(t==1)fade.Fade(0,1,180,hold=>{
                if(hold==1)FadeOut(surface,peak);
            });
        });
    }

    // Normalized progress preserves even a very faint interrupted tail.
    void FadeOut(Border surface,double from)=>fade.Fade(0,1,480,t=>surface.Opacity=from*(1-t));
}
