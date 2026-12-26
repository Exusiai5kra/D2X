using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

namespace D2X;

public sealed partial class Dashboard
{
    internal const int OutputPage=9,OverviewPage=10,JournalPage=11,SoundPage=12;
    internal int SchemePage {get;private set;}=OverviewPage;
    static readonly (int id,string name,string glyph)[] Sections=[
        (OutputPage,"方案管理","\uE8B7"),(0,"按键映射","\uE7FC"),(1,"摇杆与扳机与触控板","\uE9E9"),(SoundPage,"声音与反馈","\uE767"),(OverviewPage,"实时按键","\uE9D9")];
    readonly StackPanel planTools=new(){Orientation=Orientation.Horizontal,Spacing=2,HorizontalAlignment=HorizontalAlignment.Right};
    readonly Dictionary<int,Button> links=new();

    internal Button SectionLink(int id)=>links[id];

    internal readonly MenuFlyout PlanToolsMenu=new(){ShouldConstrainToRootBounds=true};
    internal readonly MenuFlyoutItem Import=new(){Text="导入全部方案…",Icon=new FontIcon{Glyph="\uE8B5"}};
    readonly MenuFlyoutItem Export=new(){Text="导出全部方案…",Icon=new FontIcon{Glyph="\uE74E"}};
    internal readonly MenuFlyoutItem Reset=new(){Text="恢复当前方案默认值…",Icon=new FontIcon{Glyph="\uE777"}};


