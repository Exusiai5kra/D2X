using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Win32;

namespace D2X;

internal sealed record GeneralOptions
{
    public bool FloatingApps {get;init;}
    public bool Silent {get;init;}=true;
    public bool PadNavigation {get;init;}
    public bool FnPanel {get;init;}
    // Guard PS chords locally. Only an explicit confirmation may edit Steam's VDF.
    public bool SteamInputGuard {get;init;}=true;
    public bool OverclockEnabled {get;init;}
    readonly int overclockRate=1000,edgeOverclockRate=8000;
    public int OverclockRate {get=>overclockRate;init=>overclockRate=DualSenseOverclock.Normalize(value,false);}
    public int EdgeOverclockRate {get=>edgeOverclockRate;init=>edgeOverclockRate=DualSenseOverclock.Normalize(value,true);}
    internal int ClockRate(bool edge)=>edge?EdgeOverclockRate:OverclockRate;
    internal GeneralOptions WithClockRate(bool edge,int hz)=>edge?this with{EdgeOverclockRate=hz}:this with{OverclockRate=hz};
    public bool BluetoothNativePs {get;init;}=true;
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

internal static class GeneralStorage
{
    internal const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    internal const string LoginName="D2X";
    internal static string FilePath=>Path.Combine(Settings.Folder,"general.json");
    internal static string LoginCommand(string path)=>"\""+path+"\" --login";
    internal static bool StartInTray(string mode,bool silent,bool forced)=>
        forced || (mode is "" or "--login" && silent);
    internal static bool IsInstalled(string? processPath)=>ElevatedTask.ProtectedPath(processPath) || string.Equals(processPath,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","D2X","D2X.exe"),
        StringComparison.OrdinalIgnoreCase);

    internal static (GeneralOptions Options,bool StartAtLogin) Load(bool installed,string? processPath){
        var options=new GeneralOptions{PadBindings=Shortcut.Defaults()};
        try{if(File.Exists(FilePath))options=GeneralOptions.Parse(File.ReadAllText(FilePath));}
        catch(Exception ex){Log.Write("通用设置："+ex.GetType().Name);}
        bool startAtLogin=false;
        if(installed && processPath!=null){
            try{
                using var run=Registry.CurrentUser.OpenSubKey(RunKey);
                startAtLogin=string.Equals(run?.GetValue(LoginName) as string,LoginCommand(processPath),StringComparison.OrdinalIgnoreCase);
            }catch(Exception ex){Log.Write("登录启动："+ex.GetType().Name);}
        }
        return (options,startAtLogin);
    }

    internal static void Save(GeneralOptions next){
        Directory.CreateDirectory(Settings.Folder);
        File.WriteAllText(FilePath+".tmp",JsonSerializer.Serialize(next));
        File.Move(FilePath+".tmp",FilePath,true);
    }

    internal static void SetLogin(bool enable,bool installed,string? processPath){
        if(!installed || string.IsNullOrEmpty(processPath))throw new InvalidOperationException("请先安装 D2X。");
        using var run=Registry.CurrentUser.CreateSubKey(RunKey);
        string command=LoginCommand(processPath);
        if(run.GetValue(LoginName) is object existing && !string.Equals(existing as string,command,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("同名启动项指向其他程序，未更改。");
        if(enable)run.SetValue(LoginName,command,RegistryValueKind.String);
        else run.DeleteValue(LoginName,false);
    }
}
