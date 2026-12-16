using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

namespace ControllerHelper;

public sealed partial class Dashboard
{
    internal const int OutputPage=9,OverviewPage=10;
    internal int SchemePage {get;private set;}=OverviewPage;
    static readonly (int id,string name,string glyph)[] Sections=[
        (OverviewPage,"仪表板","\uE80F"),(OutputPage,"方案管理","\uE8B7"),(0,"按键映射","\uE7FC"),(1,"摇杆与扳机","\uE9D9"),
        (2,"体感与触控","\uE815"),(3,"反馈与音频","\uE767")];
    readonly Dictionary<int,Button> links=new();
    readonly List<TextBlock> railLabels=new();
    int markedPage=-1;
    internal Button SectionLink(int id)=>links[id];
    internal readonly MenuFlyout SchemeList=new(){ShouldConstrainToRootBounds=true};
    internal readonly MenuFlyoutItem NewScheme=new(){Text="新建游戏方案…",Icon=new FontIcon{Glyph="\uE710"}};
    internal readonly MenuFlyoutItem Import=new(){Text="导入全部方案…",Icon=new FontIcon{Glyph="\uE8B5"}};
    readonly MenuFlyoutItem Export=new(){Text="导出全部方案…",Icon=new FontIcon{Glyph="\uE74E"}};
    internal readonly MenuFlyoutItem Reset=new(){Text="恢复当前方案默认值…",Icon=new FontIcon{Glyph="\uE777"}};
    const double OpenWidth=228,ClosedWidth=56;
    TextBlock quickTitle=null!;
    readonly FontIcon pauseIcon=new(){Glyph="\uE769"};
    internal readonly Border PauseBadge=new(){Width=32,Height=32,CornerRadius=new(6)};
    TextBlock pauseLabel=null!;
    internal bool Folded {get;private set;}
    double startWidth,startOpacity;
    long foldTime;
    bool folding;

