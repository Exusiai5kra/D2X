using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Hosting;
using Windows.System;
using Microsoft.Windows.Storage.Pickers;
using Windows.UI;


namespace D2X;

public sealed partial class Dashboard : UserControl
{
    readonly App app;
    readonly Window window;
    readonly bool editor;
    bool syncing;
    bool preferences;
    bool navigating;
    internal bool EditorPending {get;private set;}
    internal void PrepareEditor(){
        if(EditorPending)BuildEditor();
    }
    internal int Tab=>!editor || SettingsTabs==null?OverviewPage:preferences?SettingsTabs.Items.IndexOf(SettingsTabs.SelectedItem) switch{1=>5,2=>8,3=>4,4=>6,_=>7}:SchemePage;
    internal void Navigate(int tab){
        if(!editor || BackToProfile==null || SettingsTabs==null)return;
        if(tab is 2 or 3)tab=OverviewPage;
        navigating=true;
        preferences=tab is >=4 and <=8;
        BackToProfile.KeyboardAccelerators[0].IsEnabled=tab!=OverviewPage;

        Describe(Preferences,preferences?"返回方案":"软件设置");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(Preferences,preferences?"已选中":"");
        if(preferences)SettingsTabs.SelectedItem=SettingsTabs.Items[tab==5?1:tab==8?2:tab==4?3:tab==6?4:0];
        else SchemePage=tab;
        navigating=false;
        BuildEditor();
    }
    Windows.Foundation.TypedEventHandler<AppWindow,AppWindowChangedEventArgs>? captionChangedHandler;
    internal void Teardown(){
        SetActivePresentation(false);
        if(captionChangedHandler!=null){
            window.AppWindow.Changed-=captionChangedHandler;
            captionChangedHandler=null;
        }
        Journal?.ResetView();
        Journal=null;
        Page?.Children.Clear();
        QuickPage?.Children.Clear();
        QuickSchemeList?.Children.Clear();
        ProfileRows?.Children.Clear();
        RouteLinks?.Children.Clear();
        ProcessSky?.Children.Clear();
    }
    internal void ConnectCaption(OverlappedPresenter presenter){
        WindowActions.Visibility=Visibility.Visible;
        ConnectDrag();
        void Refresh(){
            bool enlarged=presenter.State==OverlappedPresenterState.Maximized;
            string label=enlarged?"还原":"最大化";
            SizeGlyph.Glyph=enlarged?"\uE923":"\uE922";
            Describe(MaximizePanel,label);
            ToolTipService.SetToolTip(MaximizePanel,label);
        }
        void ChangeSize(){
            if(presenter.State==OverlappedPresenterState.Maximized)presenter.Restore();
            else presenter.Maximize();
            Refresh();
        }
        MinimizePanel.Click+=(_,_)=>presenter.Minimize();
        MaximizePanel.Click+=(_,_)=>ChangeSize();
        Brand.DoubleTapped+=(_,_)=>ChangeSize();
        ClosePanel.Click+=(_,_)=>app.DismissFull();
        if(captionChangedHandler!=null)window.AppWindow.Changed-=captionChangedHandler;
        captionChangedHandler=(_,e)=>{if(e.DidSizeChange || e.DidPresenterChange)Refresh();};
        window.AppWindow.Changed+=captionChangedHandler;
        Refresh();
    }
    void ConnectDrag(){
        uint? pointerId=null;
        Windows.Graphics.PointInt32 origin=default,start=default;
        Brand.PointerPressed+=(_,e)=>{
            if(pointerId!=null || !e.GetCurrentPoint(Brand).Properties.IsLeftButtonPressed ||
               !Shell.GetCursorPos(out start) || !Brand.CapturePointer(e.Pointer))return;
            pointerId=e.Pointer.PointerId;
            origin=window.AppWindow.Position;
            e.Handled=true;
        };
        Brand.PointerMoved+=(_,e)=>{
            if(pointerId!=e.Pointer.PointerId || !Shell.GetCursorPos(out var current))return;
            if(!e.GetCurrentPoint(Brand).Properties.IsLeftButtonPressed){Brand.ReleasePointerCapture(e.Pointer);return;}
            if(editor && window.AppWindow.Presenter is OverlappedPresenter {State:OverlappedPresenterState.Maximized} presenter){
                if(Math.Abs(current.X-start.X)+Math.Abs(current.Y-start.Y)<5)return;
                double fraction=Math.Clamp((start.X-origin.X)/(double)window.AppWindow.Size.Width,0,1);
                presenter.Restore();
                origin=new(current.X-(int)(window.AppWindow.Size.Width*fraction),current.Y-24);
                start=current;
            }
            var target=Shell.DragTo(origin,start,current);
            if(target.X!=window.AppWindow.Position.X || target.Y!=window.AppWindow.Position.Y){
                window.AppWindow.Move(target);
            }
            e.Handled=true;
        };
        Brand.PointerReleased+=(_,e)=>{if(pointerId==e.Pointer.PointerId)Brand.ReleasePointerCapture(e.Pointer);};
        Brand.PointerCaptureLost+=(_,e)=>{if(pointerId==e.Pointer.PointerId)pointerId=null;};
        Brand.PointerCanceled+=(_,e)=>{if(pointerId==e.Pointer.PointerId)pointerId=null;};
    }
    void Heading(){
        if(editor && Tab==OverviewPage)SyncLinks();
    }
    Profile Edited=>app.Edited;

