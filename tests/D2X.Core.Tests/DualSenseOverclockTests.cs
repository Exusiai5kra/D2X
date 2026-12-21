using System;
using System.IO;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static D2X.OverclockWheelOutcome;

namespace D2X;

[TestClass]
public sealed class DualSenseOverclockTests
{
    [TestMethod]
    [DataRow(120,false,(int)Enable)]
    [DataRow(-120,true,(int)Disable)]
    [DataRow(120,true,(int)Tick)]
    [DataRow(-120,false,(int)Tick)]
    public void ThirdEventOnly(int delta,bool active,int expected){
        var wheel=new OverclockWheelGesture();
        Assert.AreEqual(Tick,wheel.Feed(delta,active,100));
        Assert.AreEqual(None,wheel.Feed(0,active,1100));
        Assert.AreEqual(Tick,wheel.Feed(delta,active,1300));
        Assert.AreEqual((OverclockWheelOutcome)expected,wheel.Feed(delta,active,2500));
        Assert.AreEqual(Tick,wheel.Feed(delta,active,2501));
    }

    [TestMethod]
    public void ResetReverseAndTimeout(){
        var wheel=new OverclockWheelGesture();
        long t=0;
        foreach(int delta in new[]{120,120,-120,120,120})Assert.AreEqual(Tick,wheel.Feed(delta,false,++t));
        t+=1201;
        Assert.AreEqual(Tick,wheel.Feed(1,false,t));
        Assert.AreEqual(Tick,wheel.Feed(1,false,t));
        wheel.Reset();
        Assert.AreEqual(Tick,wheel.Feed(1,false,t));
        Assert.AreEqual(Tick,wheel.Feed(1,false,t));
        Assert.AreEqual(Enable,wheel.Feed(1,false,t));
    }

    [TestMethod]
    public void NoAllocations(){
        var wheel=new OverclockWheelGesture();
        int changes=0;
        long start=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<30000;i++)if(wheel.Feed(120,false,i)==Enable)changes++;
        long bytes=GC.GetAllocatedBytesForCurrentThread()-start;
        Assert.AreEqual(10000,changes);
        Assert.AreEqual(0L,bytes);
    }

    [TestMethod]
    public void HighSpeedIntervalsAndJson(){
        foreach(var (hz,interval) in new[]{(500,5),(1000,4),(2000,3),(8000,1)}){
            Assert.AreEqual(interval,DualSenseOverclock.Interval(hz));
            Assert.AreEqual(hz,DualSenseOverclock.Rate(interval));
            var saved=new GeneralOptions{OverclockRate=hz,OverclockEnabled=true};
            var loaded=GeneralOptions.Parse(JsonSerializer.Serialize(saved));
            Assert.IsTrue(loaded.OverclockEnabled);
            Assert.AreEqual(hz,loaded.OverclockRate);
        }
        Assert.AreEqual(0,DualSenseOverclock.Rate(2));
        Assert.AreEqual(1000,GeneralOptions.Parse("{}").OverclockRate);
        Assert.IsFalse(GeneralOptions.Parse("{}").OverclockEnabled);
        foreach(int invalid in new[]{-1,0,125,999,4000,8001}){
            var parsed=GeneralOptions.Parse("{\"Silent\":true,\"OverclockRate\":"+invalid+"}");
            Assert.IsTrue(parsed.Silent);
            Assert.AreEqual(1000,parsed.OverclockRate);
            Assert.AreEqual(4,DualSenseOverclock.Interval(invalid));
        }
    }

    [TestMethod]
    public void DeviceAndDriverScope(){
        Assert.IsTrue(DualSenseOverclock.SonyUsb(@"USB\VID_054C&PID_0CE6\1"));
        Assert.IsTrue(DualSenseOverclock.SonyUsb(@"usb\vid_054c&pid_0df2\2"));
        foreach(string bad in new[]{@"BTHENUM\VID_054C&PID_0CE6\1",@"USB\VID_054C&PID_0CE6&MI_03\1",
            @"HID\VID_054C&PID_0DF2\1",@"USB\VID_054C&PID_0CE60\1",@"USB\VID_054C&PID_05C4\1"})
            Assert.IsFalse(DualSenseOverclock.SonyUsb(bad));
        Assert.IsFalse(HidUsbFilter.Supported(new byte[40672]));
    }

    sealed class Device : DualSenseOverclock.IDevice
    {
        public string[] Lower {get;set;}=["HidHide","ThirdParty"];
        public int? PollInterval {get;set;}
        public int Restarts;
        public bool Veto,FailVerify;
        public void Restart(){
            if(++Restarts==1 && Veto)throw new IOException("veto");
        }
        public bool Verified(bool enable,int? interval)=>!(Restarts==1 && FailVerify) && PollInterval==interval &&
            Array.Exists(Lower,DualSenseOverclock.IsFilter)==enable;
    }

    [TestMethod]
    public void KeepsOtherFiltersAndNeverDuplicates(){
        var device=new Device();
        DualSenseOverclock.Configure(device,true,8000);
        Assert.AreEqual(1,device.PollInterval);
        CollectionAssert.AreEqual(new[]{"HidHide","ThirdParty","hidusbf"},device.Lower);
        device.Lower[2]="HIDUSBF";
        DualSenseOverclock.Configure(device,true,500);
        Assert.AreEqual(5,device.PollInterval);
        Assert.AreEqual(3,device.Lower.Length);
        DualSenseOverclock.Configure(device,false,1000);
        Assert.IsNull(device.PollInterval);
        CollectionAssert.AreEqual(new[]{"HidHide","ThirdParty"},device.Lower);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void FailureRestoresBothProperties(bool veto){
        var device=new Device{Veto=veto,FailVerify=!veto,PollInterval=2};
        try{DualSenseOverclock.Configure(device,true,2000);Assert.Fail("unexpected success");}
        catch(IOException e){StringAssert.Contains(e.Message,"已恢复");}
        Assert.AreEqual(2,device.Restarts);
        Assert.AreEqual(2,device.PollInterval);
        CollectionAssert.AreEqual(new[]{"HidHide","ThirdParty"},device.Lower);
    }

    [TestMethod]
    public void ReadOnlyProbe(){
        if(!OperatingSystem.IsWindows())return;
        var result=DualSenseOverclock.Probe();
        Console.WriteLine(result.Message);
        Assert.IsTrue(result.Success,result.Message);
        Assert.IsFalse(result.Changed);
        Assert.IsFalse(result.BluetoothOnly && result.Active);
    }
}
