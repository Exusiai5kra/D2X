using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System.Diagnostics;
using System.Collections.Generic;

namespace D2X;

public sealed partial class Dashboard
{
    internal DualCircleOrb? heroOrb;
    internal bool Presenting {get;private set;}
    internal void SetActivePresentation(bool active){
        if(Presenting==active)return;
        Presenting=active;
        if(!active)StopTakeoverWave();
        UpdateMicMonitor(active && (editor?Tab==SoundPage:Map==null));
        if(editor){
            UpdateRadar(active && Tab==OverviewPage);
            if(active && Tab==OverviewPage)SyncLinks(true);
        }
        if(!editor)UpdateRadar(active);
        if(active){
            app.RefreshOverclock();
            RefreshNotice(app.CurrentStatus);
            return;
        }
        SettleAdminIsland();
        if(!editor){FinishCaption();ResetShade();}
        FinishSheetMotion();
        heroOrb?.Dismiss();
        SetKeyPreview(false);
        if(TestingAxes)SetAxisTest(false,false);
        Map?.StopListening();
        ExitPad();
        ResetHero();
    }
    int heroDown;
    bool testingHaptics;
    (string Name,OutputMode Mode,bool Paused,bool Released,string Model)? heroSource;
    void ConnectHero(){
        var orb=heroOrb=new DualCircleOrb(OrbSize.Hero);
        (editor?LiveRoute:QuickRoute).Children.Add(orb);
        if(!App.GalleryMode){
            orb.InputClicked+=TestHero;
            orb.PauseClicked+=()=>{if(!app.Busy && !app.WheelOpen && !QuickSchemeOpen)app.TogglePause();};
        }
        if(!App.GalleryMode)orb.OutputClicked+=ToggleRoute;
        orb.AutomationClicked+=ToggleAutomation;
        orb.OptionsClicked+=ShowOrbOptions;
        orb.RefreshClicked+=()=>{if(!app.Busy && !app.WheelOpen && !QuickSchemeOpen)app.full?.RefreshProcessSky();};
        orb.OverclockScrolled+=ScrollOverclock;
        orb.BoostConfirmed+=ConfirmOverclock;
        if(!App.GalleryMode)orb.ModeScrolled+=delta=>ScrollRoute(delta,Environment.TickCount64);
        if(!editor){
            DeviceCard.Unloaded+=(_,_)=>ResetHero();
            return;
        }
        KeyChips.SizeChanged+=(_,_)=>{
            KeyChips.Clip=new RectangleGeometry{Rect=new(0,0,KeyChips.ActualWidth,26)};
        };
        orb.LayoutSettled+=ReflowApps;
        ProcessSky.SizeChanged+=(_,_)=>ReflowApps();
        OrbBox.SizeChanged+=(_,_)=>ReflowApps();
        ExitKey.Children.Add(KeyLine.Picture(Profile.Sources[2],false,18));
        PreviewKeys.Click+=(_,_)=>SetKeyPreview(!TestingKeys);

        LiveCard.Unloaded+=(_,_)=>{SetKeyPreview(false);ResetHero();};
        ResetHero();
    }
    internal bool TestingKeys {get;private set;}
    internal void SetKeyPreview(bool on){
        if(TestingKeys==on || on && (app.Busy || app.Paused || app.WheelOpen || !editor || Tab!=JournalPage))return;
        TestingKeys=on;
        ResetHero();
        PreviewKeys.Content=on?"结束预览":"预览按键";
        PreviewKeys.Style=(Style)Application.Current.Resources[on?"AccentButtonStyle":"CommandButton"];
        PreviewHint.Visibility=on?Visibility.Visible:Visibility.Collapsed;
        if(on)CancelFreeCursor();
        app.UpdatePadRouting();
    }
    (bool Managed,bool Failure,bool Dark,bool HighContrast)? shieldState;
    internal TextBlock ShieldTip {get;}=new(){
        TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.NoWrap,FontSize=13
    };
    readonly FocusLight shieldFade=new();
    void PaintShield(bool managed,bool dark){
        if(!editor)return;
        bool failure=hideFailure!=null;
        managed&=!failure;
        var state=(managed,failure,dark,access.HighContrast);
        if(shieldState==state)return;
        bool animate=shieldState is {} prior && prior.Dark==dark && Presenting && IsLoaded && ProtocolVisual.Motion;
        shieldState=state;
        shieldFade.Stop();
        var oldInk=(ShieldIcon.Foreground as SolidColorBrush)?.Color;
        var oldBase=(ManageDevice.Background as SolidColorBrush)?.Color;
        double opacity=ShieldIcon.Opacity;
        bool lit=!access.HighContrast && (managed || failure);
        var color=failure?HideWarningColor(dark):ProtocolTheme.Label(OutputMode.XInput,dark);
        var tint=ProtocolVisual.Tint(color,dark?(byte)50:(byte)32);
        ShieldIcon.ClearValue(FontIcon.ForegroundProperty);
        var ink=lit?color:(ShieldIcon.Foreground as SolidColorBrush)?.Color;
        var surface=lit?tint:(DockPill.Background as SolidColorBrush)?.Color;
        double target=managed || failure?1:.7;
        void Finish(){
            if(lit)ShieldIcon.Foreground=new SolidColorBrush(color);
            else ShieldIcon.ClearValue(FontIcon.ForegroundProperty);
            ManageDevice.Background=lit?new SolidColorBrush(tint):DockPill.Background;
            ShieldIcon.Opacity=target;
        }
        if(animate && oldInk is {} a && oldBase is {} b && ink is {} c && surface is {} d){
            var glyph=new SolidColorBrush(a);
            var plate=new SolidColorBrush(b);
            ShieldIcon.Foreground=glyph;
            ManageDevice.Background=plate;
            shieldFade.Fade(0,1,145,t=>{
                if(t==1){Finish();return;}
                glyph.Color=ProtocolTheme.Mix(a,c,t);
                plate.Color=ProtocolTheme.Mix(b,d,t);
                ShieldIcon.Opacity=opacity+(target-opacity)*t;
            });
        }else Finish();
        string title="隐藏实体手柄(HidHide)"+(managed?"（正在生效）":failure?"（未生效）":"");
        ShieldTip.Text=title+"\n使用虚拟输出时，游戏出现重复输入时开启。";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(ManageDevice,title);
        if(ToolTipService.GetToolTip(ManageDevice) is not ToolTip)
            ToolTipService.SetToolTip(ManageDevice,new ToolTip{Content=ShieldTip,MaxWidth=520,HorizontalContentAlignment=HorizontalAlignment.Center});
    }
    Canvas KeyChips=>HeldKeys;
    sealed class PressChip(Border view,int key,double width,long now){
        internal readonly Border View=view;
        internal readonly int Key=key;
        internal readonly double Width=width;
        internal readonly long Born=now;
        internal long Shift=now,Exit;
        internal double From=-12,To,X=-12;
    }
    readonly List<PressChip> chips=new();
    internal int HeroPreviewCount=>chips.Count;
    internal int KeyAt(int index)=>chips[index].Key;
    internal double KeyLeft(int index)=>chips[index].X;