    internal Dashboard(App owner,Window host,bool large){
        app=owner;window=host;editor=large;
        InitializeComponent();
        if(editor){
            FindName(nameof(HomeScroll));
            FindName(nameof(SummaryStack));
            FindName(nameof(Editor));
            FindName(nameof(OutputActions));
            FindName(nameof(Dock));
            FindName(nameof(Quick));
            if(App.Testing){
                FindName(nameof(Manager));
                FindName(nameof(SheetScrim));
                FindName(nameof(CaptionScrim));
            }
        }else{
            FindName(nameof(SummaryStack));
            if(App.Testing)EnsureQuickScheme();
        }
        ConnectAdminIsland();
        ConnectRoute();
        if(editor)CreateWorkspace();
        else{
            Profiles.Visibility=BindingHeader.Visibility=Visibility.Collapsed;
            MiniName.Visibility=Visibility.Visible;
            MiniManage.Click+=async (_,_)=>{SelectLiveForEdit();await app.ExpandQuick(OutputPage,UsingPad);};
            QuickMap.Click+=(_,_)=>{SetQuickSchemeOpen(false);EnsureQuickEditor();OpenBindings();};
            // Parent is still null until the button template loads. A fullscreen
            // scan may finish earlier, so attach the caption exactly once.
            AddProcess.MaxWidth=144;
            AddProcess.Visibility=Visibility.Collapsed;
            Bind.Content=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center,Children={
                new TextBlock{Text="一键添加",TextAlignment=TextAlignment.Center},AddProcess}};
            Tools.Children.Remove(Theme);
            Tools.Children.Insert(0,Theme);
            FooterActions.Children.Remove(MoreActions);
            Tools.Children.Insert(0,MoreActions);
            ControlMetrics.RoundIcon(MoreActions);
            HoverIcon(MoreActions,(FontIcon)MoreActions.Content);
            ConnectCompactUi();
        }
        KeyDown+=(_,e)=>{
            if(e.Key==VirtualKey.Escape && !Profiles.IsDropDownOpen && !app.Busy){
                if(grabbed!=null){grabbed.Cancel();e.Handled=true;}
                else if(TestingKeys){SetKeyPreview(false);e.Handled=true;}
                else if(TestingAxes){SetAxisTest(false);e.Handled=true;}
                else if(!editor && QuickSchemeOpen){SetQuickSchemeOpen(false);e.Handled=true;}
                else if(Map?.Back()==true || CloseBindings())e.Handled=true;
                else if(!editor)app.HideQuick();
                else if(Tab!=OverviewPage){ReturnFromSettings(false);e.Handled=true;}
            }
        };
        if(BackToProfile!=null){
            BackToProfile.KeyboardAccelerators[0].IsEnabled=false;
            BackToProfile.Click+=(_,_)=>{
                if(Tab==OverviewPage || app.Busy)return;
                ReturnFromSettings(false);
            };
        }
        ConnectPadFeedback();
        // Keep native thumb travel and soften the state change.
        SmoothSwitches(DeviceStack);
        if(editor){
            Pin.Visibility=Hide.Visibility=Full.Visibility=Visibility.Collapsed;
            Quick.Visibility=Editor.Visibility=Visibility.Visible;
            SettingsTabs.SelectionChanged+=(_,_)=>{if(!navigating && preferences)BuildEditor();};
        }else{
            AutoOptions.Visibility=Visibility.Collapsed;
            ActualThemeChanged+=(_,_)=>ApplyAccent();
            Root.ColumnSpacing=0;
            Columns.ColumnSpacing=0;
            ConnectDrag();

        }

