using System;
using System.Linq;
using System.IO;
using System.Threading;
using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
namespace D2X;
public sealed partial class Dashboard
{
    TextBlock? diag,readings,managedState;
    internal ToggleSwitch? NativePsToggle;
    internal const string NativePsLabel="蓝牙原生 PS 体验";
    internal const string NativePsHelp="蓝牙映射时，使用系统播放的声音生成 3 kHz HD 触觉（0x32）。不支持时回退到 0x31。开启下方音频模拟震动时优先使用方案音源。直连由游戏控制。";
    internal static string NativePsStatus(Status s,bool enabled,bool paused){
        if(paused)return "已暂停";
        if(s.Released)return "直连 · 由游戏控制";
        if(s.Raw is not Frame frame)return "等待连接";
        if(!frame.BT)return "USB 有线模式";
        if(!enabled)return "已关闭";
        return s.Haptics switch{
            BluetoothFeedback.ProfileAudio=>"方案音频模拟震动优先 · 0x31 反馈",
            BluetoothFeedback.Starting=>"正在准备 HD 触觉",
            BluetoothFeedback.Ready=>"HD 触觉已就绪",
            BluetoothFeedback.Streaming=>"HD 触觉输出中 · 3 kHz",
            BluetoothFeedback.Fallback=>"已回退 0x31 标准反馈",
            _=>"0x31 反馈 · HD 触觉未启用"
        };
    }
    static void Hint(Panel page,string label)=>page.Children.Add(new TextBlock{
        Text=label,TextWrapping=TextWrapping.Wrap,FontSize=13,Opacity=.72,LineHeight=20});
    static void Header(Panel page,string label)=>page.Children.Add(new TextBlock{
        Text=label,Tag="section",FontSize=16,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,Margin=new(0,4,0,0)});
    void ButtonRow(Panel page,string label,Action action){
        var button=ControlMetrics.Command(label);button.HorizontalAlignment=HorizontalAlignment.Left;
        button.Click+=(_,_)=>{try{action();}catch(Exception e){Shell.MessageBox(App.Handle(window),e.Message,"D2X",48);}};
        page.Children.Add(button);
    }
    Grid Row(Panel page,string text,int width,FrameworkElement control){
        var row=new Grid{ColumnSpacing=ControlMetrics.Gap,MinHeight=control is Control?ControlMetrics.CommandHeight:0};
        row.ColumnDefinitions.Add(new(){Width=new(width)});
        row.ColumnDefinitions.Add(new());
        var label=new TextBlock{Text=text,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};
        row.Children.Add(label);
        if(control is Control)Microsoft.UI.Xaml.Automation.AutomationProperties.SetLabeledBy(control,label);
        Grid.SetColumn(control,1);
        row.Children.Add(control);page.Children.Add(row);return row;
    }
    readonly System.Collections.Generic.Dictionary<string,KeyVisual> icons=new();
    KeyVisual Key(string name)=>icons.TryGetValue(name,out var icon)?icon:icons[name]=new(name);
    internal Grid? MappingTiles;
    internal PageComboBox? MappingLayer;
    static void Describe(FrameworkElement view,string text){
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(view,text);
        ToolTipService.SetToolTip(view,text);
    }
    Button KeyPicker(string label,string[] values,int index,Action<int> update){
        var button=ControlMetrics.Command("");
        button.MinWidth=0;button.Padding=new(0);button.HorizontalAlignment=HorizontalAlignment.Stretch;
        bool xbox=Edited.Xbox && label!="修饰键";
        void Display(int selected){
            index=selected;
            button.Content=Key(values[index]).Icon(xbox);
            Describe(button,label+" → "+values[index]);
        }
        Display(index);
        var panel=new Grid{ColumnSpacing=8,RowSpacing=8};
        button.Click+=async (_,_)=>await Guard(async ()=>{
            panel.RequestedTheme=ActualTheme;
            bool dark=ActualTheme==ElementTheme.Dark;
            if(panel.Children.Count==0){
                const int columns=5;
                for(int i=0;i<columns;i++)panel.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
                for(int i=0;i<values.Length;i++){
                    int item=i;
                    if(i%columns==0)panel.RowDefinitions.Add(new(){Height=GridLength.Auto});
                    var tile=new Button{Width=40,Height=ControlMetrics.RowHeight,MinWidth=0,MinHeight=0,Padding=new(0),
                        BorderThickness=new(0),CornerRadius=new(ControlMetrics.Radius),
                        Style=(Style)Application.Current.Resources["SubtleButtonStyle"],
                        Content=Key(values[i]).Icon(xbox)};
                    Describe(tile,values[i]);
                    tile.Click+=(_,_)=>{
                        ShortcutEditor?.Hide();
                        if(syncing || item==index)return;
                        Display(item);update(item);app.Change();
                    };
                    Grid.SetRow(tile,i/columns);Grid.SetColumn(tile,i%columns);
                    panel.Children.Add(tile);
                }
            }
            for(int i=0;i<values.Length;i++){
                var tile=(Button)panel.Children[i];
                bool selected=i==index;
                tile.Background=access.HighContrast?null:ControlMetrics.Pill(dark);
                tile.BorderThickness=new(selected?2:access.HighContrast?1:0);
                if(selected)tile.BorderBrush=new Microsoft.UI.Xaml.Media.SolidColorBrush(app.Accent);
                else tile.ClearValue(Control.BorderBrushProperty);
            }
            await ShowShortcut(new CommandDialog{Title=label,Content=panel,FontFamily=FontFamily},button);
        });
        return button;
    }
    void MapRow(Panel page,string label,Button target){
            var row=new Grid{ColumnSpacing=4};
            row.ColumnDefinitions.Add(new(){Width=new(40)});
            row.ColumnDefinitions.Add(new(){Width=new(16)});
            row.ColumnDefinitions.Add(new());
            var source=new Border{Height=40,CornerRadius=new(20),Child=Key(label).Icon(),
                Background=(Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["CardBackgroundFillColorSecondaryBrush"]};
            Describe(source,label);
            var arrow=new FontIcon{Glyph="\uE72A",FontSize=11,Opacity=.58,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            Grid.SetColumn(arrow,1);Grid.SetColumn(target,2);
            row.Children.Add(source);row.Children.Add(arrow);row.Children.Add(target);
            page.Children.Add(row);
    }
    void Choice(Panel page,string label,string[] values,int index,Action<int> update,int width=134){
        if(Array.IndexOf(Profile.Sources,label)>=0){
            MapRow(page,label,KeyPicker(label,values,index,update));
            return;
        }
        if(label=="修饰键"){
            var modifier=KeyPicker(label,values,index,update);
            modifier.Width=96;modifier.HorizontalAlignment=HorizontalAlignment.Left;
            Row(page,label,width,modifier);
            return;
        }
        var box=new PageComboBox{HorizontalAlignment=HorizontalAlignment.Stretch,MinWidth=0,ItemsSource=values};
        box.SelectedIndex=index;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box,label);
        box.SelectionChanged+=(_,_)=>{if(box.SelectedIndex>=0 && !syncing){update(box.SelectedIndex);app.Change();}};
        Row(page,label,width,box);
    }
    static void SmoothSwitches(DependencyObject panel){
        if(!UiSettings.AnimationsEnabled)return;
        foreach(var toggle in PadControls(panel).OfType<ToggleSwitch>())
            toggle.Toggled+=(_,_)=>FadeIn(toggle,.76f);
    }
    ToggleSwitch Toggle(Panel page,string label,bool value,Action<bool> update,bool preview=false){
        var box=new ToggleSwitch{OffContent="",OnContent="",IsOn=value,Width=40,MinWidth=0,HorizontalAlignment=HorizontalAlignment.Right};
        box.Toggled+=(_,_)=>{update(box.IsOn);if(!preview)app.Change();};
        Row(page,label,180,box);
        return box;
    }
    void SliderRow(Panel page,string label,int min,int max,int value,Action<int> update,bool preview=false){
        string Caption(int n)=>n<0?"保持":n+"%";
        var slider=new PageSlider{Minimum=min,Maximum=max,StepFrequency=1,Value=value};
        var row=Row(page,label,128,slider);
        var number=new TextBlock{Text=Caption(value),HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center};
        row.ColumnDefinitions.Add(new(){Width=new(54)});Grid.SetColumn(number,2);row.Children.Add(number);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(slider,label);

        slider.ValueChanged+=(_,e)=>{
            int n=(int)e.NewValue;number.Text=Caption(n);
            if(!syncing){update(n);if(!preview){AxisView?.Refresh();app.Change();}}
        };
    }
    internal StackPanel TouchpadSettings(Profile p,bool preview=false){
        var panel=new StackPanel{Spacing=ControlMetrics.Gap,Tag="touchpad",Margin=new(0,ControlMetrics.GroupGap,ControlMetrics.Gap,0)};
        if(!preview)Header(panel,"触控板");
        var options=new StackPanel{Spacing=ControlMetrics.Gap,Visibility=p.TouchMouse?Visibility.Visible:Visibility.Collapsed};
        Toggle(panel,"触控板映射鼠标",p.TouchMouse,on=>{
            p.TouchMouse=on;
            options.Visibility=on?Visibility.Visible:Visibility.Collapsed;
        },preview);
        panel.Children.Add(options);
        SliderRow(options,"指针灵敏度",20,300,p.TouchSensitivity,n=>p.TouchSensitivity=n,preview);
        SliderRow(options,"滑行惯性（摩擦力）",0,100,p.TouchInertia,n=>p.TouchInertia=n,preview);
        Hint(options,"0% 阻力最大即停，数值越高滑行与滚屏越顺滑");
        Toggle(options,"轻点点击与拖拽",p.TouchTapClick,on=>p.TouchTapClick=on,preview);
        Hint(options,"单指轻点左键，双击按住拖拽");
        ToggleSwitch? natural=null;
        Toggle(options,"双指手势",p.TouchTwoFingerGestures,on=>{
            p.TouchTwoFingerGestures=on;
            natural!.IsEnabled=on;
        },preview);
        Hint(options,"双指轻点右键，双指滑动滚屏，双指捏合缩放");
        natural=Toggle(options,"自然滚动方向",p.TouchNaturalScroll,on=>p.TouchNaturalScroll=on,preview);
        natural.IsEnabled=p.TouchTwoFingerGestures;
        Hint(panel,"可在「按键映射」中将任意按键（如触板左按/右按）设为鼠标左/右/中/侧键。");
        return panel;
    }
    static void ArrangeTiles(Grid grid){
        const int count=2;
        if(grid.ColumnDefinitions.Count==count)return;
        grid.ColumnDefinitions.Clear();grid.RowDefinitions.Clear();
        for(int i=0;i<count;i++)grid.ColumnDefinitions.Add(new());
        for(int k=0;k<grid.Children.Count;k++){
            if(k%count==0)grid.RowDefinitions.Add(new(){Height=GridLength.Auto});
            Grid.SetRow((FrameworkElement)grid.Children[k],k/count);Grid.SetColumn((FrameworkElement)grid.Children[k],k%count);
        }
    }
    void KeyboardPage(Profile p,StackPanel? container=null){
        var keyboardHost=container??Page;
        Header(keyboardHost,"键盘映射");
        Hint(keyboardHost,"点右侧键帽改键，选「未绑定」清除。");
        var grid=MappingTiles=new Grid{ColumnSpacing=16,RowSpacing=8};
        keyboardHost.Children.Add(grid);
        for(int i=0;i<Profile.Sources.Length;i++){
            int source=i;
            string label=Profile.Sources[i];
            var button=ControlMetrics.Command("");
            button.Padding=new(0);button.MinWidth=0;button.HorizontalAlignment=HorizontalAlignment.Stretch;
            void Display(){
                int code=p.KeyboardKeys[source];
                button.Content=new TextBlock{Text=KeyVisual.MouseCaption(KeyboardOutput.Labels[code]),FontSize=13,Opacity=code==0?.62:1};
                Describe(button,label+" → "+KeyboardOutput.Labels[code]);
            }
            Display();
            var choices=new Grid{RowSpacing=4,ColumnSpacing=4};
            button.Click+=async (_,_)=>await Guard(async ()=>{
                choices.RequestedTheme=ActualTheme;
                bool dark=ActualTheme==ElementTheme.Dark;
                const int cols=8;
                if(choices.Children.Count==0){
                    for(int col=0;col<cols;col++)choices.ColumnDefinitions.Add(new());
                    foreach(var entry in KeyboardOutput.Labels){
                        int key=entry.Key,n=choices.Children.Count;
                        if(n%cols==0)choices.RowDefinitions.Add(new(){Height=GridLength.Auto});
                        var tile=new Button{Content=KeyVisual.MouseCaption(entry.Value),Tag=key,HorizontalAlignment=HorizontalAlignment.Stretch,MinWidth=0,MinHeight=0,Height=ControlMetrics.RowHeight,Padding=new(0),FontSize=12,
                            BorderThickness=new(0),CornerRadius=new(ControlMetrics.Radius),Style=(Style)Application.Current.Resources["SubtleButtonStyle"]};
                        Describe(tile,entry.Value);
                        tile.Click+=(_,_)=>{
                            ShortcutEditor?.Hide();
                            if(syncing || p!=Edited || p.KeyboardKeys[source]==key)return;
                            p.KeyboardKeys[source]=key;Display();app.Change();
                        };
                        Grid.SetRow(tile,n/cols);Grid.SetColumn(tile,n%cols);choices.Children.Add(tile);
                    }
                }
                foreach(Button tile in choices.Children){
                    bool selected=(int)tile.Tag==p.KeyboardKeys[source];
                    tile.Background=access.HighContrast?null:ControlMetrics.Pill(dark);
                    tile.BorderThickness=new(selected?2:access.HighContrast?1:0);
                    if(selected)tile.BorderBrush=new Microsoft.UI.Xaml.Media.SolidColorBrush(app.Accent);
                    else tile.ClearValue(Control.BorderBrushProperty);
                }
                await ShowShortcut(new CommandDialog{Title=label,Content=choices,FontFamily=FontFamily},button);
            });
            MapRow(grid,label,button);
        }
        ArrangeTiles(grid);
        Hint(keyboardHost,p.Global?"全局方案会向前台窗口发送按键。":p.Detached?"绑定应用后才会发送按键。":"切出绑定应用时自动松键。");
        Hint(keyboardHost,"游戏可能同时收到手柄和键盘输入。");
    }
    Microsoft.UI.Xaml.Media.Brush HairlineBrush=>access.HighContrast?Foreground:new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(32,128,128,128));
    // Keep each heading with its controls inside clean hairline-divided sections
    // rather than nested card boxes inside the already-framed sheet.
    void GroupSettings(){
        var items=Page.Children.ToArray();
        Page.Children.Clear();
        StackPanel? group=null;
        int sections=0;
        StackPanel BeginSection(){
            var panel=new StackPanel{Spacing=8};
            bool first=sections++==0;
            Page.Children.Add(new Border{
                BorderThickness=first?new(0):new(0,1,0,0),
                BorderBrush=HairlineBrush,
                Padding=first?new(0,0,0,8):new(0,16,0,8),
                Child=panel
            });
            return panel;
        }
        foreach(var item in items){
            if(item is TextBlock{Tag:"section"} heading){
                group=BeginSection();
                heading.Margin=new(0,0,0,4);
                group.Children.Add(heading);
                continue;
            }
            group??=BeginSection();
            group.Children.Add(item);
        }
    }

