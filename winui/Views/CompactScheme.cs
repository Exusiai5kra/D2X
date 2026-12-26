using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;

namespace D2X;

public sealed partial class Dashboard
{
    internal bool QuickSchemeOpen {get;private set;}
    internal string CompactWarning {get;private set;}="";
    internal bool CompactError {get;private set;}
    readonly SolidColorBrush miniLiveInk=new();
    readonly SolidColorBrush schemeDotInk=new();
    readonly SolidColorBrush warnTriangleInk=new();
    readonly CardMotion shadeMotion=new();
    internal bool ShadeMoving=>shadeMotion.Moving;
    (bool Paused,bool Input,bool Released,bool Ready,OutputMode Mode,string Current)? miniOutputSummary;

    void ConnectCompactUi(){
        if(editor)return;

        CaptionRow.Height=56;
        // The enlarged, hovering direct ring paints above the content row.
        // Extend both clipping ancestors; the matching inset keeps the orb,
        // identity and sliders at their original positions.
        DeviceScroll.Margin=new(0,-GlowHeadroom,0,0);
        MiniStage.Padding=new(0,GlowHeadroom,0,0);
        Canvas.SetZIndex(CaptionRow,1);
        CaptionRow.Padding=new(16,4,12,0); // TitleIdentity follows a 4 DIP column gap.
        Unloaded+=(_,_)=>UpdateRadar(false);
        Loaded+=(_,_)=>UpdateRadar(Presenting);
        // The same two sliders are shared by both layouts, not copies of profile state.
        BindingRow.ColumnDefinitions.Clear();
        BindingRow.ColumnDefinitions.Add(new());BindingRow.ColumnDefinitions.Add(new());

        MiniTabs.Children.Remove(QuickMap);
        BindingRow.Children.Add(QuickMap);
        Grid.SetColumn(Bind,0);Grid.SetColumn(QuickMap,1);
        ControlMetrics.QuickAction(Bind);
        ControlMetrics.QuickAction(QuickMap);
        ControlMetrics.QuickAction(Full);
        SummaryStack.Children.Remove(LevelGrid);
        LevelGrid.Margin=new(0);LevelGrid.ColumnDefinitions.Clear();
        LevelGrid.RowDefinitions.Add(new(){Height=GridLength.Auto});
        LevelGrid.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Grid.SetColumn((Grid)LevelGrid.Children[1],0);
        Grid.SetRow((Grid)LevelGrid.Children[1],1);
        RumbleLabel.Width=MicLabel.Width=66;
        RumbleText.Width=MicText.Width=48;
        HomeRumble.Height=HomeMic.Height=32;
        HomeRumble.MinHeight=HomeMic.MinHeight=0;
        // Space the painted centres, not just the touch targets: 40px actions, 32px tracks.
        ProfileStack.Spacing=8;
        LevelGrid.RowSpacing=ControlMetrics.GroupGap;
        ProfileCard.Padding=new(4,0,4,2);
        DeviceCard.Padding=new(4,2,4,12);
        ProfileStack.Children.Insert(ProfileStack.Children.IndexOf(BindingRow)+1,LevelGrid);
        ConnectHomeLevels();
        CaptionViewport.SizeChanged+=(_,e)=>CaptionViewport.Clip=new RectangleGeometry{Rect=new(0,0,e.NewSize.Width,e.NewSize.Height)};
        CaptionViewport.Unloaded+=(_,_)=>FinishCaption();
        DeviceScroll.SizeChanged+=(_,_)=>FitMiniStage();
        MiniIdentity.SizeChanged+=(_,_)=>FitMiniStage();
        ProfileCard.SizeChanged+=(_,_)=>FitMiniStage();

        QuickSchemeToggle.Click+=(_,_)=>SetQuickSchemeOpen(!QuickSchemeOpen);
    }