        Theme.Click+=async (_,_)=>{app.Look.FollowSystem=false;await app.SwitchTheme(RequestedTheme!=ElementTheme.Dark);};
        Hide.Click+=(_,_)=>app.HideQuick();
        Quit.Click+=(_,_)=>app.QuitAll();
        if(Quick!=null)Quick.Click+=async (_,_)=>await app.CollapseFull(UsingPad);
        Full.Click+=async (_,_)=>await app.ExpandQuick(OverviewPage,UsingPad);

        Preferences.Click+=(_,_)=>{
            if(app.Busy)return;
            bool pad=UsingPad;
            if(!editor){_=app.ExpandQuick(7,pad);return;}
            var target=this;
            if(target.preferences && app.FullVisible){
                target.ReturnFromSettings(pad);
                return;
            }
            target.Navigate(7);
            if(pad){
                target.UsePad();
                target.UpdateLayout();
                target.FocusHome();
            }
        };
        ActionsMenu.Opening+=(_,_)=>StyleProfileMenu(ActionsMenu,MoreActions);
        ActionsMenu.Opened+=(_,_)=>FocusMenuItem(ActionsMenu,0);
        Retry.Click+=(_,_)=>app.RestartEngine();
        Pin.Click+=(_,_)=>((OverlappedPresenter)window.AppWindow.Presenter).IsAlwaysOnTop=Pin.IsChecked==true;
        Auto.Toggled+=OnAutoToggled;

        Profiles.SelectionChanged+=(_,_)=>{
            int selected=Profiles.SelectedIndex;
            if(syncing || selected<0 || selected>=app.Config.Profiles.Count)return;
            if(!editor && selected!=LiveIndex)ActivateScheme(app.Config.Profiles[selected]);
            else if(editor && selected!=app.index)app.Select(selected);
        };

