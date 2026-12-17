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


namespace ControllerHelper;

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
    internal int Tab=>preferences?SettingsTabs.Items.IndexOf(SettingsTabs.SelectedItem) switch{1=>5,2=>8,3=>4,4=>6,_=>7}:SchemePage;
    internal void Navigate(int tab){
        navigating=true;
        preferences=tab is >=4 and <=8;
        BackToProfile.Visibility=preferences?Visibility.Visible:Visibility.Collapsed;
        BackToProfile.KeyboardAccelerators[0].IsEnabled=preferences;
        Rename.Visibility=preferences?Visibility.Collapsed:Visibility.Visible;
        SettingsTabs.Visibility=preferences?Visibility.Visible:Visibility.Collapsed;
        Describe(Preferences,preferences?"返回方案":"软件设置");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(Preferences,preferences?"已选中":"");
        if(preferences)SettingsTabs.SelectedItem=SettingsTabs.Items[tab==5?1:tab==8?2:tab==4?3:tab==6?4:0];
        else SchemePage=tab;
        navigating=false;
        BuildEditor();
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
        var profile=editor && Tab==OverviewPage?LiveScheme:Edited;
        if(ProfileTitle.Text!=profile.Title){
            ProfileTitle.Text=profile.Title;
            FadeIn(ProfileTitle,.62f);
        }
        SchemeIcon.Glyph=profile.Global?"\uE80F":"\uE7FC";
        Describe(Scheme,"切换生效方案，"+profile.Title);
        ToolTipService.SetToolTip(Scheme,profile.Title+"\n"+(profile.Global?"全局默认方案":profile.AppHint));
    }
    Profile Edited=>app.Edited;
    internal Slider? motor;
    internal Dashboard(App owner,Window host,bool large){
        app=owner;window=host;editor=large;
        InitializeComponent();
        Surface.Photo.Connect(host);
        ConnectRoute();
        if(editor)CreateWorkspace();
        else{
            QuickMap.Visibility=Visibility.Visible;
            QuickMap.Click+=(_,_)=>OpenBindings();
            MapBack.Click+=(_,_)=>{if(Map?.Back()!=true)CloseBindings();};
        }
        KeyDown+=(_,e)=>{
            if(e.Key==VirtualKey.Escape && !Profiles.IsDropDownOpen && !app.Busy){
                if(TestingAxes){SetAxisTest(false);e.Handled=true;}
                else if(Map?.Back()==true || !editor && CloseBindings())e.Handled=true;
                else if(!editor)app.HideQuick();
            }
        };
        BackToProfile.KeyboardAccelerators[0].IsEnabled=false;
        BackToProfile.Click+=(_,_)=>{
            if(!preferences || app.Busy)return;
            ReturnFromSettings(false);
        };
        ConnectPadFeedback();
        // Keep native thumb travel and soften the state change.
        SmoothSwitches(DeviceStack);
        if(editor){
            Pin.Visibility=Hide.Visibility=Full.Visibility=Diagnostic.Visibility=QuickSwitch.Visibility=Visibility.Collapsed;
            Quick.Visibility=Editor.Visibility=Visibility.Visible;
            SettingsTabs.SelectionChanged+=(_,_)=>{if(!navigating && preferences)BuildEditor();};
        }else{
            MoreModes.Visibility=AutoOptions.Visibility=RecentApp.Visibility=Visibility.Collapsed;
            BuildQuickModes();
            Root.ColumnSpacing=0;
            Columns.ColumnSpacing=0;
            ConnectDrag();

        }
        Loaded+=(_,_)=>Rise(Root);
        Theme.Click+=async (_,_)=>{app.Look.FollowSystem=false;await app.SwitchTheme(RequestedTheme!=ElementTheme.Dark);};
        Hide.Click+=(_,_)=>app.HideQuick();
        Quit.Click+=(_,_)=>app.Quit();
        Quick.Click+=(_,_)=>app.ToggleQuickFromFull();
        Full.Click+=(_,_)=>{app.full.Navigate(OverviewPage);app.ShowFull();};
        void FitStatus(){
            if(editor)return;
            double side=Math.Max(Tools.ActualWidth,FooterActions.ActualWidth)+8;
            StatusGroup.MaxWidth=Math.Max(0,FooterRow.ActualWidth-2*side);
        }
        FooterRow.SizeChanged+=(_,_)=>FitStatus();
        FooterActions.SizeChanged+=(_,_)=>FitStatus();
        Tools.SizeChanged+=(_,_)=>FitStatus();
        Preferences.Click+=(_,_)=>{
            if(app.Busy)return;
            var target=app.full;
            if(target.preferences && app.fullWindow.AppWindow.IsVisible){
                target.ReturnFromSettings(UsingPad);
                return;
            }
            else target.Navigate(7);
            bool pad=UsingPad;
            if(!editor)app.ShowFull();
            if(pad){
                target.UsePad();
                target.UpdateLayout();
                target.FocusHome();
            }
        };
        Diagnostic.Click+=(_,_)=>app.ShowFull(true);
        Retry.Click+=(_,_)=>{if(app.engine!=null)app.engine.Restart=true;app.RefreshInfo();};
        Pin.Click+=(_,_)=>((OverlappedPresenter)window.AppWindow.Presenter).IsAlwaysOnTop=Pin.IsChecked==true;
        if(editor)Direct.Click+=(_,_)=>app.Mode(OutputMode.Direct);
        KeysMode.Click+=(_,_)=>app.Mode(OutputMode.Keyboard);
        if(editor)Xbox.Click+=(_,_)=>app.Mode(OutputMode.XInput);
        DS4.Click+=(_,_)=>app.Mode(OutputMode.DS4);
        DS5.Click+=(_,_)=>app.Mode(OutputMode.DS5);
        DSE.Click+=(_,_)=>app.Mode(OutputMode.DSE);
        Pause.Click+=(_,_)=>app.TogglePause();
        Lifetime.SelectionChanged+=(_,_)=>{
            if(!syncing && app.index>0 && Lifetime.SelectedIndex>=0){
                Edited.WhileRunning=Lifetime.SelectedIndex==1;app.Change();
            }
        };
        void ToggleAuto(object sender,RoutedEventArgs e){
            if(!syncing && app.AutomaticProfiles!=((ToggleSwitch)sender).IsOn)app.SetAutomaticProfiles(((ToggleSwitch)sender).IsOn);
        }
        Auto.Toggled+=ToggleAuto;
        QuickAuto.Toggled+=ToggleAuto;
        Profiles.SelectionChanged+=(_,_)=>{
            int selected=Profiles.SelectedIndex;
            if(syncing || selected<0 || selected>=app.Config.Profiles.Count)return;
            if(!editor && selected!=LiveIndex)ActivateScheme(app.Config.Profiles[selected]);
            else if(editor && selected!=app.index)app.Select(selected);
        };
        Rename.Click+=async (_,_)=>await Guard(async ()=>{SelectLiveForEdit();await RenameCurrent();});
        Bind.Click+=async (_,_)=>await Guard(async ()=>{if(!editor)SelectLiveForEdit();await Pick();});
        RecentApp.Click+=async (_,_)=>await Guard(()=>Pick());
        Remove.Click+=async (_,_)=>await Guard(()=>UnbindApp(Edited.Apps.FirstOrDefault()));
        Reset.Click+=async (_,_)=>await Guard(async ()=>{
            SelectLiveForEdit();
            if(!await Confirm("恢复默认","保留名称、输出模式和绑定，恢复当前方案的所有参数？"))return;
            app.ResetEdited();
        });
        Import.Click+=async (_,_)=>await Guard(async ()=>{
            var file=await Open(".json");
            if(file==null)return;
            var imported=Settings.Load(file);
            if(!await Confirm("替换所有方案","导入可能启用键盘、鼠标、反馈及音频控制。导入后会暂停，恢复后生效。"))return;
            app.Config=imported;app.Paused=true;app.ClearManual();app.Reload(0);app.Change();
        });
        Export.Click+=async (_,_)=>await Guard(async ()=>{
            var picker=new FileSavePicker(window.AppWindow.Id){SuggestedFileName="ControllerHelper"};
            picker.FileTypeChoices.Add("配置文件",new[]{".json"});
            var file=await picker.PickSaveFileAsync();
            if(file!=null)app.Config.Save(file.Path);
        });
    }
    static readonly Windows.UI.ViewManagement.UISettings UiSettings=new();
    static Microsoft.UI.Composition.CompositionEasingFunction MotionEase(Microsoft.UI.Composition.Compositor compositor)=>
        compositor.CreateCubicBezierEasingFunction(new(.2f,0),new(0,1));
    internal static void Rise(FrameworkElement view){
        if(!view.IsLoaded || !UiSettings.AnimationsEnabled)return;
        var visual=ElementCompositionPreview.GetElementVisual(view);
        var anim=visual.Compositor.CreateScalarKeyFrameAnimation();
        var ease=MotionEase(visual.Compositor);
        anim.InsertKeyFrame(0,.32f);anim.InsertKeyFrame(1,1,ease);
        anim.Duration=TimeSpan.FromMilliseconds(170);
        visual.StartAnimation("Opacity",anim);
        var slide=visual.Compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(0,new Vector3(0,5,0));slide.InsertKeyFrame(1,Vector3.Zero,ease);
        slide.Duration=TimeSpan.FromMilliseconds(190);
        ElementCompositionPreview.SetIsTranslationEnabled(view,true);
        visual.StartAnimation("Translation",slide);
    }
    async Task Guard(Func<Task> action){
        if(app.Busy)return;
        app.Busy=true;RefreshRing();
        var other=editor?app.compact:app.full;
        other.IsEnabled=false;
        try{await action();}
        catch(Exception e){Shell.MessageBox(App.Handle(window),e.Message,"ControllerHelper",48);}
        finally{other.IsEnabled=true;app.Busy=false;RefreshRing();}
    }
    internal FileOpenPicker CreatePicker(params string[] extensions){
        var picker=new FileOpenPicker(window.AppWindow.Id);
        foreach(var ext in extensions)picker.FileTypeFilter.Add(ext);
        return picker;
    }
    async Task<string?> Open(params string[] extensions)=>
        (await CreatePicker(extensions).PickSingleFileAsync())?.Path;
    async Task<bool> Confirm(string heading,string message){
        var trigger=Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(XamlRoot) as Control;
        var dialog=new Confirmation{FontFamily=FontFamily,XamlRoot=XamlRoot,RequestedTheme=RequestedTheme,Title=heading,Content=message};
        InterfaceFont.Dialog(dialog);
        ActiveConfirmation=dialog;
        app.UpdatePadRouting();
        try{return await dialog.ShowAsync()==ContentDialogResult.Primary;}
        finally{
            ActiveConfirmation=null;
            app.UpdatePadRouting();
            if(UsingPad && trigger is {IsLoaded:true})FocusItem(trigger);
        }
    }
    internal ContentDialog RenameDialog(out TextBox input){
        var field=input=new TextBox{Header="方案名称",Text=Edited.Name,PlaceholderText=Edited.DefaultTitle,
            MaxLength=Profile.MaxNameLength,AcceptsReturn=false};
        var content=new StackPanel{Spacing=8};
        content.Children.Add(field);
        Hint(content,"留空恢复为「"+Edited.DefaultTitle+"」。");
        var dialog=new ContentDialog{FontFamily=FontFamily,XamlRoot=XamlRoot,RequestedTheme=RequestedTheme,Title="重命名方案",
            Content=content,PrimaryButtonText="保存",CloseButtonText="取消",DefaultButton=ContentDialogButton.Primary};
        InterfaceFont.Dialog(dialog);
        dialog.Opened+=(_,_)=>{field.Focus(FocusState.Programmatic);field.SelectAll();};
        return dialog;
    }
    async Task RenameCurrent(){
        var dialog=RenameDialog(out var field);
        if(await dialog.ShowAsync()==ContentDialogResult.Primary)app.RenameProfile(field.Text);
    }
    internal GamePicker? ActivePicker {get;private set;}
    async Task Pick(bool create=false){
        var picker=new GamePicker(app.Config,app.Recent,UsingPad,create){FontFamily=FontFamily,XamlRoot=XamlRoot,RequestedTheme=RequestedTheme};
        var trigger=create?(Tab==OutputPage?AddSelection:Scheme):Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(XamlRoot) as Control;
        InterfaceFont.Dialog(picker);
        ActivePicker=picker;
        app.UpdatePadRouting();
        ContentDialogResult result;
        try{result=await picker.ShowAsync();}
        finally{
            ActivePicker=null;
            app.UpdatePadRouting();
            if(UsingPad && trigger is {IsLoaded:true})FocusItem(trigger);
        }
        var path=picker.Accepted?picker.SelectedPath:result switch{ContentDialogResult.Primary=>picker.SelectedPath,ContentDialogResult.Secondary=>await Open(".exe"),_=>null};
        if(string.IsNullOrEmpty(path))return;
        int existing=app.Config.Owner(path);
        if(create){
            if(existing>=0){
                if(!editor || Tab==OverviewPage)ActivateScheme(app.Config.Profiles[existing]);
                else app.Select(existing);
            }else{
                if(editor && Tab==OverviewPage)app.ClearManual();
                app.Reload(app.Config.Bind(path));app.Change();
            }
        }else if(existing!=app.index){
            if(existing>=0 && !await Confirm("移动应用绑定",
                $"将 {Path.GetFileName(path)} 从「{app.Config.Profiles[existing].Title}」移到「{Edited.Title}」？原方案的设置会保留。"))return;
            app.Config.Attach(app.index,path);
            app.Reload(app.index);app.Change();
            if(UsingPad)FocusItem(Bind);
        }
        if(create && preferences)Navigate(SchemePage);
    }
    internal void LoadProfiles(string[] titles){
        syncing=true;Profiles.ItemsSource=titles;syncing=false;
    }
    internal Button[] QuickModes {get;private set;}=[];
    Button[] OutputButtons=>editor?[Direct,Xbox,MoreModes]:QuickModes;
    void BuildQuickModes(){
        OutputHeading.Text="切换输出";
        ToolTipService.SetToolTip(OutputHeading,"切换当前生效方案的输出");
        BindingHeading.Text="生效方案";
        ModeStrip.ColumnSpacing=4;
        ModeStrip.ColumnDefinitions.Clear();
        QuickModes=new Button[OverviewModes.Length];
        for(int i=0;i<QuickModes.Length;i++){
            var mode=OverviewModes[i];
            var button=mode switch{OutputMode.XInput=>Xbox,OutputMode.Direct=>Direct,_=>new Button()};
            if(button!=Xbox && button!=Direct)ModeStrip.Children.Add(button);
            button.Click+=(_,_)=>ChooseOutput(mode);
            ModeStrip.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(i==0?1.16:1,GridUnitType.Star)});
            Grid.SetColumn(button,i);
            button.HorizontalAlignment=HorizontalAlignment.Stretch;
            button.MinWidth=0;button.Padding=new Thickness(0);button.Height=36;
            string label=mode switch{OutputMode.XInput=>"Xbox",OutputMode.Direct=>"直连",OutputMode.Keyboard=>"键盘",_=>mode.ToString()};
            button.Style=(Style)Application.Current.Resources["SubtleButtonStyle"];
            button.CornerRadius=new CornerRadius(10);
            button.Content=ProtocolVisual.Face(mode,label,compact:true);
            ToolTipService.SetToolTip(button,"修改生效方案的输出 · "+OutputName(mode));
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button,OutputName(mode));
            QuickModes[i]=button;
        }
        modeMarker=new ProtocolVisual.Marker(ModeStrip);
    }

    string? protocolModel;
    int lastMode=-1;
    internal void Sync(){
        syncing=true;
        Profiles.SelectedIndex=editor?app.index:LiveIndex;
        if(!editor){
            MapHeading.Text="按键映射  ·  "+Edited.Title;
            if(Map!=null && !Map.Current)CloseBindings();
        }
        if(editor){
            SyncBindings();
            if(Tab==OverviewPage)SyncOverview();
        }
        Auto.IsOn=QuickAuto.IsOn=app.AutomaticProfiles;
        if(editor && Tab==OutputPage)SyncManager();
        if(motor!=null)motor.Value=Edited.Rumble;
        Heading();
        var shown=editor?Edited:LiveScheme;
        ToolTipService.SetToolTip(Profiles,shown.Title+(shown.AppHint==""?"":"\n"+shown.AppHint));
        WhenRow.Visibility=Lifetime.Visibility=editor && app.index>0 && !Edited.Detached?Visibility.Visible:Visibility.Collapsed;
        Lifetime.SelectedIndex=(Edited.WhileRunning??app.Config.KeepRunning)?1:0;
        Pause.Content=app.Paused?"恢复":"暂停";
        (editor?LiveWheelButton:WheelButton).IsEnabled=!app.Paused;
        int mode=editor?Edited.Mode switch{OutputMode.Direct=>0,OutputMode.XInput=>1,_=>2}:Array.IndexOf(OverviewModes,LiveScheme.Mode);
        OtherLabel.Text=mode==2?OutputName(Edited.Mode):"其他输出";
        OtherMark.Visibility=mode==2?Visibility.Visible:Visibility.Collapsed;
        if(editor)UpdateStatusTip();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(MoreModes,mode==2?"已选中":"");
        if(mode!=lastMode){
            Button[] buttons=OutputButtons;
            if(editor){
                for(int i=0;i<buttons.Length;i++)buttons[i].Style=(Style)Application.Current.Resources[i==mode?"AccentButtonStyle":"DefaultButtonStyle"];
                XboxMark.Visibility=mode==1?Visibility.Visible:Visibility.Collapsed;
                DirectMark.Visibility=mode==0?Visibility.Visible:Visibility.Collapsed;
            }
            for(int i=0;i<buttons.Length;i++)
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(buttons[i],i==mode?"已选中":"");
            if(editor && buttons[mode].Visibility==Visibility.Visible)Rise(buttons[mode]);
            lastMode=mode;ApplyAccent();
        }
        syncing=false;
    }
    internal Button QuickButton=>Quick;
    string? lastFocus,lastState;
    internal bool OutputReady {get;private set;}
    // Read the live output, independently of the scheme being edited.
    void ShowState(Status s,string current){
        bool ready=!app.Paused && !s.Released && s.Raw!=null && s.Mode!=OutputMode.Direct && s.Note!="键盘 · 等待前台";
        if(current==lastState && OutputReady==ready && footerInput==(s.Raw!=null || s.PanelInput || s.DirectAxes!=null))return;
        lastState=current;
        OutputReady=ready;
        State.Text=current=="XInput · 已连接"?"Xbox 已连接":current;
        ToolTipService.SetToolTip(State,current);
        StatusDot.Fill=new SolidColorBrush(app.Paused?Color.FromArgb(255,215,146,15):
            ready?Color.FromArgb(255,21,165,105):s.Released && (s.PanelInput || s.DirectAxes!=null)?
            Color.FromArgb(255,65,143,225):Color.FromArgb(255,133,143,157));

    }
    string footerState="",footerProfile="",footerModel="";
    OutputMode footerMode;
    bool footerReady,footerInput;
    bool footerShowProfile;
    internal void Render(Status s,string warning,int presses=0,int[]? order=null){
        Map?.Poll(s);
        if(!editor){
            QuickSaved.Text=app.full.Saved.Text;
            if(!Profiles.IsDropDownOpen && (Profiles.SelectedIndex!=LiveIndex || lastMode!=Array.IndexOf(OverviewModes,LiveScheme.Mode)))Sync();
        }
        if(TestingAxes && app.Paused)SetAxisTest(false);
        if(AxisTest!=null && AxisTest.IsEnabled==app.Paused)AxisTest.IsEnabled=!app.Paused;
        AxisView?.Render(s,app.Paused);
        Model.Text=app.Paused?"已暂停":s.Model!=""?s.Model:s.Released?"直连":"等待手柄";
        string current=app.Paused?"已暂停":s.Released?"直连":s.Raw==null?"未连接":
            s.Mode==OutputMode.Direct?"转换未就绪":s.Note;
        ShowState(s,current);
        if(protocolModel!=s.Model){
            protocolModel=s.Model;
            if(editor)SyncProtocolStrip();
            else ApplyAccent();
        }
        if(!editor || Tab==OverviewPage){
            if(!editor)lastOverviewStatus=s;
            RenderKeys(s,presses,order);
        }
        if(managedState!=null)managedState.Text=!app.Manage?"已关闭":s.Released?"已释放   ·   "+current:
            s.Mode==OutputMode.Keyboard?"键盘模式   ·   不隐藏实体手柄":s.Managed?"已接管   ·   "+s.Mode:s.Raw==null?s.Note:s.Warning==""?"等待接管":"未接管   ·   "+s.Warning;
        string profile=app.active?.Title??app.Config.Profiles[0].Title;
        bool showProfile=preferences || (app.active!=null?!ReferenceEquals(app.active,Edited):app.index!=0);
        bool input=s.Raw!=null || s.PanelInput || s.DirectAxes!=null;
        if(current!=footerState || profile!=footerProfile || footerShowProfile!=showProfile || footerModel!=s.Model ||
            footerMode!=s.Mode || footerReady!=OutputReady || footerInput!=input){
            footerMode=s.Mode;footerReady=OutputReady;footerInput=input;
            footerModel=s.Model;
            footerState=current;footerProfile=profile;footerShowProfile=showProfile;
            int split=editor || !showProfile?-1:current.IndexOf(" · ",StringComparison.Ordinal);
            Active.Text=(editor?DevicePathText(s,current,OutputReady):split<0?current:current[..split])+(!editor && showProfile?" · "+profile:"");
            string path=DeviceName.Text==""?Active.Text:DeviceName.Text+" → "+Active.Text;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(StatusGroup,path);
            if(editor){
                RunningProfile.Text=profile;
                UpdateStatusTip();
            }else ToolTipService.SetToolTip(StatusGroup,path+"\n"+current+" · "+profile);
            if(editor && Tab!=OverviewPage)Rise(StatusGroup);
        }
        if(editor){
            lastOverviewStatus=s;
            if(Tab==OverviewPage)RenderOverview(s,current,profile);
            if(Tab==OutputPage && managerActive!=app.active)SyncManager();
        }
        string focus=!editor?"":app.Recent==""?"选择正在运行的应用":
            (app.RecentIsForeground?"前台   ":"最近前台   ")+Path.GetFileName(app.Recent);
        if(editor && focus!=lastFocus){
            lastFocus=FocusText.Text=focus;
            ToolTipService.SetToolTip(RecentApp,app.Recent==""?"查看运行中的程序":app.Recent);
        }
        bool waiting=s.Raw==null && !s.Released && !app.Paused;
        bool problem=warning!="" || waiting && s.Note is not ("等待 DualSense 接入" or "正在扫描 USB 与蓝牙…");
        string message=warning!=""?warning:waiting && problem?s.Note:
            app.index>0 && !app.Config.Auto && !app.Manual?"自动切换已关闭，当前使用全局方案。":
            "";
        var alert=editor?WorkspaceNotice:Notice;
        if(preferences && editor)message="";
        if(alert.Message!=message)alert.Message=message;
        alert.Severity=problem?InfoBarSeverity.Warning:InfoBarSeverity.Informational;
        if(alert.IsOpen!=(message!="")){
            alert.Visibility=message!=""?Visibility.Visible:Visibility.Collapsed;
            alert.IsOpen=message!="";
            if(!editor){
                // Keep the profile picker visible with a one-line alert, without shrinking touch targets.
                DeviceStack.Spacing=Notice.IsOpen?2:4;
                foreach(var card in new[]{DeviceCard,OutputCard,ProfileCard}){
                    if(Notice.IsOpen)card.Padding=new Thickness(15,6,15,6);
                    else card.Padding=new Thickness(15,12,15,12);
                }
            }
        }
        if(!app.Paused && !s.Released && s.Raw is Frame f){
            Connection.Text=(f.BT?"蓝牙":"USB")+(s.Rate>0?"  ·  "+s.Rate+" Hz":"")+(f.Battery>=0?"  ·  "+(f.Charging?"充电 ":"")+f.Battery+"%":"");
            if(!editor)return;
            if(Tab==4 && readings!=null){
                var o=s.Mapped;
                readings.Text=$"原始摇杆   {f.LX}, {f.LY}   /   {f.RX}, {f.RY}\n陀螺仪   {f.Pitch}, {f.Yaw}\n映射摇杆   {o.LX}, {o.LY}   /   {o.RX}, {o.RY}\n按键   0x{o.Buttons:X4}      LT / RT   {o.LT} / {o.RT}";
            }
        }else{
            Connection.Text=app.Paused?"恢复后继续转换":s.PanelInput?"游戏直接读取手柄":s.Released?"映射未启用":"通过 USB 或蓝牙连接";
            if(readings!=null)readings.Text=s.Released?"已停止采集":"等待输入";
        }
        if(diag!=null)diag.Text=$"{app.Audio}\n实体手柄    {s.Note}\n当前方案    {s.Name}\n{s.Warning}".Trim();
    }
}