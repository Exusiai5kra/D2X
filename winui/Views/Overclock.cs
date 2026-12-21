using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace D2X;

public partial class App
{
    // One observed stack state for both panels. general.json is a preference, not proof of attachment.
    internal OverclockResult ClockState=Testing?new(true,false,"未开启",DeviceId:"demo"):new(false,false,"正在检测…");
    int probeGeneration;
    bool probing;
    internal bool ClockBusy;
    internal async void RefreshOverclock(){
        if(Testing || ClockBusy || probing)return;
        probing=true;
        int generation=probeGeneration;
        try{
            var state=await Task.Run(DualSenseOverclock.Probe);
            if(generation==probeGeneration)DisplayClock(state);
        }finally{probing=false;}
    }
    internal void DisplayClock(OverclockResult result){
        probeGeneration++;
        ClockState=result;
        compact?.TintRadar(result.Active);
        full?.TintRadar(result.Active);
        full?.ShowClockState();
        full?.GalleryClockChanged?.Invoke();
    }
}

public sealed partial class Dashboard
{
    static readonly int[] clockRates=[500,1000,2000,8000];
    internal ToggleSwitch? ClockToggle;
    internal PageComboBox? ClockRate;
    TextBlock? clockText;
    StackPanel? clockDriver;
    bool clockSync;
    int clockMeasured;
    (bool Usb,bool Bluetooth,string Model)? clockConnection;
    void UpdateClockConnection(Status s){
        if(!Presenting)return;
        var connection=(s.Raw is {BT:false},s.Raw is {BT:true},s.Model);
        if(clockConnection!=connection){
            clockConnection=connection;
            app.RefreshOverclock();
        }
        if(clockText!=null && clockMeasured!=s.Rate){
            clockMeasured=s.Rate;
            ShowClockState();
        }
    }

    void BuildOverclock(){
        Header(Page,"DS USB 超频");
        clockMeasured=app.CurrentStatus.Rate;
        clockText=new(){TextWrapping=TextWrapping.Wrap};
        Page.Children.Add(clockText);
        ClockToggle=GeneralSwitch("开启 DS USB 超频",false,on=>{
            if(!clockSync)ChangeClock(on,app.General.OverclockRate);
        });
        ClockRate=new PageComboBox{ItemsSource=new[]{"500 Hz","1000 Hz","2000 Hz","8000 Hz"},
            HorizontalAlignment=HorizontalAlignment.Stretch,MinWidth=0};
        Describe(ClockRate,"目标回报率");
        Row(Page,"目标回报率",180,ClockRate);
        ClockRate.SelectionChanged+=(_,_)=>{
            if(clockSync || ClockRate?.SelectedIndex is not >=0 || app.ClockBusy)return;
            int hz=clockRates[ClockRate.SelectedIndex];
            if(app.ClockState.Active)ChangeClock(true,hz);
            else{
                try{app.SaveGeneral(app.General with{OverclockRate=hz});}
                catch(Exception e){ShowClockState();clockText!.Text="无法保存："+e.Message;}
            }
        };
        Hint(Page,"仅限 USB 有线 DualSense / DualSense Edge。切换时手柄会短暂重连，需管理员权限。目标频率不等于实测回报率。");
        clockDriver=new(){Spacing=8};
        Hint(clockDriver,"请从官方压缩包选择 DRIVER / AMD64_AS / NoPatch 下的 hidusbf.sys（1.2.0.12）。");
        ButtonRow(clockDriver,"获取 hidusbf 驱动 ↗",()=>{
            if(App.Testing)return;
            using var browser=Process.Start(new ProcessStartInfo("https://github.com/LordOfMice/hidusbf"){UseShellExecute=true});
        });
        ButtonRow(clockDriver,"导入 hidusbf.sys 并注册服务…",()=>_=Guard(async ()=>{
            if(App.Testing || app.ClockBusy)return;
            if(!VirtualSense.Elevated){clockText!.Text="请在通用设置中申请管理员权限并重启";return;}
            var path=await Open(".sys");
            if(path==null || !await Confirm("注册 hidusbf 驱动","校验官方 NoPatch 驱动并注册内核服务，不会自动开启超频。"))return;
            app.ClockBusy=true;
            try{ShowClockState();app.DisplayClock(await Task.Run(()=>DualSenseOverclock.Import(path)));}
            finally{app.ClockBusy=false;ShowClockState();}
        }));
        Page.Children.Add(clockDriver);
        ShowClockState();
        app.RefreshOverclock();
    }
    internal void ShowClockState(){
        if(clockText==null || ClockToggle==null || ClockRate==null || clockDriver==null)return;
        var state=app.ClockState;
        clockSync=true;
        try{
            ClockToggle.IsOn=state.Active || state.Configured;
            ClockToggle.IsEnabled=ClockRate.IsEnabled=!app.ClockBusy;
            foreach(var child in clockDriver.Children)if(child is Button button)button.IsEnabled=!app.ClockBusy;
            ClockRate.SelectedIndex=Array.IndexOf(clockRates,state.Active && state.TargetHz!=0?state.TargetHz:app.General.OverclockRate);
            clockDriver.Visibility=state.DriverMissing?Visibility.Visible:Visibility.Collapsed;
            clockText.Text=(app.ClockBusy?"正在应用…":state.Message)+
                (state.DriverMissing && !state.Message.Contains("未安装")?" · 未安装 hidusbf 驱动":"")+
                (state.Active && state.TargetHz>0?" · 目标 "+state.TargetHz+" Hz":"")+
                (clockMeasured>0?" · 当前实测 "+clockMeasured+" Hz":" · 暂无实测数据")+
                (state.Hvci?"\n内存完整性已开启。安全启动或内存完整性可能拦截未签名驱动，请使用官方签名版。":"");
        }finally{clockSync=false;}
    }

    internal void ChangeClock(bool enable,int hz,DualCircleOrb? origin=null){
        if(app.ClockBusy || app.Busy || app.WheelOpen || QuickSchemeOpen){ShowClockState();return;}
        _=Guard(async ()=>{
            var prior=app.ClockState;
            app.ClockBusy=true;
            ShowClockState();
            try{
                OverclockResult result;
                if(App.Testing){
                    // Gallery and isolated checks must never install a service, touch PnP or save preferences.
                    result=prior with{Success=true,Active=enable,Configured=enable,Changed=enable!=prior.Active,
                        TargetHz=enable?hz:0,Message=enable?"已开启":"未开启"};
                }else{
                    bool install=enable && prior.DeviceId!=null && prior.DriverMissing && VirtualSense.Elevated;
                    if(install && !await Confirm("注册 hidusbf 驱动","尝试从本地 drivers 目录注册已验证的官方 NoPatch 驱动，并重连手柄。"))return;
                    result=await Task.Run(()=>DualSenseOverclock.Apply(enable,hz,prior.DeviceId,install));
                }
                app.DisplayClock(result);
                if(!result.Success){
                    Feedback(result.NeedsAdmin?"请以管理员身份重启":result.DeviceId!=null && result.DriverMissing?"请在设备诊断导入驱动":result.Message);
                    return;
                }
                if(result.Changed && origin!=null && origin.IsLoaded && Presenting){
                    origin.PulseOverclockToggle(result.Active);
                    OverclockWave(result.Active,origin);
                }
                if(!App.Testing)app.SaveGeneral(app.General with{OverclockEnabled=result.Active,OverclockRate=hz});
            }finally{app.ClockBusy=false;ShowClockState();}
        });
    }
}
