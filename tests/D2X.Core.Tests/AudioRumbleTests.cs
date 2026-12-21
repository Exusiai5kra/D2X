using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace D2X;

[TestClass]
public sealed class AudioRumbleTests
{
    static readonly AudioRumbleSettings Enabled=new(){Enabled=true};
    static float[] Tone(int rate,int hz,float amplitude,int channels=1){
        var data=new float[rate/2*channels];
        for(int i=0;i<data.Length;i++)
            data[i]=amplitude*(float)Math.Sin(2*Math.PI*hz*(i/channels)/rate);
        return data;
    }

    [TestMethod]
    public void FrequencyBandsFollowSampleRateAndChannels(){
        foreach(int rate in new[]{8000,44100,48000,96000}){
            var dsp=new AudioRumbleDsp(rate,Enabled);
            int bass=dsp.Process(Tone(rate,60,.35f,2),2);
            Assert.IsTrue((bass>>8)>(bass&255) && (bass&255)>0,$"{rate} Hz: {bass:X4}");
            dsp.Reset();
            int treble=dsp.Process(Tone(rate,500,.35f),1);
            Assert.IsTrue((treble&255)>(treble>>8),$"{rate} Hz: {treble:X4}");
            dsp.Reset();
            Assert.AreEqual(0,dsp.Process(Tone(rate,2,.2f),1)>>8);
        }
    }

    [TestMethod]
    public void PresetsTransientAndRelease(){
        const int rate=48000;
        int Run(AudioRumblePreset preset,int hz)=>new AudioRumbleDsp(rate,Enabled with{Preset=preset})
            .Process(Tone(rate,hz,.2f),1);
        Assert.IsTrue((Run(AudioRumblePreset.Bass,60)>>8)>(Run(AudioRumblePreset.Balanced,60)>>8));
        Assert.IsTrue((Run(AudioRumblePreset.Crisp,500)&255)>(Run(AudioRumblePreset.Balanced,500)&255));
        var dsp=new AudioRumbleDsp(rate,Enabled);
        var data=Tone(rate,500,.2f);
        int attack=dsp.Process(data.AsSpan(0,960),1)&255;
        Assert.IsTrue(attack>(dsp.Process(data,1)&255));
        Assert.AreEqual(0,dsp.Process(new float[rate],1));
    }

    [TestMethod]
    public void SilenceNoiseAndGainGateBothChannels(){
        const int rate=44100;
        var dsp=new AudioRumbleDsp(rate,Enabled);
        Assert.AreEqual(0,dsp.Process(new float[256],2));
        Assert.AreEqual(0,dsp.Process(Tone(rate,60,.004f),1));
        Assert.AreEqual(0,dsp.Process(Tone(rate,500,.004f),1));
        Assert.AreEqual(0,new AudioRumbleDsp(rate,Enabled with{Gain=0}).Process(Tone(rate,60,1),1));
        Assert.AreEqual(0,new AudioRumbleDsp(rate,Enabled with{Threshold=100}).Process(Tone(rate,500,.8f),1));
    }

    [TestMethod]
    public void MixMaxPerMotorBeforeScalingAndRespectTestAndOwner(){
        var p=new Profile{Rumble=100,AudioRumble=Enabled,Mode=OutputMode.DS4};
        var signal=new AudioRumbleSignal();
        var mixer=new RumbleFeedback();
        mixer.AttachAudio(p,signal);
        signal.Publish(0xc020,100);
        Assert.AreEqual(0xc080,mixer.Output(p,0x5080,250));
        Assert.AreEqual(0x5080,mixer.Output(p,0x5080,251));
        Assert.AreEqual(0,mixer.Output(p with{},0,150));
        mixer.SetPreview(p,50);
        Assert.AreEqual(0x6040,mixer.Output(p,0x5080,120));
        mixer.Test(p,0x0a00,120);
        signal.Publish(0x20c0,460);
        Assert.AreEqual(0x0500,mixer.Output(p,0xffff,469));
        Assert.AreEqual(0x2860,mixer.Output(p,0x5080,470));
        mixer.AttachAudio(null,null);
        signal.Publish(0xffff,480);
        Assert.AreEqual(0,mixer.Output(p,0,480));
    }

