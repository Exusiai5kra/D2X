using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Storage.Pickers;
using Windows.UI;

namespace D2X;

public partial class App
{
    // Do not start the main shell, the driver, shortcut registration or settings persistence.
    async Task OpenGallery(bool check){
        var host=panelWindow=new Window{Title="D2X   /   Gallery"};
        host.AppWindow.SetIcon(Shell.Icon);
        host.AppWindow.IsShownInSwitchers=!check;
        Shell.Place(host,1120,836,false,check);
        if(host.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter){
            presenter.PreferredMinimumWidth=(int)(750*Shell.WindowScale(host));
            presenter.PreferredMinimumHeight=(int)(480*Shell.WindowScale(host));
        }
        Config.Profiles=[new(){Mode=OutputMode.XInput},new(){Name="竞速",Mode=OutputMode.DS4,Detached=true},
            new(){Name="桌面",Mode=OutputMode.Keyboard,Detached=true}];
        active=Edited;
        compact=new(this,host,false);
        full=new(this,host,true);
        var gallery=new ComponentGallery(this,host);
        ControlMetrics.FocusWithin(gallery.Root);
        host.Content=gallery.Root;
        host.Closed+=(_,_)=>{gallery.Stop();Exit();};
        gallery.Theme(SystemDark);
        if(!check){host.Activate();return;}
        host.AppWindow.Show(false);
        await Task.Delay(400);
        using var log=new StreamWriter(FileInApp("gallery-results.txt")){AutoFlush=true};
        foreach(bool night in new[]{false,true}){
            gallery.Theme(night);
            await Task.Delay(280);
            await gallery.Verify(log,night,(name)=>Capture(gallery.Root,name,100));
        }
        if(shell!=null || engine!=null || timer!=null || mutex!=null)throw new Exception("Gallery has a live application service");
        log.WriteLine("PASS isolated gallery complete");
        host.Close();
    }
}

// Only the requested components leave these detached dashboards. No production
// window commands, profile tools, driver toggles or file pickers are hosted.
public sealed partial class Dashboard
{
    internal Action<Profile?>? GallerySelect;
    internal FrameworkElement GalleryRadar(Action<Profile?> select){
        GallerySelect=select;
        DeviceLine.Children.Remove(Sky);
        Sky.Height=216;OrbBox.Height=145;
        Sky.Loaded+=(_,_)=>{SetActivePresentation(true);SyncLinks(true);};
        Sky.Unloaded+=(_,_)=>SetActivePresentation(false);
        heroOrb!.IsHitTestVisible=true;
        return Sky;
    }
    internal FrameworkElement GalleryIdentity(){
        IdentityBand.Children.Remove(IdentityPair);
        return IdentityPair;
    }
    internal FrameworkElement GalleryScheme(){
        TitleIdentity.Children.Remove(QuickSchemeToggle);
        Columns.Children.Remove(QuickSchemeOverlay);
        GallerySelect=app.full.GallerySelect;
        QuickSchemeAdd.IsEnabled=false;
        QuickAuto.Toggled+=(_,_)=>{if(QuickAuto.IsOn)GallerySelect?.Invoke(null);};
        QuickSchemeToggle.HorizontalAlignment=HorizontalAlignment.Center;
        QuickSchemeOverlay.Height=312;
        MiniName.Text=LiveScheme.Title;
        return new StackPanel{Spacing=8,MaxWidth=440,Children={QuickSchemeToggle,QuickSchemeOverlay}};
    }
    internal FrameworkElement GalleryIsland(){
        PanelLayers.Children.Remove(AdminIsland);
        AdminRestart.IsEnabled=false;
        ShowAdminIsland(OutputMode.DSE);
        return AdminIsland;
    }
    internal void ReplayIsland(){ShowAdminIsland(null);ShowAdminIsland(OutputMode.DSE);}
    internal FrameworkElement GalleryTrigger(){
        var sample=new StackPanel{Spacing=8};
        Effects(sample,Edited,false,TriggerPair.Default,null);
        return sample;
    }
    internal ScrollViewer GalleryMap(){
        var rows=new StackPanel{Spacing=8};
        var scroll=new ScrollViewer{Content=rows,Height=290,HorizontalScrollMode=ScrollMode.Disabled};
        Map=new BindingList(this,rows,scroll,TargetsFor(Edited));
        return scroll;
    }
    internal void GalleryRender(){
        var mode=LiveScheme.Mode;
        var demo=new Status("DualSense Edge",OutputName(mode)+" · 已连接",
            new Frame(128,128,128,128,0,0,0,0,0,88,false,true,false),Rate:1000,Mode:mode){Released=mode==OutputMode.Direct};
        lastOverviewStatus=demo;
        ShowState(demo);
        app.compact.MiniName.Text=LiveScheme.Title;
        app.compact.ShowState(demo);
        app.compact.RenderCompactHero(demo,demo.Note,"",false);
        if(app.compact.QuickSchemeOpen){
            app.compact.ShadeTitle.Text=LiveScheme.Title;
            app.compact.RebuildQuickSchemeList();
        }
        RenderOverview(demo,demo.Note,LiveScheme.Title);
        heroOrb!.Update(demo,false,app.Dark);
        SyncLinks();
    }
    internal void GalleryTools(StackPanel bar,Action<string> clicked){
        foreach(var (_,name,glyph) in Sections){
            var button=SectionIcon(name,glyph);
            button.Click+=(_,_)=>{
                foreach(Button item in bar.Children)item.Background=item==button?ToolSelectionBrush:null;
                clicked(name);
            };
            bar.Children.Add(button);
        }
    }
}

