using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Win32;

namespace ControllerHelper;

internal readonly record struct Shortcut(uint Modifiers,uint Key)
{
    internal const int Count=4;
    internal static readonly string[] Labels=["暂停 / 恢复","快捷面板","完整面板","操作日志"];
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
    public bool Silent {get;init;}
    public bool PadNavigation {get;init;}=true;
    public bool FnPanel {get;init;}=true;
    public int QuickModifier {get;init;}=-1;
    public int QuickButton {get;init;}=8;
    internal int QuickMask=>PadInput.QuickBits(QuickModifier,QuickButton,Wheel);
    public WheelShortcut Wheel {get;init;}=WheelShortcut.PsOptions;
    public Shortcut[] Bindings {get;init;}=[new(3,123),default,default,default];
    internal static GeneralOptions Parse(string json){
        var prefs=JsonSerializer.Deserialize<GeneralOptions>(json)??throw new InvalidDataException();
        if(!Enum.IsDefined(prefs.Wheel) || prefs.Bindings is not {Length:Shortcut.Count} || prefs.Bindings.Any(k=>!k.Valid) ||
            prefs.Bindings.Where(k=>k!=default).GroupBy(k=>k).Any(group=>group.Count()>1))
            throw new InvalidDataException();
        // Invalid or conflicting combinations should not discard other preferences.
        if(prefs.QuickButton is <0 or >18 || prefs.QuickModifier!=-1 && prefs.QuickMask==0)
            prefs=prefs with{QuickModifier=-1,QuickButton=8};
        return prefs;
    }
}

public partial class App
{
    internal GeneralOptions General {get;private set;}=new();
    internal bool StartAtLogin {get;private set;}
    internal bool LoginAvailable=>Installed || Testing;
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string LoginName="ControllerHelper";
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
            if(!Installed)throw new InvalidOperationException("请先安装 ControllerHelper。");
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
        UpdatePadRouting();
    }
    internal bool Bound(int slot)=>shell?.Bound(slot)==true;
    void RegisterShortcuts(){
        for(int i=0;i<Shortcut.Count;i++)
            if(General.Bindings[i]!=default && !shell!.Assign(i,General.Bindings[i],()=>{}))
                Log.Write("快捷键不可用："+Shortcut.Labels[i]);
        RefreshShortcutHint();
    }
    void RefreshShortcutHint(){
        string hint="暂停或恢复所有方案";
        if(Bound(0))hint+=" · "+General.Bindings[0];
        else if(General.Bindings[0]!=default)hint+=" · 快捷键已被占用";
        foreach(var panel in new[]{full,compact})ToolTipService.SetToolTip(panel.Pause,hint);
    }
    internal string ChangeShortcut(int slot,Shortcut key){
        if(!key.Valid)return "请选择其他组合，避免影响正常输入或关闭窗口。";
        var bindings=(Shortcut[])General.Bindings.Clone();
        if(key==bindings[slot] && (key==default || Bound(slot)))return "";
        int duplicate=Array.IndexOf(bindings,key);
        if(key!=default && duplicate>=0 && duplicate!=slot)return "该组合已用于「"+Shortcut.Labels[duplicate]+"」。";
        bindings[slot]=key;
        try{
            if(!shell!.Assign(slot,key,()=>SaveGeneral(General with {Bindings=bindings})))
                return "该快捷键已被占用或由系统保留，请换一组。";
        }catch(Exception){return "保存失败，原快捷键未更改。";}
        RefreshShortcutHint();
        return "";
    }
}

