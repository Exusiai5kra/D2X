using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ControllerHelper;

// Kept separate from profiles so importing a scheme cannot accept terms.
internal static class Agreement
{
    internal const string Version="1.0";
    internal static string PathIn(string folder)=>Path.Combine(folder,"agreement.txt");
    internal static bool Accepted(string folder){
        var path=PathIn(folder);
        return File.Exists(path) && File.ReadAllText(path)=="accepted "+Version;
    }
    internal static void Accept(string folder){
        Directory.CreateDirectory(folder);
        string path=PathIn(folder);
        File.WriteAllText(path+".tmp","accepted "+Version);
        File.Move(path+".tmp",path,true);
    }
}

public sealed partial class WelcomeGuide : UserControl
{
    readonly GeneralOptions options;
    readonly bool first;
    internal event Action<bool>? Finished;
    const int Last=3;
    internal int Step {get;private set;}
    internal WelcomeGuide(GeneralOptions options,bool first){
        InitializeComponent();
        this.options=options;
        this.first=first;
        var mark=new DualCircleOrb(OrbSize.Core);
        Logo.Children.Add(mark);
        void UpdateMark()=>mark.Update("DualSense",OutputMode.XInput,false,false,false,dark:ActualTheme==ElementTheme.Dark);
        ActualThemeChanged+=(_,_)=>UpdateMark();
        UpdateMark();
        Back.Click+=(_,_)=>ShowStep(Step-1);
        Dismiss.Click+=(_,_)=>Finished?.Invoke(Step!=0);
        Next.Click+=(_,_)=>{
            if(Step==Last)Finished?.Invoke(true);
            else ShowStep(Step+1);
        };
        ShowStep(first?0:1);
    }

    internal void SaveFailed()=>Note.Text="无法保存协议记录。请检查配置目录的写入权限，再重试或关闭窗口。";