internal sealed partial class ComponentGallery
{
    readonly App app;
    readonly Window host;
    internal readonly Grid Root=new(){Padding=new(12,12,16,8),RowSpacing=10,ColumnSpacing=12};
    readonly StackPanel entries=new(){Spacing=12,MaxWidth=1050,Padding=new(2,0,16,32)};
    readonly ScrollViewer scroll=new(){HorizontalScrollMode=ScrollMode.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    readonly TextBox search=new(){PlaceholderText="查找组件或控件名",Width=210,VerticalAlignment=VerticalAlignment.Center};
    readonly ListView group=new(){SelectionMode=ListViewSelectionMode.Single,IsItemClickEnabled=true};
    readonly TextBlock summary=Label("",13);
    readonly Button theme=new();
    readonly Dictionary<string,TextBox> notes=new();
    readonly List<(string Group,string Title,FrameworkElement Row,FrameworkElement Part)> cards=new();
    readonly List<Action<bool>> paints=new();
    readonly ThemeSurface flow=new();
    readonly DualCircleOrb hero=new();

    readonly OutputWheel wheel;
    readonly InputEvents events=new();
    readonly InputPreview journal;
    readonly AxisPreview axis;
    readonly Profile sample=new(){Mode=OutputMode.XInput,Left=16,Right=27,Trigger=12,Curve=155};
    readonly StackPanel flowSample=new(){Spacing=6};
    readonly CheckBox enabled=new(){Content="背景流光",IsChecked=true};
    readonly SolidColorBrush tile=new();
    readonly SolidColorBrush accent=new();
    readonly TextBlock empty=Label("没有匹配的组件，换个关键词试试。");

    readonly string[] groups=["全部组件","输出与方案","按键与映射","摇杆与扳机","导航与反馈","基础控件","浮卡与快捷键"];
    int category=1,selected=1,sector,rumble=65;
    bool night;
    ToolReveal? tools;
    Grid? tray;
    Button? revealButton;
    static TextBlock Label(string text,double size=14)=>new(){Text=text,FontSize=size,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};
    static StackPanel Row(params UIElement[] children){
        var row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=ControlMetrics.Gap,VerticalAlignment=VerticalAlignment.Center};
        foreach(var child in children)row.Children.Add(child);
        return row;
    }
    static Button ActionButton(string label,Action action){
        var button=ControlMetrics.Command(label);
        button.Click+=(_,_)=>action();
        return button;
    }
    static Grid Cells(int columns,IEnumerable<FrameworkElement> parts,double gap=8){
        var grid=new Grid{RowSpacing=gap,ColumnSpacing=gap};
        for(int i=0;i<columns;i++)grid.ColumnDefinitions.Add(new());
        int n=0;
        foreach(var view in parts){
            if(n%columns==0)grid.RowDefinitions.Add(new(){Height=GridLength.Auto});
            Grid.SetRow(view,n/columns);Grid.SetColumn(view,n%columns);
            grid.Children.Add(view);n++;
        }
        return grid;
    }
    static TextBlock Caption(string title){
        var label=Label(title,12);label.Opacity=.7;label.TextAlignment=TextAlignment.Center;
        return label;
    }
    static StackPanel Sample(string text,FrameworkElement element){
        element.HorizontalAlignment=HorizontalAlignment.Center;
        return new(){Spacing=6,VerticalAlignment=VerticalAlignment.Center,Children={element,Caption(text)}};
    }
    void Add(string title,string code,FrameworkElement sample,[System.Runtime.CompilerServices.CallerLineNumber]int line=0){
        var label=Label(title,17);label.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        var id=Label(code,12);id.Opacity=.61;
        var header=new Grid{ColumnSpacing=16};
        header.ColumnDefinitions.Add(new());header.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        header.Children.Add(new StackPanel{Spacing=4,Children={label,id}});
        var note=new TextBox{PlaceholderText="写下调整意见…",AcceptsReturn=true,MinHeight=72,TextWrapping=TextWrapping.Wrap,
            Visibility=Visibility.Collapsed,MaxLength=1000};
        notes.Add(title,note);
        var edit=ActionButton("标注",()=>{
            bool open=note.Visibility==Visibility.Collapsed;
            note.Visibility=open?Visibility.Visible:Visibility.Collapsed;
            if(open)note.Focus(FocusState.Programmatic);
        });
        int index=cards.Count;
        var inspect=ActionButton("单独查看",()=>Inspect(index));
        var panel=Row(inspect,edit);Grid.SetColumn(panel,1);header.Children.Add(panel);
        var source=SourcePanel(line);
        var body=new StackPanel{Spacing=16,Children={header,sample,note,source}};
        var card=new Border{CornerRadius=new(14),Padding=new(20),Background=tile,Child=body};
        entries.Children.Add(card);cards.Add((groups[category],title+" "+code,card,sample));
        Register(index,title,code,inspect,source);
    }
    internal ComponentGallery(App app,Window host){
        this.app=app;this.host=host;
        BuildShell();
        wheel=new OutputWheel(WheelCommand,true);
        journal=new InputPreview(events,true){Height=208};
        axis=new(sample,false);
        Outputs();Mapping();Analog();Navigation();Basics();Dialogs();
        entries.Children.Add(empty);
        BindNavigation();
    }
    string Notes()=>string.Join(Environment.NewLine+Environment.NewLine,notes.Where(x=>!string.IsNullOrWhiteSpace(x.Value.Text))
        .Select(x=>x.Key+"  ·  "+cards.First(c=>c.Title.StartsWith(x.Key+" ",StringComparison.Ordinal)).Title[x.Key.Length..].Trim()+Environment.NewLine+x.Value.Text.Trim()));
    async void Export(){
        string data=Notes();
        if(data==""){summary.Text="先点组件右侧的「标注」，填入希望调整的内容。";return;}
        try{
            var save=new FileSavePicker(host.AppWindow.Id){SuggestedFileName="D2X-组件调整清单"};
            save.FileTypeChoices.Add("文本",new[]{".txt"});
            if(await save.PickSaveFileAsync() is {} file){
                await File.WriteAllTextAsync(file.Path,data);
                summary.Text="已保存到 "+file.Path;
            }
        }catch(Exception ex){summary.Text="导出失败："+ex.Message;}
    }
    internal void Theme(bool dark){
        night=dark;
        Root.RequestedTheme=dark?ElementTheme.Dark:ElementTheme.Light;
        Root.Background=new SolidColorBrush(dark?ProtocolTheme.Rgb(30,30,32):ProtocolTheme.Rgb(243,243,245));
        theme.Content=dark?"浅色模式":"深色模式";
        TintGallery(dark);
        tile.Color=dark?ProtocolTheme.Rgb(43,43,46):Microsoft.UI.Colors.White;
        app.SetTheme(dark,false);
        accent.Color=app.Accent;
        foreach(var paint in paints)paint(dark);
        app.full.GalleryRender();
        PaintMode();
    }
    void Motion(){
        bool shown=host.AppWindow.Presenter is not Microsoft.UI.Windowing.OverlappedPresenter {State:Microsoft.UI.Windowing.OverlappedPresenterState.Minimized};
        app.full.SetActivePresentation(shown && cards[0].Row.Visibility==Visibility.Visible);
        flow.SetMotionActive(shown && flow.IsLoaded && enabled.IsChecked==true && flowSample.Parent is StackPanel {Parent:Border {Visibility:Visibility.Visible}});
    }
    internal void Stop(){flow.SetMotionActive(false);app.full.SetActivePresentation(false);}
    void PaintMode(){
        var mode=Dashboard.OverviewModes[selected];
        hero.Update("DualSense Edge",mode,false,false,mode==OutputMode.Direct,88,dark:night);
    }

