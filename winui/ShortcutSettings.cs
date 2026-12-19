using System;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;

namespace D2X;

internal static class PadShortcuts
{
    internal const int Command=100;
    internal static bool Valid(int[] binding){
        for(int i=0;i<binding.Length;i++)if(Error(binding,i)!="")return false;
        return true;
    }
    internal static string Error(int[] binding,int slot){
        int mask=binding[slot];
        if(mask==0)return "";
        int count=BitOperations.PopCount((uint)mask);
        if((mask>>19)!=0 || count>2 && !(slot==Shortcut.Wheel && mask==WheelGesture.Mask(WheelShortcut.ShouldersOptions)))
            return "请选择一个或两个手柄按键。";
        if(count==1 && Shortcut.IsGlobal(slot) && (mask&0xc00)!=0)return "L1 / R1 用于切换映射或切页，请搭配另一个键使用。";
        if(count==1 && (mask&0xf6)!=0)return "确认、返回和方向键请搭配另一个键使用。";
        for(int i=0;i<binding.Length;i++){
            if(slot==i || binding[i]==0 || i==Shortcut.Test || slot==Shortcut.Test)continue;
            int common=mask&binding[i];
            if(common!=mask && common!=binding[i])continue;
            // A tap can start listening on the same key held for free movement.
            if((slot==Shortcut.Free && i==Shortcut.Listen || slot==Shortcut.Listen && i==Shortcut.Free) && mask==binding[i])continue;
            if(mask!=binding[i] && (Shortcut.Local(slot) && count==1 || Shortcut.Local(i) && BitOperations.IsPow2((uint)binding[i])))continue;
            return "与「"+Shortcut.Labels[i]+"」冲突，请换一组按键。";
        }
        return "";
    }
    internal static object[] Parts(int mask){
        var parts=new System.Collections.Generic.List<object>();
        foreach(int i in new[]{16,17,18,12,13,10,11,14,15,3,0,1,2,4,5,6,7,8,9}){
            if((mask&(1<<i))==0)continue;
            if(parts.Count!=0)parts.Add("+");
            parts.Add(i);
        }
        if(parts.Count==0)parts.Add("未设置");
        return parts.ToArray();
    }
}

public partial class App
{
    PadRoute? pausedRoute;
    internal string ChangePadShortcut(int slot,int mask){
        if(!Shortcut.IsGlobal(slot))return "此操作不支持全局快捷键。";
        int[] keys=(int[])General.Buttons.Clone();
        keys[slot]=mask;
        string error=PadShortcuts.Error(keys,slot);
        if(error!="")return error;
        try{SaveGeneral(General with{PadBindings=keys});}
        catch(Exception){return "保存失败，原快捷键未更改。";}
        return "";
    }
    internal void RunShortcut(int slot,bool pad){
        if(Busy || quitting || Expanding || StagingPanel || full.TestingAxes || full.TestingKeys ||
            CurrentPanel.Map?.Listening==true || engine?.GameBarFocused==true)return;
        if(!Shortcut.IsGlobal(slot) && !(pad && Shortcut.Local(slot)))return;
        if(WheelOpen){
            if(slot==Shortcut.Test)WheelCommand(WheelGesture.Test);
            if(slot==Shortcut.Wheel)CloseWheel();
            return;
        }
        switch(slot){
            case Shortcut.Pause:TogglePause();break;
            case Shortcut.Mini:
                if(FullVisible)_=CollapseFull(pad);
                else if(pad)ToggleFnPanel();
                else if(QuickVisible)HideQuick();else ShowQuick();
                break;
            case Shortcut.Full:
                if(QuickVisible)_=ExpandQuick(Dashboard.OverviewPage,pad);
                else if(pad)ShowWithPad(full);else ShowFull();
                break;
            case Shortcut.Wheel:OpenWheel();break;
            case Shortcut.Resize:
                if(FullVisible)_=CollapseFull(pad);
                else if(QuickVisible)_=ExpandQuick(Dashboard.OverviewPage,pad);
                break;
            case Shortcut.Return:if(FullVisible)ReturnToGame();break;
            case Shortcut.Gear:if(panelWindow.AppWindow.IsVisible)CurrentPanel.PadPress(3);break;
            case Shortcut.Free:if(panelWindow.AppWindow.IsVisible)CurrentPanel.ToggleFree();break;
            case Shortcut.Listen:if(panelWindow.AppWindow.IsVisible)CurrentPanel.PadPress(0);break;
        }
    }
}

