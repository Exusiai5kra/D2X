using System;
using Microsoft.UI.Xaml.Controls;

namespace D2X;

public sealed partial class Dashboard
{
    void SteamSwitch(){
        var toggle=GeneralSwitch("Steam Input 兼容",app.General.SteamInputGuard && app.General.SteamAdded!=null,_=>{});
        bool changing=false;
        toggle.Toggled+=async (_,_)=>{
            if(changing)return;
            changing=true;
            bool enable=toggle.IsOn;
            try{
                if(!App.Testing){
                    bool confirmed=false;
                    await Guard(async ()=>{confirmed=await Confirm(enable?"让 Steam 忽略手柄？":"恢复 Steam 手柄输入？",SteamIsolation.Explanation);});
                    if(!confirmed){toggle.IsOn=!enable;return;}
                }
                app.ApplySteamIsolation(enable);
            }catch(Exception ex){
                toggle.IsOn=!enable;
                if(App.Testing)throw;
                Shell.MessageBox(App.Handle(window),ex.Message,"Steam 设置未完成",48);
            }finally{changing=false;}
        };
        Hint(Page,"退出 Steam 后切换。让 Steam 忽略支持的实体和虚拟手柄，包括桌面、PS 主页和大屏幕。设置在本程序退出后仍有效。");
    }
}
