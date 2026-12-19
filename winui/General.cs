using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Win32;

namespace D2X;

internal readonly record struct Shortcut(uint Modifiers,uint Key)
{
    internal const int Count=15;
    internal const int Pause=0,Mini=1,Full=2,Live=3,Wheel=4,Resize=5,Return=6,Gear=7,Manager=8,Mapping=9,Axes=10,Theme=11,Free=12,Test=13,Listen=14;
    internal static readonly string[] Labels=["暂停 / 恢复","快捷面板","完整面板","实时按键","输出轮盘","切换面板大小","收起并返回游戏","右键选项","方案管理","按键映射","摇杆与扳机","切换主题","自由光标","轮盘试震","映射行监听"];
    internal static int[] Defaults()=>[0,0,0,0,WheelGesture.Mask(WheelShortcut.PsOptions),1<<9,12,8,0,0,0,0,1,1<<11,1];
    internal static bool Local(int slot)=>slot is Resize or Return or Gear or Free or Test or Listen;
    // Keep old slot numbers for persisted settings; retired actions stay unbound.
    internal static bool IsGlobal(int slot)=>slot is Pause or Mini or Full or Wheel;
    internal static readonly int[] Global=[Pause,Mini,Full,Wheel];
    internal static Shortcut[] DefaultKeyboard(){var buttons=new Shortcut[Count];buttons[Pause]=new(3,123);return buttons;}
    internal static readonly uint[] Masks=[3,6,5,7,2,1,4];
    internal static readonly uint[] Keys=Enumerable.Range(112,12).Concat(Enumerable.Range(65,26))
        .Concat(Enumerable.Range(48,10)).Select(n=>(uint)n).ToArray();
    internal static string KeyName(uint key)=>key>=112?"F"+(key-111):((char)key).ToString();
    internal static string ModifierName(uint mask)=>string.Join(" + ",new[]{"Ctrl","Alt","Shift"}
        .Where((_,i)=>(mask & (i==0?2:i==1?1:4))!=0));
    internal bool Valid=>this==default || Masks.Contains(Modifiers) && Keys.Contains(Key)
        && !(Modifiers==4 && Key<112) && !(Modifiers==1 && Key==115);
    public override string ToString()=>this==default?"未设置":ModifierName(Modifiers)+" + "+KeyName(Key);
}

internal sealed record GeneralOptions
{
    public bool FloatingApps {get;init;}=true;
    public bool Silent {get;init;}
    public bool PadNavigation {get;init;}=true;
    public bool FnPanel {get;init;}=true;
    public bool SteamInputGuard {get;init;}
    public string[]? SteamAdded {get;init;}
    public string? SteamConfig {get;init;}
    public int QuickModifier {get;init;}=-1;
    public int QuickButton {get;init;}=8;
    internal int QuickMask=>PadInput.QuickBits(QuickModifier,QuickButton,Wheel);
    public WheelShortcut Wheel {get;init;}=WheelShortcut.PsOptions;
    public Shortcut[] Bindings {get;init;}=Shortcut.DefaultKeyboard();
    public int[]? PadBindings {get;init;}
    internal int[] Buttons=>PadBindings??LegacyButtons();
    int[] LegacyButtons(){
        var buttons=Shortcut.Defaults();
        buttons[Shortcut.Mini]=QuickMask;
        buttons[Shortcut.Wheel]=WheelGesture.Mask(Wheel);
        return buttons;
    }
    internal static GeneralOptions Parse(string json){
        var prefs=JsonSerializer.Deserialize<GeneralOptions>(json)??throw new InvalidDataException();
        if(prefs.Bindings is {Length:4} old){
            var keys=new Shortcut[Shortcut.Count];
            old.CopyTo(keys,0);
            prefs=prefs with{Bindings=keys};
        }
        // Legacy local shortcuts must never take ownership of a system hotkey.
        if(prefs.Bindings is {Length:Shortcut.Count})
            for(int i=0;i<Shortcut.Count;i++)if(!Shortcut.IsGlobal(i))prefs.Bindings[i]=default;
        if(!Enum.IsDefined(prefs.Wheel) || prefs.Bindings is not {Length:Shortcut.Count} || prefs.Bindings.Any(k=>!k.Valid) ||
            prefs.Bindings.Where(k=>k!=default).GroupBy(k=>k).Any(group=>group.Count()>1))
            throw new InvalidDataException();
        // Invalid or conflicting combinations should not discard other preferences.
        if(prefs.QuickButton is <0 or >18 || prefs.QuickModifier!=-1 && prefs.QuickMask==0)
            prefs=prefs with{QuickModifier=-1,QuickButton=8};
        var defaults=Shortcut.Defaults();
        var buttons=prefs.PadBindings is {Length:Shortcut.Count} saved?saved:prefs.LegacyButtons();
        for(int i=0;i<Shortcut.Count;i++)if(!Shortcut.IsGlobal(i))buttons[i]=defaults[i];
        foreach(int slot in Shortcut.Global)if(PadShortcuts.Error(buttons,slot)!="")buttons[slot]=0;
        prefs=prefs with{PadBindings=buttons};
        return prefs;
    }
}

