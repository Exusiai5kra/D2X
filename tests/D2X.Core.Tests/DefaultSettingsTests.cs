using System;
using System.IO;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace D2X;

[TestClass]
public sealed class DefaultSettingsTests
{
    [TestMethod]
    public void FirstRunUsesDirectWithoutHidingTheController(){
        var file=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json");
        var config=Settings.Load(file);
        Assert.IsFalse(File.Exists(file));
        Assert.IsTrue(config.Auto);
        Assert.AreEqual(1,config.Profiles.Count);
        var p=config.Profiles[0];
        Assert.IsTrue(p.Global && p.Mode==OutputMode.Direct && p.Guide==GuideMethod.Disabled);
        Assert.AreEqual((80,8,8,3),(p.Rumble,p.Left,p.Right,p.Trigger));
        Assert.IsFalse(p.Effective(true,false).Managed);
    }

    [TestMethod]
    public void NewBindingStartsDirectEvenWhenGlobalMapsToXbox(){
        const string path=@"C:\Games\Sample.exe";
        var config=new Settings{Auto=false};
        var global=config.Profiles[0];
        global.Mode=OutputMode.XInput;
        global.Guide=GuideMethod.Native;
        global.Rumble=42;
        var game=config.Profiles[config.Bind(path)];
        Assert.IsTrue(config.Auto && game.WhileRunning==true && game.Guide==GuideMethod.Disabled);
        Assert.AreEqual(OutputMode.Direct,game.Mode);
        Assert.AreEqual(42,game.Rumble);
        Assert.AreEqual(OutputMode.XInput,global.Mode);
        game.Mode=OutputMode.DS4;
        Assert.IsTrue(game.Effective(true,false).Managed);
        Assert.AreEqual(OutputMode.DS4,config.Profiles[config.Bind(path)].Mode);
    }

    [TestMethod]
    public void SavedModesAndLegacyXboxAreNotOverwritten(){
        var dir=Directory.CreateTempSubdirectory();
        try{
            var file=Path.Combine(dir.FullName,"profiles.json");
            File.WriteAllText(file,"{ \"Auto\":false, \"Profiles\":[{ \"Xbox\":true, \"Rumble\":31 }] }");
            var saved=Settings.Load(file);
            Assert.IsFalse(saved.Auto);
            Assert.AreEqual(OutputMode.XInput,saved.Profiles[0].Mode);
            Assert.AreEqual(31,saved.Profiles[0].Rumble);
            saved.Profiles[0].Mode=OutputMode.DS5;
            saved.Save(file);
            Assert.AreEqual(OutputMode.DS5,Settings.Load(file).Profiles[0].Mode);
        }finally{dir.Delete(true);}
    }

    [TestMethod]
    public void OnlyMissingGeneralOptionsUseNewDefaults(){
        foreach(var g in new[]{new GeneralOptions(),GeneralOptions.Parse("{}")}){
            Assert.IsTrue(g is {FloatingApps:false,PadNavigation:false,FnPanel:false,Silent:true,SteamInputGuard:true});
            Assert.IsNull(g.SteamAdded);
            Assert.IsNull(g.SteamConfig);
        }
        var old=GeneralOptions.Parse("""{"FloatingApps":true,"PadNavigation":true,"FnPanel":true,"Silent":false,"SteamInputGuard":false}""");
        var saved=GeneralOptions.Parse(JsonSerializer.Serialize(old));
        Assert.IsTrue(saved is {FloatingApps:true,PadNavigation:true,FnPanel:true,Silent:false,SteamInputGuard:false});
        Assert.IsTrue(GeneralOptions.Parse("""{"Silent":false}""") is {Silent:false,FloatingApps:false,SteamInputGuard:true});
        Assert.IsTrue(GeneralStorage.StartInTray("",new GeneralOptions().Silent,false));
        Assert.IsFalse(GeneralStorage.StartInTray("--panel=full",true,false));
    }

    [TestMethod]
    public void SteamGuardDoesNotRequireSteamOrForgetOwnedEntries(){
        var options=new GeneralOptions();
        SteamIsolation.Apply(false,options,g=>options=g);
        Assert.IsFalse(options.SteamInputGuard);
        SteamIsolation.ApplyToSteam(null,true,options,g=>options=g);
        Assert.IsTrue(options is {SteamInputGuard:true,SteamAdded:null,SteamConfig:null});
        var missing=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString());
        options=options with{SteamAdded=["54c/ce6"],SteamConfig="previous"};
        SteamIsolation.ApplyToSteam(missing,false,options,g=>options=g);
        Assert.IsTrue(options is {SteamInputGuard:false,SteamAdded:["54c/ce6"],SteamConfig:"previous"});
        Assert.IsFalse(Directory.Exists(missing));
    }

    [TestMethod]
    public void TakeoverFollowsAvailabilityOnlyWhenPreferenceIsMissing(){
        var dir=Directory.CreateTempSubdirectory();
        try{
            var file=Path.Combine(dir.FullName,"Data","takeover.enabled");
            Assert.IsFalse(Takeover.LoadPreference(file,false));
            Assert.IsTrue(Takeover.LoadPreference(file,true));
            Assert.IsFalse(File.Exists(file));
            Takeover.SavePreference(file,false);
            Assert.AreEqual("0",File.ReadAllText(file));
            Assert.IsFalse(Takeover.LoadPreference(file,true));
            Takeover.SavePreference(file,true);
            Assert.AreEqual("1",File.ReadAllText(file));
            Assert.IsTrue(Takeover.LoadPreference(file,false));
            foreach(string value in new[]{""," \r\n","1"," TrUe ","legacy"}){
                File.WriteAllText(file,value);
                Assert.IsTrue(Takeover.LoadPreference(file,false));
            }
            foreach(string value in new[]{" 0\r\n"," FaLsE "}){
                File.WriteAllText(file,value);
                Assert.IsFalse(Takeover.LoadPreference(file,true));
            }
        }finally{dir.Delete(true);}
    }
}