    void Row(string key,string description){
        var row=new Grid{Padding=new(16,Step==2?7:12,16,Step==2?7:12),ColumnSpacing=16};
        row.ColumnDefinitions.Add(new(){Width=new(154)});
        row.ColumnDefinitions.Add(new());
        if(Rows.Children.Count>0){
            row.BorderThickness=new(0,1,0,0);
            row.Style=(Style)Resources["GuideRow"];
        }
        var label=new TextBlock{Text=key,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
        var value=new TextBlock{Text=description,TextWrapping=TextWrapping.Wrap,LineHeight=21};
        Grid.SetColumn(value,1);
        row.Children.Add(label);
        row.Children.Add(value);
        Rows.Children.Add(row);
    }

    Grid Tiles(int count=2){
        var grid=new Grid{ColumnSpacing=10,RowSpacing=7,Padding=new(12)};
        for(int i=0;i<count;i++)grid.ColumnDefinitions.Add(new());
        Rows.Children.Add(grid);
        return grid;
    }
    static void Tile(Grid grid,FrameworkElement picture,string action,int width=98){
        int index=grid.Children.Count,columns=grid.ColumnDefinitions.Count;
        if(index%columns==0)grid.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var cell=new Grid{MinHeight=39,ColumnSpacing=8};
        cell.ColumnDefinitions.Add(new(){Width=new(width)});
        cell.ColumnDefinitions.Add(new());
        picture.HorizontalAlignment=HorizontalAlignment.Center;
        var label=new TextBlock{Text=action,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
        Grid.SetColumn(label,1);
        cell.Children.Add(picture);cell.Children.Add(label);
        Grid.SetColumn(cell,index%columns);Grid.SetRow(cell,index/columns);
        grid.Children.Add(cell);
    }
    static void Keys(Grid grid,string action,params object[] parts){
        var line=KeyLine.Hint(parts);
        Tile(grid,line,action);
    }
    static void Stick(Grid grid,bool left,string action){
        // Unlike the L3/R3 buttons, these gestures only require tilting the stick.
        var diagram=new Grid{Width=44,Height=34};
        var ink=new Microsoft.UI.Xaml.Media.SolidColorBrush();
        void Paint()=>ink.Color=diagram.ActualTheme==ElementTheme.Dark?Microsoft.UI.Colors.White:Microsoft.UI.Colors.Black;
        diagram.ActualThemeChanged+=(_,_)=>Paint();Paint();
        diagram.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse{Width=24,Height=24,Stroke=ink,Opacity=.4,StrokeThickness=1.5,
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center});
        diagram.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse{Width=16,Height=16,Stroke=ink,StrokeThickness=2,
            Margin=left?new Thickness(6,-4,0,0):new Thickness(0,-6,0,0),
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center});
        void Arrow(string glyph,HorizontalAlignment x,VerticalAlignment y){
            diagram.Children.Add(new FontIcon{Glyph=glyph,FontSize=9,HorizontalAlignment=x,VerticalAlignment=y});
        }
        Arrow("\uE70E",HorizontalAlignment.Center,VerticalAlignment.Top);
        Arrow("\uE70D",HorizontalAlignment.Center,VerticalAlignment.Bottom);
        if(left){
            Arrow("\uE76B",HorizontalAlignment.Left,VerticalAlignment.Center);
            Arrow("\uE76C",HorizontalAlignment.Right,VerticalAlignment.Center);
        }
        Tile(grid,diagram,action);
    }
    internal double Overflow=>Reader.ScrollableHeight;
    void ShowStep(int step){
        Step=step;
        Rows.Children.Clear();
        Reader.ChangeView(null,0,null,true);
        Counter.Text=step==0?"v"+Agreement.Version:$"{step}  /  {Last}";
        Back.Visibility=step>1 || step==1 && !first?Visibility.Visible:Visibility.Collapsed;
        Back.Content=step==1?"用户协议":"上一步";
        Dismiss.Visibility=step==Last?Visibility.Collapsed:Visibility.Visible;
        Dismiss.Content=!first?"关闭":step==0?"不同意并退出":"跳过引导";
        Next.Content=step==0?(first?"同意并继续":"返回引导"):step==Last?(first?"开始使用":"完成"):"下一步";
        switch(step){
            case 0:
                Heading.Text="用户协议";
                Intro.Text="ControllerHelper 用于手柄映射和设备管理。使用前，请阅读以下约定。";
                Row("使用范围","请在有权操作的设备上使用，并遵守游戏和平台规则。部分游戏可能限制虚拟手柄或键盘映射。");
                Row("输入与方案","程序读取手柄输入及前台程序路径，用于转换输入和匹配方案。键盘映射可能向前台窗口发送按键。");
                Row("驱动与权限","隐藏设备可能影响其他应用。部分输出需要驱动、管理员权限或受信任证书。同意本协议不会安装驱动或授予系统权限。");
                Row("本地数据与更新","方案、协议版本和日志保存在本机。调试包可能含路径和按键记录，分享前请检查。检查或下载更新时会连接 GitHub。");
                Note.Text=first?"选择「同意并继续」表示你同意本协议。不同意将退出程序。":"当前用户协议可在软件设置中随时查看。";
                break;
            case 1:{
                Heading.Text="连接手柄";
                Intro.Text="通过 USB 或蓝牙连接，确认「实际输出」已连接。";
                var stage=new Grid{Height=154,ColumnSpacing=8,Padding=new(10)};
                stage.ColumnDefinitions.Add(new());
                stage.ColumnDefinitions.Add(new(){Width=new(148)});
                stage.ColumnDefinitions.Add(new());
                var orb=new DualCircleOrb(OrbSize.Hero){IsHitTestVisible=false};
                void Paint()=>orb.Update("DualSense",OutputMode.XInput,false,false,false,dark:ActualTheme==ElementTheme.Dark);
                orb.ActualThemeChanged+=(_,_)=>Paint();Paint();
                var art=new Viewbox{Child=orb,Stretch=Microsoft.UI.Xaml.Media.Stretch.Uniform};
                Grid.SetColumn(art,1);stage.Children.Add(art);
                void Callout(int col,string title,string caption){
                    var block=new StackPanel{Spacing=5,HorizontalAlignment=HorizontalAlignment.Center,
                        VerticalAlignment=VerticalAlignment.Center,Margin=new(0,col==0?0:36,0,col==0?36:0)};
                    block.Children.Add(new TextBlock{Text=title,FontSize=16,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold});
                    block.Children.Add(new TextBlock{Text=caption,Opacity=.76,FontSize=13});
                    Grid.SetColumn(block,col);stage.Children.Add(block);
                }
                Callout(0,"左上 · 输入","点击试震");
                Callout(2,"右下 · 输出","点击切换直连");
                Rows.Children.Add(stage);
                var modes=Tiles();
                var sample=new KeyLine{IconSize=24};
                sample.Key(Profile.Sources[1]);sample.Link();sample.Key("A",true);
                Tile(modes,sample,"Xbox 映射");
                Tile(modes,ProtocolVisual.Face(OutputMode.Direct,"直连",false),"保留原生输入");
                Tile(modes,new FontIcon{Glyph="\uE962",FontSize=22},"滚轮切换输出");
                Tile(modes,new FontIcon{Glyph="\uE7FC",FontSize=22},"绑定游戏方案");
                Note.Text="游戏收到两次输入？检查实体手柄隐藏和 Steam Input。";
                break;
            }
            case 2:{
                Heading.Text="操作面板";
                Intro.Text=options.PadNavigation?"从托盘打开面板，试试这些操作。":"手柄导航已关闭，可在「通用」中开启。";
                var grid=Tiles();
                Stick(grid,true,"左摇杆移动");
                Stick(grid,false,"右摇杆滚动");
                Keys(grid,"逐项移动",4,5,6,7);
                Keys(grid,"按住自由移动",0);
                Keys(grid,"确认",1);
                Keys(grid,"返回",2);
                Keys(grid,"切换面板",9);
                Keys(grid,"收起或展开侧栏",8);
                Keys(grid,"侧栏翻页",10,11);
                Keys(grid,options.FnPanel?"快捷面板 · Edge":"Fn 已关闭",19,20);
                if(options.QuickMask!=0)Keys(grid,"开关快捷面板",options.QuickModifier,"+",options.QuickButton);
                Keys(grid,"收起并返回游戏",3,"+",2);
                Note.Text=options.Bindings[0]==default?"从托盘暂停或恢复转换。":"暂停或恢复转换   "+options.Bindings[0];
                break;
            }
            case 3:{
                Heading.Text="输出轮盘";
                Intro.Text="轮盘出现后松开按键，摇杆回中。";
                var firstRow=Tiles(1);
                firstRow.Padding=new(12,6,12,4);
                var chord=new KeyLine{IconSize=23};
                if(options.Wheel!=WheelShortcut.Off)chord.Wheel(options.Wheel);
                else chord.Caption("输出轮盘");
                Tile(firstRow,chord,options.Wheel==WheelShortcut.Off?"在面板中点击打开":"按住呼出轮盘",159);
                var diagram=new Grid{Padding=new(8,0,12,8),ColumnSpacing=6};
                diagram.ColumnDefinitions.Add(new(){Width=new(248)});
                diagram.ColumnDefinitions.Add(new());
                var wheel=new OutputWheel(_=>{},illustration:true){IsHitTestVisible=false,Width=404,Height=304};
                wheel.BeginSelection("DualSense",OutputMode.XInput);
                wheel.Display("",0,65);
                foreach(var child in wheel.Children)Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(child,Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
                var picture=new Viewbox{Child=wheel,VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false};
                diagram.Children.Add(picture);
                var steps=Tiles(1);
                Rows.Children.Remove(steps);
                steps.Padding=new(0);steps.RowSpacing=2;
                Grid.SetColumn(steps,1);diagram.Children.Add(steps);
                Stick(steps,true,"左摇杆选，回中确认");
                Keys(steps,"逐项选择",4,5,6,7);
                Stick(steps,false,"右摇杆调震动");
                Keys(steps,"试震",11);
                Keys(steps,"确认",1);
                Keys(steps,"取消并恢复",2);
                Rows.Children.Add(diagram);
                Note.Text="重新查看请打开「软件设置 › 通用 › 操作引导与用户协议」。";
                break;
            }
        }
    }
}

public partial class App
{
    Window? guideWindow;

