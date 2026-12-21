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
        var id=DualSenseOverclock.DeviceKey(@"USB\VID_054C&PID_0DF2\1");
        const string mode=DualSenseOverclock.Helper;
        foreach(var verb in new[]{"enable","disable","install"}){
            Assert.IsTrue(DualSenseOverclock.ValidRequest([mode,verb,"1000",id],out int rate));
            Assert.AreEqual(1000,rate);
        }
        Assert.IsFalse(DualSenseOverclock.ValidRequest([mode,"install","0",id],out _));
        Assert.IsFalse(DualSenseOverclock.ValidRequest([mode,"install","1000","file.sys"],out _));
        Assert.IsFalse(DualSenseOverclock.ValidRequest([mode,"install","1000",id,"extra"],out _));
        Assert.IsFalse(DualSenseOverclock.ValidRequest([mode,"other","1000",id],out _));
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
