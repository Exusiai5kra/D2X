using System;
using System.IO;
using System.ComponentModel;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace D2X;

[TestClass]
public sealed class SafetyTests
{
    [TestMethod]
    public void JournalMustBeClearedBeforeStartingAnotherSession(){
        var path=Path.GetTempFileName();
        try{
            File.WriteAllText(path,"old rules");
            Assert.ThrowsExactly<IOException>(()=>Takeover.EnsureRecovered(path,()=>false));
            Assert.ThrowsExactly<IOException>(()=>Takeover.EnsureRecovered(path,()=>true));
            Assert.AreEqual("old rules",File.ReadAllText(path));
            Takeover.EnsureRecovered(path,()=>{File.Delete(path);return true;});
            Assert.IsFalse(File.Exists(path));
        }finally{File.Delete(path);}
    }

    [TestMethod]
    public void ListsRetryOnlyOnGrowthAndValidateLengths(){
        int calls=0;
        var bytes=Encoding.Unicode.GetBytes("one\0two\0\0");
        var items=HideDriver.ReadList(buffer=>{
            if(buffer==null)return calls==0?4:bytes.Length;
            if(calls++==0)throw new Win32Exception(122);
            bytes.CopyTo(buffer,0);
            return bytes.Length;
        });
        CollectionAssert.AreEqual(new[]{"one","two"},items);
        calls=0;
        Assert.ThrowsExactly<Win32Exception>(()=>HideDriver.ReadList(buffer=>{
            if(buffer==null)return 2;
            calls++;
            throw new Win32Exception(234);
        }));
        Assert.AreEqual(4,calls);
        Assert.ThrowsExactly<InvalidDataException>(()=>HideDriver.ReadList(b=>b==null?4:3));
        Assert.ThrowsExactly<InvalidDataException>(()=>HideDriver.ReadList(b=>4_000_002));
    }

    [TestMethod]
    public void KeyboardPreservesVirtualKeysAndE0ScanPrefix(){
        var key=KeyboardOutput.BuildInput('A',true,0x1e);
        Assert.AreEqual((ushort)'A',key.Key);
        Assert.AreEqual((ushort)0x1e,key.Scan);
        Assert.AreEqual(0u,key.Flags);
        var up=KeyboardOutput.BuildInput(39,false,0xe04d);
        Assert.AreEqual((ushort)0x4d,up.Scan);
        Assert.AreEqual(3u,up.Flags);
        Assert.AreEqual(1u,KeyboardOutput.BuildInput(46,true,0).Flags);
        Assert.AreEqual(2u,KeyboardOutput.BuildInput(16,false,0x2a).Flags);
    }

    [TestMethod]
    public void KeyReleaseCanRecoverOnThirdAttempt(){
        int releases=0;
        var profile=new Profile{Mode=OutputMode.Keyboard};
        profile.KeyboardKeys[0]='A';
        using(var keys=new KeyboardOutput((_,down)=>down || ++releases==3)){
            keys.Submit(default,profile,true);
            keys.Submit(default(Frame) with {Bits=1},profile,true);
        }
        Assert.AreEqual(3,releases);
    }

    sealed class BlockingRead() : FileStream(Path.GetTempFileName(),FileMode.Open,FileAccess.ReadWrite,FileShare.None,1,FileOptions.DeleteOnClose)
    {
        internal readonly TaskCompletionSource Ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken token=default){
            Ready.TrySetResult();
            await Task.Delay(Timeout.Infinite,token);
            return 0;
        }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> data,CancellationToken token=default){
            token.ThrowIfCancellationRequested();
            return ValueTask.CompletedTask;
        }
    }

    [TestMethod]
    public async Task InterruptingReadPreservesFinalFeedbackWrites(){
        var file=new BlockingRead();
        using var stream=new InputStream(file);
        var pending=Task.Run(()=>stream.Read(new byte[78],5000));
        await file.Ready.Task.WaitAsync(TimeSpan.FromSeconds(2));
        stream.Write(new byte[48]);
        stream.InterruptRead();
        await Assert.ThrowsAsync<OperationCanceledException>(async ()=>await pending.WaitAsync(TimeSpan.FromSeconds(2)));
        stream.Write(new byte[48]);
    }

    [TestMethod]
    public void FailedFallbackIsNotReportedAsXbox(){
        var target=Engine.TryFallback(()=>throw new IOException("offline"),"DS4",out var message);
        Assert.IsNull(target);
        StringAssert.Contains(message,"DS4");
        StringAssert.Contains(message,"XInput");
        StringAssert.Contains(message,"offline");
    }
}
