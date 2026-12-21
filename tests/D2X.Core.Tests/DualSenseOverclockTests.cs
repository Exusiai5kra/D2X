using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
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
    [DataRow("0DF2")]
    [DataRow("0CE6")]
    public void OnlyPhysicalHidInterfaces(string pid){
        string prefix=@"USB\VID_054C&PID_"+pid;
        string id=prefix+@"&MI_03\8&1&0&0003",parent=prefix+@"\1";
        const string root=@"USB\ROOT_HUB30\1",pci=@"PCI\VEN_1022\2",hid="{745a17a0-74d3-11d0-b6fe-00a0c90f57da}";
        Assert.IsTrue(UsbOverclockDevice.Physical(id,"hidusb",null,[parent,root,pci]));
        Assert.IsTrue(UsbOverclockDevice.Physical(id,null,hid,[parent,@"USB\VID_174C&PID_2074\2",root,pci]));
        Assert.IsFalse(UsbOverclockDevice.Physical(id,"usbaudio",null,[parent,root,pci]));
        Assert.IsFalse(UsbOverclockDevice.Physical(id,"HidUsb",hid,[parent,pci]));
        Assert.IsFalse(UsbOverclockDevice.Physical(id,"HidUsb",hid,[parent,root,@"ROOT\VIGEMBUS\0"]));
        Assert.IsFalse(UsbOverclockDevice.Physical(id,"HidUsb",hid,[@"USB\VID_1234&PID_5678\1",root,pci]));
        Assert.IsFalse(UsbOverclockDevice.Physical(parent,"HidUsb",hid,[parent,root,pci]));
    }

    [TestMethod]
    public void DeviceAndDriverScope(){
        Assert.IsTrue(DualSenseOverclock.SonyUsb(@"USB\VID_054C&PID_0CE6&MI_03\1"));
        Assert.IsTrue(DualSenseOverclock.SonyUsb(@"usb\vid_054c&pid_0df2&mi_03\2"));
        Assert.IsTrue(DualSenseOverclock.IsEdge(@"usb\vid_054c&pid_0df2&mi_03\2"));
        Assert.IsFalse(DualSenseOverclock.IsEdge(null));
        Assert.IsFalse(DualSenseOverclock.IsEdge(@"USB\VID_054C&PID_0CE6&MI_03\1"));
        foreach(string bad in new[]{@"USB\VID_054C&PID_0DF2\2",@"USB\VID_054C&PID_0CE6\1",
            @"USB\VID_054C&PID_0DF2&MI_00\2",@"USB\VID_054C&PID_0CE6&MI_00\1",
            @"USB\VID_054C&PID_0DF20&MI_03\2",@"BTHENUM\VID_054C&PID_0CE6&MI_03\1",
            @"HID\VID_054C&PID_0DF2&MI_03\1",@"USB\VID_054C&PID_0CE60&MI_03\1",@"USB\VID_054C&PID_05C4&MI_03\1",
            @"USB\VID_054C&PID_0DF2&MI_03\",@"USB\VID_054C&PID_0CE6&MI_030\1",@"USB\VID_054C&PID_0DF2&MI_03\1\2"})
            Assert.IsFalse(DualSenseOverclock.SonyUsb(bad),bad);
        Assert.IsFalse(HidUsbFilter.Supported(new byte[40672]));
    }

    static MemoryStream Archive(params (string Name,byte[] Data)[] files){
        var stream=new MemoryStream();
        using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,true)){
            foreach(var file in files){
                using var entry=zip.CreateEntry(file.Name).Open();
                entry.Write(file.Data);
            }
        }
        stream.Position=0;
        return stream;
    }

    [TestMethod]
    public void SignedNoPatchPayloadAndExactZipEntry(){
        var bytes=File.ReadAllBytes(HidUsbFilter.Bundled);
        Assert.AreEqual(40672,bytes.Length);
        Assert.IsTrue(HidUsbFilter.Supported(bytes));
        using var zip=Archive(("DRIVER/AMD64_AS/hidusbf.sys",new byte[12]),(HidUsbFilter.ArchiveEntry,bytes));
        CollectionAssert.AreEqual(bytes,HidUsbFilter.Extract(zip));
        Assert.IsTrue(zip.CanRead);
    }

    [TestMethod]
    public void RejectWrongArchivePathsDuplicatesAndAlteredDrivers(){
        var real=File.ReadAllBytes(HidUsbFilter.Bundled);
        const string entry=HidUsbFilter.ArchiveEntry;
        using var wrong=Archive(("../"+entry,real),("DRIVER/AMD64/NoPatch/hidusbf.sys",real));
        using var doubleEntry=Archive((entry,real),(entry,real));
        using var truncated=Archive((entry,real[..^1]));
        using var extra=Archive((entry,new byte[real.Length+1]));
        real[^1]^=1;
        using var altered=Archive((entry,real));
        using var corrupt=new MemoryStream(new byte[44]);
        using var oversized=new MemoryStream(new byte[4194305]);
        foreach(var stream in new[]{wrong,doubleEntry,truncated,extra,altered,corrupt,oversized})
            Assert.ThrowsExactly<InvalidDataException>(()=>HidUsbFilter.Extract(stream));
    }

    [TestMethod]
    public void OnlyMissingBundleAllowsDownload(){
        var bytes=File.ReadAllBytes(HidUsbFilter.Bundled);
        int calls=0;
        byte[] Fetch(){calls++;return bytes;}
        string missing=Path.Combine(AppContext.BaseDirectory,Guid.NewGuid().ToString("N"),"hidusbf.sys");
        CollectionAssert.AreEqual(bytes,HidUsbFilter.Resolve(null,HidUsbFilter.Bundled,Fetch));
        CollectionAssert.AreEqual(bytes,HidUsbFilter.Resolve(HidUsbFilter.Bundled,missing,Fetch));
        Assert.ThrowsExactly<DirectoryNotFoundException>(()=>HidUsbFilter.Resolve(missing,missing,Fetch));
        Assert.ThrowsExactly<InvalidDataException>(()=>HidUsbFilter.Resolve(null,typeof(DualSenseOverclockTests).Assembly.Location,Fetch));
        Assert.AreEqual(0,calls);
        CollectionAssert.AreEqual(bytes,HidUsbFilter.Resolve(null,missing,Fetch));
        Assert.AreEqual(1,calls);
        Assert.ThrowsExactly<InvalidDataException>(()=>HidUsbFilter.Resolve(null,missing,()=>new byte[40672]));
    }

    sealed class OfficialFixture(Uri redirect,byte[] contents) : HttpMessageHandler
    {
        internal int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){
            if(++Calls==1){
                Assert.AreEqual("https://github.com/LordOfMice/hidusbf/raw/master/hidusbf.zip",request.RequestUri!.AbsoluteUri);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found){Headers={Location=redirect}});
            }
            Assert.AreEqual(redirect,request.RequestUri);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(contents)});
        }
    }

    [TestMethod]
    public async Task OfflineDownloadFixtureVerifiesRedirectAndPayload(){
        var bytes=File.ReadAllBytes(HidUsbFilter.Bundled);
        using var zip=Archive((HidUsbFilter.ArchiveEntry,bytes));
        var uri=new Uri("https://raw.githubusercontent.com/LordOfMice/hidusbf/refs/heads/master/hidusbf.zip");
        var fixture=new OfficialFixture(uri,zip.ToArray());
        using var client=new HttpClient(fixture);
        CollectionAssert.AreEqual(bytes,await HidUsbFilter.Download(client,default));
        Assert.AreEqual(2,fixture.Calls);
        var oversized=new OfficialFixture(uri,new byte[4194305]);
        using var large=new HttpClient(oversized);
        await Assert.ThrowsExactlyAsync<HttpRequestException>(()=>HidUsbFilter.Download(large,default));
        foreach(var url in new[]{"http://raw.githubusercontent.com/LordOfMice/hidusbf/master/hidusbf.zip",
            "https://example.org/hidusbf.zip","https://raw.githubusercontent.com/other/hidusbf/master/hidusbf.zip"}){
            var rejected=new OfficialFixture(new Uri(url),[]);
            using var blocked=new HttpClient(rejected);
            await Assert.ThrowsExactlyAsync<HttpRequestException>(()=>HidUsbFilter.Download(blocked,default));
            Assert.AreEqual(1,rejected.Calls);
        }
    }

    [TestMethod]
    public void OnlyConfirmedDriverBlocksShowPolicyHint(){
        foreach(int code in new[]{577,1275})
            StringAssert.Contains(DualSenseOverclock.DriverError(new System.ComponentModel.Win32Exception(code)),"Windows 已阻止");
        Assert.AreEqual("无设备",DualSenseOverclock.DriverError(new IOException("无设备")));
    }

    [TestMethod]
    public void ClockHelperOnlyAcceptsConstrainedRequests(){
        var id=DualSenseOverclock.DeviceKey(@"USB\VID_054C&PID_0DF2&MI_03\1");
        const string mode=DualSenseOverclock.Helper;
        foreach(var verb in new[]{"enable","disable","install"}){
            Assert.IsTrue(DualSenseOverclock.ValidRequest([mode,verb,"1000",id],out int rate));
            Assert.AreEqual(1000,rate);
        }
        Assert.IsTrue(DualSenseOverclock.ValidRequest([mode,"install","4000",id],out int dseRate));
        Assert.AreEqual(4000,dseRate);
        Assert.IsFalse(DualSenseOverclock.ValidRequest([mode,"install","0",id],out _));
        Assert.IsFalse(DualSenseOverclock.ValidRequest([mode,"install","1000","file.sys"],out _));
        Assert.IsFalse(DualSenseOverclock.ValidRequest([mode,"install","1000",id,"extra"],out _));
        Assert.IsFalse(DualSenseOverclock.ValidRequest([mode,"other","1000",id],out _));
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