    void CreateWorkspace(){
        Columns.Children.Remove(DeviceScroll);
        Grid.SetRow(DeviceScroll,2);
        Workspace.Children.Add(DeviceScroll);
        DeviceScroll.Visibility=DeviceCard.Visibility=Profiles.Visibility=Notice.Visibility=Visibility.Collapsed;
        Brand.Children.Remove(Wordmark);
        TitleIdentity.Children.Remove(QuickSchemeToggle);
        Wordmark.Visibility=Visibility.Visible;
        TitleIdentity.Children.Add(Wordmark);
        TitleIdentity.Visibility=Visibility.Visible;
        Footer.Visibility=Visibility.Collapsed;
        Dock.Visibility=Visibility.Visible;
        ControlMetrics.QuickAction(Quick);
        Quick.HorizontalAlignment=HorizontalAlignment.Right;
        Quick.MinWidth=98;

        Tools.Children.Remove(Theme);

        FooterActions.Children.Remove(MoreActions);

        BindingHeading.Text="应用绑定";
        BindingHeading.FontSize=16;
        BoundInfo.Visibility=Visibility.Visible;
        BindingRow.Children.Remove(Bind);
        Grid.SetColumn(Bind,0);
        Bind.Margin=new(0,0,6,0);
        AutoOptions.Children.Insert(0,Bind);
        ProfileStack.Children.Remove(Lifetime);
        ProfileStack.Children.Remove(Remove);
        Grid.SetColumn(Remove,2);
        BindingRow.Children.Add(Lifetime);
        BindingRow.Children.Add(Remove);
        Bind.MinWidth=Remove.MinWidth=108;
        BindingRow.ColumnSpacing=8;
        BindingRow.MinHeight=ControlMetrics.RowHeight;
        ConfigureTiming(Lifetime);
        SummaryStack.Children.Remove(LevelGrid);
        ConnectOverview();
        Columns.Margin=new(0);
        Columns.ColumnSpacing=0;
        CaptionRow.Height=48;
        CaptionRow.Padding=new(14,0,6,0);
        TitleIdentity.Width=182;
        if(Manager!=null)EnsureManager();
        ProfileCard.ClearValue(StyleProperty);
        ProfileCard.Background=null;
        ProfileCard.CornerRadius=new(0);
        ProfileCard.BorderBrush=HairlineBrush;
        ProfileCard.BorderThickness=new(0,1,0,0);
        ProfileCard.Padding=new(2,16,2,8);
        DeviceStack.Margin=new(0,0,12,0);
        DeviceStack.Spacing=ControlMetrics.Gap;
        Bind.HorizontalAlignment=HorizontalAlignment.Right;
        WidthLeft.Width=new(0);
        WidthRight.Width=new(1,GridUnitType.Star);
        foreach(var (id,name,glyph) in Sections){
            var link=SectionIcon(name,glyph);
            planTools.Children.Add(link);
            links[id]=link;
            link.Click+=(_,_)=>CycleTool(id);
        }
        ToolExpandedHost.Children.Add(planTools);
        ToolStandby.Click+=(_,_)=>OpenTools();
        Tools.Children.Remove(Preferences);


        DockItem("切换主题","",Theme,ThemeGlyph);

        DockItem("软件设置","\uE713",Preferences);
        DockItem("更多操作","\uE700",MoreActions);

        var duplicate=new MenuFlyoutItem{Text="复制方案",Icon=new FontIcon{Glyph="\uE8C8"}};
        duplicate.Click+=(_,_)=>{if(!app.Busy)CopyPlan(Edited);};
        PlanToolsMenu.Items.Add(Import);
        PlanToolsMenu.Items.Add(Export);
        PlanToolsMenu.Items.Add(duplicate);
        PlanToolsMenu.Items.Add(new MenuFlyoutSeparator());
        PlanToolsMenu.Items.Add(Reset);
        PlanToolsMenu.Opened+=(_,_)=>FocusMenuItem(PlanToolsMenu,0);
        PlanToolsMenu.Closed+=(_,_)=>{
            var owner=managerMenuOwner;managerMenuOwner=null;
            if(UsingPad && !app.Busy && Tab==OutputPage && owner is {IsLoaded:true})FocusItem(owner);
        };
        // Both ends of the centred plate move as the host retracts.
        ArrowPlate.SizeChanged+=(_,_)=>{
            if(UsingPad && XamlRoot!=null && Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(XamlRoot) is Button focused &&
               (focused==ToolStandby || focused.Parent==planTools)){
                trackingDock=true;
                try{RefreshRing();}finally{trackingDock=false;}
                QueueRingRefresh();
            }
        };
        if(SheetScrim!=null)EnsureScrim();
        SetSection();
    }
    bool managerWired,scrimWired;
    internal void EnsureManager(){
        if(!editor)return;
        if(Manager==null)FindName(nameof(Manager));
        if(managerWired)return;
        managerWired=true;
        Manager!.Visibility=Visibility.Visible;
        UndoDrop.Click+=(_,_)=>UndoRemovedPlan();
        DeleteSelection.Click+=async (_,_)=>await Guard(DeleteCurrent);
        RenameSelection.Click+=async (_,_)=>await Guard(()=>RenameCurrent());
        AddSelection.Click+=async (_,_)=>await Guard(()=>Pick(true));
        Manager.ClearValue(StyleProperty);
        Manager.Background=null;
        Manager.BorderThickness=new(0);
        Manager.CornerRadius=new(0);
        Manager.Padding=new(2,0,2,8);
        if(app.Look.Font!="")InterfaceFont.Apply(Manager,FontFamily);
    }
    internal void EnsureScrim(){
        if(!editor)return;
        if(SheetScrim==null)FindName(nameof(SheetScrim));
        if(CaptionScrim==null)FindName(nameof(CaptionScrim));
        if(scrimWired)return;
        scrimWired=true;
        SheetScrim!.PointerPressed+=(_,e)=>{
            if(Tab==OverviewPage || app.Busy)return;
            e.Handled=true;
            ReturnFromSettings(false);
        };
    }
    Button DockItem(string label,string glyph,Button? existing=null,FontIcon? symbol=null){
        var button=existing??new Button();
        button.Content=null;
        var icon=symbol??new FontIcon{Glyph=glyph};
        icon.FontSize=16;
        button.Content=icon;
        ControlMetrics.RoundIcon(button);
        button.BorderThickness=new(0);
        button.Style=(Style)Application.Current.Resources["SubtleButtonStyle"];
        Describe(button,label);
        HoverIcon(button,icon);
        if(button==MoreActions)DockTools.Children.Insert(0,button);
        else DockTools.Children.Add(button);
        return button;
    }
    static Button SectionIcon(string name,string glyph){
        var icon=new FontIcon{Glyph=glyph,FontSize=16};
        var link=new Button{Content=icon,BorderThickness=new(0),
            Style=(Style)Application.Current.Resources["SubtleButtonStyle"]};
        ControlMetrics.RoundIcon(link);
        Describe(link,name);
        HoverIcon(link,icon);
        return link;
    }
    static void FadeIn(FrameworkElement target,float from){
        if(!target.IsLoaded || !UiSettings.AnimationsEnabled)return;
        var v=ElementCompositionPreview.GetElementVisual(target);
        using var fade=v.Compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0,from);
        using var ease=MotionEase(v.Compositor);
        fade.InsertKeyFrame(1,1,ease);
        fade.Duration=TimeSpan.FromMilliseconds(160);
        v.StartAnimation("Opacity",fade);
    }
    static void AnimateRow(Button row,FrameworkElement arrow){
        row.PointerEntered+=(_,_)=>FadeIn(row,.9f);
        void Slide(float x){
            if(!UiSettings.AnimationsEnabled || !arrow.IsLoaded)return;
            ElementCompositionPreview.SetIsTranslationEnabled(arrow,true);
            var v=ElementCompositionPreview.GetElementVisual(arrow);
            using var motion=v.Compositor.CreateVector3KeyFrameAnimation();
            using var ease=MotionEase(v.Compositor);
            motion.InsertKeyFrame(1,new(x,0,0),ease);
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
            using var pulse=visual.Compositor.CreateVector3KeyFrameAnimation();
            using var ease=MotionEase(visual.Compositor);
            pulse.InsertKeyFrame(1,new Vector3(value,value,1),ease);
            pulse.Duration=TimeSpan.FromMilliseconds(155);
            visual.StartAnimation("Scale",pulse);
        }
        host.PointerEntered+=(_,_)=>Scale(1.1f);
        host.PointerExited+=(_,_)=>Scale(1);
    }
    internal int SelectedTool=>SchemePage switch{JournalPage=>OverviewPage,OverviewPage=>OutputPage,_=>SchemePage};
    internal InputPreview? Journal;
    internal void CycleTool(int id){
        if(app.Busy || app.Expanding)return;
        bool pad=UsingPad;
        if(Tab!=OverviewPage && SelectedTool==id){
            ReturnFromSettings(pad);
            return;
        }
        if(Tab==OverviewPage)SelectLiveForEdit();
        Navigate(id==OverviewPage?JournalPage:id);
        if(pad){UpdateLayout();UsePad();FocusItem(SectionLink(id));}
    }
    internal void ShowHistory(){
        if(Tab!=JournalPage)Navigate(JournalPage);
    }
    internal int SlideDirection {get;private set;}
    void SlideSection(FrameworkElement view,int direction,float distance=44){
        SlideDirection=direction;
        if(!ProtocolVisual.Motion || !IsLoaded || app.StagingPanel)return;
        ElementCompositionPreview.SetIsTranslationEnabled(view,true);
        var visual=ElementCompositionPreview.GetElementVisual(view);
        using var motion=visual.Compositor.CreateVector3KeyFrameAnimation();
        motion.InsertKeyFrame(0,new(direction*distance,0,0));
        using var ease=MotionEase(visual.Compositor);
        motion.InsertKeyFrame(1,Vector3.Zero,ease);
        motion.Duration=TimeSpan.FromMilliseconds(190);
        visual.StartAnimation("Translation",motion);
        FadeIn(view,.54f);
    }
    static readonly int[] SettingsOrder=[7,5,8,4,6];
    int presented=-1,stepDirection;
    void StepSection(int direction){
        if(!editor || Tab==OverviewPage)return;
        int count=preferences?SettingsOrder.Length:Sections.Length;
        int index=preferences?Array.IndexOf(SettingsOrder,Tab):Array.FindIndex(Sections,s=>s.id==SelectedTool);
        if(index<0)return;
        int next=(index+direction+count)%count;
        EndCursor();
        stepDirection=direction;
        try{
            if(preferences){
                SettingsTabs.SelectedItem=SettingsTabs.Items[next];
                UpdateLayout();
                FocusItem(SettingsTabs.SelectedItem);
            }else CycleTool(Sections[next].id);
        }finally{stepDirection=0;}
    }

    bool dockOpen,padTools;
    Control ToolsEntry=>ToolsExpanded?SectionLink(SelectedTool):ToolStandby;
    void OpenTools(){
        if(preferences || app.Busy)return;
        if(ToolsExpanded){
            if(Tab!=OverviewPage)Navigate(OverviewPage);
            StandbyTools();
            return;
        }
        padTools=UsingPad;
        dockOpen=!UsingPad;
        UpdateToolsBar();
        UpdateLayout();
        if(UsingPad)FocusItem(SectionLink(SelectedTool));
    }
    void StandbyTools(){
        padTools=dockOpen=false;
        UpdateToolsBar();
        UpdateLayout();
        FocusItem(ToolStandby);
    }
    internal bool ToolsExpanded {get;private set;}
    ToolReveal? toolReveal;
    internal void UpdateToolsBar(bool immediate=false){
        if(!editor)return;
        ArrowPlate.Visibility=ToolStandby.Visibility=preferences?Visibility.Collapsed:Visibility.Visible;
        if(!UsingPad)padTools=false;
        if(preferences)dockOpen=padTools=false;
        bool expand=!preferences && (Tab!=OverviewPage || (UsingPad?padTools:dockOpen));
        foreach(var link in links.Values)link.IsTabStop=expand;
        bool shield=Tab==OverviewPage && !expand;
        OutputActions.Visibility=shield?Visibility.Visible:Visibility.Collapsed;
        OutputActions.IsHitTestVisible=ManageDevice.IsEnabled=shield;
        if(ToolsExpanded==expand && !immediate)return;
        ToolsExpanded=expand;
        Describe(ToolStandby,"详细设置");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(ToolStandby,expand?"已展开":"已收起");
        toolReveal??=new(ToolExpandedHost,ToolArrow,k=>{
            ArrowPlate.Margin=new(0,0,52*(1-k),0);
            ExpandedSurface.Opacity=k;
            OutputActions.Opacity=Math.Max(0,1-k*4);
            ToolStandby.Background=k==1?null:DockPill.Background;
        });
        toolReveal.Show(expand,immediate || preferences);
    }
    internal void ResetWorkspace(){
        ExitPad();
        FinishSheetMotion();
        if(Tab!=OverviewPage){
            presented=-1;
            Navigate(OverviewPage);
        }
        padTools=dockOpen=false;
        UpdateToolsBar(true);
    }
    void SetSection(){
        bool alreadyManaging=presented==OutputPage;
        bool output=Tab==OutputPage,home=Tab==OverviewPage,journal=Tab==JournalPage;
        if(journal && Journal==null){
            Journal=new InputPreview(app.Events,true){FontFamily=FontFamily};
            InterfaceFont.Apply(Journal,FontFamily);
            Grid.SetRow(Journal,1);
            JournalHost.Children.Add(Journal);
        }

        if(!journal){SetKeyPreview(false);if(presented==JournalPage)ResetHero();}
        if(!home)heroOrb?.Dismiss();
        HomeScroll.Visibility=Visibility.Visible;
        HomeScroll.IsHitTestVisible=home;
        HomeScroll.IsEnabled=home;
        UpdateToolsBar(immediate:presented<0 || app.StagingPanel);
        bool switchSheet=presented>=0 && presented!=Tab && IsLoaded && (home || presented==OverviewPage)
            && Presenting && !app.StagingPanel && !app.Expanding && ProtocolVisual.Motion && !access.HighContrast;
        if(presented!=Tab && !switchSheet)FinishSheetMotion();
        if(!home || switchSheet || SheetMoving)EnsureScrim();
        if(!home)StyleSheet();
        if(!switchSheet && !SheetMoving)PaintSheet(home?0:1);
        Overview.Visibility=Visibility.Visible;
        Editor.IsHitTestVisible=!home;
        Editor.Visibility=home && !switchSheet && !SheetMoving?Visibility.Collapsed:Visibility.Visible;
        UpdateRadar(home);
        UpdateMicMonitor(Tab==SoundPage && Presenting);
        if(SheetScrim!=null)SheetScrim.Visibility=Editor.Visibility;
        if(preferences)Preferences.Background=ToolSelectionBrush;
        else Preferences.ClearValue(BackgroundProperty);
        // Leave the outgoing page intact until the last frame, but disable input immediately.
        if(!home || !switchSheet && !SheetMoving)ShowSheetContent();
        MarkTools();
        if(presented!=Tab){
            if(presented>=0 && IsLoaded){
                int before=Array.FindIndex(Sections,s=>s.id==(presented==JournalPage?OverviewPage:presented));
                int after=Array.FindIndex(Sections,s=>s.id==SelectedTool);
                if(switchSheet)MoveSheet(!home);
                else if(preferences && Array.IndexOf(SettingsOrder,presented) is int prior && prior>=0){
                    SlideSection(Scroll,stepDirection!=0?stepDirection:Math.Sign(Array.IndexOf(SettingsOrder,Tab)-prior));
                }else if(!preferences && !home && before>=0 && after>=0 && presented!=OverviewPage){
                    int direction=stepDirection!=0?stepDirection:Math.Sign(after-before);
                    SlideSection(journal?JournalHost:output?DeviceScroll:Scroll,direction);
                    SlideSection(SectionTitle,direction,22);
                }else if(!home && !app.StagingPanel)SlideSection(Workspace,preferences?1:-1,26);
            }
            presented=Tab;
        }
        if(home){
            SyncOverview();
            RenderOverview(lastOverviewStatus,lastState??"未连接",app.active?.Title??app.Config.Profiles[0].Title);
        }
        if(output){EnsureManager();SyncManager();if(!alreadyManaging)DeviceScroll.ChangeView(null,0,null,true);}
    }
    void ShowSheetContent(){
        bool home=Tab==OverviewPage,output=Tab==OutputPage,journal=Tab==JournalPage;
        BackToProfile.Visibility=Page.Visibility=home?Visibility.Collapsed:Visibility.Visible;
        SettingsTabs.Visibility=preferences?Visibility.Visible:Visibility.Collapsed;
        DeviceScroll.Visibility=output?Visibility.Visible:Visibility.Collapsed;
        JournalHost.Visibility=journal?Visibility.Visible:Visibility.Collapsed;
        Scroll.Visibility=home || output || journal?Visibility.Collapsed:Visibility.Visible;
        WorkspaceNotice.Visibility=!home && !preferences && WorkspaceNotice.IsOpen?Visibility.Visible:Visibility.Collapsed;
        if(!home)SectionTitle.Text=preferences?"软件设置":Tab==0?"按键映射  ·  "+Edited.Title:Sections.Single(s=>s.id==SelectedTool).name;
    }
    // Reuse one editor so changing tools preserves controller routing, capture
    // and nested pickers. Keep its frame intact through the closing animation.
    void StyleSheet(){
        bool tool=!preferences;
        Editor.MaxWidth=tool?672:double.PositiveInfinity;
        Editor.VerticalAlignment=tool?VerticalAlignment.Bottom:VerticalAlignment.Stretch;
        Editor.Padding=tool?new(16):new(20,12,20,16);
        Editor.Margin=tool?new(12,0,12,62):new(16,4,16,68);
        Editor.Background=tool?toolGlass:preferenceGlass;
        Editor.BorderThickness=new(tool?1:0);
        Editor.BorderBrush=tool?cardEdge:null;
        SheetHeader.Margin=tool?new(0):new(0,0,12,0);
        Grid.SetColumn(BackToProfile,tool?2:0);
        BackToProfile.Margin=tool?new(8,0,0,0):new(0,0,8,0);
        SheetCloseIcon.Glyph=tool?"\uE711":"\uE72B";
        SheetCloseIcon.FontSize=tool?12:16;
        Describe(BackToProfile,tool?"关闭 (Esc)":"返回方案 (Alt + ←)");
        SectionTitle.FontSize=tool?16:22;
        SectionTitle.Margin=tool?new(4,0,0,0):new(0);
        Page.Margin=tool?new(0,0,4,0):new(24,0,20,0);
        JournalHost.Margin=new(4,0,4,0);
        DeviceStack.Margin=new(2,0,4,0);
    }
    readonly SolidColorBrush cardEdge=new(Windows.UI.Color.FromArgb(28,128,128,128));
    void PaintSheet(double k){
        bool settings=SettingsTabs.Visibility==Visibility.Visible;
        HomeScroll.Opacity=settings?1-.76*k:1;
        if(SheetScrim!=null)SheetScrim.Opacity=settings?0:k;
    }
    readonly CardMotion sheet=new();
    internal double SheetProgress=>sheet.Progress;
    internal bool SheetMoving=>sheet.Moving;
    internal int SheetFrames=>sheet.Frames;
    void MoveSheet(bool opening){
        EnsureScrim();
        Editor.RenderTransformOrigin=preferences || SettingsTabs.Visibility==Visibility.Visible?new(.08,1):new(.5,1);
        sheet.Run(Editor,opening,k=>{
            PaintSheet(k);
            if(UsingPad)RefreshRing();
        },()=>{
            if(Tab==OverviewPage){
                if(SheetScrim!=null)SheetScrim.Visibility=Visibility.Collapsed;
                ShowSheetContent();
                Page.Children.Clear();
            }
            RefreshRing();
        });
    }
    internal void FinishSheetMotion()=>sheet.Finish();
    void MarkTools(){
        foreach(var (id,button) in links){
            bool selected=!preferences && Tab!=OverviewPage && SelectedTool==id;
            if(selected)button.Background=ToolSelectionBrush;
            else button.ClearValue(BackgroundProperty);
            AutomationProperties.SetItemStatus(button,selected?"已选中":"");
        }
    }
    readonly SolidColorBrush ToolSelectionBrush=new();
    internal static string OutputName(OutputMode mode)=>mode switch{
            OutputMode.XInput=>"Xbox 360",OutputMode.DS4=>"DualShock 4",OutputMode.DS5=>"DualSense",
            OutputMode.DSE=>"DualSense Edge",OutputMode.Keyboard=>"键盘",_=>"直连"
        };
}