    void AddPress(int key,long now){
        const double width=24;
        var chip=new Border{Width=width,Height=24,Opacity=0,
            Child=KeyLine.Picture(Profile.Sources[key],false,24)};
        Canvas.SetTop(chip,1);
        if(chips.Count==0)CompositionTarget.Rendering+=AnimatePresses;
        // Bound memory even when a whole report arrives between two render frames.
        if(chips.Count>=32)RemovePress(chips.Count-1);
        foreach(var older in chips){
            older.From=older.X;
            older.To+=width+6;
            older.Shift=now;
        }
        chips.Insert(0,new(chip,key,width,now));
        KeyChips.Children.Add(chip);
    }
    void RemovePress(int i){
        KeyChips.Children.Remove(chips[i].View);
        chips.RemoveAt(i);
    }
    void AnimatePresses(object? sender,object args){
        long now=Stopwatch.GetTimestamp();
        double width=KeyChips.ActualWidth;
        bool motion=ProtocolVisual.Motion;
        for(int i=chips.Count-1;i>=0;i--){
            var chip=chips[i];
            double age=Stopwatch.GetElapsedTime(chip.Born,now).TotalMilliseconds;
            bool end=width>0 && chip.To+chip.Width>=width-2;
            if(chip.Exit==0 && (end || age>=1550))chip.Exit=now;
            double exit=chip.Exit==0?0:motion?Math.Min(1,Stopwatch.GetElapsedTime(chip.Exit,now).TotalMilliseconds/430):1;
            if(exit>=1){RemovePress(i);continue;}
            double t=motion?Math.Min(1,Stopwatch.GetElapsedTime(chip.Shift,now).TotalMilliseconds/205):1;
            double dest=end?Math.Min(chip.To,Math.Max(chip.From,width-chip.Width)):chip.To;
            chip.X=dest+(chip.From-dest)*(1-t)*(1-t)*(1-t);
            Canvas.SetLeft(chip.View,chip.X);
            double enter=motion?Math.Min(1,age/145):1;
            chip.View.Opacity=enter*(1-exit*exit*(3-2*exit));
        }
        if(chips.Count==0)CompositionTarget.Rendering-=AnimatePresses;
    }
    void ResetHero(){
        CompositionTarget.Rendering-=AnimatePresses;
        chips.Clear();
        HeldKeys?.Children.Clear();
        heroDown=0;
        heroSource=null;

    }
    async void TestHero(){
        if(app.Busy || app.WheelOpen || testingHaptics)return;
        bool direct=!app.Paused && lastOverviewStatus.Released;
        heroOrb!.FireSignalPulse(!direct);
        if(!direct){
            Feedback(app.Pulse());
            if(!app.Paused && lastOverviewStatus.Virtual && app.DesiredRumble>0)heroOrb.TriggerRumbleShake(240);
            return;
        }
        int strength=(app.active??app.Config.Profiles[0]).Rumble;
        if(strength==0){Feedback("震动已关闭 · 0%");return;}
        if(App.Testing){Feedback("直连 · 四声道触觉测试");return;}
        testingHaptics=true;
        try{
            Feedback("正在测试左右触觉…");
            Feedback(await Task.Run(()=>QuadHaptics.PlayQuadHapticsTest(strength)));
        }catch(Exception ex){Feedback("触觉测试失败 · "+ex.Message);}
        finally{testingHaptics=false;}
    }
    long resumeUntil;
    void PaintHero(Status s,bool dark){
        if(heroOrb is not {} orb)return;
        orb.CheckBoostContext(LiveScheme,app.ClockState);
        if(app.Paused)resumeUntil=-1;
        else if(resumeUntil<0)resumeUntil=Environment.TickCount64+650;
        // A paused engine releases the device in every mode. Keep the original
        // silhouettes until the first usable sample, never infer a mode from that release.
        bool direct=LiveMode==OutputMode.Direct;
        bool pending=!app.Paused && (direct?!s.Released && s.Raw==null:s.Released || s.Raw==null);
        if(app.Paused || pending && Environment.TickCount64<resumeUntil && !s.NeedsAdmin){
            orb.Update(s.Model,LiveMode,true,false,direct,dark:dark);
            return;
        }
        resumeUntil=0;
        orb.Update(s,app.Paused,dark);
    }
    void RenderHero(Status s,int bits,int[]? order){
        if(editor){
            if(PreviewKeys.IsEnabled==app.Paused)PreviewKeys.IsEnabled=!app.Paused;
            if(app.Paused)SetKeyPreview(false);
        }
        var source=(s.Name,s.Mode,app.Paused,s.Released,s.Model);
        bool changed=heroSource!=source;
        if(changed){
            ResetHero();
            heroSource=source;
        }
        var orb=heroOrb!;
        PaintHero(s,app.Dark);
        if(app.Paused || (s.Raw==null && !s.PanelInput))bits=0;
        int down=bits & ~heroDown;
        if(bits!=0 && (down!=0 || order is {Length:>0})){
            long now=Stopwatch.GetTimestamp();
            void Push(int mask){
                while(mask!=0){
                    int key=System.Numerics.BitOperations.TrailingZeroCount((uint)mask);
                    if(Presenting && editor && Tab==JournalPage && key<Profile.Sources.Length)AddPress(key,now);
                    mask&=mask-1;
                }
            }
            if(order!=null)foreach(int mask in order){
                Push(mask);
                down&=~mask;
            }
            Push(down);
            orb.FireSignalPulse(s.Virtual && OutputReady);
        }
        heroDown=bits;
    }
}
