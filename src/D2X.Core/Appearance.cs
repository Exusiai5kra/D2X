using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace D2X;

internal readonly record struct BranchPosition(bool Right,double Reach,double Height);

internal sealed class Appearance
{
    internal const int FlowPaletteCount=6;
    public Dictionary<string,BranchPosition> Branches{get;set;}=new();
    public string Picture{get;set;}="";
    public int PictureMode{get;set;}
    public string Font{get;set;}="";
    public int Palette{get;set;}
    public uint Custom{get;set;}=0x6374ed;
    public bool FollowSystem{get;set;}
    public bool FlowLight{get;set;}
    public int FlowPalette{get;set;}
    public int FlowSpeed{get;set;}=1;
    public int Transparency{get;set;}=32;
    public int Frost{get;set;}=25;
    public bool AutoDim{get;set;}=true;
    public int Dim{get;set;}=42;

    public static Appearance Parse(string json){
        var a=JsonSerializer.Deserialize<Appearance>(json)??new();
        a.Branches??=new();
        a.Picture??="";a.Font??="";a.Palette=Math.Clamp(a.Palette,0,3);
        if(a.PictureMode is <0 or >5)a.PictureMode=0;
        a.Transparency=Math.Clamp(a.Transparency,0,100);
        a.Frost=Math.Clamp(a.Frost,0,100);
        if(a.FlowPalette<0 || a.FlowPalette>=FlowPaletteCount)a.FlowPalette=0;
        if(a.FlowSpeed is <0 or >2)a.FlowSpeed=1;
        a.Dim=Math.Clamp(a.Dim,0,100);
        return a;
    }
}

internal static class AppearanceStorage
{
    internal static string LookFile=>Path.Combine(Settings.Folder,"theme.json");
    internal static string ThemeFile=>Path.Combine(Settings.Folder,"appearance.txt");
    internal static string TriggerFile=>Path.Combine(Settings.Folder,"adaptive-triggers.json");

    internal static Appearance LoadLook(){
        try{if(File.Exists(LookFile))return Appearance.Parse(File.ReadAllText(LookFile));}
        catch(Exception e){Log.Write("主题："+e.Message);}
        return new();
    }

    internal static void SaveLook(Appearance look){
        Directory.CreateDirectory(Settings.Folder);
        File.WriteAllText(LookFile+".tmp",JsonSerializer.Serialize(look));
        File.Move(LookFile+".tmp",LookFile,true);
    }

    internal static bool LoadDark(bool fallback){
        try{if(File.Exists(ThemeFile))return File.ReadAllText(ThemeFile)=="dark";}
        catch(Exception e){Log.Write("明暗读取："+e.Message);}
        return fallback;
    }

    internal static void SaveDark(bool dark){
        Directory.CreateDirectory(Settings.Folder);
        File.WriteAllText(ThemeFile+".tmp",dark?"dark":"light");
        File.Move(ThemeFile+".tmp",ThemeFile,true);
    }

    internal static TriggerPair LoadTriggers(){
        try{if(File.Exists(TriggerFile))return TriggerPair.Parse(File.ReadAllText(TriggerFile));}
        catch(Exception e){Log.Write("扳机设置："+e.Message);}
        return TriggerPair.Default;
    }

    internal static void SaveTriggers(TriggerPair pair){
        if(!pair.Valid)throw new InvalidDataException("扳机设置无效");
        Directory.CreateDirectory(Settings.Folder);
        File.WriteAllText(TriggerFile+".tmp",JsonSerializer.Serialize(pair));
        File.Move(TriggerFile+".tmp",TriggerFile,true);
    }
}
