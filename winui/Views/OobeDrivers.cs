using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

namespace D2X;

// Shared by the real window, isolated checks and Gallery. Simulation never probes the host.
internal sealed partial class OobeDrivers : StackPanel
{
    readonly bool simulate;
    readonly TextBlock message=OobeWindow.Text("仅用直连模式可直接跳过。",13);
    readonly AccessibilitySettings access=new();
    readonly StackPanel rows=new(){Spacing=ControlMetrics.Gap};
    readonly FontFamily font;
    readonly bool[] ready=[true,false,false,false];
    internal readonly Button Refresh=ControlMetrics.Command("重新检测");
    internal DriverStatus[] Inventory {get;private set;}=[];
    internal bool Installing {get;private set;}
    internal Action<bool>? BusyChanged;
    bool night,checking,disposed;

    internal OobeDrivers(bool preview,bool dark,FontFamily font){
        simulate=preview;
        this.font=font;
        night=dark;
        Spacing=ControlMetrics.GroupGap;
        var header=new Grid();
        var title=OobeWindow.Text("选择需要的驱动",24,true);
        title.VerticalAlignment=VerticalAlignment.Center;
        Refresh.HorizontalAlignment=HorizontalAlignment.Right;
        Refresh.Click+=async (_,_)=>await Inspect();
        header.Children.Add(title);
        header.Children.Add(Refresh);
        Children.Add(header);
        Children.Add(rows);
        Children.Add(message);
        message.Opacity=.82;
        if(preview)_=Inspect();
    }
    internal void Paint(bool dark){
        night=dark;
        Render();
    }
    internal void Stop(){disposed=true;BusyChanged=null;}
    internal async Task Inspect(string? note=null){
        if(checking || Installing || disposed)return;
        checking=true;
        Refresh.IsEnabled=rows.IsHitTestVisible=false;
        message.Text="正在检测本机驱动…";
        try{
            var data=simulate?DriverProbe.Inspect(a=>ready[(int)a]):await Task.Run(DriverProbe.Inspect);
            if(disposed)return;
            Inventory=data;
            Render();
            message.Text=note??"仅用直连模式可直接跳过。以后可从「设备诊断」重新打开。";
        }catch(Exception e){if(!disposed)message.Text="检测未完成："+e.Message;}
        finally{
            checking=false;
            if(!disposed)Refresh.IsEnabled=rows.IsHitTestVisible=true;
        }
    }