public sealed partial class Dashboard
{
    internal void ToggleFree(){
        if(freeCursor)CancelFreeCursor();
        else SquareCursor(true,Environment.TickCount64);
    }
    internal Button[] PadButtons=new Button[Shortcut.Count];
    internal CommandDialog? ShortcutEditor;
    void BuildShortcuts(){
        var heading=Row(Page,"操作",146,new TextBlock{Text="键盘",HorizontalAlignment=HorizontalAlignment.Center,Opacity=.75});
        heading.ColumnDefinitions.Add(new());
        var caption=new TextBlock{Text="手柄",HorizontalAlignment=HorizontalAlignment.Center,Opacity=.75};
        Grid.SetColumn(caption,2);heading.Children.Add(caption);
        foreach(int i in Shortcut.Global){
            int slot=i;
            var keyboard=BindingButtons[i]=ControlMetrics.Command("");
            var pad=PadButtons[i]=ControlMetrics.Command("");
            keyboard.HorizontalAlignment=pad.HorizontalAlignment=HorizontalAlignment.Stretch;
            string title=Shortcut.Labels[i];
            var row=Row(Page,title,146,keyboard);
            row.ColumnDefinitions.Add(new());
            Grid.SetColumn(pad,2);row.Children.Add(pad);
            void Refresh(){
                var key=app.General.Bindings[slot];
                keyboard.Content=key.ToString()+(key!=default && !app.Bound(slot)?"（占用）":"");
                Describe(keyboard,title+" · 键盘 "+keyboard.Content);
                var parts=PadShortcuts.Parts(app.General.Buttons[slot]);
                pad.Content=KeyLine.Hint(parts);
                Describe(pad,title+" · 手柄 "+string.Join(" ",parts.Select(x=>x is int k?Profile.Sources[k]:x.ToString())));
            }
            Refresh();
            keyboard.Click+=async (_,_)=>await Guard(async ()=>{await EditShortcut(slot);Refresh();});
            pad.Click+=async (_,_)=>await Guard(async ()=>{await ShowShortcut(PadShortcutDialog(slot),pad);Refresh();});
        }
    }
    internal CommandDialog PadShortcutDialog(int slot)=>ListenShortcut(slot,true);
    internal sealed partial class ChordDialog : CommandDialog
    {
        internal Action<int>? ReceivePad;
        internal Action<Shortcut>? ReceiveKeyboard;
        internal bool Recording;
    }
    ChordDialog ListenShortcut(int slot,bool pad){
        int mask=app.General.Buttons[slot];
        var key=app.General.Bindings[slot];
        var listen=ControlMetrics.Command("监听按键");
        listen.HorizontalAlignment=HorizontalAlignment.Stretch;
        var message=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=13,Opacity=.8};
        var value=new TextBlock{HorizontalAlignment=HorizontalAlignment.Center,FontSize=17,
            FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,Margin=new(0,6,0,4)};
        var dialog=new ChordDialog{FontFamily=FontFamily,RequestedTheme=RequestedTheme,
            Title=Shortcut.Labels[slot]+(pad?" · 手柄":" · 键盘"),PrimaryButtonText="保存",SecondaryButtonText="清除",CloseButtonText="取消",
            IsSecondaryButtonEnabled=pad?mask!=0:key!=default,Content=new StackPanel{Spacing=10,Children={value,listen,message}}};
        int held=0;
        void Refresh(bool recording,string error=""){
            dialog.Recording=recording;
            listen.Content=recording?"正在监听…":"重新监听";
            value.Text=pad?string.Join(" ",PadShortcuts.Parts(mask).Select(x=>x is int i?Profile.Sources[i]:x.ToString())):key.ToString();
            message.Text=error!=""?error:recording?(pad?"按下手柄按键或组合键，松开后确认。":"按下 Ctrl、Alt 或 Shift 与字母、数字或 F1–F12 的组合。"):
                "按「保存」应用，或重新监听。";
            dialog.IsPrimaryButtonEnabled=!recording && error=="" && (pad?mask!=0:key!=default);
            if(dialog==ShortcutEditor)app.UpdatePadRouting();
        }
        void Start(){
            held=0;Refresh(true);
            listen.Focus(FocusState.Programmatic);
        }
        listen.Click+=(_,_)=>Start();
        if(pad)dialog.ReceivePad=bits=>{
            if(!dialog.Recording)return;
            if(bits!=0){
                if(held==0 || BitOperations.PopCount((uint)bits)>=BitOperations.PopCount((uint)held))held=bits;
                mask=held;Refresh(true);return;
            }
            if(held==0)return;
            mask=held;held=0;
            if(mask==4){dialog.Hide();return;}
            var bindings=(int[])app.General.Buttons.Clone();bindings[slot]=mask;
            var error=PadShortcuts.Error(bindings,slot);
            Refresh(error!="",error);
            if(error=="")dialog.Command("PrimaryButton").Focus(FocusState.Programmatic);
        };
        else{
            dialog.ReceiveKeyboard=combination=>{
                if(!dialog.Recording)return;
                if(!combination.Valid || combination==default){Refresh(true,"请使用有效组合键，避免占用普通输入或关闭窗口。");return;}
                key=combination;
                Refresh(false);
                dialog.Command("PrimaryButton").Focus(FocusState.Programmatic);
            };
            dialog.PreviewKeyDown+=(_,e)=>{
                if(!dialog.Recording || e.Key is Windows.System.VirtualKey.Tab or Windows.System.VirtualKey.Escape)return;
                uint code=(uint)e.OriginalKey;
                if(code is 16 or 17 or 18 or >=160 and <=165 || e.Key is Windows.System.VirtualKey.Enter or Windows.System.VirtualKey.Space)return;
                e.Handled=true;
                static bool Down(Windows.System.VirtualKey k)=>
                    (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(k)&Windows.UI.Core.CoreVirtualKeyStates.Down)!=0;
                uint mods=(Down(Windows.System.VirtualKey.Control)?2u:0)|(Down(Windows.System.VirtualKey.Menu)?1u:0)|(Down(Windows.System.VirtualKey.Shift)?4u:0);
                if(Down(Windows.System.VirtualKey.LeftWindows) || Down(Windows.System.VirtualKey.RightWindows))return;
                dialog.ReceiveKeyboard(new(mods,code));
            };
        }
        dialog.Opened+=(_,_)=>Start();
        dialog.Closing+=(_,_)=>dialog.Recording=false;
        void Save(bool clear,CommandDialog.ClickArgs args){
            var error=pad?app.ChangePadShortcut(slot,clear?0:mask):app.ChangeShortcut(slot,clear?default:key);
            if(error!=""){args.Cancel=true;Refresh(false,error);}
        }
        dialog.PrimaryButtonClick+=(_,e)=>Save(false,e);
        dialog.SecondaryButtonClick+=(_,e)=>Save(true,e);
        return dialog;
    }
    async Task<ContentDialogResult> ShowShortcut(CommandDialog dialog,Control? origin=null){
        var source=origin??FocusManager.GetFocusedElement(XamlRoot) as Control;
        ShortcutEditor=dialog;
        app.UpdatePadRouting();
        try{return await ExpandCommand(dialog,source);}
        finally{
            ShortcutEditor=null;app.UpdatePadRouting();
            if(source?.IsLoaded==true && UsingPad)FocusItem(source);
        }
    }
    void ShortcutPress(CommandDialog dialog,int key){
        var combos=PadControls((DependencyObject)dialog.Content).OfType<ComboBox>().ToArray();
        if(combos.FirstOrDefault(c=>c.IsDropDownOpen) is {} open){BrowseOptions(open,key);return;}
        if(key==2){dialog.Hide();return;}
        var focused=FocusManager.GetFocusedElement(XamlRoot) as Control;
        if(key==1 && focused is ComboBox or Button or Microsoft.UI.Xaml.Controls.Primitives.ToggleButton){Activate(focused);return;}
        if(key is >=4 and <=7){
            FocusManager.TryMoveFocus(key switch{4=>FocusNavigationDirection.Up,5=>FocusNavigationDirection.Down,
                6=>FocusNavigationDirection.Left,_=>FocusNavigationDirection.Right},new FindNextElementOptions{SearchRoot=dialog});
        }
    }
}