        Bind.Click+=async (_,_)=>await Guard(()=>editor?Pick(false,Bind):AddCurrentApp(Bind));
        Remove.Click+=async (_,_)=>await Guard(()=>UnbindApp(Edited.Apps.FirstOrDefault()));
        Reset.Click+=async (_,_)=>await Guard(async ()=>{
            if(!await Confirm("恢复默认",$"保留名称、输出模式和绑定，恢复「{Edited.Title}」的所有参数？"))return;
            app.ResetEdited();
        });
        Import.Click+=async (_,_)=>await Guard(async ()=>{
            var file=await Open(".json");
            if(file==null)return;
            var imported=Settings.Load(file);
            if(!await Confirm("替换所有方案","导入可能启用键盘、鼠标、反馈及音频控制。导入后会暂停，恢复后生效。"))return;
            app.ImportConfig(imported);
        });
        Export.Click+=async (_,_)=>await Guard(async ()=>{
            var picker=new FileSavePicker(window.AppWindow.Id){SuggestedFileName="D2X"};
            picker.FileTypeChoices.Add("配置文件",new[]{".json"});
            var file=await picker.PickSaveFileAsync();
            if(file!=null)app.Config.Save(file.Path);
        });
    }
    void OnAutoToggled(object sender,RoutedEventArgs e){
        if(!syncing && app.AutomaticProfiles!=((ToggleSwitch)sender).IsOn)app.SetAutomaticProfiles(((ToggleSwitch)sender).IsOn);
    }
    internal void EnsureQuickEditor(){
        if(editor || QuickEditor!=null)return;
        FindName(nameof(QuickEditor));
        MapBack.Click+=(_,_)=>{if(Map?.Back()!=true)CloseBindings();};
        QuickScroll.ViewChanged+=(_,e)=>{
            if(UsingPad){
                if(!e.IsIntermediate && QuickScroll==lastStickPane)TrackScrolledFocus(QuickScroll);
                RefreshRing();QueueRingRefresh();
            }
        };
        if(app.Look.Font!="")InterfaceFont.Apply(QuickEditor,FontFamily);
        if(QuickSaved!=null)QuickSaved.Text=shownSave=app.SaveStatus;
    }
    static readonly Windows.UI.ViewManagement.UISettings UiSettings=new();
    static Microsoft.UI.Composition.CompositionEasingFunction MotionEase(Microsoft.UI.Composition.Compositor compositor)=>
        compositor.CreateCubicBezierEasingFunction(new(.2f,0),new(0,1));
    internal static void Rise(FrameworkElement view){
        if(!view.IsLoaded || !UiSettings.AnimationsEnabled)return;
        var visual=ElementCompositionPreview.GetElementVisual(view);
        using var anim=visual.Compositor.CreateScalarKeyFrameAnimation();
        using var ease=MotionEase(visual.Compositor);
        anim.InsertKeyFrame(0,.32f);anim.InsertKeyFrame(1,1,ease);
        anim.Duration=TimeSpan.FromMilliseconds(170);
        visual.StartAnimation("Opacity",anim);
        using var slide=visual.Compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(0,new Vector3(0,5,0));slide.InsertKeyFrame(1,Vector3.Zero,ease);
        slide.Duration=TimeSpan.FromMilliseconds(190);
        ElementCompositionPreview.SetIsTranslationEnabled(view,true);
        visual.StartAnimation("Translation",slide);
    }
    async Task Guard(Func<Task> action){
        if(app.Busy)return;
        app.Busy=true;RefreshRing();
        var other=editor?app.compact:app.full;
        if(other!=null)other.IsEnabled=false;
        try{await action();}
        catch(Exception e){Shell.MessageBox(App.Handle(window),e.Message,"D2X",48);}
        finally{if(other!=null)other.IsEnabled=true;app.Busy=false;RefreshRing();}
    }
    internal FileOpenPicker CreatePicker(params string[] extensions){
        var picker=new FileOpenPicker(window.AppWindow.Id);
        foreach(var ext in extensions)picker.FileTypeFilter.Add(ext);
        return picker;
    }
    async Task<string?> Open(params string[] extensions)=>
        (await CreatePicker(extensions).PickSingleFileAsync())?.Path;
    async Task<bool> Confirm(string heading,string message,Button? origin=null){
        var trigger=Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(XamlRoot) as Control;
        var dialog=new Confirmation{FontFamily=FontFamily,RequestedTheme=RequestedTheme,Title=heading,Content=message};
        InterfaceFont.Dialog(dialog);
        ActiveConfirmation=dialog;
        app.UpdatePadRouting();
        try{return await ExpandCommand(dialog,origin)==ContentDialogResult.Primary;}
        finally{
            ActiveConfirmation=null;
            app.UpdatePadRouting();
            if(UsingPad && trigger is {IsLoaded:true})FocusItem(trigger);
        }
    }
    internal CommandDialog RenameDialog(out TextBox input,Profile? target=null){
        target??=Edited;
        var field=input=new TextBox{VerticalContentAlignment=VerticalAlignment.Center,MinHeight=ControlMetrics.CommandHeight,Text=target.Name,PlaceholderText=target.DefaultTitle,
            MaxLength=Profile.MaxNameLength,AcceptsReturn=false};
        var content=new StackPanel{Spacing=8};
        content.Children.Add(field);
        Hint(content,"留空恢复为「"+target.DefaultTitle+"」。");
        var dialog=new CommandDialog{FontFamily=FontFamily,RequestedTheme=RequestedTheme,Title="重命名方案",
            Content=content,PrimaryButtonText="保存",CloseButtonText="取消",DefaultButton=ContentDialogButton.Primary};
        InterfaceFont.Dialog(dialog);
        dialog.Opened+=(_,_)=>{field.Focus(FocusState.Programmatic);field.SelectAll();};
        return dialog;
    }
    async Task RenameCurrent(Profile? target=null,Button? owner=null){
        target??=Edited;
        var dialog=RenameDialog(out var field,target);
        if(await ShowShortcut(dialog,owner)==ContentDialogResult.Primary)app.RenameProfile(field.Text,target);
    }
    internal GamePicker? ActivePicker {get;private set;}
    async Task AddCurrentApp(Button origin){
        string path=await app.RefreshFullscreen();
        if(!FullscreenApp.Eligible(path)){
            await Pick(true,origin,"");
            return;
        }
        int existing=app.Config.Owner(path);
        if(existing<0 && !LiveScheme.Global){
            var (targetIndex,merged)=app.Config.QuickBind(path,LiveScheme);
            if(merged){
                FinishQuickMerge(targetIndex,path);
                return;
            }
            AddOrSelect(path,-1,targetIndex);
        }else AddOrSelect(path,existing);
        Feedback((existing<0?"已添加 · ":"已绑定 · ")+ApplicationNames.For(path));
    }
    void FinishQuickMerge(int targetIndex,string path){
        app.Reload(targetIndex);
        app.Change(keepLiveProfile:true);
        Feedback($"已加入「{app.Config.Profiles[targetIndex].Title}」 · {ApplicationNames.For(path)}");
    }
    void AddOrSelect(string path,int existing,int? createdIndex=null){
        bool home=!editor || Tab==OverviewPage;
        if(existing>=0){
            if(!home)app.Select(existing);
            else if(!ReferenceEquals(LiveScheme,app.Config.Profiles[existing]))ActivateScheme(app.Config.Profiles[existing]);
            else SelectLiveForEdit();
        }else{
            if(home)app.ClearManual();
            app.Reload(createdIndex??app.Config.Bind(path));app.Change();
        }
    }
    async Task Pick(bool create=false,Control? origin=null,string? fullscreen=null){
        var picker=new GamePicker(app.Config,fullscreen??await app.RefreshFullscreen(),UsingPad,create){FontFamily=FontFamily,RequestedTheme=RequestedTheme};
        var trigger=origin??(create?(Tab==OutputPage?AddSelection:AddRoute):Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(XamlRoot) as Control);
        InterfaceFont.Dialog(picker);
        ActivePicker=picker;
        app.UpdatePadRouting();
        ContentDialogResult result;
        try{result=await ExpandCommand(picker,trigger);}
        finally{
            ActivePicker=null;
            app.UpdatePadRouting();
            if(UsingPad && trigger is {IsLoaded:true})FocusItem(trigger);
        }
        var path=picker.Accepted?picker.SelectedPath:result switch{ContentDialogResult.Primary=>picker.SelectedPath,ContentDialogResult.Secondary=>await Open(".exe"),_=>null};
        if(string.IsNullOrEmpty(path))return;
        int existing=app.Config.Owner(path);
        if(create){
            AddOrSelect(path,existing);
        }else if(existing!=app.index){
            if(existing>=0 && !await Confirm("移动应用绑定",
                $"将 {ApplicationNames.For(path)} 从「{app.Config.Profiles[existing].Title}」移到「{Edited.Title}」？原方案的设置会保留。"))return;
            app.AttachApplication(path);
            if(UsingPad)FocusItem(Bind);
        }
        if(create && preferences)Navigate(SchemePage);
    }
    internal void LoadProfiles(string[] titles){
        syncing=true;Profiles.ItemsSource=titles;syncing=false;
        // A binding or rename can change the action without a new fullscreen path.
        if(!editor)lastAddPath=null;
    }
    OutputMode? lastMode;
    internal void Sync(){
        syncing=true;
        Profiles.SelectedIndex=editor?app.index:LiveIndex;
        if(!editor && MapHeading!=null){
            MapHeading.Text="按键映射  ·  "+Edited.Title;
            if(Map!=null && !Map.Current)CloseBindings();
        }
        if(editor){
            SyncBindings();
            audioRumble?.Sync();
            if(Tab==OverviewPage)SyncOverview();
        }
        MiniName.Text=shownTitle=LiveScheme.Title;
        if(QuickSchemeOpen)SyncShadeRows();
        Auto.IsOn=app.AutomaticProfiles;
        if(QuickAuto!=null)QuickAuto.IsOn=app.AutomaticProfiles;
        SyncHomeLevels();
        if(editor && Tab==OutputPage){EnsureManager();SyncManager();}

        Heading();
        var shown=editor?Edited:LiveScheme;
        ToolTipService.SetToolTip(Profiles,shown.Title+(shown.AppHint==""?"":"\n"+string.Join("\n",shown.Apps.Select(ApplicationNames.For))));
        if(!editor && lastMode!=LiveScheme.Mode){
            lastMode=LiveScheme.Mode;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(MiniOutputModel,OutputName(LiveScheme.Mode));
        }
        syncing=false;
    }
    internal Button QuickButton=>Quick;
    string? lastState;
    internal bool OutputReady {get;private set;}
    // Read the live output, independently of the scheme being edited.
    void ShowState(Status s){
        OutputReady=!app.Paused && !s.Released && !s.NeedsAdmin && s.Raw!=null && s.Mode!=OutputMode.Direct && s.Note!="键盘 · 等待前台";
    }
    string OutputGlyph(Status s)=>s.Released?"\uE8CE":!OutputReady?"\uE7BA":s.Mode==OutputMode.Keyboard?"\uE765":"\uE7FC";
    string? lastAddPath;
    internal readonly TextBlock AddProcess=new(){FontSize=11,LineHeight=14,TextAlignment=TextAlignment.Center,
        TextTrimming=TextTrimming.CharacterEllipsis,MaxLines=1};
    void ShowAddTarget(string path){
        if(editor){SyncLinks();return;}
        var button=Bind;
        bool available=FullscreenApp.Eligible(path);
        bool merge=available && app.Config.Owner(path)<0 && !LiveScheme.Global;
        string action=merge?"加入当前方案":available?"快捷添加全屏游戏":"新建方案";
        if(QuickSchemeAdd!=null){
            QuickSchemeAdd.Content="＋ "+action;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(QuickSchemeAdd,action);
            if(!available)QuickSchemeAdd.ContextFlyout=null;
            else QuickSchemeAdd.ContextFlyout??=ManualAddMenu(QuickSchemeAdd);
        }
        AddProcess.Text=available?ApplicationNames.For(path):"";
        AddProcess.Visibility=available?Visibility.Visible:Visibility.Collapsed;
        string hint=merge?$"加入「{LiveScheme.Title}」 · {AddProcess.Text}":
            available?"一键添加 · "+AddProcess.Text:"一键添加 · 选择应用";
        Describe(button,hint);
        if(!merge)ToolTipService.SetToolTip(button,available?AddProcess.Text:"选择要添加的应用");
    }
    Profile? shownProfile;
    string? shownTitle,shownModel,shownSave;
    (string Message,bool Problem)? shownNotice;
    (bool Paused,bool Released,bool Panel,bool? Bluetooth,int? Battery,bool? Charging,int Rate,bool DirectAxes)? connectionState;
    internal void Render(Status s,string warning,int presses=0,int[]? order=null){
        Map?.Poll(s);
        UpdateClockConnection(s);
        audioRumble?.RefreshStatus();
        RefreshNotice(s);
        if(hideFailure!=null && warning==s.HideFailure)warning="";
        if(!editor && QuickSaved!=null){
            if(shownSave!=app.SaveStatus)QuickSaved.Text=shownSave=app.SaveStatus;
            if(!Profiles.IsDropDownOpen && (Profiles.SelectedIndex!=LiveIndex || lastMode!=LiveScheme.Mode))Sync();
        }
        if(TestingAxes && app.Paused)SetAxisTest(false);
        if(AxisTest!=null && AxisTest.IsEnabled==app.Paused)AxisTest.IsEnabled=!app.Paused;
        AxisView?.Render(s,app.Paused);
        string model=app.Paused?"已暂停":s.Model!=""?s.Model:"等待手柄";
        if(shownModel!=model)Model.Text=shownModel=model;
        string current=app.Paused?"已暂停":s.Released?"直连":s.Raw==null?"未连接":
            s.NeedsAdmin?"需要管理员权限":s.Mode==OutputMode.Direct?"转换未就绪":s.Note;
        lastState=current;
        ShowState(s);
        if(!editor || Tab is OverviewPage or JournalPage){
            if(!editor)lastOverviewStatus=s;
            RenderKeys(s,presses,order);
        }
        if(managedState!=null)managedState.Text=!app.Manage?"已关闭":s.Released?"已释放 · "+current:
            s.Mode==OutputMode.Keyboard?"键盘模式 · 不隐藏实体手柄":s.HideFailure!=""?"未隐藏 · "+s.HideFailure:s.NeedsAdmin?"未隐藏 · 需要管理员权限":s.Managed?"已隐藏 · "+s.Mode:s.Raw==null?s.Note:s.Warning==""?"等待隐藏":"未隐藏 · "+s.Warning;
        string profile=app.active?.Title??app.Config.Profiles[0].Title;
        if(!ReferenceEquals(shownProfile,app.active) || shownTitle!=profile){
            shownProfile=app.active;
            if(!editor)lastAddPath=null;
            MiniName.Text=shownTitle=profile;
            if(QuickSchemeOpen)SyncShadeRows();
            SyncHomeLevels();
        }
        if(editor){
            lastOverviewStatus=s;
            if(Tab==OverviewPage)RenderOverview(s,current,profile);
            if(Tab==OutputPage){
                if(managerActive!=app.active){EnsureManager();SyncManager();}
            }
        }
        if((!editor || Tab==OverviewPage) && lastAddPath!=app.FullscreenPath){
            lastAddPath=app.FullscreenPath;
            ShowAddTarget(lastAddPath);
        }
        bool waiting=s.Raw==null && !s.Released && !app.Paused;
        bool problem=warning!="" || waiting && s.Note is not ("等待 DualSense 接入" or "正在扫描 USB 与蓝牙…");
        string message=warning!=""?warning:waiting && problem?s.Note:
            app.index>0 && !app.Config.Auto && !app.Manual?"自动切换已关闭，当前使用全局方案。":
            "";
        if(editor && preferences)message="";
        if(shownNotice!=(message,problem)){
            shownNotice=(message,problem);
            var notice=editor?WorkspaceNotice:Notice;
            notice.Message=message;
            notice.Severity=problem?InfoBarSeverity.Warning:InfoBarSeverity.Informational;
            if(editor && notice.IsOpen!=(message!="")){
                notice.Visibility=message!=""?Visibility.Visible:Visibility.Collapsed;
                notice.IsOpen=message!="";
            }
        }
        if(!editor)RenderCompactHero(s,current,message,problem);
        var connection=(app.Paused,s.Released,s.PanelInput,s.Raw?.BT,s.Raw?.Battery,s.Raw?.Charging,s.Rate,s.DirectAxes!=null);
        if(connection!=connectionState){
            connectionState=connection;
            Connection.Text=!app.Paused && !s.Released && s.Raw is Frame frame?
                (frame.BT?"蓝牙":"USB")+(s.Rate>0?" · "+s.Rate+" Hz":"")+(frame.Battery>=0?" · "+(frame.Charging?"充电中 ":"")+frame.Battery+"%":""):
                app.Paused?"恢复后继续转换":s.Released && (s.PanelInput || s.DirectAxes!=null)?"直连模式":"通过 USB 或蓝牙连接";
        }
        if(!app.Paused && !s.Released && s.Raw is Frame f){
            if(!editor)return;
            if(Tab==4 && readings!=null){
                var o=s.Mapped;
                readings.Text=$"原始摇杆   {f.LX}, {f.LY}   /   {f.RX}, {f.RY}\n陀螺仪   {f.Pitch}, {f.Yaw}\n映射摇杆   {o.LX}, {o.LY}   /   {o.RX}, {o.RY}\n按键   0x{o.Buttons:X4}      LT / RT   {o.LT} / {o.RT}";
            }
        }else{
            if(readings!=null)readings.Text=s.Released?"已停止采集":"等待输入";
        }
        if(diag!=null)diag.Text=$"{app.Audio}\n实体手柄    {s.Note}\n当前方案    {s.Name}\n蓝牙原生 PS：{NativePsStatus(s,app.General.BluetoothNativePs,app.Paused)}\n{s.Warning}".Trim();
    }
}