    Window GuideWindow(WelcomeGuide guide){
        var host=new Window{Title="ControllerHelper · 操作引导与用户协议",Content=guide};
        host.AppWindow.SetIcon(Shell.Icon);
        Shell.Place(host,620,584,false,Testing);
        return host;
    }

    // Keep the first window alive until the regular windows have been created.
    async Task<bool> FirstRun(string folder){
        if(Agreement.Accepted(folder))return true;
        var result=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var guide=new WelcomeGuide(General,true);
        var host=guideWindow=GuideWindow(guide);
        guide.Finished+=Finish;
        void Finish(bool accept){
            if(result.Task.IsCompleted)return;
            if(accept){
                try{Agreement.Accept(folder);}
                catch(Exception e) when(e is IOException or UnauthorizedAccessException){
                    guide.SaveFailed();
                    return;
                }
            }
            host.AppWindow.Hide();
            result.TrySetResult(accept);
        }
        host.AppWindow.Closing+=(_,e)=>{
            if(result.Task.IsCompleted)return;
            e.Cancel=true;
            Finish(false);
        };
        if(Testing)host.AppWindow.Show(false);
        else host.Activate();
        return await result.Task;
    }

    internal void ReviewGuide(){
        if(guideWindow!=null){guideWindow.Activate();return;}
        var guide=new WelcomeGuide(General,false){
            RequestedTheme=full.RequestedTheme,FontFamily=full.FontFamily};
        var host=guideWindow=GuideWindow(guide);
        guide.Finished+=_=>host.Close();
        host.Closed+=(_,_)=>guideWindow=null;
        if(Testing)host.AppWindow.Show(false);
        else host.Activate();
    }
}
