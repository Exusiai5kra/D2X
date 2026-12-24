using System;
using System.Linq;
using System.Numerics;

namespace D2X;

internal readonly record struct Shortcut(uint Modifiers,uint Key)
{
    internal const int Count=15;
    internal const int Pause=0,Mini=1,Full=2,Live=3,Wheel=4,Resize=5,Return=6,Gear=7,Manager=8,Mapping=9,Axes=10,Theme=11,Free=12,Test=13,Listen=14;
    internal static readonly string[] Labels=["暂停 / 恢复","快捷面板","完整面板","实时按键","输出轮盘","切换面板大小","收起并返回游戏","右键选项","方案管理","按键映射","摇杆与扳机与触控板","切换主题","自由光标","轮盘试震","映射行监听"];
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
