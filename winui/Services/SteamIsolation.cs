using System;
using Microsoft.UI.Xaml.Controls;

namespace D2X;

public sealed partial class Dashboard
{
    void SteamSwitch(){
        var toggle=GeneralSwitch("Steam Input 兼容",app.General.SteamInputGuard,_=>{});
        bool changing=false;
        toggle.Toggled+=async (_,_)=>{
            if(changing)return;
            changing=true;
            bool enable=toggle.IsOn;
            try{
                if(!App.Testing && (enable || app.General.SteamAdded is {Length:>0})){
                    if(!SteamIsolation.HasConfig(SteamIsolation.SteamPath())){
                        app.SaveGeneral(app.General with{SteamInputGuard=enable});
                        return;
                    }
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
        Hint(Page,"默认只保护 PS 组合键，不修改 Steam。需要让 Steam 忽略手柄时，请完全退出 Steam，再关闭并重新开启此项，确认后才会修改忽略列表。");
    }
}