    [TestMethod]
    public void DspPublicationAndMixAllocateNothingAfterWarmup(){
        var p=new Profile{Rumble=100,AudioRumble=Enabled,Mode=OutputMode.XInput};
        var signal=new AudioRumbleSignal();
        var mixer=new RumbleFeedback();
        mixer.AttachAudio(p,signal);
        var dsp=new AudioRumbleDsp(48000,Enabled);
        var buffer=Tone(48000,60,.2f,2);
        int Run(int n){
            int sum=0;
            for(int i=0;i<n;i++){
                // Advance through 30 complete cycles, not repeated copies of the attack.
                signal.Publish(dsp.Process(buffer.AsSpan(i%375*128,128),2),i);
                sum|=mixer.Output(p,0x1010,i);
            }
            return sum;
        }
        Run(1000);
        long start=GC.GetAllocatedBytesForCurrentThread();
        int motors=Run(10000);
        long bytes=GC.GetAllocatedBytesForCurrentThread()-start;
        Console.WriteLine($"10000 DSP + publish + mix blocks: {bytes} bytes");
        Assert.IsTrue(motors>0x1010);
        Assert.AreEqual(0L,bytes);
    }

    [TestMethod]
    public void LegacyProfileDefaultsAndSettingsRoundTrip(){
        string path=Path.GetTempFileName();
        try{
            File.WriteAllText(path,"""{"Profiles":[{"Xbox":true,"Rumble":73}]}""");
            var config=Settings.Load(path);
            var p=config.Profiles[0];
            Assert.AreEqual(OutputMode.XInput,p.Mode);
            Assert.AreEqual(73,p.Rumble);
            Assert.IsFalse(p.AudioRumble.Enabled);
            Assert.AreEqual(AudioRumbleSource.App,p.AudioRumble.Source);
            Assert.AreEqual(AudioRumblePreset.Balanced,p.AudioRumble.Preset);
            Assert.AreEqual(60,p.AudioRumble.Gain);
            Assert.AreEqual(15,p.AudioRumble.Threshold);
            p.AudioRumble=Enabled with{Source=AudioRumbleSource.System,Preset=AudioRumblePreset.Bass,Gain=84,Threshold=7};
            config.Save(path);
            var read=Settings.Load(path).Profiles[0];
            Assert.AreEqual(p.AudioRumble,read.AudioRumble);
            Assert.AreEqual(p.AudioRumble,read.Effective(false,false).AudioRumble);
            Assert.IsFalse(read.Effective(false,true).AudioRumble.Enabled);
        }finally{File.Delete(path);File.Delete(path+".bak");File.Delete(path+".new");}
    }

    [TestMethod]
    public void InvalidSettingsClampWithoutWideningCapture(){
        var p=JsonSerializer.Deserialize<Profile>("""{"AudioRumble":{"Source":99,"Preset":-2,"Gain":150,"Threshold":-12}}""")!;
        Assert.AreEqual(AudioRumbleSettings.Default with{Gain=100,Threshold=0},p.AudioRumble);
        Assert.AreEqual(AudioRumbleSettings.Default,JsonSerializer.Deserialize<Profile>("""{"AudioRumble":null}""")!.AudioRumble);
        var settings=Enabled with{Gain=-1,Threshold=123};
        Assert.AreEqual(0,settings.Gain);
        Assert.AreEqual(100,settings.Threshold);
    }