    void CreateWorkspace(){
        Columns.Children.Remove(DeviceScroll);
        Grid.SetRow(DeviceScroll,2);
        Workspace.Children.Add(DeviceScroll);
        DeviceScroll.Visibility=DeviceCard.Visibility=Profiles.Visibility=Pause.Visibility=Notice.Visibility=Visibility.Collapsed;
        Brand.Children.Remove(Wordmark);
        TitleIdentity.Children.Add(Wordmark);
        TitleIdentity.Visibility=Visibility.Visible;
        Footer.Visibility=Visibility.Collapsed;
        FooterRow.Children.Remove(StatusGroup);
        StatusHost.Children.Add(StatusGroup);
        FloatingStatus.Visibility=Visibility.Visible;
        StatusGroup.ColumnDefinitions[2].Width=GridLength.Auto;
        Active.FontSize=12;
        DeviceName.FontSize=12;
        Saved.RegisterPropertyChangedCallback(TextBlock.TextProperty,(_,_)=>UpdateStatusTip());
        Tools.Children.Remove(Theme);
        FooterActions.Children.Remove(Quick);
        FooterActions.Children.Remove(MoreActions);
        ActionsMenu.Placement=Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.TopEdgeAlignedLeft;
        Columns.SizeChanged+=(_,_)=>FloatingStatus.MaxWidth=Math.Max(0,Columns.ActualWidth-WidthLeft.Width.Value-48);
        OutputHeading.Text="方案输出";BindingHeading.Text="应用绑定";
        OutputHeading.FontSize=BindingHeading.FontSize=16;
        State.Visibility=Visibility.Collapsed;
        XboxWidth.Width=DirectWidth.Width=OtherWidth.Width=new(1,GridUnitType.Star);
        BoundInfo.Visibility=Visibility.Visible;
        BindingRow.MinHeight=44;
        BindingRow.Padding=new(0,8,0,0);
        BindingRow.BorderThickness=new(0,1,0,0);

        ((StackPanel)ProfileCard.Child).Children.Remove(Remove);
        Grid.SetColumn(Remove,2);
        BindingRow.Children.Add(Remove);
        Remove.Height=32;
        Bind.Width=Remove.Width=107;
        BindingRow.ColumnSpacing=0;
        Remove.Margin=new(8,0,0,0);
        BoundInfo.Margin=new(0,0,10,0);
        RecentApp.MinHeight=36;
        RecentApp.Padding=new(2,0,9,0);
        ((StackPanel)OutputCard.Child).Spacing=14;
        Rail.SizeChanged+=(_,_)=>FitRail();
        ConnectOverview();
        Rail.Visibility=Scheme.Visibility=Rename.Visibility=Fold.Visibility=Visibility.Visible;
        RailGlass.Visibility=Visibility.Visible;
        Columns.Margin=new(0);
        Columns.ColumnSpacing=24;
        CaptionRow.Height=54;
        CaptionRow.Padding=new(11,0,6,0);
        TitleIdentity.Width=OpenWidth-CaptionRow.Padding.Left-Fold.Width-4;
        Manager.Visibility=Visibility.Visible;
        DeleteSelection.Click+=async (_,_)=>await Guard(DeleteCurrent);
        RenameSelection.Click+=async (_,_)=>await Guard(RenameCurrent);
        ApplySelection.Click+=(_,_)=>{
            if(app.Manual && app.active==Edited)app.SetAutomaticProfiles(true);
            else app.UseProfile(Edited);
        };
        AddSelection.Click+=async (_,_)=>await Guard(()=>Pick(true));
        Rail.Margin=new(6,0,6,0);
        Editor.Margin=new(0,6,12,50);
        foreach(var group in new[]{OutputCard,ProfileCard}){
            group.ClearValue(Border.BorderBrushProperty);
            group.ClearValue(Border.BorderThicknessProperty);
            group.Style=(Style)Resources["Card"];
        }
        DeviceStack.Margin=new(0,0,12,0);
        DeviceStack.Spacing=10;
        Bind.HorizontalAlignment=HorizontalAlignment.Right;
        SetRailWidth(OpenWidth);
        WidthRight.Width=new(1,GridUnitType.Star);
        foreach(var (id,name,glyph) in Sections){
            var link=RailItem(name,glyph,RailLinks);
            links[id]=link;
            link.Click+=(_,_)=>{
                if(preferences || SchemePage!=id)Navigate(id);
                if(UsingPad){UpdateLayout();FocusHome();}
            };
        }
        Tools.Children.Remove(Preferences);
        RailBottom.Children.Remove(PauseFull);
        RailItem("暂停转换","",RailBottom,PauseFull,pauseIcon);
        pauseLabel=railLabels[^1];
        RailItem("切换主题","",RailBottom,Theme,ThemeGlyph);
        RailItem("快捷面板","",RailBottom,Quick,QuickGlyph);
        quickTitle=railLabels[^1];
        RailItem("软件设置","\uE713",RailBottom,Preferences);
        RailItem("更多操作","\uE712",RailBottom,MoreActions);
        Fold.Click+=(_,_)=>SetFolded(!Folded);
        Describe(Fold,"收起导航（创建键）");
        Unloaded+=(_,_)=>EndFold();
        Active.FontSize=13;
        SchemeList.Placement=Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft;
        Scheme.Flyout=SchemeList;
        ConnectLiveMenu();
        NewScheme.Click+=async (_,_)=>await Guard(()=>Pick(true));
        SchemeList.Opening+=(_,_)=>{
            StyleProfileMenu(SchemeList,Scheme);
            SchemeList.Items.Clear();
            for(int i=0;i<app.Config.Profiles.Count;i++){
                int index=i;
                var profile=app.Config.Profiles[i];
                var item=new MenuFlyoutItem{FontFamily=FontFamily,Text=profile.Title,Icon=new FontIcon{Glyph=i==app.index?"\uE73E":i==0?"\uE80F":"\uE7FC"}};
                ToolTipService.SetToolTip(item,i==0 && profile.AppHint==""?"全局方案":profile.AppHint);
                item.Click+=(_,_)=>{
                    if(index!=app.index)app.Select(index);
                    if(preferences)Navigate(SchemePage);
                };
                SchemeList.Items.Add(item);
            }
            SchemeList.Items.Add(new MenuFlyoutSeparator());
            SchemeList.Items.Add(NewScheme);
            SchemeList.Items.Add(Import);
            SchemeList.Items.Add(Export);
            SchemeList.Items.Add(new MenuFlyoutSeparator());
            SchemeList.Items.Add(Reset);
            Turn(SchemeChevron,0,180);
        };
        SchemeList.Opened+=(_,_)=>FocusMenuItem(SchemeList,app.index);
        SchemeList.Closed+=(_,_)=>{Turn(SchemeChevron,180,0);if(UsingPad && !app.Busy)FocusItem(Scheme);};
        PauseFull.Click+=(_,_)=>app.TogglePause();
        HoverIcon(Fold,FoldIcon);
        FitRail();
        SetSection();
    }
    Button RailItem(string label,string glyph,StackPanel host,Button? existing=null,FontIcon? symbol=null){
        var content=new Grid();
        if(existing!=null)existing.Content=null;
        var icon=symbol??new FontIcon{Glyph=glyph};
        icon.FontSize=18;icon.Width=icon.Height=32;
        var holder=new Grid{Width=44,Height=44,HorizontalAlignment=HorizontalAlignment.Left};
        if(icon==pauseIcon){
            PauseBadge.Child=icon;
            holder.Children.Add(PauseBadge);
        }else holder.Children.Add(icon);
        var title=new TextBlock{Text=label,Margin=new(48,0,6,0),VerticalAlignment=VerticalAlignment.Center,
            TextTrimming=TextTrimming.CharacterEllipsis};
        content.Children.Add(holder);content.Children.Add(title);
        railLabels.Add(title);
        var button=existing??new Button();
        button.Content=content;
        button.Width=double.NaN;button.Height=44;
        button.Padding=new(0);button.BorderThickness=new(0);button.CornerRadius=new(4);
        button.HorizontalAlignment=HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        button.VerticalContentAlignment=VerticalAlignment.Stretch;
        button.Style=(Style)Application.Current.Resources["SubtleButtonStyle"];
        Describe(button,label);
        HoverIcon(button,icon);
        host.Children.Add(button);
        return button;
    }
    static void Turn(FrameworkElement icon,float from,float to){
        icon.RenderTransformOrigin=new(.5,.5);
        icon.RenderTransform=new RotateTransform{Angle=to};
        if(!UiSettings.AnimationsEnabled || !icon.IsLoaded)return;
        var visual=ElementCompositionPreview.GetElementVisual(icon);
        visual.CenterPoint=new((float)icon.ActualWidth/2,(float)icon.ActualHeight/2,0);
        var spin=visual.Compositor.CreateScalarKeyFrameAnimation();
        spin.InsertKeyFrame(0,from-to);spin.InsertKeyFrame(1,0,MotionEase(visual.Compositor));
        spin.Duration=TimeSpan.FromMilliseconds(180);
        visual.StartAnimation("RotationAngleInDegrees",spin);
    }
    static void FadeIn(FrameworkElement target,float from){
        if(!target.IsLoaded || !UiSettings.AnimationsEnabled)return;
        var v=ElementCompositionPreview.GetElementVisual(target);
        var fade=v.Compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0,from);
        fade.InsertKeyFrame(1,1,MotionEase(v.Compositor));
        fade.Duration=TimeSpan.FromMilliseconds(160);
        v.StartAnimation("Opacity",fade);
    }
    static void AnimateRow(Button row,FrameworkElement arrow){
        row.PointerEntered+=(_,_)=>FadeIn(row,.9f);
        void Slide(float x){
            if(!UiSettings.AnimationsEnabled || !arrow.IsLoaded)return;
            ElementCompositionPreview.SetIsTranslationEnabled(arrow,true);
            var v=ElementCompositionPreview.GetElementVisual(arrow);
            var motion=v.Compositor.CreateVector3KeyFrameAnimation();
            motion.InsertKeyFrame(1,new(x,0,0),MotionEase(v.Compositor));
            motion.Duration=TimeSpan.FromMilliseconds(160);
            v.StartAnimation("Translation",motion);
        }
        row.PointerEntered+=(_,_)=>Slide(3);
        row.PointerExited+=(_,_)=>Slide(0);
    }
    static void HoverIcon(FrameworkElement host,FrameworkElement icon){
        void Scale(float value){
            if(!UiSettings.AnimationsEnabled || !icon.IsLoaded)return;
            var visual=ElementCompositionPreview.GetElementVisual(icon);
            visual.CenterPoint=new((float)icon.ActualWidth/2,(float)icon.ActualHeight/2,0);
            var pulse=visual.Compositor.CreateVector3KeyFrameAnimation();
            pulse.InsertKeyFrame(1,new Vector3(value,value,1),MotionEase(visual.Compositor));
            pulse.Duration=TimeSpan.FromMilliseconds(155);
            visual.StartAnimation("Scale",pulse);
        }
        host.PointerEntered+=(_,_)=>Scale(1.1f);
        host.PointerExited+=(_,_)=>Scale(1);
    }
    void SetSection(){
        bool output=Tab==OutputPage,home=Tab==OverviewPage;
        Customize.Visibility=Overview.Visibility=home?Visibility.Visible:Visibility.Collapsed;
        Page.Visibility=home?Visibility.Collapsed:Visibility.Visible;
        if(preferences)Preferences.Background=RailSelectionBrush;
        else Preferences.ClearValue(BackgroundProperty);
        if(preferences)WorkspaceNotice.Visibility=Visibility.Collapsed;
        else if(WorkspaceNotice.IsOpen)WorkspaceNotice.Visibility=Visibility.Visible;
        DeviceScroll.Visibility=output?Visibility.Visible:Visibility.Collapsed;
        Scroll.Visibility=output?Visibility.Collapsed:Visibility.Visible;
        SectionTitle.Text=preferences?"软件设置":Sections.Single(s=>s.id==SchemePage).name;
        foreach(var (id,button) in links){
            bool selected=!preferences && SchemePage==id;
            if(selected)button.Background=RailSelectionBrush;
            else button.ClearValue(BackgroundProperty);
            AutomationProperties.SetItemStatus(button,selected?"已选中":"");
        }
        MoveSelection();
        if(home){
            SyncOverview();
            RenderOverview(lastOverviewStatus,lastState??"未连接",app.active?.Title??app.Config.Profiles[0].Title);
            Scroll.ChangeView(null,0,null,true);Rise(Overview);
        }
        if(output){SyncManager();DeviceScroll.ChangeView(null,0,null,true);Rise(DeviceStack);}
        Rise(SectionTitle);
    }
    readonly SolidColorBrush RailSelectionBrush=new();
    void MoveSelection(){
        RailMark.Visibility=preferences?Visibility.Collapsed:Visibility.Visible;
        int next=preferences?-1:SchemePage;
        if(markedPage==next)return;
        if(next>=0 && RailScroll.ScrollableHeight>0)links[next].StartBringIntoView(new BringIntoViewOptions{AnimationDesired=false});
        bool animate=markedPage>=0 && next>=0 && RailMark.IsLoaded && UiSettings.AnimationsEnabled;
        markedPage=next;
        if(next<0)return;
        var item=links[next];
        float y=(float)(RailLinks.Children.IndexOf(item)*(item.Height+RailLinks.Spacing)+(item.Height-RailMark.Height)/2);
        // The marker shares the scroller with the buttons. Its implicit offset
        // transition can reverse in flight without restarting at the old row.
        RailMark.TranslationTransition=animate?new Vector3Transition{Duration=TimeSpan.FromMilliseconds(180)}:null;
        RailMark.Translation=new(0,y,0);
    }
    void FitRail(){
        double size=Rail.ActualHeight is >0 and <560?40:44;
        RailBottom.Spacing=RailLinks.Spacing=size<44?0:4;
        foreach(Button button in RailLinks.Children.Concat(RailBottom.Children).Cast<Button>()){
            button.Height=size;
            var holder=(Grid)((Grid)button.Content).Children[0];
            holder.Width=holder.Height=size;
        }
        double inset=(ClosedWidth-size)/2;
        Rail.Margin=new(inset,0,inset,0);
        if(markedPage>=0){markedPage=-1;MoveSelection();}
    }
    void SetRailWidth(double width){
        WidthLeft.Width=new(width);
        TitleIdentity.Padding=new(7+12*(OpenWidth-width)/(OpenWidth-ClosedWidth),0,5,0);
        RailGlass.Width=width;
        FloatingStatus.MaxWidth=Math.Max(0,Columns.ActualWidth-width-48);
    }
    internal void SetFolded(bool folded){
        Folded=folded;
        Describe(Fold,folded?"展开导航（创建键）":"收起导航（创建键）");
        startWidth=WidthLeft.Width.Value;
        foldTime=System.Diagnostics.Stopwatch.GetTimestamp();
        startOpacity=railLabels[0].Visibility==Visibility.Visible?railLabels[0].Opacity:0;
        foreach(var label in railLabels){
            label.Opacity=startOpacity;
            label.Visibility=Visibility.Visible;
        }
        if(!UiSettings.AnimationsEnabled || !IsLoaded){EndFold();return;}
        if(!folding){folding=true;CompositionTarget.Rendering+=AnimateFold;}
    }
    void AnimateFold(object? sender,object args){
        double t=System.Diagnostics.Stopwatch.GetElapsedTime(foldTime).TotalMilliseconds/215;
        if(t>=1){EndFold();return;}
        double goal=Folded?ClosedWidth:OpenWidth;
        SetRailWidth(goal+(startWidth-goal)*Math.Pow(1-t,3));
        double opacity=Folded?startOpacity*Math.Max(0,1-t*3):startOpacity+(1-startOpacity)*Math.Clamp((t-.1)*1.5,0,1);
        foreach(var label in railLabels)label.Opacity=opacity;
    }
    void EndFold(){
        if(folding){CompositionTarget.Rendering-=AnimateFold;folding=false;}
        SetRailWidth(Folded?ClosedWidth:OpenWidth);
        foreach(var label in railLabels){
            label.Visibility=Folded?Visibility.Collapsed:Visibility.Visible;
            label.Opacity=1;
        }
        if(UsingPad)QueueRingRefresh();
    }
    void SwitchSection(int delta){
        int i=Array.FindIndex(Sections,x=>x.id==SchemePage);
        Navigate(Sections[(i+delta+Sections.Length)%Sections.Length].id);
        UpdateLayout();FocusHome();
    }
    internal void MarkQuick(bool visible){
        Describe(Quick,visible?"收起快捷面板":"打开快捷面板");
        QuickGlyph.Glyph="\uE8A7";
        quickTitle.Text=visible?"收起面板":"快捷面板";
        Rise(QuickGlyph);
    }
    internal bool PointerOnQuick(){
        if(!Quick.IsLoaded || !Shell.GetCursorPos(out var cursor) || !ScreenToClient(App.Handle(window),ref cursor))return false;
        var scale=XamlRoot.RasterizationScale;
        return BoundsOf(Quick).Contains(new(cursor.X/scale,cursor.Y/scale));
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool ScreenToClient(nint handle,ref Windows.Graphics.PointInt32 point);

    void SetPauseAction(){
        if(lastOverviewStatus is {} status)UpdatePauseColors(status);
        pauseLabel.Text=app.Paused?"恢复转换":"暂停转换";
        pauseIcon.Glyph=app.Paused?"\uE768":"\uE769";
        Describe(PauseFull,pauseLabel.Text+"（所有方案）");
    }
    string? pauseState;
    void UpdatePauseColors(Status status){
        string state=App.IconState(status,app.Paused);
        if(access.HighContrast){PauseBadge.Background=null;pauseState=null;return;}
        if(state==pauseState)return;
        pauseState=state;
        var parts=state.Split('-');
        static Windows.UI.Color ColorOf(string id)=>id switch{
            "DS5" or "Direct"=>Windows.UI.Color.FromArgb(255,40,130,237),
            "DSE"=>Windows.UI.Color.FromArgb(255,151,80,237),
            "DS4"=>Windows.UI.Color.FromArgb(255,244,127,130),
            "Keyboard"=>Windows.UI.Color.FromArgb(255,239,146,17),
            "XInput"=>Windows.UI.Color.FromArgb(255,22,175,87),
            _=>Windows.UI.Color.FromArgb(255,131,144,160)
        };
        var input=ColorOf(parts[0]);var output=ColorOf(parts[^1]);
        var brush=new LinearGradientBrush{StartPoint=new(0,0),EndPoint=new(0,1)};
        void Stop(double y,Windows.UI.Color color)=>brush.GradientStops.Add(new GradientStop{Color=color,Offset=y});
        Stop(0,input);Stop(.5,input);Stop(.5,output);Stop(1,output);
        PauseBadge.Background=brush;
    }
    void UpdateStatusTip(){
        string device=DeviceName.Text!=""?DeviceName.Text+" → ":"";
        string tip=device+Active.Text+"\n"+RunningProfile.Text+" · "+Saved.Text;
        ToolTipService.SetToolTip(FloatingStatus,tip);

    }
    string DevicePathText(Status s,string current,bool ready){
        bool connected=current!="已暂停" && s.Model!="" && (s.Raw!=null || s.PanelInput || s.DirectAxes!=null);
        DeviceName.Text=connected?s.Model:"";
        DevicePath.Visibility=connected?Visibility.Visible:Visibility.Collapsed;
        TargetIcon.Glyph=s.Released?"\uE8CE":!ready?"\uE7BA":s.Mode==OutputMode.Keyboard?"\uE765":"\uE7FC";
        if(current=="已暂停")return current;
        if(!connected)return "等待手柄";
        return ready?OutputName(s.Mode):current;
    }
    static string OutputName(OutputMode mode)=>mode switch{
            OutputMode.XInput=>"Xbox 360",OutputMode.DS4=>"DualShock 4",OutputMode.DS5=>"DualSense",
            OutputMode.DSE=>"DualSense Edge",OutputMode.Keyboard=>"键盘",_=>"直连"
        };
}