    static string[] TargetsFor(Profile p)=>p.Mode is OutputMode.DSE or OutputMode.DS5 or OutputMode.DS4
            ? ["不输出","× 叉","○ 圆圈","□ 方块","△ 三角","↑","↓","←","→",p.Mode==OutputMode.DS4?"Share":"创建",p.Mode==OutputMode.DS4?"Options":"选项","L1","R1","L3","R3","L2","R2","PS",..Profile.MouseNames]
            : Profile.Targets;

    void GuideChoice(Panel parent,Profile p){
        GuideMethod[] methods=[GuideMethod.Disabled,GuideMethod.Auto,GuideMethod.Native,GuideMethod.GameBar];
        Choice(parent,"PS / Guide 键",["不呼出","自动（优先 Xbox Guide）","Xbox Guide","Game Bar（兼容模式）"],
            Array.IndexOf(methods,p.Guide),v=>{
                p.Guide=methods[v];
                var other=editor?app.compact:app.full;
                if(other?.Map?.Current==true && other.Edited.Xbox){
                    var target=other.Map.Guide.Children.OfType<Grid>()
                        .SelectMany(g=>g.Children.OfType<PageComboBox>()).FirstOrDefault(box=>Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(box)=="PS / Guide 键");
                    if(target!=null && target.SelectedIndex!=v){other.syncing=true;target.SelectedIndex=v;other.syncing=false;}
                }
            },editor?134:104);
    }
    internal void BuildEditor(){
        BuildPage();
        if(editor && app.Look.Font!="")InterfaceFont.Apply(Page,FontFamily);
    }
    void BuildPage(){
        if(!editor)return;
        if(TestingAxes)SetAxisTest(false,false);
        if(!window.AppWindow.IsVisible){
            EditorPending=true;
            return;
        }
        EditorPending=false;
        SetSection();
        var p=Edited;
        componentRows=null;diag=null;readings=null;managedState=null;NativePsToggle=null;
        ClockToggle=null;ClockRate=EdgeClockRate=null;standardRates=edgeRates=clockDriver=null;clockText=null;
        CheckUpdate=null;InstallUpdate=null;updateText=null;AutoUpdate=null;UpdateChannel=null;DebugExport=null;
        LoginToggle=null;SilentToggle=null;AdminToggle=null;swatch=null;
        Array.Clear(BindingButtons);Array.Clear(PadButtons);
        Map?.CloseInline();Map=null;
        MappingTiles=null;MappingLayer=null;AxisView=null;AxisTest=null;
        if(Tab!=1)app.UpdatePadRouting();
        AdaptiveSwitch=GlobalOverride=null;ApplyEffects=null;TriggerScope=null;EffectMode=new PageComboBox[2];
        audioRumble=null;
        if(Tab==OverviewPage && SheetMoving)return;
        Page.Children.Clear();
        // Presets stay editable while pass-through is active.
        bool muted=Tab==1 && p.Mode==OutputMode.Direct && !access.HighContrast;
        var mutedBrush=new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Gray);
        var mutedKnobBrush=new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White);
        foreach(var key in PaletteKeys){
            if(key.StartsWith("Slider") || key.StartsWith("ToggleSwitchFill") || key.StartsWith("ToggleSwitchStroke"))
                Page.Resources[key]=muted?mutedBrush:Resources[key];
            else if(key.StartsWith("ToggleSwitchKnob"))
                Page.Resources[key]=muted?mutedKnobBrush:Resources[key];
        }
        Heading();
        if(Tab==SoundPage){
            // Leave the overlay scrollbar clear of percentage labels and toggle switches.
            Page.Margin=new(0,0,ControlMetrics.SectionGap,0);
            Hint(Page,"震动强度跟随当前方案。音量调节仅作用于连接的手柄。");
            LevelGrid.ColumnDefinitions.Clear();
            if(LevelGrid.RowDefinitions.Count==0){
                LevelGrid.RowDefinitions.Add(new(){Height=GridLength.Auto});
                LevelGrid.RowDefinitions.Add(new(){Height=GridLength.Auto});
                LevelGrid.RowSpacing=16;
                Grid.SetColumn((FrameworkElement)LevelGrid.Children[1],0);
                Grid.SetRow((FrameworkElement)LevelGrid.Children[1],1);
                RumbleLabel.Width=MicLabel.Width=96;
            }
            LevelGrid.Margin=new(0,12,0,0);
            Page.Children.Add(LevelGrid);
            AddSpeakerControls();
            NativePsToggle=GeneralSwitch(NativePsLabel,app.General.BluetoothNativePs,
                value=>app.SaveGeneral(app.General with{BluetoothNativePs=value}));
            Hint(Page,NativePsHelp);
            audioRumble=new(this);
            Page.Children.Add(audioRumble.Root);
            SyncHomeLevels();
        }
        if(Tab==8)ControllerTests();
        if(Tab==7)GeneralPage();
        if(Tab==6)SupportPage();
        if(Tab is OutputPage or OverviewPage or JournalPage)return;
        if(Tab==5)ThemePage();
        if(p.Mode==OutputMode.Keyboard && Tab is 0 or 1){
            if(Tab==0)KeyboardPage(p);
            else if(Tab==1){
                Header(Page,"扳机");
                SliderRow(Page,"扳机死区",0,90,p.Trigger,v=>p.Trigger=v);
                AddPreview(p);
                app.UpdatePadRouting();
                AdaptiveControls(p);
                Page.Children.Add(TouchpadSettings(p));
            }
            Scroll.ChangeView(null,0,null,true);return;
        }
        if(Tab==0){
        if(!p.Virtual)Hint(Page,"直连时改键不生效。");
        var targets=TargetsFor(p);
        Map=new BindingList(this,Page,Scroll,targets);
        }
        if(Tab==1){
        bool direct=p.Mode==OutputMode.Direct;
        AddPreview(p);
        int mappingStart=Page.Children.Count;
        SliderRow(Page,"左摇杆死区",0,50,p.Left,v=>p.Left=v);
        SliderRow(Page,"右摇杆死区",0,50,p.Right,v=>p.Right=v);
        SliderRow(Page,"扳机死区",0,90,p.Trigger,v=>p.Trigger=v);
        SliderRow(Page,"响应曲线",50,250,p.Curve,v=>p.Curve=v);
        ToolTipService.SetToolTip(AxisView,"响应曲线为 100% 时是线性的。预览不含改键、轴交换、反转或体感。");
        Toggle(Page,"反转右摇杆 Y 轴",p.Flip,v=>p.Flip=v);
        Toggle(Page,"交换左右摇杆",p.Swap,v=>p.Swap=v);
        AdaptiveControls(p);
        Page.Children.Add(TouchpadSettings(p));
        if(muted)for(int i=mappingStart;i<Page.Children.Count;i++)Page.Children[i].Opacity=.68;
        }

        if(Tab==4){
        diag=new(){TextWrapping=TextWrapping.Wrap};readings=new(){TextWrapping=TextWrapping.Wrap};
        ComponentPanel();
        Header(Page,"实体手柄与 HidHide");
        managedState=new(){TextWrapping=TextWrapping.Wrap};
        Page.Children.Add(managedState);
        Hint(Page,"可在「通用 › 手柄操作」开关；切回直连、键盘、暂停或退出时自动恢复。");
        ButtonRow(Page,"获取 HidHide 官方安装程序 ↗",()=>{
            if(!App.Testing){using var browser=Process.Start(new ProcessStartInfo("https://github.com/nefarius/HidHide/releases/latest"){UseShellExecute=true});}
        });
        BuildOverclock();
        Header(Page,"DSE / DS5 虚拟手柄");
        Hint(Page,"仅使用 DSE / DS5 模拟时需安装 HIDMaestro 驱动（会同时安装本机受信任签名证书）。");
        var driver=ControlMetrics.Command("安装 HIDMaestro 驱动…");
        driver.HorizontalAlignment=HorizontalAlignment.Left;
        Page.Children.Add(driver);
        driver.Click+=async (_,_)=>await Guard(async ()=>{
            if(!await Confirm("安装虚拟手柄驱动","继续将请求管理员权限。确认后安装 HIDMaestro 驱动和本机签名证书。") || App.Testing)return;
            using var setup=Process.Start(new ProcessStartInfo(Environment.ProcessPath!,"--install-sony"){UseShellExecute=true,Verb="runas"});
        });
        if(!app.Manage){
        Header(Page,"输入与兼容性");
        Toggle(Page,"当前方案虚拟输出时尝试独占实体手柄",p.Exclusive,v=>{p.Exclusive=v;app.RefreshInfo();});
        Hint(Page,"未启用 HidHide 时可尝试独占手柄以减少双重输入；已被占用的设备会自动退回共享读取。");
        }
        Header(Page,"设备状态");
        Page.Children.Add(diag);
        Header(Page,"输入与映射预览");
        Page.Children.Add(readings);
        Hint(Page,"若游戏仍出现双重按键，请检查 HidHide 或 Steam Input，并重启游戏。");
        var diagLinks=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};
        ButtonRow(diagLinks,"打开配置与日志目录",()=>{
            Directory.CreateDirectory(Settings.Folder);
            using var explorer=Process.Start(new ProcessStartInfo(Settings.Folder){UseShellExecute=true});
        });
        ButtonRow(diagLinks,"打开 HidHide 配置",()=>{
            string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"Nefarius Software Solutions\HidHide\x64\HidHideClient.exe");
            using var client=Process.Start(new ProcessStartInfo(File.Exists(path)?path:"https://docs.nefarius.at/projects/HidHide/Simple-Setup-Guide/"){UseShellExecute=true});
        });
        Page.Children.Add(diagLinks);
        ButtonRow(Page,"重新打开新手引导（OOBE）",()=>app.ShowWelcome());
        }
        if(preferences && Tab!=6)GroupSettings();
        SmoothSwitches(Page);
        if(Tab==1)app.UpdatePadRouting();
        if(Tab==4)app.RefreshInfo();
        Scroll.ChangeView(null,0,null,true);

    }
}