using System;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace D2X;

[TestClass]
public sealed class OrbAndTrayTests
{
    [TestMethod]
    public void OrbWrapsOnlyThroughMappings(){
        OutputMode[] expected=[OutputMode.XInput,OutputMode.DS4,OutputMode.DS5,OutputMode.DSE,OutputMode.Keyboard];
        CollectionAssert.AreEqual(expected,ProtocolColors.OrbScrollModes);
        for(int i=0;i<5;i++)for(int step=-21;step<=21;step++)
            Assert.AreEqual(expected[(i+step+25)%5],ProtocolColors.Scroll(expected[i],step,true));
        Assert.AreEqual(OutputMode.Direct,ProtocolColors.Scroll(OutputMode.Direct,1,true));
    }

    [TestMethod]
    public void TrayAndShouldersRetainDirect(){
        Assert.AreEqual(6,ProtocolColors.OverviewModes.Length);
        Assert.AreEqual(OutputMode.Direct,ProtocolColors.Scroll(OutputMode.XInput,-1,false));
        Assert.AreEqual(OutputMode.Direct,ProtocolColors.Scroll(OutputMode.Keyboard,1,false));
        Assert.AreEqual(OutputMode.Keyboard,ProtocolColors.Scroll(OutputMode.Direct,-1,false));
    }

    [TestMethod]
    public void InputFamilyAndDirectRingShareBrandColor(){
        foreach(var (model,expected) in new (string,uint)[]{
            ("DualSense Edge",0x9750ED),("DualSense",0x2882ED),("DualShock 4",0xF47F82),
            ("DS4",0xF47F82),("Xbox Series",0x16AF57),("Switch",0xE03A4A),
            ("Pro Controller",0xE03A4A),("Joy-Con (L)",0xE03A4A),("Generic",0x7E8A9A)}){
            var color=ProtocolColors.InputColor(model);
            Assert.AreEqual(0xFF000000u|expected,color.ToArgb(),model);
            Assert.AreEqual(color,ProtocolColors.Tone(OutputMode.Direct,model));
            Assert.AreEqual(0xFF8390A0u,ProtocolColors.InputColor(model,paused:true).ToArgb());
            Assert.AreEqual(0xFF8390A0u,ProtocolColors.InputColor(model,waiting:true).ToArgb());
        }
    }

    [TestMethod]
    public void MenuCoordinatesRoundTripAcrossLaunchAndIpc(){
        var req=new TrayMenuRequest(-41000,72000,9876543210);
        Assert.IsTrue(TrayMenuRequest.TryParse(req.Arguments.Split(' '),out var parsed));
        Assert.AreEqual(req,parsed);
        var result=new TrayMenuResult(req,true);
        var payload=JsonSerializer.SerializeToUtf8Bytes(result,IpcProtocol.Json);
        Assert.AreEqual(result,JsonSerializer.Deserialize<TrayMenuResult>(payload,IpcProtocol.Json));
        Assert.IsFalse(TrayMenuRequest.TryParse(["--panel=tray-menu","--x=bad","--y=2"],out _));
        Assert.IsFalse(TrayMenuRequest.TryParse(["--panel=full","--x=3","--y=2"],out _));
    }
}