    void SelectMode(int i){
        if(i==selected)hero.BounceOutput();else hero.Sweep(i>selected?1:-1);
        if(i!=0)priorMode=i;
        selected=i;PaintMode();
    }
    void WheelCommand(int action){
        if(action>=WheelGesture.Select && action<WheelGesture.Select+6)sector=action-WheelGesture.Select;
        if(action==WheelGesture.Next)sector=(sector+1)%6;
        if(action==WheelGesture.Prev)sector=(sector+5)%6;
        if(action==WheelGesture.Louder)rumble=Math.Min(100,rumble+5);
        if(action==WheelGesture.Quieter)rumble=Math.Max(0,rumble-5);
        wheel.Display("组件预览",sector,rumble);
    }
    void Outputs(){
        var scene=app.full.GalleryRadar(profile=>{
            if(profile!=null)app.compact.QuickAuto.IsOn=false;
            app.active=profile??app.Config.Profiles[0];
            app.full.GalleryRender();
        });
        Add("方案线与雷达","PlanCallout  /  Sky  ·  悬停编辑，拖动排序；左圆右键刷新，右圆右键显隐后台应用",scene);
        hero.InputClicked+=()=>hero.FireSignalPulse();
        hero.OutputClicked+=()=>SelectMode(selected==0?priorMode:0);
        hero.ModeScrolled+=d=>SelectMode((selected+(d>0?5:1))%6);
        Add("双圆与协议切换","DualCircleOrb  ·  左上圆模拟震动，右下圆点按直连，滚轮切换",
            hero);
        Add("实体手柄与实际输出","IdentityPair  ·  跟随模拟方案",app.full.GalleryIdentity());
        Add("协议色与标记","ProtocolSwatch  /  ProtocolTheme",Cells(6,Dashboard.OverviewModes.Select(mode=>{
            var dot=new ProtocolSwatch(32,5,true);
            var box=Sample(ProtocolTheme.OutputShortName(mode),dot);
            var name=(TextBlock)box.Children[1];name.Opacity=1;
            paints.Add(d=>{dot.Update(mode,"DualSense Edge",d);name.Foreground=new SolidColorBrush(ProtocolTheme.Label(mode,d));});
            return box;
        })));
        Add("设备与连接状态","DualCircleOrb.Core  /  Mini",Cells(6,new[]{"正常","充电","暂停","未连接","直连","迷你"}.Select((text,i)=>{
            var orb=new DualCircleOrb(i==5?OrbSize.Mini:OrbSize.Core);
            paints.Add(d=>orb.Update("DualSense",i==4?OutputMode.Direct:OutputMode.XInput,i==2,i==3,i==4,65,i==1,dark:d));
            return Sample(text,orb);
        })));
        wheel.BeginSelection("DualSense Edge",OutputMode.XInput);
        wheel.Display("组件预览",0,rumble);
        Add("输出轮盘","OutputWheel  ·  点击选择，滚轮调整震动",wheel);
        Add("方案胶囊与列表","QuickSchemeToggle  /  QuickSchemeShade  ·  点击展开",app.compact.GalleryScheme());
        Add("声音与反馈","PageSlider  /  HomeLevels  ·  震动、麦克风与扬声器，模拟四声道调节",LevelSample());
    }
    void Mapping(){
        category=2;
        Grid Symbols(IEnumerable<string> names,bool xbox)=>Cells(7,names.Select(name=>Sample(name,KeyLine.Picture(name,xbox,29))),14);
        Add("手柄按键图标","KeyVisual  /  DualSense Edge  ·  PS  /  Fn  /  背键",Symbols(Profile.Sources.Concat(new[]{"Share","Options"}),false));
        Add("Xbox 按键图标","KeyVisual  /  Xbox 360",Symbols(Profile.Targets.Skip(1),true));
        Add("按键提示与组合键","KeyLine  /  WheelShortcut",Cells(3,Enum.GetValues<WheelShortcut>().Select(s=>{
            var line=new KeyLine();line.Wheel(s);return Sample(WheelGesture.Labels[(int)s],line);
        })));
        Add("映射列表与选键","BindingList  ·  仅修改样例，可模拟按键",app.full.GalleryMap());
        var keys=KeyboardOutput.Labels.Values.Select(key=>new TextBlock{Text=key,FontSize=12,TextAlignment=TextAlignment.Center,
            TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center});
        Add("键盘与鼠标键位","KeyboardOutput.Labels",Cells(8,keys));
        void Emit(){
            events.Preview("× 叉","A",OutputMode.XInput);
            events.Preview("R2","鼠标左键",OutputMode.Keyboard);
            events.Preview("L1","LB",OutputMode.XInput);
            journal.Drain();
        }
        Emit();
        Add("实时按键与映射预览","InputPreview  /  InputEvents",new StackPanel{Spacing=6,Children={journal,ActionButton("追加模拟输入",Emit)}});
    }
    void Analog(){
        category=3;
        var controls=new StackPanel{Spacing=8,Children={axis}};
        paints.Add(axis.ApplyTheme);
        void Refresh(int n)=>axis.Render(new Status(Raw:new Frame((byte)n,58,205,165,(byte)n,(byte)(255-n),0,0,0,80,false,false,false)),false);
        void Slide(string name,int min,int max,int value,Action<int> change){
            var slider=new PageSlider{Header=name,Minimum=min,Maximum=max,Value=value,StepFrequency=1};
            slider.ValueChanged+=(_,e)=>{change((int)e.NewValue);axis.Refresh();};
            controls.Children.Add(slider);
        }
        Slide("模拟输入",0,255,70,Refresh);
        Slide("响应曲线",50,250,155,n=>sample.Curve=n);
        Slide("左摇杆死区",0,50,16,n=>sample.Left=n);
        Refresh(70);
        Add("摇杆、死区、扳机与响应曲线","AxisPreview  /  PageSlider",controls);
        Add("自适应扳机","TriggerPair  /  Effects  ·  不会写入设备",app.full.GalleryTrigger());
        var tests=new StackPanel{Spacing=8};app.full.TestControls(tests);
        Add("测试音与震动","ControllerTests  ·  仅模拟提示",tests);
    }
    void Navigation(){
        category=4;
        var plate=new Border{Height=40,Padding=new(6,4,6,4),CornerRadius=new(20),HorizontalAlignment=HorizontalAlignment.Left};
        paints.Add(d=>plate.Background=new SolidColorBrush(d?Color.FromArgb(24,255,255,255):Color.FromArgb(16,0,0,0)));
        var current=Caption("点击箭头展开");
        var bar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=2,HorizontalAlignment=HorizontalAlignment.Left};
        app.full.GalleryTools(bar,name=>current.Text=name);
        tray=new Grid{Width=0,Height=32,Visibility=Visibility.Collapsed,Children={bar}};
        Button Icon(string glyph)=>new(){Content=new FontIcon{Glyph=glyph,FontSize=16}};
        revealButton=Icon("\uE76B");
        var strip=Row(Icon("\uE700"),Icon("\uE708"),Icon("\uE713"));
        strip.Spacing=2;
        foreach(var item in strip.Children.OfType<Button>().Append(revealButton)){
            item.Style=(Style)Application.Current.Resources["SubtleButtonStyle"];
            item.BorderThickness=new(0);
            ControlMetrics.RoundIcon(item);
        }
        plate.Child=strip;
        var shield=Icon("\uEA18");
        foreach(var button in new[]{revealButton,shield}){
            button.Template=(ControlTemplate)Application.Current.Resources["DockToggleTemplate"];
            button.Width=button.Height=40;
            button.Padding=new(0);
            button.CornerRadius=new(20);
        }
        ToolTipService.SetToolTip(revealButton,"详细设置");
        var surface=new Border{CornerRadius=new(20),Opacity=0,IsHitTestVisible=false};
        bar.HorizontalAlignment=HorizontalAlignment.Right;
        var cluster=Row(tray,revealButton);cluster.Spacing=0;
        var arrow=new Grid{Height=40,HorizontalAlignment=HorizontalAlignment.Center,Margin=new(0,0,52,0),
            Children={surface,cluster}};
        shield.HorizontalAlignment=HorizontalAlignment.Center;
        shield.Margin=new(52,0,0,0);
        var actions=new Grid{Height=40,Children={plate,shield,arrow}};
        actions.SizeChanged+=(_,e)=>plate.Visibility=e.NewSize.Width>=460?Visibility.Visible:Visibility.Collapsed;
        bool expanded=false;
        paints.Add(_=>{
            surface.Background=shield.Background=plate.Background;
            revealButton.Background=expanded?null:plate.Background;
        });
        tools=new(tray,(FontIcon)revealButton.Content,k=>{
            arrow.Margin=new(0,0,52*(1-k),0);
            surface.Opacity=k;
            shield.Opacity=Math.Max(0,1-k*4);
            revealButton.Background=k==1?null:plate.Background;
        });
        revealButton.Click+=(_,_)=>{
            expanded=!expanded;
            shield.Visibility=expanded?Visibility.Collapsed:Visibility.Visible;
            tools.Show(expanded);
            current.Text=expanded?"选择一个工具":"点击箭头展开";
        };
        Add("快捷工具与五个入口","ToolReveal  /  SectionLink",new StackPanel{Spacing=8,Children={actions,current}});
        Add("设置标签栏","SettingsStrip",new SettingsStrip());
        var icons=new[]{("明暗","\uE708"),("设置","\uE713"),("更多","\uE700"),("置顶","\uE718"),("接管","\uEA18"),
            ("收起","\uE70E"),("返回","\uE72B"),("刷新","\uE72C"),("暂停","\uE769"),("恢复","\uE768"),("清空","\uE74D"),
            ("最小化","\uE921"),("最大化","\uE922"),("关闭","\uE8BB")};
        Add("圆形按钮与工具图标","DockTools  /  FontIcon",Cells(7,icons.Select(pair=>{
            var b=new Button{Content=new FontIcon{Glyph=pair.Item2,FontSize=16}};
            ControlMetrics.RoundIcon(b);
            b.Click+=(_,_)=>ProtocolVisual.Pop(b);
            return Sample(pair.Item1,b);
        })));
        var island=app.full.GalleryIsland();
        Add("权限提示胶囊","AdminIsland  ·  提权禁用",new StackPanel{Spacing=12,Children={island,ActionButton("重播",app.full.ReplayIsland)}});
        var notices=new StackPanel{Spacing=8};
        foreach(var (status,text) in new[]{(InfoBarSeverity.Informational,"已绑定 · Deadlock"),(InfoBarSeverity.Success,"方案已保存"),
            (InfoBarSeverity.Warning,"等待连接手柄"),(InfoBarSeverity.Error,"配置未能保存")})
            notices.Children.Add(new InfoBar{IsOpen=true,IsClosable=false,Severity=status,Message=text});
        Add("提示与状态","InfoBar  /  Notice",notices);
        flow.Height=174;flow.CornerRadius=new(14);
        enabled.Click+=(_,_)=>Motion();
        var look=new Appearance{FlowLight=true};
        var colors=ThemeSurface.Picker(false,0,i=>{look.FlowPalette=i;flow.Apply(look,night,null);});
        var speed=ThemeSurface.Picker(true,1,i=>{look.FlowSpeed=i;flow.Apply(look,night,null);});
        colors.Width=140;speed.Width=115;
        paints.Add(d=>flow.Apply(look,d,null));
        flowSample.Children.Add(flow);flowSample.Children.Add(Row(enabled,colors,speed));
        Add("背景流光","ThemeSurface  /  WallpaperLayer",flowSample);
        flow.Loaded+=(_,_)=>Motion();
        host.AppWindow.Changed+=(_,e)=>{if(e.DidPresenterChange)Motion();};
    }
    readonly List<Button> compareButtons=new();
    static readonly string[] commandStates=["Normal","PointerOver","Pressed","Disabled"];
    void PaintExamples(){
        // A collapsed gallery card has no live template when Loaded first runs.
        // Reapply the real WinUI states when it becomes visible or changes theme.
        if(compareButtons.Count==0 || compareButtons[0].ActualWidth<=0)return;
        for(int i=0;i<compareButtons.Count;i++){
            var item=compareButtons[i];
            item.ApplyTemplate();
            VisualStateManager.GoToState(item,commandStates[i],false);
        }
    }
    FrameworkElement MetricSample(){
        var panel=new StackPanel{Spacing=16,Padding=new(16),CornerRadius=new(14)};
        panel.SizeChanged+=(_,_)=>PaintExamples();
        void Example(string label,FrameworkElement sample){
            var row=new Grid{ColumnSpacing=16};
            row.ColumnDefinitions.Add(new(){Width=new(144)});row.ColumnDefinitions.Add(new());
            var title=Label(label,13);title.Opacity=.78;row.Children.Add(title);
            Grid.SetColumn(sample,1);row.Children.Add(sample);panel.Children.Add(row);
        }
        Button Icon(string glyph){
            var item=new Button{Content=new FontIcon{Glyph=glyph,FontSize=16}};
            ControlMetrics.RoundIcon(item);return item;
        }
        var states=Row();
        foreach(string state in commandStates){
            var item=ControlMetrics.Command("重命名");
            item.IsEnabled=state!="Disabled";
            item.IsHitTestVisible=item.IsTabStop=false;
            compareButtons.Add(item);
            states.Children.Add(Sample(state switch{"Normal"=>"默认","PointerOver"=>"悬停","Pressed"=>"按下",_=>"禁用"},item));
        }
        Example("操作按钮 · 高 40\n圆角 20　间距 8",states);
        Example("输入与选择 · 高 40\n圆角 20　间距 8",Row(
            new TextBox{Text="竞速",Width=116,MinHeight=ControlMetrics.CommandHeight},
            new PageComboBox{ItemsSource=new[]{"当前方案","全局默认"},SelectedIndex=0,Width=128},
            ControlMetrics.Command("保存")));
        var add=ControlMetrics.Command("一键添加");var map=ControlMetrics.Command("按键映射");
        ControlMetrics.QuickAction(add);ControlMetrics.QuickAction(map);
        var actions=Cells(2,[add,map]);actions.Width=320;actions.HorizontalAlignment=HorizontalAlignment.Left;
        Example("快捷操作 · 高 40\n圆角 20　间距 8",actions);
        Example("图标 · 32 × 32\n圆角 16　间距 8",Row(Icon("\uE713"),Icon("\uE708"),Icon("\uE700"),Icon("\uE72C")));
        var dock=new Border{Height=40,CornerRadius=new(20),Padding=new(5,3,5,3),BorderThickness=new(1),
            HorizontalAlignment=HorizontalAlignment.Left};
        var tools=Row(Icon("\uE700"),Icon("\uE708"),Icon("\uE713"));tools.Spacing=2;
        foreach(Button item in tools.Children)item.Style=(Style)Application.Current.Resources["SubtleButtonStyle"];
        dock.Child=tools;
        var open=new Button{Content="完整面板",MinWidth=98,Height=40,CornerRadius=new(20),Padding=new(16,0,16,0)};
        Example("悬浮底栏 · 高 40\n圆角 20　内间距 2",Row(dock,open));
        paints.Add(d=>{
            panel.Background=Root.Background;
            add.Background=map.Background=app.compact.Bind.Background;
            dock.Background=open.Background=app.compact.CompactDockPill.Background;
            dock.BorderBrush=open.BorderBrush=app.compact.CompactDockPill.BorderBrush;
            panel.DispatcherQueue.TryEnqueue(PaintExamples);
        });
        return panel;
    }
    const string MetricsTitle="圆角、高度与间距";
    void Basics(){
        category=5;
        Add(MetricsTitle,"ControlMetrics  ·  对照常用按钮和不同交互状态",MetricSample());
        var disabled=ControlMetrics.Command("不可用");disabled.IsEnabled=false;
        var primary=ControlMetrics.Command("确认");primary.Style=(Style)Application.Current.Resources["AccentButtonStyle"];
        var more=ControlMetrics.Command("更多选项");
        var menu=new MenuFlyout();
        foreach(var s in new[]{"编辑方案","复制方案","重命名","删除方案"})menu.Items.Add(new MenuFlyoutItem{Text=s});
        more.Flyout=menu;
        Add("操作按钮与菜单","Button  /  MenuFlyout",Row(primary,ControlMetrics.Command("取消"),disabled,more,ControlMetrics.Command("一键添加")));
        Add("开关与选择","ToggleSwitch  /  CheckBox  /  PageComboBox",Row(
            new ToggleSwitch{IsOn=true},new CheckBox{Content="显示后台应用",IsChecked=true},
            new PageComboBox{ItemsSource=new[]{"当前方案","全局覆盖"},SelectedIndex=0,Width=150}));
        Add("文字输入与进度","TextBox  /  ProgressRing  /  ProgressBar",Row(
            new TextBox{PlaceholderText="方案名称",Width=200,MinHeight=ControlMetrics.CommandHeight},new ProgressRing{IsIndeterminate=false,Value=68,Width=30,Height=30},new ProgressBar{Value=65,Width=170}));
        var fonts=new StackPanel{Spacing=8};
        foreach(var (label,size) in new[]{("页面标题",24),("设备名称",21),("分组标题",16),("正文与操作",14),("方案与按钮",13),("说明与状态",12)})
            fonts.Children.Add(Label(label+"  /  DualSense Edge   "+size+" px",size));
        Add("文字层级","TextBlock  /  Metric  /  Minor",fonts);
        var colors=new ColorPicker{Color=app.Accent,IsAlphaEnabled=false,IsAlphaSliderVisible=false,IsAlphaTextInputVisible=false};
        var chip=new Border{Height=50,Width=148,CornerRadius=new(25),Background=accent};
        colors.ColorChanged+=(_,e)=>accent.Color=e.NewColor;
        Add("主题色选择","ColorPicker",Row(colors,chip));
    }
    readonly List<Button> dialogs=new();
    CommandDialog? openDialog;
    void Dialogs(){
        category=6;
        Button Dialog(string name,Func<CommandDialog> factory){
            var b=ControlMetrics.Command(name);
            dialogs.Add(b);
            b.Click+=async (_,_)=>{
                if(openDialog!=null)return;
                try{
                    FrameworkElement anchor=b;
                    while(anchor.Parent is not StackPanel {Orientation:Orientation.Vertical} && anchor.Parent is FrameworkElement next)anchor=next;
                    var host=(StackPanel)anchor.Parent;
                    openDialog=factory();
                    InterfaceFont.Dialog(openDialog);
                    openDialog.RequestedTheme=Root.RequestedTheme;
                    await openDialog.Expand(host,b);
                }catch(Exception ex){summary.Text="无法预览："+ex.Message;}
                finally{openDialog=null;}
            };
            return b;
        }
        Add("应用选择与确认浮卡","GamePicker  /  Confirmation  /  CommandDialog",Row(
            Dialog("新建方案",()=>{
                var picker=new GamePicker(app.Config,@"D:\Demo\示例游戏\Game.exe",create:true);
                picker.Populate([new(@"D:\Demo\示例游戏\Game.exe","示例游戏",true,true),new(@"D:\Demo\创作工具\Studio.exe","创作工具",true,false),new(@"D:\Demo\音频助手\Audio.exe","",false,false)]);
                return picker;
            }),
            Dialog("确认操作",()=>new Dashboard.Confirmation{Title="删除方案",Content="这是演示面板，不会删除任何内容。"}),
            Dialog("重命名",()=>new CommandDialog{Title="重命名方案",Content=new TextBox{Text="竞速",VerticalContentAlignment=VerticalAlignment.Center,MinHeight=ControlMetrics.CommandHeight},PrimaryButtonText="保存",CloseButtonText="取消"})));
        var shortcuts=new StackPanel{Spacing=8};
        foreach(int slot in Shortcut.Global){
            shortcuts.Children.Add(Cells(3,[Label(Shortcut.Labels[slot]),Dialog("键盘",()=>app.full.ShortcutDialog(slot)),
                Dialog("手柄",()=>app.full.PadShortcutDialog(slot))]));
        }
        Add("全局快捷键编辑","ShortcutDialog  /  PadShortcutDialog  ·  不注册热键",shortcuts);
    }
    internal async Task Verify(TextWriter log,bool dark,Func<string,Task> capture){
        void Check(bool ok,string label){
            if(!ok)throw new Exception(label);
            log.WriteLine("PASS "+label);
        }
        static void Click(Button button){
            var peer=new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(button);
            ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer).Invoke();
        }
        string suffix=dark?"-dark":"";
        ShowIndex();Root.UpdateLayout();await Task.Delay(160);
        Check(tiles.Count==cards.Count && tiles.All(b=>b.ActualWidth>0),"complete component index");
        Check(tiles.All(b=>b.CornerRadius.TopLeft==14) && Math.Abs(search.ActualHeight-theme.ActualHeight)<1,
            "catalog cards and toolbar sizing");
        await capture("gallery-index"+suffix);
        Inspect(titles.IndexOf(MetricsTitle));Root.UpdateLayout();await Task.Delay(180);
        Check(compareButtons.Select((button,i)=>VisualTreeHelper.GetChild(button,0) is FrameworkElement face &&
            VisualStateManager.GetVisualStateGroups(face).Any(g=>g.CurrentState?.Name==commandStates[i])).All(ok=>ok),
            "native command states visible");
        Check(compareButtons.Count==4 && compareButtons.All(b=>Math.Abs(b.ActualHeight-40)<1 && b.CornerRadius.TopLeft==20),
            "command geometry in four states");
        await capture("gallery-metrics"+suffix);
        sources[detail].IsExpanded=true;await Task.Delay(100);
        Check(sources[detail].Content is TextBlock src && src.Text.Contains("ControlMetrics.QuickAction"),"geometry sample source");
        sources[detail].IsExpanded=false;BackToList();
        ShowGroup(0);Root.UpdateLayout();await Task.Delay(230);
        Check(cards.Count>=25 && cards.All(c=>c.Part.ActualWidth>0 && c.Part.ActualHeight>0),"all component groups laid out "+cards.Count);
        Check(app.full.RouteLinks.Children.Count==4 && app.full.ActiveLink.ActualWidth>0,"native scheme lines");
        foreach(var card in cards){
            var rect=card.Row.TransformToVisual(scroll).TransformBounds(new(0,0,card.Row.ActualWidth,card.Row.ActualHeight));
            if(rect.X< -1 || rect.Right>scroll.ActualWidth+1)throw new Exception($"{card.Title} outside {rect} viewport {scroll.ActualWidth}");
        }
        Check(scroll.ScrollableWidth<1,"no horizontal overflow "+scroll.ActualWidth);
        Check(journal.HasVisibleRows && axis.Live,"input and axes");
        await capture("gallery"+suffix);
        for(int i=0;i<6;i++){
            SelectMode(i);WheelCommand(WheelGesture.Select+i);
            Check(hero.MorphMode==Dashboard.OverviewModes[i] && wheel.LitIndex==i,"mode "+i);
        }
        wheel.HandleMouseWheel(-120);Check(rumble==60,"wheel adjustment");wheel.HandleMouseWheel(120);
        for(int i=1;i<groups.Length;i++){
            ShowGroup(i);
            await Task.Delay(100);
            Check(cards.All(c=>(c.Row.Visibility==Visibility.Visible)==(c.Group==groups[i])),"filter "+groups[i]);
            if(i==1){
                app.compact.SetQuickSchemeOpen(true);await Task.Delay(255);
                Check(app.compact.QuickSchemeList.Children.Count==3 && app.compact.QuickSchemeShade.ActualHeight>100,"live scheme shade");
                Click((Button)app.compact.QuickSchemeList.Children[1]);await Task.Delay(220);
                Check(app.full.ActiveName=="竞速" && app.full.OutputModel.Text=="DualShock 4","scheme preview follows selection");
                app.full.GallerySelect!(app.Config.Profiles[0]);
            }
            if(i==2){
                var map=app.full.Map!;
                Click(map.Rows[0]);await Task.Delay(120);
                Check(map.Choosing && map.Options.Count==25 && map.InlineVisible && map.Rows.All(b=>b.IsLoaded),"open inline mapping row");
                Click(map.Options[1]);await Task.Delay(120);
                Check(map.Reviewing && !map.Listening,"simulated input review");
                map.Back();map.Back();Check(!map.Detail,"return from review");
                scroll.ChangeView(null,0,null,true);await Task.Delay(100);
            }
            if(i==6){
                foreach(int n in new[]{0,1,3,4}){
                    Click(dialogs[n]);
                    for(int j=0;j<25 && openDialog?.IsLoaded!=true;j++)await Task.Delay(40);
                    Check(openDialog?.IsLoaded==true,"dialog "+n+" "+summary.Text);
                    if(openDialog is GamePicker picker){
                        Check(picker.Rows.Items.Count==2,"mock picker only");
                        await Task.Delay(300);
                        foreach(var name in new[]{"PrimaryButton","CloseButton"}){
                            var command=picker.Command(name)!;
                            Check(command.ActualHeight>=39.5 && command.CornerRadius.TopLeft==20,
                                $"picker {name} h={command.ActualHeight:F1}, min={command.MinHeight}, radius={command.CornerRadius.TopLeft}");
                        }
                    }
                    openDialog!.Hide();
                    for(int j=0;j<25 && openDialog!=null;j++)await Task.Delay(40);
                    Check(openDialog==null,"dismiss dialog "+n);
                }
            }
            if(i==4){
                var palette=((StackPanel)flowSample.Children[1]).Children.OfType<PageComboBox>().ToArray();
                palette[0].SelectedIndex=dark?2:3;palette[1].SelectedIndex=2;
                Check(flow.FlowEnabled==ProtocolVisual.Motion && palette[0].Items.Count==6 && palette[1].Items.Count==3,"interactive flow preview");
                if(tray!.Visibility==Visibility.Visible){Click(revealButton!);await Task.Delay(260);}
                Click(revealButton!);await Task.Delay(285);
                Check(tray.Width>=167 && tray.Clip==null && tray.IsHitTestVisible && revealButton!.Width==40 &&
                    ToolTipService.GetToolTip(revealButton) as string=="详细设置","single details button reveals five icons");
            }
            await capture("gallery-"+i+suffix);
        }
        ShowIndex();search.Text="AxisPreview";await Task.Delay(120);
        Check(tiles.Count(c=>c.Visibility==Visibility.Visible)==1,"type search");
        int found=tiles.FindIndex(c=>c.Visibility==Visibility.Visible);
        Click(tiles[found]);await Task.Delay(140);
        Check(detail==found && cards.Count(c=>c.Row.Visibility==Visibility.Visible)==1,"open isolated component");
        await capture("gallery-detail"+suffix);
        sources[found].IsExpanded=true;await Task.Delay(120);
        Check(sources[found].Content is TextBlock code && code.Text.Contains("AxisPreview"),"embedded C# example");
        sources[found].IsExpanded=false;
        BackToList();Check(detail<0 && search.Text=="AxisPreview","return to filtered index");
        search.Text="";ShowGroup(1);await Task.Delay(140);
        Inspect(1);await Task.Delay(130);await capture("gallery-orb"+suffix);
        BackToList();Check(group.SelectedIndex==2 && !indexVisible,"return to category");
        ShowIndex();
        notes.First().Value.Text="标注";Check(Notes().Contains("标注"),"export text");
        notes.First().Value.Text="";search.Text="";SelectMode(1);WheelCommand(WheelGesture.Select);
        await Task.Delay(150);
    }
}
