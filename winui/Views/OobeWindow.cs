using System;
using System.Threading.Tasks;
using Microsoft.UI.Windowing;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI.ViewManagement;

namespace D2X;

public partial class App
{
    OobeWindow? welcome;

    internal void ShowWelcome(bool first=false){
        if(quitting)return;
        if(welcome!=null){welcome.Activate();return;}
        idleExitAt=0;idleClosing=false;
        var view=new OobeWindow(this,async (login,silent)=>{
            if(!Testing){
                if(LoginAvailable && login!=StartAtLogin)SetLogin(login);
                if(silent!=General.Silent)General=await daemon!.SetSilent(silent);
                OobeState.MarkDone();
            }
        },()=>{
            welcome=null;
            if(quitting)return;
            if(first && (!General.Silent || !HasTray))ShowFull();
            else SyncPresentation();
        });
        welcome=view;
        try{
            view.Open(Offscreen);
            UpdatePadRouting();
        }catch{
            welcome=null;
            view.Dispose();
            throw;
        }
    }
}

internal sealed class OobeWindow : IDisposable
{
    readonly Window host=new(){Title="D2X · 新手引导"};
    readonly Func<bool,bool,Task> save;
    readonly Action closed;
    readonly FocusLight transition=new();
    readonly TranslateTransform offset=new();
    readonly Grid page=new();
    readonly Border[] dots=new Border[3];
    readonly CheckBox login=new(){Content="开机自启"};
    readonly CheckBox silent=new(){Content="静默启动到托盘"};
    readonly bool initialLogin,initialSilent; // A skip ignores any edits on the welcome page.
    readonly Button back=ControlMetrics.Command("上一步");
    readonly bool high=new AccessibilitySettings().HighContrast;
    readonly SolidColorBrush accent;
    readonly FrameworkElement[] steps;
    readonly ScrollViewer scroll=new(){HorizontalScrollMode=ScrollMode.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    bool disposed,finishing;
    internal readonly Button Next=ControlMetrics.Command("下一步"),Skip=ControlMetrics.Command("跳过");
    internal Window Host=>host;
    internal readonly Grid Root=new();
    readonly Grid body=new(){Padding=new(32,16,32,24),RowSpacing=ControlMetrics.GroupGap};
    internal readonly OobeDrivers Drivers;
    internal int Step {get;private set;}
    internal static TextBlock Text(string text,double size,bool bold=false){
        var label=new TextBlock{Text=text,FontSize=size,TextWrapping=TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis};
        if(bold)label.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        return label;
    }
    static StackPanel Row(double gap,params UIElement[] parts){
        var row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=gap,VerticalAlignment=VerticalAlignment.Center};
        foreach(var part in parts)row.Children.Add(part);
        return row;
    }