    internal void EnsureQuickScheme(){
        if(editor || QuickSchemeOverlay!=null)return;
        FindName(nameof(QuickSchemeOverlay));
        if(!App.GalleryMode && QuickAuto!=null)QuickAuto.Toggled+=OnAutoToggled;
        QuickSchemeAdd.Click+=async (_,_)=>{
            SetQuickSchemeOpen(false);
            await Guard(()=>AddCurrentApp(QuickSchemeToggle));
        };
        QuickSchemeCollapse.Click+=(_,_)=>SetQuickSchemeOpen(false);
        QuickSchemeScrim.PointerPressed+=(_,e)=>{e.Handled=true;SetQuickSchemeOpen(false);};
        ShadeScroll.ViewChanged+=(_,e)=>{
            if(UsingPad){
                if(!e.IsIntermediate && ShadeScroll==lastStickPane)TrackScrolledFocus(ShadeScroll);
                RefreshRing();QueueRingRefresh();
            }
        };
        bool wasSyncing=syncing;
        syncing=true;
        if(QuickAuto!=null)QuickAuto.IsOn=app.AutomaticProfiles;
        syncing=wasSyncing;
        if(app.Look.Font!="")InterfaceFont.Apply(QuickSchemeOverlay,FontFamily);
        PaintQuickSchemeSurface(app.Dark);
        ShowAddTarget(lastAddPath??app.FullscreenPath);
        compactSummary=null;
    }

    const double GlowHeadroom=48;
    void FitMiniStage(){
        if(DeviceScroll.ActualHeight<1 || Map!=null)return;
        double room=DeviceScroll.ActualHeight-GlowHeadroom-MiniIdentity.ActualHeight-ProfileCard.ActualHeight-
            DeviceCard.Padding.Top-DeviceCard.Padding.Bottom-DeviceStack.Spacing-2;
        // Reserve one row inside the clipped text viewport. Neither orb nor radar
        // participates in feedback transitions, even at fractional display scales.
        double stage=Math.Max(140,Math.Floor(room)-QuickFeedback.Height);
        MiniStage.Height=stage+GlowHeadroom;
        MiniRadar.Height=MiniRadar.Width=Math.Min(206,stage);
        MiniOrb.Height=Math.Min(176,stage-10);
        MiniOrb.Width=MiniOrb.Height*174/146;
        Model.FontSize=MiniOutputModel.FontSize=DeviceScroll.ActualWidth<366?17:19;
        UpdateRadar(Presenting);
    }
    bool captionOpen,captionMoving;
    double captionFrom,captionTo,captionDuration;
    long captionStart;
    internal double CaptionOffset=>CaptionShift.Y;
    internal bool CaptionMoving=>captionMoving;
    void SlideCaption(bool show){
        if(captionOpen==show)return;
        captionOpen=show;
        if(show)QuickFeedback.Visibility=Visibility.Visible;
        captionFrom=CaptionShift.Y;
        captionTo=show?0:QuickFeedback.Height;
        double distance=Math.Abs(captionTo-captionFrom);
        if(distance<.01 || !Presenting || !CaptionViewport.IsLoaded || Map!=null ||
            !ProtocolVisual.Motion || access.HighContrast){FinishCaption();return;}
        captionDuration=245*Math.Sqrt(distance/QuickFeedback.Height);
        captionStart=System.Diagnostics.Stopwatch.GetTimestamp();
        if(!captionMoving)CompositionTarget.Rendering+=MoveCaption;
        captionMoving=true;
    }
    void MoveCaption(object? sender,object args){
        double t=System.Diagnostics.Stopwatch.GetElapsedTime(captionStart).TotalMilliseconds/captionDuration;
        if(t>=1 || !Presenting || Map!=null){FinishCaption();return;}
        // Quintic smoothstep: zero velocity and acceleration at both ends.
        double k=t*t*t*(10+t*(6*t-15));
        CaptionShift.Y=captionFrom+(captionTo-captionFrom)*k;
    }
    void FinishCaption(){
        if(captionMoving)CompositionTarget.Rendering-=MoveCaption;
        captionMoving=false;
        CaptionShift.Y=captionOpen?0:QuickFeedback.Height;
        if(!captionOpen){
            QuickFeedback.Visibility=Visibility.Collapsed;
            QuickFeedback.Text="";
        }
    }
    internal void SetQuickSchemeOpen(bool open){
        if(editor || QuickSchemeOpen==open)return;
        if(!open && QuickSchemeOverlay==null){QuickSchemeOpen=false;return;}
        if(open){
            EnsureQuickScheme();
            RenderCompactHero(lastOverviewStatus,lastState??"未连接",CompactWarning,CompactError);
        }
        EndCursor();adjusting=null;
        QuickSchemeOpen=open;
        if(open)SettleAdminIsland();
        UpdateRadar(!open);
        if(open){
            RebuildQuickSchemeList();
            ShadeTitle.Text=MiniName.Text;
            QuickSchemeOverlay.Visibility=Visibility.Visible;
        }
        QuickSchemeOverlay.IsHitTestVisible=open;
        shadeMotion.Run(QuickSchemeShade,open,_=>{if(UsingPad)RefreshRing();},()=>{
            if(!QuickSchemeOpen){QuickSchemeOverlay.Visibility=Visibility.Collapsed;SettleAdminIsland();}
        });
        if(UsingPad)FocusItem(open?QuickSchemeCollapse:QuickSchemeToggle);
    }
    internal void ResetShade(){
        if(editor)return;
        QuickSchemeOpen=false;
        shadeMotion.Finish();
        SettleAdminIsland();
        if(QuickSchemeOverlay==null)return;
        QuickSchemeOverlay.Visibility=Visibility.Collapsed;
        QuickSchemeOverlay.IsHitTestVisible=false;
    }

