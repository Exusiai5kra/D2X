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
    [DataRow(false,500,2)]
    [DataRow(false,1000,1)]
    [DataRow(true,2000,3)]
    [DataRow(true,4000,2)]
    [DataRow(true,8000,1)]
    public void IntervalsFollowBusSpeed(bool edge,int hz,int interval){
        Assert.AreEqual(hz,DualSenseOverclock.Normalize(hz,edge));
        Assert.AreEqual(interval,DualSenseOverclock.Interval(hz,edge));
        Assert.AreEqual(hz,DualSenseOverclock.Rate(interval,edge));
        var device=new Device{IsEdge=edge};
        DualSenseOverclock.Configure(device,true,hz);
        Assert.AreEqual(interval,device.PollInterval);
        Assert.AreEqual(1,device.Restarts);
        DualSenseOverclock.Configure(device,false,hz);
        Assert.IsNull(device.PollInterval);
        CollectionAssert.AreEqual(new[]{"HidHide","ThirdParty"},device.Lower);
    }

    [TestMethod]
    public void NativeIntervalsAreNotPresets(){
        CollectionAssert.AreEqual(new[]{500,1000},DualSenseOverclock.SupportedRates(false).ToArray());
        CollectionAssert.AreEqual(new[]{2000,4000,8000},DualSenseOverclock.SupportedRates(true).ToArray());
        Assert.AreEqual(250,DualSenseOverclock.Rate(4,false));
        Assert.AreEqual(1000,DualSenseOverclock.Rate(4,true));
        Assert.AreEqual(0,DualSenseOverclock.Rate(3,false));
        foreach(int interval in new[]{-1,0,5,17}){
            Assert.AreEqual(0,DualSenseOverclock.Rate(interval,false));
            Assert.AreEqual(0,DualSenseOverclock.Rate(interval,true));
        }
    }

    [TestMethod]
    public void IndependentTargetsAndLegacyJson(){
        var old=GeneralOptions.Parse("""{"Silent":false,"OverclockRate":500}""");
        Assert.IsFalse(old.Silent || old.OverclockEnabled);
        Assert.AreEqual(500,old.OverclockRate);
        Assert.AreEqual(8000,old.EdgeOverclockRate);
        foreach(int standard in new[]{500,1000})
        foreach(int edge in new[]{2000,4000,8000}){
            var saved=old.WithClockRate(true,edge).WithClockRate(false,standard) with{OverclockEnabled=true};
            var loaded=GeneralOptions.Parse(JsonSerializer.Serialize(saved));
            Assert.IsTrue(loaded.OverclockEnabled);
            Assert.AreEqual(standard,loaded.ClockRate(false));
            Assert.AreEqual(edge,loaded.ClockRate(true));
        }
        foreach(bool edge in new[]{false,true}){
            int fallback=edge?8000:1000;
            foreach(int invalid in new[]{-1,0,125,250,999,8001,edge?1000:2000,edge?500:4000,edge?250:8000}){
                Assert.AreEqual(fallback,DualSenseOverclock.Normalize(invalid,edge));
                Assert.AreEqual(1,DualSenseOverclock.Interval(invalid,edge));
                var parsed=GeneralOptions.Parse(JsonSerializer.Serialize(new{OverclockRate=invalid,EdgeOverclockRate=invalid,Silent=false}));
                Assert.IsFalse(parsed.Silent);
                Assert.AreEqual(fallback,parsed.ClockRate(edge));
            }
        }
    }

    [TestMethod]
    public void DeviceAndDriverScope(){
        Assert.IsTrue(DualSenseOverclock.SonyUsb(@"USB\VID_054C&PID_0CE6\1"));
        Assert.IsTrue(DualSenseOverclock.SonyUsb(@"usb\vid_054c&pid_0df2\2"));
        Assert.IsTrue(DualSenseOverclock.IsEdge(@"usb\vid_054c&pid_0df2\2"));
        Assert.IsFalse(DualSenseOverclock.IsEdge(null));
        Assert.IsFalse(DualSenseOverclock.IsEdge(@"USB\VID_054C&PID_0CE6\1"));
        foreach(string bad in new[]{@"USB\VID_054C&PID_0DF2&MI_00\2",@"USB\VID_054C&PID_0DF2&MI_03\2",
            @"USB\VID_054C&PID_0DF20\2",@"BTHENUM\VID_054C&PID_0CE6\1",@"USB\VID_054C&PID_0CE6&MI_03\1",
            @"HID\VID_054C&PID_0DF2\1",@"USB\VID_054C&PID_0CE60\1",@"USB\VID_054C&PID_05C4\1"})
            Assert.IsFalse(DualSenseOverclock.SonyUsb(bad));
        Assert.IsFalse(HidUsbFilter.Supported(new byte[40672]));
    }

    sealed class Device : DualSenseOverclock.IDevice
    {
        public bool IsEdge {get;init;}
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
        DualSenseOverclock.Configure(device,true,1000);
        Assert.AreEqual(1,device.PollInterval);
        CollectionAssert.AreEqual(new[]{"HidHide","ThirdParty","hidusbf"},device.Lower);
        device.Lower[2]="HIDUSBF";
        DualSenseOverclock.Configure(device,true,500);
        Assert.AreEqual(2,device.PollInterval);
        Assert.AreEqual(3,device.Lower.Length);
        DualSenseOverclock.Configure(device,false,1000);
        Assert.IsNull(device.PollInterval);
        CollectionAssert.AreEqual(new[]{"HidHide","ThirdParty"},device.Lower);
    }

    [TestMethod]
    [DataRow(true,true)]
    [DataRow(true,false)]
    [DataRow(false,true)]
    [DataRow(false,false)]
    public void FailureRestoresBothProperties(bool edge,bool veto){
        var device=new Device{IsEdge=edge,Veto=veto,FailVerify=!veto,PollInterval=2};
        try{DualSenseOverclock.Configure(device,true,edge?2000:1000);Assert.Fail("unexpected success");}
        catch(IOException e){StringAssert.Contains(e.Message,"已恢复");}
        Assert.AreEqual(2,device.Restarts);
        Assert.AreEqual(2,device.PollInterval);
        CollectionAssert.AreEqual(new[]{"HidHide","ThirdParty"},device.Lower);
    }

    [TestMethod]
    public void ReadOnlyProbe(){
        if(!OperatingSystem.IsWindows())return;
        var result=DualSenseOverclock.Probe();
        Console.WriteLine($"{result.Message}; USB={result.DeviceId!=null}, Edge={result.IsEdge}, filter={result.Configured}, rate={result.TargetHz}");
        Assert.AreEqual(DualSenseOverclock.IsEdge(result.DeviceId),result.IsEdge);
        Assert.IsTrue(result.Success,result.Message);
        Assert.IsFalse(result.Changed);
        Assert.IsFalse(result.BluetoothOnly && result.Active);
    }
}
