using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace D2X;

[TestClass]
public sealed class WheelGestureTests
{
    static readonly Frame Idle=new(128,128,128,128,0,0,0,0,0,100,false,true,false);
    readonly WheelGesture wheel=new();
    readonly List<int> commands=[];
    void Input(int bits,byte x=128,byte y=128,int test=1<<11)=>
        wheel.Navigate(Idle with{Bits=bits,LX=x,LY=y},bits,100,commands.Add,test);
    [TestMethod]
    public void SideButtonsLightImmediatelyAndFireOnlyOnRelease(){
        int[] expected=[WheelGesture.OpenMini,WheelGesture.QuickAdd,WheelGesture.Cancel,WheelGesture.OpenFull,
            WheelGesture.Louder,WheelGesture.Quieter,WheelGesture.TestLeft,WheelGesture.TestRight];
        for(int i=0;i<8;i++){
            int key=1<<i;
            wheel.Reset();commands.Clear();
            Input(key);Input(0); // Must release the chord that opened the wheel first.
            Input(key);Input(key);
            CollectionAssert.AreEqual(new[]{WheelGesture.HoldMask|key},commands);
            Input(0);Input(0);
            CollectionAssert.AreEqual(new[]{WheelGesture.HoldMask|key,WheelGesture.HoldMask,expected[i]},commands);
        }
    }

    [TestMethod]
    public void CircleWinsAcrossReleaseOrdersAndNeutralStick(){
        foreach(int key in new[]{1,2,8,16,32,64,128,1|8|16}){
            foreach(bool simultaneous in new[]{true,false}){
                wheel.Reset();commands.Clear();Input(0);Input(key,128,0);
                commands.Clear();
                Input(4|(simultaneous?0:key));Input(4);Input(4|2048);Input(0);Input(key);Input(0);
                CollectionAssert.AreEqual(new[]{WheelGesture.Cancel},commands.FindAll(v=>(v&WheelGesture.HoldMask)==0));
                Assert.AreEqual(WheelGesture.HoldMask,commands[^2]);
            }
            wheel.Reset();commands.Clear();Input(0);Input(key|4);Input(key);Input(0);
            Assert.AreEqual(WheelGesture.Cancel,commands[^1]);
        }
    }

    [TestMethod]
    public void CombinedReleaseAdjustsBeforeOpeningAndKeepsSelection(){
        Input(0);Input(17,128,0);Input(1);Input(0);
        CollectionAssert.AreEqual(new[]{WheelGesture.HoldMask|17,WheelGesture.Select,WheelGesture.Aim,
            WheelGesture.HoldMask|1,WheelGesture.Louder,WheelGesture.HoldMask,WheelGesture.OpenMini},commands);
        wheel.Reset();commands.Clear();Input(0);Input(34);Input(0);
        CollectionAssert.AreEqual(new[]{WheelGesture.HoldMask|34,WheelGesture.HoldMask,WheelGesture.Quieter,WheelGesture.QuickAdd},commands);
    }

    [TestMethod]
    public void OldTestBindingCannotBypassCancellationOrSideButtonRelease(){
        Input(0);Input(2,test:2);Input(0,test:2);
        Assert.IsFalse(commands.Contains(WheelGesture.Test));
        wheel.Reset();commands.Clear();Input(0);Input(2048);Input(0);Input(128,128,0);Input(4);
        Input(0);
        Assert.AreEqual(WheelGesture.Test,commands[0]);
        Assert.AreEqual(WheelGesture.Cancel,commands[^1]);
        Assert.IsFalse(commands.Contains(WheelGesture.Confirm) || commands.Contains(WheelGesture.TestRight));
    }

    [TestMethod]
    public void TenPercentStepsClampAndPulsesUsePreviewGain(){
        Assert.AreEqual(100,WheelGesture.Level(94,WheelGesture.Louder));
        Assert.AreEqual(0,WheelGesture.Level(6,WheelGesture.Quieter));
        Assert.AreEqual(65,WheelGesture.Level(55,WheelGesture.Louder));
        Assert.AreEqual(45,WheelGesture.Level(55,WheelGesture.Quieter));
        var p=new Profile{Mode=OutputMode.XInput,Rumble=80};
        var mix=new RumbleFeedback();
        mix.SetPreview(p,50);
        mix.Test(p,WheelGesture.Motors(WheelGesture.TestLeft),10);
        Assert.AreEqual(0x7000,mix.Output(p,0xffff,11));
        mix.Test(p,WheelGesture.Motors(WheelGesture.TestRight),12);
        Assert.AreEqual(0x0070,mix.Output(p,0xffff,13));
        mix.SetPreview(p,0);
        Assert.AreEqual(0,mix.Output(p,0xffff,14));
        mix.ClosePreview();
        Assert.IsFalse(mix.Testing(p,15));
        Assert.AreEqual(80,mix.Level(p));
        Assert.AreEqual(0x6565,WheelGesture.Motors(WheelGesture.Test));
    }

    [TestMethod]
    public void HeldMaskRoundTripsAndInputLoopAllocatesNothing(){
        int bits=WheelGesture.HoldMask|255;
        Assert.AreEqual((bits,123L),IpcProtocol.DecodePadCommand(IpcProtocol.EncodePadCommand(bits,123)));
        int count=0;
        Action<int> sink=_=>count++;
        void Run(int loops){
            for(int i=0;i<loops;i++){
                wheel.Reset();
                wheel.Navigate(Idle,0,0,sink);
                wheel.Navigate(Idle,64,1,sink);
                wheel.Navigate(Idle,0,2,sink);
                wheel.Navigate(Idle with{LX=240},2,3,sink);
                wheel.Navigate(Idle,6,4,sink);
                wheel.Navigate(Idle,0,5,sink);
            }
        }
        Run(500);
        long start=GC.GetAllocatedBytesForCurrentThread();
        Run(10000);
        long bytes=GC.GetAllocatedBytesForCurrentThread()-start;
        Assert.IsTrue(count>80000);
        Assert.AreEqual(0L,bytes);
    }
}