    internal void RebuildQuickSchemeList(){
        if(editor)return;
        EnsureQuickScheme();
        QuickSchemeList.Children.Clear();
        var profiles=app.Config.Profiles;
        bool contrast=access.HighContrast;
        for(int i=0;i<profiles.Count;i++){
            var profile=profiles[i];
            var grid=new Grid{ColumnSpacing=8};
            grid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            grid.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
            grid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            var icon=new FontIcon{
                FontSize=13,VerticalAlignment=VerticalAlignment.Center
            };
            var title=new TextBlock{
                Text=profile.Title,FontSize=13,
                TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center
            };
            var modeText=new TextBlock{
                Text=OutputName(profile.Mode),FontSize=12,
                VerticalAlignment=VerticalAlignment.Center
            };
            Grid.SetColumn(title,1);Grid.SetColumn(modeText,2);
            grid.Children.Add(icon);grid.Children.Add(title);grid.Children.Add(modeText);
            var row=new Button{
                Content=grid,Height=ControlMetrics.RowHeight,MinHeight=0,Padding=new(12,0,12,0),CornerRadius=new(ControlMetrics.Radius),
                HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch,
                BorderThickness=contrast?new(1):new(0),
                Tag=profile,
                Style=(Style)Application.Current.Resources["SubtleButtonStyle"]
            };
            row.Click+=(_,_)=>{
                if(GallerySelect!=null)GallerySelect(profile);
                else app.UseProfile(profile);
                SetQuickSchemeOpen(false);
            };
            QuickSchemeList.Children.Add(row);
        }
        if(app.Look.Font!="")InterfaceFont.Apply(QuickSchemeList,FontFamily);
        SyncShadeRows();
    }

    // Do not replace a focused row when automatic matching, theme or mode changes.
    void SyncShadeRows(){
        var profiles=app.Config.Profiles;
        var active=app.active??profiles[0];
        bool dark=app.Dark;
        ShadeTitle.Text=active.Title;
        if(QuickSchemeList.Children.Count!=profiles.Count ||
           QuickSchemeList.Children.Cast<Button>().Where((row,i)=>!ReferenceEquals(row.Tag,profiles[i])).Any()){
            RebuildQuickSchemeList();return;
        }
        foreach(Button row in QuickSchemeList.Children){
            var profile=(Profile)row.Tag;
            bool selected=ReferenceEquals(profile,active);
            var grid=(Grid)row.Content;
            var icon=(FontIcon)grid.Children[0];
            var title=(TextBlock)grid.Children[1];
            var mode=(TextBlock)grid.Children[2];
            icon.Glyph=selected?"\uE73E":profile.Global?"\uE80F":"\uE7FC";
            icon.Opacity=selected?1:.72;
            title.Text=profile.Title;
            title.FontWeight=selected?Microsoft.UI.Text.FontWeights.SemiBold:Microsoft.UI.Text.FontWeights.Normal;
            mode.Text=OutputName(profile.Mode);mode.Opacity=selected?.88:.62;
            row.BorderThickness=access.HighContrast?new(1):new(0);
            row.Background=new SolidColorBrush(access.HighContrast?Microsoft.UI.Colors.Transparent:
                selected?ProtocolVisual.Tint(app.Accent,dark?(byte)64:(byte)34):
                dark?Color.FromArgb(18,255,255,255):Color.FromArgb(12,0,0,0));
            Describe(row,$"{profile.Title}，{mode.Text}{(selected?"，当前生效":"")}");
        }
    }