public partial class App
{
    internal GeneralOptions General {get;private set;}=new(){PadBindings=Shortcut.Defaults()};
    internal bool StartAtLogin {get;private set;}
    internal bool LoginAvailable=>Installed || Testing;
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string LoginName="D2X";
    internal static string LoginCommand(string path)=>"\""+path+"\" --login";
    static string GeneralFile=>Path.Combine(Settings.Folder,"general.json");
    internal static bool StartInTray(string mode,bool silent,bool forced)=>
        forced || (mode is "" or "--login" && silent);

    void LoadGeneral(){
        try{if(File.Exists(GeneralFile))General=GeneralOptions.Parse(File.ReadAllText(GeneralFile));}
        catch(Exception ex){Log.Write("通用设置："+ex.GetType().Name);}
        if(!Installed)return;
        try{
            using var run=Registry.CurrentUser.OpenSubKey(RunKey);
            StartAtLogin=string.Equals(run?.GetValue(LoginName) as string,LoginCommand(Environment.ProcessPath!),StringComparison.OrdinalIgnoreCase);
        }catch(Exception ex){Log.Write("登录启动："+ex.GetType().Name);}
    }
    internal void SetLogin(bool enable){
        if(!Testing){
            if(!Installed)throw new InvalidOperationException("请先安装 D2X。");
            using var run=Registry.CurrentUser.CreateSubKey(RunKey);
            string command=LoginCommand(Environment.ProcessPath!);
            if(run.GetValue(LoginName) is object existing && !string.Equals(existing as string,command,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("同名启动项指向其他程序，未更改。");
            if(enable)run.SetValue(LoginName,command,RegistryValueKind.String);
            else run.DeleteValue(LoginName,false);
        }
        StartAtLogin=enable;
    }
    internal void SaveGeneral(GeneralOptions next){
        if(!Testing){
            Directory.CreateDirectory(Settings.Folder);
            File.WriteAllText(GeneralFile+".tmp",JsonSerializer.Serialize(next));
            File.Move(GeneralFile+".tmp",GeneralFile,true);
        }
        General=next;
        pausedRoute=null;
        UpdatePadRouting();
    }
    internal bool Bound(int slot)=>shell?.Bound(slot)==true;
    void RegisterShortcuts(){
        foreach(int i in Shortcut.Global)
            if(General.Bindings[i]!=default && !shell!.Assign(i,General.Bindings[i],()=>{}))
                Log.Write("快捷键不可用："+Shortcut.Labels[i]);

    }
    internal string ChangeShortcut(int slot,Shortcut key){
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
            ?"静默启动只缩进托盘，不弹出窗口；若开启每次申请管理员，开机仍需系统确认。"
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