    internal OobeWindow(App app,Func<bool,bool,Task> save,Action closed){
        this.save=save;this.closed=closed;
        bool dark=app.Dark;
        var font=app.Look.Font==""?FontFamily.XamlAutoFontFamily:new FontFamily(app.Look.Font);
        var colors=new UISettings();
        accent=new(high?colors.GetColorValue(UIColorType.Foreground):app.Accent);
        Root.RequestedTheme=dark?ElementTheme.Dark:ElementTheme.Light;
        if(!high){
            foreach(string key in Dashboard.PaletteKeys)Root.Resources[key]=new SolidColorBrush();
            Dashboard.ApplyAccentResources(Root.Resources,app.Accent);
        }
        Root.Background=new SolidColorBrush(high?colors.GetColorValue(UIColorType.Background):ProtocolTheme.SurfaceBase(dark));
        Root.Children.Add(body);
        body.RowDefinitions.Add(new(){Height=GridLength.Auto});
        body.RowDefinitions.Add(new());
        body.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var header=new Grid{Height=40};
        var brand=Text("D2X",17,true);
        brand.CharacterSpacing=90;brand.VerticalAlignment=VerticalAlignment.Center;
        header.Children.Add(brand);
        var progress=Row(6);
        progress.HorizontalAlignment=HorizontalAlignment.Center;
        for(int i=0;i<3;i++){
            dots[i]=new Border{Height=5,CornerRadius=new(3),Background=accent};
            progress.Children.Add(dots[i]);
        }
        header.Children.Add(progress);
        Skip.Style=back.Style=(Style)Application.Current.Resources["SubtleButtonStyle"];
        Skip.HorizontalAlignment=HorizontalAlignment.Right;
        header.Children.Add(Skip);
        body.Children.Add(header);
        scroll.Content=page;
        page.RenderTransform=offset;
        Grid.SetRow(scroll,1);body.Children.Add(scroll);
        var footer=new Grid();
        Next.Style=(Style)Application.Current.Resources["AccentButtonStyle"];
        Next.MinWidth=124;Next.HorizontalAlignment=HorizontalAlignment.Right;
        footer.Children.Add(back);footer.Children.Add(Next);
        Grid.SetRow(footer,2);body.Children.Add(footer);
        login.IsEnabled=app.LoginAvailable;
        login.IsChecked=initialLogin=app.StartAtLogin;
        silent.IsChecked=initialSilent=app.General.Silent;
        if(!login.IsEnabled)login.Content="开机自启（仅安装版）";
        Drivers=new(App.Testing,dark,font);
        Drivers.BusyChanged=busy=>Skip.IsEnabled=Next.IsEnabled=back.IsEnabled=!busy;
        steps=[Welcome(dark),Drivers,Guide(dark)];
        foreach(var step in steps){
            page.Children.Add(step);
            InterfaceFont.Apply(step,font);
        }
        InterfaceFont.Apply(Root,font);
        ControlMetrics.FocusWithin(Root);
        Next.Click+=async (_,_)=>{if(Step<2)Move(Step+1);else await Finish(false);};
        back.Click+=(_,_)=>Move(Step-1);
        Skip.Click+=async (_,_)=>await Finish(true);
        Root.PreviewKeyDown+=async (_,e)=>{
            if(e.Key==VirtualKey.Escape){
                e.Handled=true;
                if(Step>0)Move(Step-1);else await Finish(true);
            }
        };
        host.Content=Root;
        var window=host.AppWindow;
        window.SetIcon(Shell.Icon);
        var presenter=(OverlappedPresenter)window.Presenter;
        presenter.IsMaximizable=presenter.IsResizable=false;
        WindowChrome.ApplyRoundedBorderless(host,dark);
        brand.HorizontalAlignment=HorizontalAlignment.Left;
        // Native drag region stops before Skip. LayoutUpdated also follows monitor DPI changes.
        var input=InputNonClientPointerSource.GetForWindowId(window.Id);
        Windows.Graphics.RectInt32 previous=default;
        header.LayoutUpdated+=(_,_)=>{
            if(disposed || Root.XamlRoot==null || Skip.ActualWidth<=0)return;
            var end=Skip.TransformToVisual(Root).TransformPoint(new(0,0));
            double dpi=Root.XamlRoot.RasterizationScale;
            var rect=new Windows.Graphics.RectInt32(0,0,(int)(end.X*dpi),(int)((end.Y+Skip.ActualHeight)*dpi));
            if(rect.Width<=0 || rect.Height<=0 || rect.Equals(previous))return;
            input.SetRegionRects(NonClientRegionKind.Caption,[rect]);
            previous=rect;
        };
        window.Closing+=async (_,e)=>{
            if(disposed)return;
            e.Cancel=true;
            await Finish(true);
        };
        Move(0);
    }

    FrameworkElement Welcome(bool dark){
        var orb=new DualCircleOrb{IsHitTestVisible=false};
        orb.Update("DualSense Edge",OutputMode.XInput,false,false,false,88,dark:dark);
        var stack=new StackPanel{Spacing=ControlMetrics.GroupGap,VerticalAlignment=VerticalAlignment.Center};
        stack.Children.Add(new Grid{Height=178,Children={orb}});
        var title=Text("欢迎使用 D2X",30,true);
        title.HorizontalAlignment=HorizontalAlignment.Center;
        stack.Children.Add(title);
        var sub=Text("极简双圆交互    ·    多场景自动切换    ·    后台待机约 15 MB",14);
        sub.Opacity=.8;sub.TextAlignment=TextAlignment.Center;
        stack.Children.Add(sub);
        var check=Row(24,login,silent);
        check.Margin=new(0,18,0,0);check.HorizontalAlignment=HorizontalAlignment.Center;
        stack.Children.Add(check);
        return stack;
    }