    static bool IsHardError(Status s,string warning,bool waiting,bool problem){
        if(!problem)return false;
        if(warning!="" && (warning.Contains("驱动") || warning.Contains("未安装") || warning.Contains("失败") ||
            warning.Contains("错误") || warning.Contains("不可用") || warning.Contains("异常")))return true;
        return waiting && s.Raw==null && !s.Released;
    }

    (bool Paused,bool Input,bool Released,bool Ready,OutputMode Mode,string Model,string Current,
        string Warning,bool Problem,bool HasRaw,bool Dark,bool Contrast,string Title)? compactSummary;
    void RenderCompactHero(Status s,string current,string message,bool problem){
        if(editor)return;
        bool input=!app.Paused && (s.Raw!=null || s.PanelInput || s.DirectAxes!=null);
        bool dark=app.Dark;
        var next=(app.Paused,input,s.Released,OutputReady,s.DisplayMode,s.Model,current,message,problem,
            s.Raw!=null,dark,access.HighContrast,shownTitle??MiniName.Text);
        if(compactSummary==next)return;
        compactSummary=next;
        // 1. Update right column of split hero telemetry (matching Full panel Overview).
        MiniOutputSymbol.Glyph=OutputGlyph(s);
        var liveTone=app.Paused || !s.Released && (!input || !OutputReady)?ProtocolTheme.MutedGray:
            ProtocolVisual.Tone(s.Released?OutputMode.Direct:s.Mode,s.Model);
        var dotColor=ProtocolTheme.Symbol(liveTone,dark);
        if(access.HighContrast)MiniLiveDot.Fill=MiniOutputModel.Foreground;
        else if(MiniLiveDot.Fill!=miniLiveInk || miniLiveInk.Color!=dotColor){miniLiveInk.Color=dotColor;MiniLiveDot.Fill=miniLiveInk;}

        var summary=(app.Paused,input,s.Released,OutputReady,s.DisplayMode,current);
        if(summary!=miniOutputSummary){
            miniOutputSummary=summary;
            int split=current.IndexOf(" · ",StringComparison.Ordinal);
            PresentOutput(MiniOutputModel,MiniPriorOutput,app.Paused?"已暂停":s.Released?"直连":!input?"无输出":
                OutputReady?OutputName(s.Mode):s.Mode==OutputMode.Keyboard?"键盘":"未就绪",s.DisplayMode);
            MiniOutputDetails.Text=app.Paused?"转换已暂停":s.Released?"游戏直接读取手柄":!input?"等待连接":
                split<0?current:current[(split+3)..];
        }

        // 2. Update top-left scheme pill dot (Green=active, Yellow=warning+triangle, Red=error+triangle, Gray=disconnected).
        bool waiting=s.Raw==null && !s.Released && !app.Paused;
        bool hasWarn=message!="";
        bool isError=hasWarn && IsHardError(s,message,waiting,problem);
        bool isWarning=!isError && (hasWarn || app.Paused);
        CompactWarning=message;
        CompactError=isError;

        Color statusColor=isError?(dark?Color.FromArgb(255,255,107,107):Color.FromArgb(255,209,52,56)):
            isWarning?(dark?Color.FromArgb(255,245,184,0):Color.FromArgb(255,201,138,0)):
            (OutputReady || (s.Released && input))?ProtocolTheme.Symbol(ProtocolTheme.XInput,dark):
            ProtocolTheme.Symbol(ProtocolTheme.MutedGray,dark);
        schemeDotInk.Color=statusColor;
        QuickSchemeDot.Fill=access.HighContrast?MiniName.Foreground:schemeDotInk;
        if(ShadeDot!=null)ShadeDot.Fill=QuickSchemeDot.Fill;

        bool showTriangle=hasWarn;
        QuickWarnIcon.Visibility=showTriangle?Visibility.Visible:Visibility.Collapsed;
        if(ShadeWarnIcon!=null)ShadeWarnIcon.Visibility=QuickWarnIcon.Visibility;
        if(showTriangle){
            warnTriangleInk.Color=isError?(dark?Color.FromArgb(255,255,107,107):Color.FromArgb(255,209,52,56)):
                (dark?Color.FromArgb(255,245,184,0):Color.FromArgb(255,196,132,0));
            QuickWarnIcon.Foreground=warnTriangleInk;
            ToolTipService.SetToolTip(QuickWarnIcon,message);
            ToolTipService.SetToolTip(QuickSchemeToggle,message);
            if(ShadeWarnIcon!=null){
                ShadeWarnIcon.Foreground=warnTriangleInk;
                ToolTipService.SetToolTip(ShadeWarnIcon,message);
            }
            if(ShadeWarnText!=null)ShadeWarnText.Text=message;
            if(ShadeWarnBanner!=null){
                ShadeWarnBanner.Visibility=Visibility.Visible;
                ShadeWarnBanner.Background=new SolidColorBrush(isError
                    ?Color.FromArgb(dark?(byte)42:(byte)26,229,72,77)
                    :Color.FromArgb(dark?(byte)42:(byte)28,245,184,0));
            }
        }else{
            ToolTipService.SetToolTip(QuickWarnIcon,null);
            if(ShadeWarnIcon!=null)ToolTipService.SetToolTip(ShadeWarnIcon,null);
            ToolTipService.SetToolTip(QuickSchemeToggle,"点击展开方案列表与自动切换");
            if(ShadeWarnBanner!=null)ShadeWarnBanner.Visibility=Visibility.Collapsed;
        }
        if(ShadeTitle!=null)ShadeTitle.Text=MiniName.Text;
    }

