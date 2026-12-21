using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace D2X;

public partial class App
{
    // One observed stack state for both panels. general.json is a preference, not proof of attachment.
    internal static OverclockResult SimulatedUsb(bool edge)=>new(true,false,"未开启",
        DeviceId:edge?@"USB\VID_054C&PID_0DF2&MI_03\demo":@"USB\VID_054C&PID_0CE6&MI_03\demo",IsEdge:edge);
    internal OverclockResult ClockState=Testing?SimulatedUsb(true):new(false,false,"正在检测…");
    GeneralOptions? previewClockOptions;
    internal GeneralOptions ClockOptions=>previewClockOptions??General;
    internal void SaveClockOptions(GeneralOptions next){
        if(Testing)previewClockOptions=next;
        else SaveGeneral(next);
    }
    int probeGeneration;
    bool probing,probeAgain;
    internal bool ClockBusy;
    internal async void RefreshOverclock(){
        if(Testing || ClockBusy)return;
        if(probing){probeAgain=true;return;}
        probing=true;
        int generation=probeGeneration;
        try{
            var state=await Task.Run(DualSenseOverclock.Probe);
            if(!probeAgain && !ClockBusy && generation==probeGeneration)DisplayClock(state);
        }finally{
            probing=false;
            if(probeAgain){probeAgain=false;RefreshOverclock();}
        }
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
    internal ToggleSwitch? ClockToggle;
    internal PageComboBox? ClockRate,EdgeClockRate;
    StackPanel? standardRates,edgeRates;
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
            clockMeasured=-1;
            app.RefreshOverclock();
        }
        if(clockText!=null && clockMeasured!=s.Rate){
            clockMeasured=s.Rate;
            ShowClockState();
        }
    }

    // Separate selectors keep the target and event handler bound to the same device family
    // even if a hot-plug arrives while a drop-down is open.
    StackPanel BuildClockRates(Panel host,bool edge,out PageComboBox selector){
        var block=new StackPanel{Spacing=ControlMetrics.Gap};
        string title=edge?"DSE 目标轮询率":"DS5 目标轮询率";
        var rates=DualSenseOverclock.SupportedRates(edge).ToArray();
        var combo=selector=new PageComboBox{ItemsSource=Array.ConvertAll(rates,hz=>hz+" Hz"),
            HorizontalAlignment=HorizontalAlignment.Stretch,MinWidth=0,PlaceholderText="请选择目标频率"};
        Describe(combo,title);
        Row(block,title,180,combo);
        Hint(block,edge?"DualSense Edge 原生 USB 即 1000 Hz，支持 High-Speed 超频至 2000 / 4000 / 8000 Hz；8000 Hz 轮询间隔最短，但会增加少量 CPU 中断开销。":
            "DualSense 标准版原生 250 Hz，USB Full-Speed 最高支持 1000 Hz。");
        host.Children.Add(block);
        combo.SelectionChanged+=(_,_)=>{
            if(clockSync || combo.SelectedIndex<0 || app.ClockBusy || block.Visibility!=Visibility.Visible)return;
            var state=app.ClockState;
            if(state.DeviceId!=null && state.IsEdge!=edge)return;
            int hz=rates[combo.SelectedIndex];
            if(state.Active)ChangeClock(true,hz);
            else{
                try{app.SaveClockOptions(app.ClockOptions.WithClockRate(edge,hz));}
                catch(Exception e){ShowClockState();Feedback("无法保存："+e.Message);}
            }
        };
        return block;
    }
    internal void AddClockRates(Panel host){
        standardRates=BuildClockRates(host,false,out ClockRate);
        edgeRates=BuildClockRates(host,true,out EdgeClockRate);
    }
    void BuildOverclock(){
        Header(Page,"DS USB 超频");
        clockMeasured=app.CurrentStatus.Rate;
        clockText=new(){TextWrapping=TextWrapping.Wrap};
        Page.Children.Add(clockText);
        ClockToggle=GeneralSwitch("开启 DS USB 超频",false,on=>{
            if(!clockSync)ChangeClock(on);
        });
        AddClockRates(Page);
        Hint(Page,"仅限 USB 有线 DualSense / DualSense Edge。切换时手柄会短暂重连，需管理员权限。目标频率不等于实测回报率。");
        clockDriver=DriverOffer(()=>_=Guard(async ()=>{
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
    internal const string DriverHint="开启超频时将自动安装微软签名 hidusbf 驱动（无需手动下载）。";
    internal static StackPanel DriverOffer(Action import){
        var panel=new StackPanel{Spacing=ControlMetrics.Gap};
        Hint(panel,DriverHint);
        Hint(panel,"使用 x64 NoPatch 版，通常兼容安全启动和内存完整性。随包文件缺失时才会从官方 GitHub 下载并校验。");
        var button=ControlMetrics.Command("手动导入 hidusbf.sys…");
        button.HorizontalAlignment=HorizontalAlignment.Left;
        button.Click+=(_,_)=>import();
        panel.Children.Add(button);
        return panel;
    }
    internal const string EdgePollingHint="DSE 固件每秒约产出 1000 帧，超频至 2000/4000/8000 Hz 可将 USB 轮询等待间隔缩短至 0.5/0.25/0.125 ms。";
    internal void ShowClockState(){
        if(standardRates==null || edgeRates==null || ClockRate==null || EdgeClockRate==null)return;
        var state=app.ClockState;
        bool connected=state.DeviceId!=null;
        void SyncRates(StackPanel block,PageComboBox combo,bool edge){
            bool show=!connected || state.IsEdge==edge;
            if(!show && combo.IsDropDownOpen)combo.IsDropDownOpen=false;
            block.Visibility=show?Visibility.Visible:Visibility.Collapsed;
            combo.IsEnabled=show && !app.ClockBusy;
            int hz=show && state.Active?state.TargetHz:app.ClockOptions.ClockRate(edge);
            combo.SelectedIndex=DualSenseOverclock.SupportedRates(edge).IndexOf(hz);
        }
        clockSync=true;
        try{
            SyncRates(standardRates,ClockRate,false);
            SyncRates(edgeRates,EdgeClockRate,true);
            if(clockText==null || ClockToggle==null || clockDriver==null)return;
            ClockToggle.IsOn=state.Active || state.Configured;
            ClockToggle.IsEnabled=connected && !app.ClockBusy;
            foreach(var child in clockDriver.Children)if(child is Button button)button.IsEnabled=!app.ClockBusy;
            clockDriver.Visibility=state.DriverMissing?Visibility.Visible:Visibility.Collapsed;
            bool measured=connected && clockMeasured>0 && clockConnection is {Usb:true} input &&
                ProtocolColors.IsEdge(input.Model)==state.IsEdge;
            clockText.Text=(connected?(state.IsEdge?"DualSense Edge":"DualSense")+" · ":"")+
                (app.ClockBusy?"正在应用…":state.Message)+
                (state.DriverMissing && !state.Message.Contains("未安装")?" · 未安装 hidusbf 驱动":"")+
                (state.Active && state.TargetHz>0?" · 目标 "+state.TargetHz+" Hz":"")+
                (measured?" · 当前实测 "+clockMeasured+" Hz":connected?" · 暂无实测数据":" · 可分别预设两款手柄的目标频率")+
                (state is {Active:true,IsEdge:true,TargetHz:>0}?"\n"+EdgePollingHint:"");
        }finally{clockSync=false;}
    }

    async Task<OverclockResult> ElevateClock(OverclockResult prior,bool enable,int hz,bool install){
        var start=new ProcessStartInfo(App.FileInApp("D2X.exe")){
            UseShellExecute=true,Verb="runas",WorkingDirectory=AppContext.BaseDirectory,
            ErrorDialogParentHandle=App.Handle(window)
        };
        start.ArgumentList.Add(DualSenseOverclock.Helper);
        start.ArgumentList.Add(install?"install":enable?"enable":"disable");
        start.ArgumentList.Add(hz.ToString(System.Globalization.CultureInfo.InvariantCulture));
        start.ArgumentList.Add(DualSenseOverclock.DeviceKey(prior.DeviceId!));
        try{
            using var helper=Process.Start(start)??throw new InvalidOperationException("无法启动 USB 超频助手。");
            await helper.WaitForExitAsync();
            var state=await Task.Run(DualSenseOverclock.Probe);
            if(helper.ExitCode!=0 || !state.Success || state.DeviceId!=prior.DeviceId ||
                state.Active!=enable || state.Configured!=enable || enable && state.TargetHz!=hz)
                return state with{Success=false,Message=helper.ExitCode==1167?"手柄已更换，请重新操作":"未能确认超频状态，请刷新设备诊断。"};
            return state with{Changed=prior.Active!=state.Active};
        }catch(System.ComponentModel.Win32Exception e) when(e.NativeErrorCode==1223){
            return prior with{Success=false,Message="已取消授权，未更改超频设置。"};
        }
    }

    internal void ChangeClock(bool enable,int? target=null,DualCircleOrb? origin=null){
        if(app.ClockBusy || app.Busy || app.WheelOpen || QuickSchemeOpen){ShowClockState();return;}
        _=Guard(async ()=>{
            var prior=app.ClockState;
            if(prior.DeviceId==null){Feedback(prior.Message);app.RefreshOverclock();ShowClockState();return;}
            int hz=target??app.ClockOptions.ClockRate(prior.IsEdge);
            app.ClockBusy=true;
            ShowClockState();
            try{
                OverclockResult result;
                if(App.Testing){
                    // Gallery and isolated checks must never install a service, touch PnP or save preferences.
                    result=prior with{Success=true,Active=enable,DriverMissing=!enable && prior.DriverMissing,Configured=enable,Changed=enable!=prior.Active,
                        TargetHz=enable?hz:0,Message=enable?"已开启":"未开启"};
                }else{
                    bool install=enable && prior.DriverMissing;
                    if(install && !await Confirm("安装驱动并开启 USB 超频",
                        "将校验微软签名的 NoPatch 驱动，复制到系统驱动目录并注册 HIDUSBF 服务，随后手柄会短暂重连。随包文件缺失时将联网从官方 GitHub 下载。是否继续？"))return;
                    result=VirtualSense.Elevated?
                        await Task.Run(()=>DualSenseOverclock.Apply(enable,hz,prior.DeviceId,install)):
                        await ElevateClock(prior,enable,hz,install);
                }
                app.DisplayClock(result);
                if(!result.Success){
                    Feedback(result.Message);
                    return;
                }
                if(result.Changed && origin!=null && origin.IsLoaded && Presenting){
                    origin.PulseOverclockToggle(result.Active);
                    OverclockWave(result.Active,origin);
                }
                var next=app.ClockOptions with{OverclockEnabled=result.Active};
                app.SaveClockOptions(enable?next.WithClockRate(result.IsEdge,hz):next);
            }finally{app.ClockBusy=false;ShowClockState();}
        });
    }
}
