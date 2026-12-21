using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace D2X;

public partial class App
{
    internal GeneralOptions General {get;private set;}=new(){PadBindings=Shortcut.Defaults()};
    internal bool StartAtLogin {get;private set;}
    internal bool LoginAvailable=>Installed || Testing;
    internal static string LoginCommand(string path)=>GeneralStorage.LoginCommand(path);
    internal static bool StartInTray(string mode,bool silent,bool forced)=>
        GeneralStorage.StartInTray(mode,silent,forced);

    void LoadGeneral(){
        (General,StartAtLogin)=GeneralStorage.Load(Installed,DaemonExecutablePath);
    }
    internal void SetLogin(bool enable){
        if(DaemonConnected){
            daemon!.SetLogin(enable);
            StartAtLogin=enable;
            return;
        }
        if(!Testing){
            if(!Installed)throw new InvalidOperationException("请先安装 D2X。");
            GeneralStorage.SetLogin(enable,Installed,DaemonExecutablePath);
        }
        StartAtLogin=enable;
    }
    internal void SaveGeneral(GeneralOptions next){
        if(DaemonConnected){
            daemon!.SaveGeneral(next);
            General=next;
            pausedRoute=null;
            return;
        }
        if(!Testing)GeneralStorage.Save(next);
        bool feedbackChanged=General.BluetoothNativePs!=next.BluetoothNativePs;
        General=next;
        if(feedbackChanged && engine!=null)Apply(true);
        pausedRoute=null;
        UpdatePadRouting();
    }
    internal bool Bound(int slot)=>DaemonConnected?daemon!.IsShortcutBound(slot):shell?.Bound(slot)==true;
    void RegisterShortcuts(){
        if(DaemonConnected)return;
        foreach(int i in Shortcut.Global)
            if(General.Bindings[i]!=default && !shell!.Assign(i,General.Bindings[i],()=>{}))
                Log.Write("快捷键不可用："+Shortcut.Labels[i]);

    }
    internal string ChangeShortcut(int slot,Shortcut key){
        if(DaemonConnected){
            string err=daemon!.ChangeShortcut(slot,key,out var updated);
            if(err=="")General=updated;
            return err;
        }
        if(!Shortcut.IsGlobal(slot))return "此操作不注册全局快捷键。";
        if(!key.Valid)return "请选择其他组合，避免影响正常输入或关闭窗口。";
        var bindings=(Shortcut[])General.Bindings.Clone();
        if(key==bindings[slot] && (key==default || Bound(slot)))return "";
        int duplicate=Array.IndexOf(bindings,key);
        if(key!=default && duplicate>=0 && duplicate!=slot)return "该组合已用于「"+Shortcut.Labels[duplicate]+"」。";
        bindings[slot]=key;
        if(GalleryMode){General=General with{Bindings=bindings};return "";}
        try{
            if(!shell!.Assign(slot,key,()=>SaveGeneral(General with {Bindings=bindings})))
                return "该快捷键已被占用或由系统保留，请换一组。";
        }catch(Exception){return "保存失败，原快捷键未更改。";}
        return "";
    }
}

public sealed partial class Dashboard
{
    internal ToggleSwitch? LoginToggle,SilentToggle,AdminToggle;
    internal Button[] BindingButtons=new Button[Shortcut.Count];
    ToggleSwitch GeneralSwitch(string label,bool enabled,Action<bool> apply,Panel? host=null,int labelWidth=180,Func<bool>? actual=null){
        var toggle=new ToggleSwitch{IsOn=enabled,OnContent="",OffContent="",MinWidth=0,Width=40,HorizontalAlignment=HorizontalAlignment.Right};
        Describe(toggle,label);
        Row(host??Page,label,labelWidth,toggle);
        bool rollback=false;
        toggle.Toggled+=(_,_)=>{
            if(rollback)return;
            try{
                apply(toggle.IsOn);
                if(actual!=null && toggle.IsOn!=actual()){
                    rollback=true;toggle.IsOn=actual();rollback=false;
                }
            }
            catch(Exception ex){
                rollback=true;toggle.IsOn=!toggle.IsOn;rollback=false;
                Shell.MessageBox(App.Handle(window),ex.Message,"无法保存设置",48);
            }
        };
        return toggle;
    }
    void GeneralPage(){
        Header(Page,"启动");
        LoginToggle=GeneralSwitch("开机自启动",app.StartAtLogin,app.SetLogin);
        LoginToggle.IsEnabled=app.LoginAvailable;
        SilentToggle=GeneralSwitch("静默启动",app.General.Silent,v=>app.SaveGeneral(app.General with {Silent=v}));
        Hint(Page,app.LoginAvailable
            ?app.ProtectedInstall?"静默启动只显示托盘图标。开启自动管理员启动后，登录时由 Windows 任务计划启动。":"静默启动只缩进托盘，不弹出窗口；若开启每次申请管理员，开机仍需系统确认。"
            :"便携版暂不支持开机自启动。开启静默启动后，启动时直接缩进右下角托盘。");
        Header(Page,"手柄操作");
        GeneralSwitch("手柄操作面板",app.General.PadNavigation,v=>app.SaveGeneral(app.General with{PadNavigation=v}));
        GeneralSwitch("用 Fn 呼出快捷面板",app.General.FnPanel,v=>app.SaveGeneral(app.General with{FnPanel=v}));
        Hint(Page,"仅支持 DualSense Edge。如果当前方案给 Fn 配了改键，则以改键为准。");
        SteamSwitch();
        GeneralSwitch("隐藏实体手柄 · HidHide",app.Manage,v=>{if(v!=app.Manage)ToggleDeviceManagement();},actual:()=>app.Manage);
        Hint(Page,"游戏同时识别到两个手柄时开启。仅虚拟手柄模式下生效，直连、键盘、暂停或退出会自动恢复。");
        Header(Page,"全局快捷键");
        Hint(Page,"手柄单键需长按约半秒触发，双键组合轻按即可。暂停后仅响应恢复键；直连模式游戏仍会收到按键。");
        BuildShortcuts();
        PermissionPage();
    }
    internal CommandDialog ShortcutDialog(int slot)=>ListenShortcut(slot,false);
    async System.Threading.Tasks.Task EditShortcut(int slot){
        await ShowShortcut(ShortcutDialog(slot),BindingButtons[slot]);
    }
}
