using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using Windows.ApplicationModel.DataTransfer;

namespace D2X;

public sealed partial class Dashboard
{
    internal DebugReport Snapshot(bool bundle,bool operations){
        var profile=app.active??app.Config.Profiles[0];
        var history=operations && bundle?app.SnapshotArchive():default;
        return new(app.CurrentStatus,profile.Copy() with{Exe="",AdditionalApps=[],AppTiming=new()},
            app.Config.Profiles.IndexOf(profile),app.index,app.Paused,app.Manage,app.AutomaticProfiles,
            app.Config.KeepRunning,app.AlwaysAdmin,app.GameBarFocused,app.Triggers,
            ActualTheme.ToString(),XamlRoot?.RasterizationScale??1,
            bundle?DebugReport.SettingsSnapshot(app):null,history.Rows,history.Dropped);
    }
    internal async Task<string> ExportDebug(string folder,bool operations=true,bool original=false){
        var snapshot=Snapshot(true,operations);
        if(app.DaemonConnected && operations){
            var remote=await app.SnapshotArchiveAsync();
            snapshot=snapshot with{Operations=remote.Rows,Dropped=remote.Dropped};
        }
        return await Task.Run(()=>snapshot.Export(folder,App.Testing?null:Settings.Folder,original));
    }
    internal FolderPicker DebugFolder()=>new(window.AppWindow.Id);
    internal Button? DebugExport;
    internal const string Slug="ExusiaiSkraCovenant/D2X";
    internal const string Repository="https://github.com/"+Slug;
    internal const string NewIssue=Repository+"/issues/new";
    static HyperlinkButton ProjectLink(string caption,string address){
        var link=new HyperlinkButton{NavigateUri=new Uri(address),Padding=new(12,0,12,0),MinHeight=ControlMetrics.CommandHeight,
            VerticalContentAlignment=VerticalAlignment.Center,CornerRadius=new(ControlMetrics.Radius),
            Content=new StackPanel{Orientation=Orientation.Horizontal,Spacing=6,Children={
                new TextBlock{Text=caption,VerticalAlignment=VerticalAlignment.Center},
                new FontIcon{Glyph="\uE8A7",FontSize=11,VerticalAlignment=VerticalAlignment.Center}}}};
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(link,caption);
        ToolTipService.SetToolTip(link,address);
        return link;
    }
    StackPanel SupportGroup(string title,string glyph){
        var group=new StackPanel{Spacing=8};
        group.Children.Add(new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,Children={
            new FontIcon{Glyph=glyph,FontSize=16,VerticalAlignment=VerticalAlignment.Center},
            new TextBlock{Text=title,FontSize=16,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold}}});
        bool first=Page.Children.Count==0;
        Page.Children.Add(new Border{
            BorderThickness=first?new(0):new(0,1,0,0),
            BorderBrush=HairlineBrush,
            Padding=first?new(2,0,2,8):new(2,16,2,8),
            Child=group
        });
        return group;
    }
    void SupportPage(){
        UpdateControls();
        var feedback=SupportGroup("GitHub 反馈","\uE8F2");
        var copy=ControlMetrics.Command("复制环境信息");copy.Style=(Style)Application.Current.Resources["AccentButtonStyle"];
        var copied=new TextBlock{VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap,Opacity=.8};
        Hint(feedback,"遇到问题时，可先复制环境信息并附上复现步骤（不含应用名、路径和按键记录）。");
        feedback.Children.Add(new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,Children={
            copy,ProjectLink("提交问题",NewIssue),ProjectLink("项目主页",Repository)}});
        copied.Visibility=Visibility.Collapsed;
        feedback.Children.Add(copied);
        copy.Click+=async (_,_)=>await Guard(async ()=>{
            copy.IsEnabled=false;
            copied.Visibility=Visibility.Visible;copied.Text="正在读取…";
            try{
                var report=Snapshot(false,false);
                var components=app.DaemonConnected?await app.ReadComponentsAsync(false):await Task.Run(()=>Components.Read());
                var summary=report.Summary(components);
                var data=new DataPackage();
                data.SetText(summary);
                Clipboard.SetContent(data);
                Clipboard.Flush();
                copied.Text="已复制，可粘贴到 Issue";
            }catch{copied.Text="无法复制，请重试";}
            finally{copy.IsEnabled=true;}
        });
        var bundle=SupportGroup("导出调试包","\uE8B7");
        Hint(bundle,"打包本机环境、驱动状态、方案配置和日志，方便排查问题。");
        var events=new CheckBox{Content="附带手柄操作和映射输出",IsChecked=true,HorizontalAlignment=HorizontalAlignment.Left};
        var original=new CheckBox{Content="保留日志原文（含个人信息）",HorizontalAlignment=HorizontalAlignment.Left};
        bundle.Children.Add(events);
        bundle.Children.Add(new TextBlock{Margin=new(28,-4,0,2),FontSize=12,LineHeight=18,Opacity=.75,TextWrapping=TextWrapping.Wrap,
            Text="最多附带最近 10,000 条按键记录；清空日志或关闭面板后自动清除。"});
        bundle.Children.Add(original);
        var note=new TextBlock{Margin=new(28,-4,0,2),TextWrapping=TextWrapping.Wrap,FontSize=12,LineHeight=18,Opacity=.8};
        void Privacy()=>note.Text=original.IsChecked==true?
            "原文可能包含用户名、路径和设备编号，请勿直接发到公开页面。":
            "默认自动隐藏路径和设备编号；导出文件仅保存在本地，分享前请自行检查。";
        Privacy();original.Checked+=(_,_)=>Privacy();original.Unchecked+=(_,_)=>Privacy();
        bundle.Children.Add(note);
        var export=DebugExport=ControlMetrics.Command("选择文件夹并导出…");
        var result=new TextBlock{TextWrapping=TextWrapping.Wrap,IsTextSelectionEnabled=true,Visibility=Visibility.Collapsed};
        export.Click+=async (_,_)=>await Guard(async ()=>{
            export.IsEnabled=events.IsEnabled=original.IsEnabled=false;
            result.Visibility=Visibility.Collapsed;result.Text="";
            try{
                var folder=await DebugFolder().PickSingleFolderAsync();
                if(string.IsNullOrEmpty(folder?.Path))return;
                result.Text="正在打包…";
                result.Text="已保存到 "+await ExportDebug(folder.Path,events.IsChecked==true,original.IsChecked==true);
            }catch(Exception e){result.Text="导出失败："+e.Message;}
            finally{result.Visibility=result.Text.Length==0?Visibility.Collapsed:Visibility.Visible;export.IsEnabled=events.IsEnabled=original.IsEnabled=true;}
        });
        bundle.Children.Add(export);bundle.Children.Add(result);
    }
}