    [TestMethod]
    public void GateAndBoundPidSelection(){
        const string game=@"C:\Games\one.exe",alt=@"D:\Games\two.exe";
        var p=new Profile{Exe=game,AdditionalApps=[alt],Mode=OutputMode.Keyboard,AudioRumble=Enabled};
        var s=new Status(Raw:new Frame(),Mode:p.Mode);
        var live=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase){[game]=81,[alt]=72};
        Assert.AreEqual(72,AudioTarget.Resolve(p,alt,live).Pid);
        Assert.AreEqual(81,AudioTarget.Resolve(p,"",live).Pid);
        live.Remove(game);
        Assert.AreEqual(72,AudioTarget.Resolve(p,game,live).Pid);
        live.Clear();
        Assert.AreEqual(0,AudioTarget.Resolve(p,alt,live).Pid);
        Assert.IsNull(AudioRumbleEngine.InactiveReason(p,false,s,81));
        Assert.IsNotNull(AudioRumbleEngine.InactiveReason(p,true,s,81));
        Assert.IsNotNull(AudioRumbleEngine.InactiveReason(p,false,s with{Raw=null},81));
        Assert.IsNotNull(AudioRumbleEngine.InactiveReason(p,false,s with{Released=true},81));
        Assert.IsNotNull(AudioRumbleEngine.InactiveReason(p,false,s with{Mode=OutputMode.Direct},81));
        Assert.IsNotNull(AudioRumbleEngine.InactiveReason(p with{Mode=OutputMode.Direct},false,s,81));
        Assert.IsNotNull(AudioRumbleEngine.InactiveReason(p with{Rumble=0},false,s,81));
        Assert.AreEqual("等待目标应用运行",AudioRumbleEngine.InactiveReason(p,false,s,0));
        Assert.AreEqual("全局默认无绑定应用，可切换为全部系统音频",
            AudioRumbleEngine.InactiveReason(p with{Exe="",AdditionalApps=[]},false,s,0));
        Assert.IsNull(AudioRumbleEngine.InactiveReason(p with{AudioRumble=Enabled with{Source=AudioRumbleSource.System}},false,s,0));
        Assert.AreEqual("",AudioRumbleEngine.InactiveReason(new(),false,s,81));
    }

    [TestMethod]
    public void StatusExtensionAlsoAcceptsLegacyFrames(){
        byte[] Encode(string state)=>IpcProtocol.EncodeStatusUpdate(new(),0,[],false,"","","","设备","",false,true,2,false,state);
        var old=IpcProtocol.DecodeStatusUpdate(Encode(""));
        Assert.AreEqual("",old.AudioRumbleStatus);
        var current=IpcProtocol.DecodeStatusUpdate(Encode("系统音频运行中"));
        Assert.AreEqual("系统音频运行中",current.AudioRumbleStatus);
        Assert.AreEqual("设备",current.Audio);
        Assert.AreEqual(2,current.ActiveIndex);
    }

    [TestMethod]
    public void SnapshotTransportsAudioSettingsAndStatus(){
        var config=new Settings{Profiles=[new(){AudioRumble=Enabled with{Gain=88}}]};
        var snap=new DaemonSnapshot(1,"1",false,false,true,config,0,false,false,false,
            new GeneralOptions{PadBindings=Shortcut.Defaults()},new(),false,TriggerPair.Default,
            new(),false,"",null,null,false,"","","","","","",false,AudioRumbleStatus:"已锁定 game 音频");
        var data=JsonSerializer.SerializeToUtf8Bytes(snap,IpcProtocol.Json);
        var decoded=JsonSerializer.Deserialize<DaemonSnapshot>(data,IpcProtocol.Json)!;
        Assert.AreEqual(snap.AudioRumbleStatus,decoded.AudioRumbleStatus);
        Assert.AreEqual(config.Profiles[0].AudioRumble,decoded.Config.Profiles[0].AudioRumble);
    }

    [TestMethod]
    public void ProcessLoopbackRejectsInvalidPidBeforeActivation(){
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(()=>ProcessLoopback.Open(0,CancellationToken.None));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(()=>ProcessLoopback.Open(-1,CancellationToken.None));
    }

    [TestMethod]
    public void ProcessCaptureWaitsForTargetAndDetachesOnPause(){
        var mixer=new RumbleFeedback();
        using var engine=new AudioRumbleEngine(mixer);
        var p=new Profile{Mode=OutputMode.XInput,AudioRumble=Enabled,Exe=Environment.ProcessPath!};
        var s=new Status(Raw:new Frame(),Mode:p.Mode);
        var target=new AudioTarget(Environment.ProcessId,Environment.ProcessPath!);
        engine.Update(p,p,false,s,default);
        Assert.AreEqual("等待目标应用运行",engine.AudioRumbleStatus);
        Assert.IsTrue(engine.Completion.IsCompleted);
        // Explicit integration check only. Never opens desktop or third-party audio.
        if(Environment.GetEnvironmentVariable("D2X_TEST_SELF_LOOPBACK")=="1"){
            engine.Update(p,p,false,s,target);
            bool started=SpinWait.SpinUntil(()=>{
                engine.Update(p,p,false,s,target);
                return engine.AudioRumbleStatus!="正在连接音频";
            },5000);
            Console.WriteLine(engine.AudioRumbleStatus);
            Assert.IsTrue(started && engine.AudioRumbleStatus.StartsWith("已锁定"),engine.AudioRumbleStatus);
        }
        engine.Update(p,p,true,s,target);
        Assert.AreEqual("已暂停",engine.AudioRumbleStatus);
        Assert.IsTrue(engine.Completion.Wait(2000),"Capture thread did not release the audio client");
        Assert.AreEqual(0,mixer.Output(p,0,Environment.TickCount64));
        engine.Update(p,p,false,s with{Raw=null},target);
        Assert.AreEqual("等待手柄连接",engine.AudioRumbleStatus);
    }
}
