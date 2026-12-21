using System;
using System.Buffers.Binary;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace D2X;

[TestClass]
public sealed class BluetoothNativePsTests
{
    static Profile Native()=>new(){NativePs=true,Mode=OutputMode.DS5,Light=3,Speaker=74,MuteMic=true,
        Adaptive=new(true,new(TriggerStyle.Constant,20,50),new(TriggerStyle.Pulse,10,75,17))};

    static void CheckCrc(byte[] packet){
        // Independent test oracle: reflected IEEE CRC using a byte lookup table.
        Span<uint> table=stackalloc uint[256];
        for(uint i=0;i<256;i++){
            uint c=i;
            for(int j=0;j<8;j++)c=(c>>1)^((0u-(c&1))&0xedb88320u);
            table[(int)i]=c;
        }
        uint crc=0xffffff^table[0x5d]; // initial 0xffffffff, HID output prefix 0xa2
        foreach(byte b in packet.AsSpan(0,packet.Length-4))crc=(crc>>8)^table[(byte)(crc^b)];
        Assert.AreEqual(~crc,BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(packet.Length-4)));
    }

    [TestMethod]
    public void NativeFeedbackLightsAudioTriggersAndRumble(){
        var p=Native();
        var data=Reports.MakeScaled(true,19,p,0xba45,true,true,true);
        Assert.AreEqual(78,data.Length);
        CollectionAssert.AreEqual(new byte[]{0x31,0x30,0x10},data[..3]);
        var b=data.AsSpan(3);
        Assert.AreEqual(0xae,(int)b[0]);
        Assert.AreEqual(0x75,(int)b[1]);
        Assert.AreEqual(0x45,(int)b[2]);Assert.AreEqual(0xba,(int)b[3]);
        Assert.AreEqual(74,(int)b[5]);Assert.AreEqual(0x30,(int)b[7]);Assert.AreEqual(1,(int)b[8]);
        Assert.AreEqual(0x26,(int)b[10]);Assert.AreEqual(17,(int)b[19]);Assert.AreEqual(0x21,(int)b[21]);
        Assert.AreEqual(6,(int)b[38]);Assert.AreEqual(2,(int)b[41]);Assert.AreEqual(0x24,(int)b[43]);
        CollectionAssert.AreEqual(new byte[]{152,55,235},b.Slice(44,3).ToArray());
        CheckCrc(data);
        p.MuteMic=false;p.Speaker=-1;
        Reports.MakeScaled(true,20,p,0,false,false,true,data);
        Assert.AreEqual(0,(int)b[8]);Assert.AreEqual(1,b[1]&1);
        Assert.AreEqual(0,b[0]&0xa0);Assert.AreEqual(0,(int)b[5]);Assert.AreEqual(0,(int)b[7]);
        CheckCrc(data);
    }

    [TestMethod]
    public void HdDisablesEmulationAndRestoresFilterOnExit(){
        var p=Native();
        var data=Reports.MakeScaled(true,0,p,0xffff,true,true,true,hd:true);
        var b=data.AsSpan(3);
        Assert.AreEqual(0,b[0]&3);Assert.AreEqual(0,b[38]&4);
        Assert.AreEqual(0,b[2]|b[3]);Assert.AreEqual(0x60,b[1]&0x60);
        Assert.AreEqual(1,(int)b[39]);Assert.AreEqual(0x10,(int)b[36]);
        Assert.AreEqual(0x26,(int)b[10]);CheckCrc(data);
        Reports.MakeScaled(true,1,p,0x1234,false,true,true,data);
        Assert.AreEqual(4,b[38]&4);Assert.AreEqual(0,b[36]|b[39]);
        Assert.AreEqual(0x34,(int)b[2]);CheckCrc(data);
        Reports.MakeScaled(true,2,p with{NativePs=false},0,false,false,true,data,releaseNative:true);
        Assert.AreEqual(0x71,(int)b[1]);Assert.AreEqual(0,b[36]|b[39]|b[43]|b[8]);CheckCrc(data);
    }

    [TestMethod]
    public void DisabledAndUsbKeepLegacyLayout(){
        var p=Native();
        var plain=p with{NativePs=false};
        CollectionAssert.AreEqual(Reports.Make(false,2,plain,234,true,true,true),Reports.Make(false,2,p,234,true,true,true));
        var old=Reports.MakeScaled(true,0,plain,0x4433,false,false,true);
        Assert.AreEqual(3,(int)old[3]);Assert.AreEqual(0,(int)old[4]);
        Assert.AreEqual(0,(int)old[41]);CheckCrc(old);
        foreach(int gain in new[]{0,100,125}){
            var report=Reports.MakeScaled(true,0,p with{Speaker=gain},0,false,false,false);
            Assert.AreEqual(Math.Min(100,gain),(int)report[8]);CheckCrc(report);
        }
    }

    [TestMethod]
    public void AudioReportSequenceCounterPaddingAndStereo(){
        var data=new byte[142];Array.Fill(data,(byte)255);
        var pcm=new byte[64];for(int i=0;i<64;i++)pcm[i]=(byte)(255-i);
        foreach(int seq in new[]{0,1,15,16,255,256}){
            BluetoothHaptics.Pack(data,seq,seq,pcm);
            CollectionAssert.AreEqual(new byte[]{0x32,(byte)(seq<<4),0x91,7,0xfe,0,0,0,0,0xff,(byte)seq,0x92,64},data[..13]);
            CollectionAssert.AreEqual(pcm,data[13..77]);
            CollectionAssert.AreEqual(new byte[61],data[77..138]);
            CheckCrc(data);
        }
    }

    [TestMethod]
    public void ResamplingKeepsPhaseAcrossFragments(){
        foreach(int rate in new[]{48000,44100}){
            var dsp=new BluetoothHapticResampler(rate);
            var samples=new float[2*rate/10];
            for(int i=0;i<samples.Length;i+=2){samples[i]=1;samples[i+1]=-.5f;}
            var block=new byte[64];
            int count=0;
            for(int i=0;i<samples.Length;i+=178){
                dsp.Feed(samples.AsSpan(i,Math.Min(178,samples.Length-i)),50);
                while(dsp.Take(block)){
                    count++;
                    Assert.IsTrue((sbyte)block[62] is 63 or 64);
                    Assert.AreEqual(-32,(int)(sbyte)block[63]);
                }
            }
            Assert.AreEqual(300/32,count);
        }
    }

    [TestMethod]
    public void SilenceGainClampAndDiscontinuity(){
        var dsp=new BluetoothHapticResampler(48000);
        var samples=new float[1024];var block=new byte[64];
        foreach(float value in new[]{0,.00001f,float.NaN}){
            Array.Fill(samples,value);dsp.Feed(samples,100);
            Assert.IsFalse(dsp.Take(block));
        }
        Array.Fill(samples,-4);dsp.Feed(samples,0);Assert.IsFalse(dsp.Pending);
        dsp.Feed(samples,100);Assert.IsTrue(dsp.Take(block));Assert.AreEqual(-128,(int)(sbyte)block[63]);
        Array.Fill(samples,4);dsp.Feed(samples,100);Assert.IsTrue(dsp.Take(block));Assert.AreEqual(127,(int)(sbyte)block[63]);
        dsp.Feed(samples.AsSpan(0,512),100);dsp.Reset();dsp.Feed(samples.AsSpan(0,512),100);
        Assert.IsFalse(dsp.Pending);
    }

    [TestMethod]
    public void PreferencesAndGating(){
        Assert.IsTrue(new GeneralOptions().BluetoothNativePs && GeneralOptions.Parse("{}").BluetoothNativePs);
        var off=GeneralOptions.Parse(JsonSerializer.Serialize(new GeneralOptions{BluetoothNativePs=false}));
        Assert.IsFalse(off.BluetoothNativePs);
        var p=Native();
        Assert.IsTrue(BluetoothNativePs.Eligible(true,true,p));
        Assert.IsTrue(BluetoothNativePs.Eligible(true,true,p with{Mode=OutputMode.Keyboard}));
        Assert.IsFalse(BluetoothNativePs.Eligible(false,true,p));
        Assert.IsFalse(BluetoothNativePs.Eligible(true,false,p));
        Assert.IsFalse(BluetoothNativePs.Eligible(true,true,p with{Rumble=0}));
        Assert.IsFalse(BluetoothNativePs.Eligible(true,true,p.Effective(false,true)));
        Assert.IsFalse(BluetoothNativePs.Eligible(true,true,p with{Mode=OutputMode.Direct}));
    }

    [TestMethod]
    public void ExplicitAudioSourceOwnsFeedbackAndBothStatusesSurviveIpc(){
        var settings=GeneralOptions.Parse("{}");
        Assert.IsTrue(settings.BluetoothNativePs && settings.Silent && settings.SteamInputGuard);
        Assert.IsFalse(settings.FloatingApps || settings.PadNavigation || settings.FnPanel || settings.OverclockEnabled);
        Assert.AreEqual(1000,settings.OverclockRate);
        foreach(var mode in new[]{OutputMode.XInput,OutputMode.Keyboard}){
            var profile=Native() with{Mode=mode};
            Assert.IsTrue(BluetoothNativePs.Eligible(true,true,profile));
            foreach(var source in new[]{AudioRumbleSource.App,AudioRumbleSource.System}){
                profile.AudioRumble=new(){Enabled=true,Source=source};
                Assert.IsFalse(BluetoothNativePs.Eligible(true,true,profile));
                var packet=Reports.MakeScaled(true,1,profile,0xabcd,false,false,true);
                Assert.AreEqual(0xcd,(int)packet[5]);Assert.AreEqual(0xab,(int)packet[6]);
                Assert.AreEqual(4,packet[41]&4);CheckCrc(packet);
            }
        }
        var both=IpcProtocol.EncodeStatusUpdate(new(){Haptics=BluetoothFeedback.ProfileAudio},0,[],false,
            "","","","","",false,false,0,false,"等待目标应用运行");
        var result=IpcProtocol.DecodeStatusUpdate(both);
        Assert.AreEqual(BluetoothFeedback.ProfileAudio,result.Status.Haptics);
        Assert.AreEqual("等待目标应用运行",result.AudioRumbleStatus);
        Assert.AreEqual("等待目标应用运行",IpcProtocol.DecodeStatusUpdate(both[..^1]).AudioRumbleStatus);
    }

    [TestMethod]
    public void AdapterRejectionLogsOnceAndLatchesFallback(){
        foreach(Exception fault in new Exception[]{new IOException(),new Win32Exception(87),new TimeoutException()}){
            int writes=0,logs=0;
            using var s=new BluetoothNativePs((_,_)=>{writes++;throw fault;},_=>logs++);
            s.Start(80,(session,_)=>{session.Ready();session.Select(true);session.Send(new byte[64]);});
            Assert.IsTrue(SpinWait.SpinUntil(()=>s.Stopped,3000));
            Assert.AreEqual(BluetoothFeedback.Fallback,s.State);
            Assert.IsFalse(s.WantsHd);
            s.Start(60,(_,_)=>throw new Exception());
            Assert.AreEqual(1,writes);Assert.AreEqual(1,logs);
        }
    }

    [TestMethod]
    public void FirstBlockWaitsForModeAndCancellationReleasesWait(){
        using var s=new BluetoothNativePs((_,_)=>Assert.Fail("unexpected output"),_=>{});
        using var entered=new ManualResetEvent(false);
        s.Start(75,(owner,cancel)=>{
            owner.Ready();entered.Set();
            owner.Send(new byte[64]);
            cancel.WaitOne();
        });
        Assert.IsTrue(entered.WaitOne(2000));
        Assert.IsTrue(SpinWait.SpinUntil(()=>s.WantsHd,2000));
        Assert.IsFalse(s.Selected);
        s.Dispose();
        Assert.IsTrue(SpinWait.SpinUntil(()=>s.Stopped,2000));
        Assert.IsFalse(s.WantsHd);
    }

    [TestMethod]
    public void LifecycleAndQueueSequence(){
        int writes=0;bool valid=true;
        using var s=new BluetoothNativePs((_,p)=>{
            valid&=p[1]==(byte)(writes<<4) && p[10]==(byte)writes;
            writes++;
        },_=>valid=false);
        using var done=new ManualResetEvent(false);
        s.Start(80,(session,cancel)=>{
            session.Ready();session.Select(true);
            for(int i=0;i<260;i++)session.Send(new byte[64]);
            session.SetLevel(0);session.Send(new byte[64]);
            done.Set();cancel.WaitOne();
        });
        Assert.IsTrue(done.WaitOne(3000));
        Assert.AreEqual(260,writes);Assert.IsTrue(valid);Assert.IsFalse(s.WantsHd);
        s.Dispose();Assert.IsTrue(SpinWait.SpinUntil(()=>s.Stopped,3000));
    }

    [TestMethod]
    public void WarmDspAndBothReportsDoNotAllocate(){
        var p=Native();var small=new byte[78];var pcm=new byte[64];
        var wave=new float[1024];Array.Fill(wave,.4f);
        var dsp=new BluetoothHapticResampler(48000);
        int writes=0;
        using var session=new BluetoothNativePs((_,_)=>writes++,_=>{});
        session.Ready();session.SetLevel(80);session.Select(true);
        void Run(int count){
            for(int i=0;i<count;i++){
                dsp.Feed(wave,80);
                if(dsp.Take(pcm))session.Send(pcm);
                Reports.MakeScaled(true,i,p,i,true,true,true,small,session.WantsHd);
            }
        }
        Run(200);
        long before=GC.GetAllocatedBytesForCurrentThread();
        Run(10000);
        long bytes=GC.GetAllocatedBytesForCurrentThread()-before;
        Assert.AreEqual(10200,writes);Assert.AreEqual(0L,bytes);
    }
}
