using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ControllerHelper;

public sealed partial class Dashboard
{
    internal Button[] ProtocolButtons=new Button[6];
    ProtocolVisual.Marker? modeMarker;
    internal Windows.UI.Color? MarkerColor=>modeMarker?.CurrentColor;
    internal Button OverviewMode=>ProtocolButtons[Array.IndexOf(WheelGesture.Modes,LiveScheme.Mode)];
    Profile LiveScheme=>app.active is {} live && app.Config.Profiles.Exists(p=>ReferenceEquals(p,live))?live:app.Config.Profiles[0];
    int LiveIndex{
        get{
            var live=LiveScheme;
            return app.Config.Profiles.FindIndex(p=>ReferenceEquals(p,live));
        }
    }
    void ActivateScheme(Profile profile){
        int index=app.Config.Profiles.FindIndex(p=>ReferenceEquals(p,profile));
        if(index<0)return;
        app.UseProfile(profile);
        if(index!=app.index)app.Select(index);
    }
    void SelectLiveForEdit(){
        if((!editor || Tab==OverviewPage) && !ReferenceEquals(Edited,LiveScheme))app.Select(LiveIndex);
    }
    void ToggleDeviceManagement(){
        if(!app.Manage && !App.Testing && !Takeover.Available())
            throw new IOException("请先安装 HidHide，关闭其配置器并确认没有开启反向名单。");
        app.SetManage(!app.Manage);
    }
    void BuildProtocolStrip(){
        for(int i=0;i<ProtocolButtons.Length;i++){
            var mode=WheelGesture.Modes[i];
            string label=mode switch{OutputMode.XInput=>"Xbox",OutputMode.Keyboard=>"键盘",OutputMode.Direct=>"直连",_=>mode.ToString()};
            var button=ProtocolButtons[i]=new Button{Content=ProtocolVisual.Face(mode,label),MinWidth=0,Height=34,Padding=new Thickness(0),
                Style=(Style)Application.Current.Resources["SubtleButtonStyle"],CornerRadius=new CornerRadius(10),
                HorizontalAlignment=HorizontalAlignment.Stretch};
            Describe(button,OutputName(mode));
            ToolTipService.SetToolTip(button,"修改生效方案的输出 · "+OutputName(mode));
            button.Click+=(_,_)=>ChooseOutput(mode);
            HeroModes.ColumnDefinitions.Add(new());
            Grid.SetColumn(button,i);
            HeroModes.Children.Add(button);
        }
        modeMarker=new ProtocolVisual.Marker(HeroModes);
        ManageDevice.Click+=async (_,_)=>await Guard(()=>{
            ToggleDeviceManagement();
            return Task.CompletedTask;
        });
        AddGameRow.Click+=async (_,_)=>await Guard(()=>Pick(true));
        QuickBind.Click+=async (_,_)=>await Guard(()=>{
            if(QuickBind.Tag is string path && path==app.Recent && Profile.ValidApp(path)){
                int existing=app.Config.Owner(path);
                if(existing>=0)ActivateScheme(app.Config.Profiles[existing]);
                else if(App.Testing || App.RunningPath(path)){
                    int index=app.Config.Bind(path);
                    app.ClearManual();
                    app.Reload(index);
                    app.Change();
                    Feedback("已绑定 · "+Path.GetFileName(path));
                }else Feedback("进程已退出，请选择其他程序");
            }
            return Task.CompletedTask;
        });
        ActualThemeChanged+=(_,_)=>SyncProtocolStrip();
    }
    OutputMode? previousSelection;
    void SyncProtocolStrip(){
        if(ProtocolButtons[0]==null)return;
        var live=LiveScheme;
        bool changed=previousSelection!=null && previousSelection!=live.Mode;
        for(int i=0;i<ProtocolButtons.Length;i++){
            var mode=WheelGesture.Modes[i];
            ProtocolVisual.Select(ProtocolButtons[i],mode,live.Mode==mode,changed,protocolModel);
        }
        modeMarker?.Move(OverviewMode,live.Mode,protocolModel);
        previousSelection=live.Mode;
    }
    (string Path,bool Foreground,Profile? Active)? lastCandidate;
    void RefreshQuickBind(bool force=false){
        string path=app.Recent;
        var key=(path,app.RecentIsForeground,app.active);
        if(!force && lastCandidate==key)return;
        lastCandidate=key;
        bool valid=Profile.ValidApp(path);
        int owner=valid?app.Config.Owner(path):-1;
        bool live=owner>=0 && ReferenceEquals(app.Config.Profiles[owner],app.active);
        QuickBind.Tag=valid?path:null;
        QuickBind.IsEnabled=valid && !live;
        RecentProcess.Text=valid?(app.RecentIsForeground?"前台  ":"最近前台  ")+Path.GetFileName(path):"切到游戏后可快捷绑定";
        QuickBindAction.Text=live?"已生效":owner<0?"一键绑定":"切换方案";
        ToolTipService.SetToolTip(RecentProcess,valid?path:null);
        ToolTipService.SetToolTip(QuickBind,valid?path:null);
        Describe(QuickBind,QuickBindAction.Text+" "+RecentProcess.Text);
    }
}