public sealed partial class Dashboard
{
    internal ToggleSwitch? LoginToggle,SilentToggle,AdminToggle;
    internal Button[] BindingButtons=new Button[Shortcut.Count];
    ToggleSwitch GeneralSwitch(string label,bool enabled,Action<bool> apply,Panel? host=null,int labelWidth=180){
        var toggle=new ToggleSwitch{IsOn=enabled,OnContent="",OffContent="",MinWidth=0,Width=40,HorizontalAlignment=HorizontalAlignment.Right};
        Describe(toggle,label);
        Row(host??Page,label,labelWidth,toggle);
        bool rollback=false;
        toggle.Toggled+=(_,_)=>{
            if(rollback)return;
            try{apply(toggle.IsOn);}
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
        Hint(Page,"静默启动时只显示托盘图标。管理员权限仍需 Windows 确认。");
        Header(Page,"手柄操作");
        GeneralSwitch("手柄操作面板",app.General.PadNavigation,v=>app.SaveGeneral(app.General with{PadNavigation=v}));
        GeneralSwitch("用 Fn 呼出快捷面板",app.General.FnPanel,v=>app.SaveGeneral(app.General with{FnPanel=v}));
        Hint(Page,"已改键的 Fn 保留原功能。暂停后手柄操作不可用。");
        int[] modifiers=[-1,16,17,18,12,13];
        PageComboBox ButtonChoice(string label,int[] indices,int selected){
            var choice=new PageComboBox{MinWidth=170};
            foreach(int i in indices){
                if(i<0){choice.Items.Add("关闭");continue;}
                string name=Profile.Sources[i];
                string caption=i switch{8=>"创建",9=>"选项",16=>"PS",17=>"触控板",_=>i<8?name[2..]:name};
                var line=KeyLine.Hint(i,caption);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(line,caption);
                choice.Items.Add(line);
            }
            choice.SelectedIndex=Array.IndexOf(indices,selected);
            Describe(choice,label);Row(Page,label,180,choice);
            return choice;
        }
        var modifier=ButtonChoice("快捷面板 · 按住",modifiers,app.General.QuickModifier);
        var buttonKey=ButtonChoice("快捷面板 · 再按",Enumerable.Range(0,19).ToArray(),app.General.QuickButton);
        const string quickHelp="同时按住两键可打开或收起快捷面板。直连时游戏也可能收到按键。";
        var notice=new TextBlock{Text=quickHelp,Opacity=.78,TextWrapping=TextWrapping.Wrap,FontSize=13};
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetLiveSetting(notice,Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        Page.Children.Add(notice);
        var wheel=new PageComboBox{MinWidth=170};
        foreach(var shortcut in Enum.GetValues<WheelShortcut>()){
            var line=new KeyLine();
            line.Wheel(shortcut);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(line,WheelGesture.Labels[(int)shortcut]);
            wheel.Items.Add(line);
        }
        wheel.SelectedIndex=(int)app.General.Wheel;
        Describe(wheel,"呼出输出轮盘");
        bool reverting=false;
        void SaveGesture(object sender,SelectionChangedEventArgs args){
            if(reverting || modifier.SelectedIndex<0 || buttonKey.SelectedIndex<0 || wheel.SelectedIndex<0)return;
            var current=app.General;
            var next=current with{QuickModifier=modifiers[modifier.SelectedIndex],QuickButton=buttonKey.SelectedIndex,
                Wheel=(WheelShortcut)wheel.SelectedIndex};
            if(next==current)return;
            if(next.QuickModifier==next.QuickButton)notice.Text="请选择两个不同的手柄按键。";
            else if(next.QuickModifier>=0 && next.QuickMask==0)notice.Text="与输出轮盘快捷键冲突，请更换按键。";
            else try{
                app.SaveGeneral(next);notice.Text=quickHelp;return;
            }catch(Exception){notice.Text="保存失败，已保留原来的快捷键。";}
            reverting=true;
            modifier.SelectedIndex=Array.IndexOf(modifiers,current.QuickModifier);
            buttonKey.SelectedIndex=current.QuickButton;
            wheel.SelectedIndex=(int)current.Wheel;
            reverting=false;
        }
        modifier.SelectionChanged+=SaveGesture;
        buttonKey.SelectionChanged+=SaveGesture;
        wheel.SelectionChanged+=SaveGesture;
        Row(Page,"呼出输出轮盘",180,wheel);
        Hint(Page,"按住组合键后松开，用左摇杆选择。直连时游戏仍可读取实体手柄。");
        ButtonRow(Page,"操作引导与用户协议",app.ReviewGuide);
        Header(Page,"全局快捷键");
        for(int i=0;i<Shortcut.Count;i++){
            int slot=i;
            var button=BindingButtons[i]=new Button{MinWidth=164,Height=32,Padding=new(8,0,8,0),
                HorizontalAlignment=HorizontalAlignment.Right,VerticalContentAlignment=VerticalAlignment.Center};
            void Refresh(){
                var key=app.General.Bindings[slot];
                string name=key.ToString()+(key!=default && !app.Bound(slot)?"（占用）":"");
                button.Content=name;
                Describe(button,Shortcut.Labels[slot]+" · "+name);
            }
            Refresh();
            button.Click+=async (_,_)=>await Guard(async ()=>{
                await EditShortcut(slot);
                Refresh();
            });
            Row(Page,Shortcut.Labels[i],122,button);
        }
        PermissionPage();
    }
    internal ContentDialog ShortcutDialog(int slot){
        var current=app.General.Bindings[slot];
        var masks=new PageComboBox{ItemsSource=Shortcut.Masks.Select(Shortcut.ModifierName).ToArray(),
            SelectedIndex=Math.Max(0,Array.IndexOf(Shortcut.Masks,current.Modifiers)),Width=180};
        var keys=new PageComboBox{ItemsSource=Shortcut.Keys.Select(Shortcut.KeyName).ToArray(),
            SelectedIndex=Array.IndexOf(Shortcut.Keys,current.Key),PlaceholderText="选择按键",Width=112};
        Describe(masks,"修饰键");Describe(keys,"按键");
        var message=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=13};
        var dialog=new ContentDialog{FontFamily=FontFamily,XamlRoot=XamlRoot,RequestedTheme=RequestedTheme,Title=Shortcut.Labels[slot],
            PrimaryButtonText="保存",SecondaryButtonText="清除",CloseButtonText="取消",IsSecondaryButtonEnabled=current!=default,
            Content=new StackPanel{Spacing=12,Children={
                new StackPanel{Orientation=Orientation.Horizontal,Spacing=10,Children={masks,keys}},message
            }}};
        InterfaceFont.Dialog(dialog);
        dialog.IsPrimaryButtonEnabled=keys.SelectedIndex>=0;
        keys.SelectionChanged+=(_,_)=>dialog.IsPrimaryButtonEnabled=keys.SelectedIndex>=0;
        dialog.PrimaryButtonClick+=(_,e)=>{
            message.Text=app.ChangeShortcut(slot,new(Shortcut.Masks[masks.SelectedIndex],Shortcut.Keys[keys.SelectedIndex]));
            e.Cancel=message.Text!="";
        };
        dialog.SecondaryButtonClick+=(_,e)=>{
            message.Text=app.ChangeShortcut(slot,default);
            e.Cancel=message.Text!="";
        };
        return dialog;
    }
    async System.Threading.Tasks.Task EditShortcut(int slot){
        await ShortcutDialog(slot).ShowAsync();
    }
}