    internal static FrameworkElement Guide(bool dark){
        bool high=new AccessibilitySettings().HighContrast;
        var colors=new UISettings();
        SolidColorBrush Ink(OutputMode mode)=>new(high?colors.GetColorValue(UIColorType.Foreground):ProtocolTheme.Label(mode,dark));
        FontIcon Glyph(string glyph,OutputMode mode)=>new(){Glyph=glyph,FontSize=18,Foreground=Ink(mode),
            FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),IsTextScaleFactorEnabled=false};
        var pair=new Canvas{Width=40,Height=32};
        var source=new Ellipse{Width=19,Height=19,Fill=high?Ink(OutputMode.XInput):new SolidColorBrush(ProtocolTheme.MutedGray),Opacity=high?1:.64};
        var output=new Ellipse{Width=23,Height=23,Fill=Ink(OutputMode.XInput)};
        Canvas.SetLeft(output,16);Canvas.SetTop(output,9);
        pair.Children.Add(source);pair.Children.Add(output);
        var times=Text("×3",14,true);
        times.Foreground=Ink(OutputMode.DSE);
        times.IsTextScaleFactorEnabled=false;
        var shortcut=new KeyLine{IconSize=26,Gap=7};
        shortcut.Wheel(WheelShortcut.PsOptions);
        if(high)shortcut.RequestedTheme=colors.GetColorValue(UIColorType.Background).R<128?ElementTheme.Dark:ElementTheme.Light;
        var list=new StackPanel{Spacing=ControlMetrics.GroupGap,VerticalAlignment=VerticalAlignment.Center};
        list.Children.Add(Text("三个常用操作",24,true));
        void Tip(FrameworkElement glyph,string hint,string title,string detail){
            glyph.HorizontalAlignment=HorizontalAlignment.Center;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(glyph,hint);
            var tag=new Border{CornerRadius=new(ControlMetrics.Radius),MinWidth=110,Height=40,Child=glyph,
                VerticalAlignment=VerticalAlignment.Center};
            glyph.VerticalAlignment=VerticalAlignment.Center;
            if(!high)tag.Background=ControlMetrics.Pill(dark);
            var text=new StackPanel{Spacing=4,VerticalAlignment=VerticalAlignment.Center};
            text.Children.Add(Text(title,16,true));
            var description=Text(detail,13);description.Opacity=.8;
            text.Children.Add(description);
            var card=new Grid{Padding=new(16),ColumnSpacing=16,CornerRadius=new(ControlMetrics.Radius),MinHeight=90};
            card.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            card.ColumnDefinitions.Add(new());
            card.Children.Add(tag);
            Grid.SetColumn(text,1);card.Children.Add(text);
            if(!high)card.Background=new SolidColorBrush(ProtocolTheme.CardSurface(dark));
            list.Children.Add(card);
        }
        Tip(Row(8,pair,Glyph("\uE8CB",OutputMode.XInput)),"滚动或点击右下圆","切换输出模式","滚动切换映射，左键切至直连。再点单圆恢复映射。");
        Tip(Row(5,Glyph("\uE945",OutputMode.DSE),Glyph("\uE74A",OutputMode.DSE),times),"向上滚动三次","开启有线超频","在左上圆或直连单圆上滚三次，点击红圆确认。下滚三次再点可关闭。");
        Tip(shortcut,"PS + Options","呼出输出轮盘","默认组合键打开轮盘。左侧试震与调节强度，右侧打开面板或快捷添加。");
        return list;
    }

    internal void UpdateTheme(bool dark){
        if(disposed || Root.RequestedTheme==(dark?ElementTheme.Dark:ElementTheme.Light))return;
        Root.RequestedTheme=dark?ElementTheme.Dark:ElementTheme.Light;
        if(!high)Root.Background=new SolidColorBrush(ProtocolTheme.SurfaceBase(dark));
        WindowChrome.ApplyRoundedBorderless(host,dark);
        Drivers.Paint(dark);
        var guide=Guide(dark);
        guide.Visibility=steps[2].Visibility;
        page.Children[2]=steps[2]=guide;
    }

    internal void Open(bool offscreen){
        App.TrySetShownInSwitchers(host.AppWindow,!offscreen);
        Shell.Place(host,680,540,false,offscreen);
        host.AppWindow.Show(!offscreen);
        if(!offscreen)Activate();
    }
    internal void Activate(){if(!disposed)host.Activate();}
    void Move(int next){
        if(disposed || finishing || Drivers.Installing || next<0 || next>=steps.Length)return;
        bool forward=next>=Step;
        Step=next;
        for(int i=0;i<steps.Length;i++){
            steps[i].Visibility=i==Step?Visibility.Visible:Visibility.Collapsed;
            dots[i].Width=i==Step?32:12;
            dots[i].Opacity=i==Step?1:.27;
        }
        back.Visibility=Step==0?Visibility.Collapsed:Visibility.Visible;
        Next.Content=Step==2?"开始使用 D2X":"下一步";
        scroll.ChangeView(null,0,null,true);
        if(Step==1)_=Drivers.Inspect();
        page.Opacity=0;
        transition.Stop();
        transition.Fade(0,1,190,t=>{
            page.Opacity=t;
            offset.X=(forward?12:-12)*(1-t);
        },high);
    }
    async Task Finish(bool skip){
        if(disposed || finishing || Drivers.Installing)return;
        finishing=true;
        Root.IsHitTestVisible=false;
        try{
            await save(skip?initialLogin:login.IsChecked==true,skip?initialSilent:silent.IsChecked==true);
        }catch(Exception e){
            if(!disposed){
                finishing=false;Root.IsHitTestVisible=true;
                Shell.MessageBox(App.Handle(host),e.Message,"无法保存启动设置",48);
            }
            return;
        }
        if(disposed)return;
        transition.Stop();
        transition.Fade(1,0,150,t=>{
            body.Opacity=t;
            if(t!=0)return;
            Root.DispatcherQueue.TryEnqueue(()=>{
                if(disposed)return;
                Dispose();closed();
            });
        },high || !host.AppWindow.IsVisible);
    }
    public void Dispose(){
        if(disposed)return;
        disposed=true;
        transition.Stop();Drivers.Stop();
        host.Close();
    }
}