    static string Caption(DriverStatus d,bool demo)=>d.ActionKind switch{
        DriverAction.HidMaestro=>"一键安装驱动…",
        DriverAction.UsbFilter=>"一键自动安装",
        _=>demo || File.Exists(d.SetupPath)?"安装驱动…":"获取官方安装程序 ↗"
    };
    void Render(){
        rows.Children.Clear();
        foreach(var d in Inventory){
            var title=OobeWindow.Text(d.Name,15,true);
            var purpose=OobeWindow.Text(d.Purpose,12);
            purpose.Opacity=.76;
            var line=new Grid{ColumnSpacing=ControlMetrics.GroupGap,VerticalAlignment=VerticalAlignment.Center};
            line.ColumnDefinitions.Add(new());
            line.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            line.ColumnDefinitions.Add(new(){Width=new GridLength(168)});
            line.Children.Add(new StackPanel{Spacing=2,VerticalAlignment=VerticalAlignment.Center,Children={title,purpose}});
            var status=OobeWindow.Text(d.Unknown?"需检查":d.Installed?"已就绪":"未安装",12,true);
            var badge=new Border{Padding=new(10,4,10,4),CornerRadius=new(ControlMetrics.Radius),
                VerticalAlignment=VerticalAlignment.Center,Child=status};
            var card=new Border{Padding=new(16,9,12,9),MinHeight=66,Child=line,
                CornerRadius=new(ControlMetrics.Radius),BorderThickness=new(1)};
            if(!access.HighContrast){
                card.Background=new SolidColorBrush(ProtocolTheme.CardSurface(night));
                card.BorderBrush=new SolidColorBrush(ProtocolTheme.CardBorder(night));
                badge.Background=ControlMetrics.Pill(night);
                if(d.Installed){
                    status.Foreground=new SolidColorBrush(ProtocolTheme.Label(OutputMode.XInput,night));
                    badge.Background=new SolidColorBrush(ProtocolTheme.Mix(ProtocolTheme.CardSurface(night),ProtocolTheme.XInput,night?.15:.08));
                }
            }else card.BorderBrush=new SolidColorBrush(new UISettings().GetColorValue(UIColorType.Foreground));
            Grid.SetColumn(badge,1);
            line.Children.Add(badge);
            if(!d.Installed){
                var button=ControlMetrics.Command(d.Unknown?"重新检测":Caption(d,simulate));
                button.HorizontalAlignment=HorizontalAlignment.Right;
                button.FontSize=13;
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button,d.Name+" · "+button.Content);
                button.Click+=async (_,_)=>{
                    if(d.Unknown)await Inspect("驱动不可用时，请检查权限或关闭驱动配置器后重试。");
                    else await Install(d);
                };
                Grid.SetColumn(button,2);
                line.Children.Add(button);
            }else{
                var icon=new FontIcon{Glyph="\uE73E",FontSize=16,HorizontalAlignment=HorizontalAlignment.Right,Margin=new(0,0,12,0)};
                if(!access.HighContrast)icon.Foreground=status.Foreground;
                Grid.SetColumn(icon,2);
                line.Children.Add(icon);
            }
            rows.Children.Add(card);
        }
        InterfaceFont.Apply(rows,font);
    }

    async Task Install(DriverStatus driver){
        if(Installing || checking || disposed)return;
        Installing=true;
        BusyChanged?.Invoke(true);
        rows.IsHitTestVisible=Refresh.IsEnabled=false;
        message.Text="请在安装窗口中确认，完成后会重新检测。";
        string? note=null;
        try{
            if(simulate)ready[(int)driver.ActionKind]=true;
            else note=await Task.Run(()=>Launch(driver));
        }catch(Win32Exception e) when(e.NativeErrorCode==1223){note="已取消授权，未继续安装。";}
        catch(Exception e){note="安装未完成："+e.Message;}
        finally{
            Installing=false;
            if(!disposed)BusyChanged?.Invoke(false);
        }
        await Inspect(note);
    }

    static async Task<string?> Launch(DriverStatus driver){
        ProcessStartInfo start;
        FileStream? pinned=null;
        try{
            if(driver.SetupPath is string setup){
                if(!File.Exists(setup)){
                    using var web=Process.Start(new ProcessStartInfo(driver.ReleasePage!){UseShellExecute=true});
                    return "请在官方页面下载安装，完成后点「重新检测」。";
                }
                // Hold the verified file read-only across the shell handoff.
                pinned=File.Open(setup,FileMode.Open,FileAccess.Read,FileShare.Read);
                if(!await Task.Run(()=>driver.Matches(pinned)))throw new InvalidDataException("随包安装程序校验失败，请重新安装 D2X。");
                start=new(setup){WorkingDirectory=Path.GetDirectoryName(setup)!};
            }else{
                // The helper confirms the driver/certificate action independently; never overclock here.
                start=new(App.FileInApp("D2X.exe"),driver.ActionKind==DriverAction.HidMaestro?"--install-sony":"--install-hidusbf"){
                    Verb="runas",WorkingDirectory=AppContext.BaseDirectory};
            }
            start.UseShellExecute=true;
            using var child=Process.Start(start)??throw new IOException("无法打开安装程序。");
            pinned?.Dispose();pinned=null;
            await child.WaitForExitAsync();
            return child.ExitCode switch{
                0=>null,3010=>"请重启 Windows 以完成安装。",1223 or 1602=>"已取消安装。",
                _=>"安装程序返回 "+child.ExitCode+"，请检查驱动状态。"
            };
        }finally{pinned?.Dispose();}
    }
}
