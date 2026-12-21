using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace D2X;

[TestClass]
public sealed class OobeStateTests
{
    [TestMethod]
    public void FirstRunAndExplicitReplay(){
        string folder=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        try{
            Assert.IsTrue(OobeState.OnLaunch("",false,folder));
            Assert.IsFalse(OobeState.OnLaunch("",true,folder));
            Assert.IsFalse(OobeState.ShouldShow(false,false,true,folder));
            Assert.IsFalse(Directory.Exists(folder));
            OobeState.MarkDone(folder);
            OobeState.MarkDone(folder);
            Assert.IsTrue(File.Exists(Path.Combine(folder,"oobe.done")));
            Assert.IsFalse(OobeState.OnLaunch("",false,folder));
            Assert.IsTrue(OobeState.OnLaunch("--oobe",true,folder));
            Assert.IsTrue(OobeState.ShouldShow(true,true,true,folder));
            Assert.AreEqual(1,Directory.GetFiles(folder).Length);
        }finally{
            if(Directory.Exists(folder))Directory.Delete(folder,true);
        }
    }

    [TestMethod]
    public void BackgroundAndUpdateLaunchRemainSilent(){
        foreach(string mode in new[]{"--tray","--login","--silent","--restart-admin","--panel=quick",ElevatedTask.Mode})
            Assert.IsFalse(OobeState.OnLaunch(mode,false,Path.GetTempPath()),mode);
    }

    [TestMethod]
    public void ProbeRechecksAllFourAndIsolatesFailures(){
        int calls=0;
        var first=DriverProbe.Inspect(action=>{
            calls++;
            if(action==DriverAction.HidHide)throw new UnauthorizedAccessException();
            return action==DriverAction.HidMaestro;
        });
        Assert.AreEqual(4,calls);
        CollectionAssert.AreEqual(Enum.GetValues<DriverAction>(),first.Select(d=>d.ActionKind).ToArray());
        Assert.IsTrue(first[1].Unknown && !first[1].Installed && first[2].Installed && !first[3].Installed);
        Assert.IsTrue(DriverProbe.Inspect(_=>true).All(d=>d.Installed && !d.Unknown));
        Assert.AreEqual("https://github.com/nefarius/ViGEmBus/releases/latest",first[0].ReleasePage);
        Assert.IsNull(first[2].SetupPath);
        Assert.IsNull(first[3].ReleasePage);
        foreach(var d in first)Assert.IsFalse(d.Matches(new MemoryStream([0,1,2])));
    }

    [TestMethod]
    public void ReadOnlyDriverInventory(){
        var status=DriverProbe.Inspect();
        Assert.AreEqual(4,status.Length);
        foreach(var d in status)Console.WriteLine($"{d.Name}: installed={d.Installed}, unknown={d.Unknown}");
    }
}
