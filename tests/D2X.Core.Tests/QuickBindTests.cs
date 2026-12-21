using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace D2X;

[TestClass]
public sealed class QuickBindTests
{
    const string Game=@"D:\Games\Aurora\Game.exe";
    const string Launcher=@"D:\Games\Aurora\Launcher.exe";
    const string Other=@"E:\Games\Other.exe";

    [TestMethod]
    public void GlobalOrMissingActiveCreatesIndependentProfile(){
        var config=new Settings{Auto=false};
        Assert.AreEqual((1,false),config.QuickBind(Game,config.Profiles[0]));
        Assert.AreEqual(Game,config.Profiles[1].Exe);
        Assert.IsTrue(config.Auto);
        Assert.AreEqual((2,false),config.QuickBind(Launcher,null));
        Assert.AreEqual(Launcher,config.Profiles[2].Exe);
        Assert.IsEmpty(config.Profiles[0].AdditionalApps);
    }

    [TestMethod]
    public void MergedAppResolvesToActiveProfileAndInheritsTiming(){
        var config=new Settings{KeepRunning=true};
        var live=config.Profiles[config.Bind(Game)];
        live.WhileRunning=false;
        Assert.AreEqual((1,true),config.QuickBind(Launcher,live));
        Assert.HasCount(2,config.Profiles);
        Assert.AreEqual(Game,live.Exe);
        CollectionAssert.AreEqual(new[]{Launcher},live.AdditionalApps);
        Assert.AreSame(live,config.Resolve(Launcher,null,_=>false));
        Assert.AreSame(config.Profiles[0],config.Resolve("",live,path=>path==Launcher));
        live.WhileRunning=null;
        Assert.AreSame(live,config.Resolve("",null,path=>path==Launcher));
    }

    [TestMethod]
    public void DetachedProfileGetsPrimaryAppWithoutChangingAutoMode(){
        var config=new Settings{Auto=false};
        var detached=new Profile{Detached=true,Name="竞速"};
        config.Profiles.Add(detached);
        Assert.AreEqual((1,true),config.QuickBind(Game,detached));
        Assert.IsFalse(detached.Detached);
        Assert.AreEqual(Game,detached.Exe);
        Assert.IsEmpty(detached.AdditionalApps);
        Assert.AreEqual((1,true),config.QuickBind(Launcher,detached));
        Assert.IsFalse(config.Auto);
        Assert.HasCount(2,config.Profiles);
    }

    [TestMethod]
    public void ExistingOwnerWinsEvenIfAnotherProfileIsActive(){
        var config=new Settings();
        var live=config.Profiles[config.Bind(Game)];
        config.Bind(Other);
        config.Auto=false;
        Assert.AreEqual((2,false),config.QuickBind(Other.ToUpperInvariant(),live));
        Assert.AreEqual((1,false),config.QuickBind(Game,live));
        Assert.AreEqual((1,true),config.QuickBind(Launcher,live));
        Assert.AreEqual((1,false),config.QuickBind(Launcher.ToLowerInvariant(),config.Profiles[0]));
        CollectionAssert.AreEqual(new[]{Launcher},live.AdditionalApps);
        Assert.AreEqual(Other,config.Profiles[2].Exe);
        Assert.HasCount(3,config.Profiles);
        Assert.IsFalse(config.Auto);
    }

    [TestMethod]
    public void SnapshotReplacementMatchesLayoutButRemovedProfileDoesNot(){
        var config=new Settings();
        var prior=config.Profiles[config.Bind(Game)];
        config.Profiles[1]=prior.Copy();
        Assert.AreEqual((1,true),config.QuickBind(Launcher,prior));
        Assert.IsTrue(config.Profiles[1].Includes(Launcher));
        Assert.IsEmpty(prior.AdditionalApps);
        config.Profiles.RemoveAt(1);
        Assert.AreEqual((1,false),config.QuickBind(Other,prior));
        Assert.AreEqual(Other,config.Profiles[1].Exe);
    }

    [TestMethod]
    public void InvalidPathCannotModifyBindings(){
        var config=new Settings();
        var live=config.Profiles[config.Bind(Game)];
        Assert.ThrowsExactly<InvalidDataException>(()=>config.QuickBind("relative.exe",live));
        Assert.ThrowsExactly<InvalidDataException>(()=>config.QuickBind(@"D:\Games\data.txt",null));
        Assert.IsEmpty(live.AdditionalApps);
        Assert.HasCount(2,config.Profiles);
    }
}