    internal static Brush SchemeSurface(bool dark,bool contrast){
        if(contrast)return new SolidColorBrush(dark?Microsoft.UI.Colors.Black:Microsoft.UI.Colors.White);
        return new AcrylicBrush{
            TintColor=dark?Color.FromArgb(255,36,36,40):Color.FromArgb(255,250,250,252),
            TintOpacity=dark?.82:.86,
            TintLuminosityOpacity=dark?.78:.82,
            FallbackColor=dark?Color.FromArgb(248,38,38,42):Color.FromArgb(250,248,248,250)
        };
    }
    void PaintQuickSchemeSurface(bool dark){
        if(QuickSchemeOverlay==null)return;
        bool contrast=access.HighContrast;
        var pillSurface=contrast?new SolidColorBrush(Microsoft.UI.Colors.Transparent):
            ControlMetrics.Pill(dark);
        QuickSchemeAdd.Background=pillSurface;
        QuickSchemeAdd.BorderThickness=contrast?new(1):new(0);
        QuickSchemeSurface.Background=SchemeSurface(dark,contrast);
    }
    void PaintCompactTheme(bool dark){
        if(editor)return;
        bool contrast=access.HighContrast;
        UpdateRadar(Presenting);
        var pillSurface=contrast?new SolidColorBrush(Microsoft.UI.Colors.Transparent):
            ControlMetrics.Pill(dark);
        QuickSchemeToggle.Background=pillSurface;
        QuickSchemeToggle.BorderThickness=contrast?new(1):new(0);
        Bind.Background=QuickMap.Background=Full.Background=CompactDockPill.Background;
        PaintQuickSchemeSurface(dark);
        if(QuickSchemeOpen)SyncShadeRows();
        compactSummary=null;
        RenderCompactHero(lastOverviewStatus,lastState??"未连接",CompactWarning,CompactError);
    }
}
