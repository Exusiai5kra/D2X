using System;
using System.IO;
using System.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace D2X;

[TestClass]
public sealed class HotPathTests
{
    [TestMethod]
    public void ReusedPacketsAreClearedAndIdentical(){
        var profile=new Profile{Rumble=70,Light=2};
        foreach(bool bt in new[]{false,true}){
            var buffer=new byte[bt?78:48];
            for(int seq=0;seq<32;seq++){
                bool led=(seq&1)!=0,trigger=(seq&2)!=0,vib=(seq&4)!=0;
                Array.Fill(buffer,(byte)255);
                var expected=Reports.Make(bt,seq,profile,0x2299,led,trigger,vib);
                Assert.AreSame(buffer,Reports.Make(bt,seq,profile,0x2299,led,trigger,vib,buffer));
                CollectionAssert.AreEqual(expected,buffer);
                Reports.Lamp(bt,seq,null,buffer);
                CollectionAssert.AreEqual(Reports.Lamp(bt,seq,null),buffer);
            }
        }
    }

    [TestMethod]
    public void SustainedFeedbackDoesNotAllocatePackets(){
        var p=new Profile();
        var bytes=new byte[48];
        void Run(int n){
            for(int i=0;i<n;i++)Reports.MakeScaled(false,i,p,i,false,false,true,bytes);
        }
        Run(1000);
        long t=Stopwatch.GetTimestamp();
        long before=GC.GetAllocatedBytesForCurrentThread();
        Run(100_000);
        long allocated=GC.GetAllocatedBytesForCurrentThread()-before;
        Console.WriteLine($"100000 synthetic USB feedback packets: {allocated} bytes, {Stopwatch.GetElapsedTime(t).TotalMilliseconds:F2} ms");
        Assert.AreEqual(0L,allocated);
    }

    [TestMethod]
    public void SwitchInvalidatesOwnerImmediately(){
        var owner=new Native.WindowOwner();
        int lookups=0;
        int Query(nint h){lookups++;return (int)h*2;}
        for(int i=0;i<100_000;i++)Assert.AreEqual(2,owner.Resolve(1,Query));
        Assert.AreEqual(1,lookups);
        Assert.AreEqual(4,owner.Resolve(2,Query));
        Assert.AreEqual(0,owner.Resolve(0,Query));
        Assert.AreEqual(4,owner.Resolve(2,Query));
        Assert.AreEqual(3,lookups);
        Assert.AreEqual(0,owner.Resolve(3,_=>0));
        Assert.AreEqual(6,owner.Resolve(3,Query));
    }

    [TestMethod]
    public void BoundedRetryAndUtf8Rotation(){
        Assert.AreEqual(1000,Engine.RetryDelay(0));
        Assert.AreEqual(2000,Engine.RetryDelay(1));
        Assert.AreEqual(5000,Engine.RetryDelay(20));
        string name=Path.GetTempFileName();
        try{
            using(var log=new RollingLog(name,6)){
                log.Append("测试");
                log.Append("ok");
            }
            Assert.AreEqual("测试"+Environment.NewLine,File.ReadAllText(name+".old"));
            Assert.AreEqual("ok"+Environment.NewLine,File.ReadAllText(name));
        }finally{File.Delete(name);File.Delete(name+".old");}
    }
}
