using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace D2X;

[TestClass]
public sealed class TouchpadMouseTests
{
    static readonly Frame Up=new(128,128,128,128,0,0,0,0,0,90,false,true,false);
    static Frame One(int x=400,int y=300)=>Up with{Finger=7,TouchX=x,TouchY=y};
    static Frame Two(int x=400,int y=300,int x2=900,int y2=300)=>
        One(x,y) with{Finger2=19,TouchX2=x2,TouchY2=y2};
    readonly TouchpadMouse pad=new();
    readonly Profile p=new(){TouchMouse=true,Mode=OutputMode.XInput};
    TouchDelta Step(Frame f,double dt=.01)=>pad.Apply(f,p,dt);

    [TestMethod]
    public void PrecisionAndAcceleration(){
        p.TouchSensitivity=20;
        Step(One());
        int total=0;
        for(int i=1;i<=10;i++)total+=Step(One(400+i)).X;
        Assert.AreEqual(2,total);
        p.TouchSensitivity=300;
        Assert.AreEqual(3,Step(One(411)).X);
        Assert.IsTrue(Step(One(471)).X>180);
        p.TouchMouse=false;
        Assert.AreEqual(default,Step(One(551)));
    }
    [TestMethod]
    public void ClickEdgeAndPhysicalRelay(){
        Step(One());
        const int held=1<<17;
        var d=Step(One(403) with{Bits=held});
        Assert.AreEqual((byte)1,d.Buttons);Assert.AreEqual(0,d.X);
        for(int i=1;i<=4;i++)Assert.AreEqual(0,Step(One(403+i) with{Bits=held}).X);
        Step(Two(407) with{Bits=held});
        Assert.AreEqual(10,Step(Two(407,300,910) with{Bits=held}).X);
        Assert.AreEqual(8,Step(One(918) with{Finger=19,Bits=held}).X);
        Assert.AreEqual(default,Step(Up));
    }
    [TestMethod]
    public void TapDragAndHandOff(){
        Step(One());Assert.AreEqual((byte)1,Step(Up).Click);
        Assert.AreEqual((byte)1,Step(One()).Buttons);
        Assert.AreEqual(12,Step(Two(412)).X);
        var next=Step(One(901) with{Finger=19});
        Assert.AreEqual(0,next.X);Assert.AreEqual((byte)1,next.Buttons);
        Assert.AreEqual(9,Step(One(910) with{Finger=19}).X);
        Assert.AreEqual(default,Step(Up));
        Step(One());Step(Up);pad.Reset();
        Assert.AreEqual(default,Step(One()));
    }
    [TestMethod]
    public void TapTimingAndTravel(){
        for(int i=0;i<24;i++)Step(One());
        Assert.AreEqual((byte)0,Step(Up).Click);
        Step(One());Step(One(410));Step(One());
        Assert.AreEqual((byte)0,Step(Up).Click);
        Step(One());Step(Up);
        for(int i=0;i<25;i++)Step(Up);
        Assert.AreEqual(default,Step(One()));
        p.TouchTapClick=false;
        Assert.AreEqual(default,Step(Up));
    }
    [TestMethod]
    public void StaggeredTwoFingerTap(){
        Step(One());Step(Two());Step(One(900) with{Finger=19});
        Assert.AreEqual((byte)2,Step(Up).Click);
        Step(Two());Assert.AreEqual((byte)2,Step(Up).Click);
        Step(Two());Step(Two(x2:921));Step(Two());
        Assert.AreEqual((byte)0,Step(Up).Click);
        for(int i=0;i<25;i++)Step(Two());
        Assert.AreEqual((byte)0,Step(Up).Click);
        p.TouchTwoFingerGestures=false;
        Step(Two());Assert.AreEqual(default,Step(Up));
    }
    [TestMethod]
    public void ScrollBothAxesAndLockUntilAllLift(){
        foreach(bool natural in new[]{true,false}){
            p.TouchNaturalScroll=natural;
            Step(Two());
            var move=Step(Two(412,310,912,310));
            Assert.AreEqual(natural?15:-15,move.Wheel);
            Assert.AreEqual(natural?-18:18,move.Horizontal);
            Assert.AreEqual(0,Step(Two(310,310,1014,310)).Zoom);
            Assert.AreEqual(0,Step(One(430)).X);
            Assert.AreEqual(0,Step(One(450)).X);
            Assert.AreEqual((byte)0,Step(Up).Click);
        }
    }
    [TestMethod]
    public void PinchIgnoresCentroidAndSlotChanges(){
        Step(Two());
        Assert.AreEqual(120,Step(Two(360,300,940)).Zoom);
        var swapped=Step(Two(950,330,370,330) with{Finger=19,Finger2=7});
        Assert.AreEqual(default,swapped);
        Assert.AreEqual(-240,Step(Two(450,330,850,330)).Zoom);
        Assert.AreEqual(default,Step(Up));
        Step(Two());Step(Two(340,300,960));pad.Reset();
        Assert.AreEqual(default,Step(Up));
    }
    [TestMethod]
    public void MomentumAndContactBrake(){
        foreach(bool scroll in new[]{false,true}){
            int Distance(int inertia){
                p.TouchInertia=inertia;
                for(int i=0;i<10;i++)Step(scroll?Two(y:300+12*i,y2:300+12*i):One(y:300+12*i));
                int total=0;
                for(int i=0;i<10;i++){
                    var d=Step(Up);total+=scroll?d.Wheel:d.Y;
                }
                Assert.AreEqual(default,Step(One()));
                pad.Reset();Assert.AreEqual(default,Step(Up));
                return total;
            }
            Assert.AreEqual(0,Distance(0));
            int slow=Distance(35);
            Assert.IsTrue(slow>0 && Distance(100)>slow);
        }
    }
    [TestMethod]
    public void AllVirtualLayersAndSideButtons(){
        for(int i=0;i<5;i++){
            var map=new Mapper();
            p.Keys[0]=18+i;p.Alternate[0]=18+(i+1)%5;p.Shift=2;p.Hold[2]=18+i;
            p.Validate();
            Assert.AreEqual((byte)(1<<i),map.Apply(Up with{Bits=1},p,.01).MouseButtons);
            Assert.AreEqual((byte)(1<<((i+1)%5)),map.Apply(Up with{Bits=3},p,.01).MouseButtons);
            Assert.AreEqual((byte)0,map.Apply(Up with{Bits=4},p,.1).MouseButtons);
            Assert.AreEqual((byte)(1<<i),map.Apply(Up with{Bits=4},p,.31).MouseButtons);
            Assert.AreEqual(Profile.Targets[18+i],KeyboardOutput.Labels[MouseOutput.Keys[i]]);
        }
        Assert.AreEqual((128u,1),Native.ButtonEvent(5,true));
        Assert.AreEqual((256u,2),Native.ButtonEvent(6,false));
        Assert.AreEqual((64u,0),Native.ButtonEvent(4,false));
    }
    [TestMethod]
    public void ZoneClickDoesNotLeakWholePadOrShare(){
        p.Keys[23]=19;
        var mapper=new Mapper();
        var act=mapper.Apply(One() with{Bits=1<<17|1<<23},p,.01);
        Assert.AreEqual((byte)2,act.MouseButtons);
        Assert.AreEqual((ushort)0,act.Buttons);
        Assert.AreEqual(default,mapper.Apply(Up,p,.01).MouseButtons);
        Assert.AreEqual(default,mapper.Pointer);
    }
    [TestMethod]
    public void KeyboardVirtualKeysAndGestureOwnership(){
        var events=new List<int>();
        using var kb=new KeyboardOutput((k,d)=>{events.Add(d?k:-k);return true;});
        p.Mode=OutputMode.Keyboard;
        for(int i=0;i<5;i++)p.KeyboardKeys[i]=MouseOutput.Keys[i];
        p.Validate();
        kb.Submit(Up,p,true);
        kb.Submit(Up with{Bits=31},p,true);kb.Submit(Up with{Bits=31},p,true);
        kb.Submit(Up,p,false);
        CollectionAssert.AreEqual(new[]{1,2,4,5,6,-1,-2,-4,-5,-6},events);
        events.Clear();
        kb.Submit(Up,p,true);
        kb.Submit(One(),p,true);kb.Submit(Up,p,true);kb.Submit(One(),p,true);
        kb.Submit(One() with{Bits=1},p,true);kb.Submit(Up with{Bits=1},p,true);
        CollectionAssert.AreEqual(new[]{1,-1,1},events);
        Assert.IsTrue(kb.Reset());
        kb.Submit(Up with{Bits=1},p,true);
        CollectionAssert.AreEqual(new[]{1,-1,1,-1},events);
    }
    [TestMethod]
    public void ResetReleasesDragAndRetriesFailedUp(){
        var events=new List<int>();int failures=1;
        using var mouse=new MouseOutput((k,d)=>{
            if(!d && failures-->0)return false;
            events.Add(d?k:-k);return true;
        });
        var mapper=new Mapper();
        p.Keys[1]=18;
        var held=Up with{Bits=2};
        mouse.Submit(mapper.Apply(held,p,.01).MouseButtons,default);
        mouse.Submit(1,new(Buttons:1));mouse.Submit(1,default);
        Assert.IsFalse(mouse.Reset());
        Assert.IsTrue(mouse.Reset());
        CollectionAssert.AreEqual(new[]{1,-1},events);
        mapper.ResetMouse(held);
        Assert.AreEqual((byte)0,mapper.Apply(held,p,.01).MouseButtons);
        mapper.Apply(Up,p,.01);
        Assert.AreEqual((byte)1,mapper.Apply(held,p,.01).MouseButtons);
    }
    [TestMethod]
    public void FocusResetSuppressesPendingMouseNotGamepadTap(){
        p.Keys[0]=18;p.Hold[0]=22;p.Hold[1]=19;
        var mapper=new Mapper();
        mapper.Apply(Up with{Bits=3},p,.01);
        var tap=mapper.Apply(Up,p,.01);
        Assert.AreEqual((byte)1,tap.MouseButtons);Assert.AreEqual((ushort)4096,tap.Buttons);
        mapper.ResetMouse(Up);
        for(int i=0;i<3;i++){
            var next=mapper.Apply(Up,p,.01);
            Assert.AreEqual((byte)0,next.MouseButtons);
            Assert.AreEqual((ushort)4096,next.Buttons);
        }
    }
    [TestMethod]
    public void SimultaneousGestureAndButtonResetOnFocusLoss(){
        p.Mode=OutputMode.Keyboard;
        p.KeyboardKeys[3]=6;
        var events=new List<int>();
        using var keys=new KeyboardOutput((key,down)=>{events.Add(down?key:-key);return true;});
        keys.Submit(Up,p,true);
        keys.Submit(One(),p,true);
        keys.Submit(Up,p,true);
        var held=One() with{Bits=8};
        keys.Submit(held,p,true);
        keys.Submit(held,p,false);
        keys.Submit(held,p,true);
        keys.Submit(Up,p,true);
        CollectionAssert.AreEqual(new[]{1,-1,1,6,-1,-6},events);
    }
    [TestMethod]
    public void LegacyAndRoundTrip(){
        var legacy=JsonSerializer.Deserialize<Profile>("{}")!;
        legacy.Validate();
        Assert.IsTrue(!legacy.TouchMouse && legacy.TouchSensitivity==100 && legacy.TouchInertia==35 &&
            legacy.TouchTapClick && legacy.TouchTwoFingerGestures && legacy.TouchNaturalScroll);
        legacy.Keys[0]=17;
        var copy=legacy.Copy() with{TouchSensitivity=256,TouchTapClick=false,TouchNaturalScroll=false,TouchTwoFingerGestures=false};
        copy.Keys[0]=22;Assert.AreEqual(17,legacy.Keys[0]);
        var loaded=JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(copy))!;
        loaded.Validate();
        Assert.IsTrue(!loaded.TouchNaturalScroll && !loaded.TouchTapClick && !loaded.TouchTwoFingerGestures &&
            loaded.TouchSensitivity==256 && loaded.Keys[0]==22);
        foreach(int bad in new[]{19,301})Assert.ThrowsExactly<InvalidDataException>(()=>(copy with{TouchSensitivity=bad}).Validate());
    }
    [TestMethod]
    public void NoAllocationsAcrossBothModes(){
        using var mouse=new MouseOutput((_,_)=>true);
        using var keys=new KeyboardOutput((_,_)=>true);
        var map=new Mapper();
        p.Keys[1]=22;
        var keyboard=p.Copy() with{Mode=OutputMode.Keyboard};
        keyboard.KeyboardKeys[0]=6;keyboard.KeyboardKeys[1]=65;
        void Run(int count){
            for(int i=0;i<count;i++){
                Step(One());Step(One(412));Step(Up);
                Step(Two());Step(Two(401,315,901,315));Step(Up);
                Step(Two());Step(Two(320,300,980));Step(Up);
                var o=map.Apply(Up with{Bits=i&2},p,.004);
                mouse.Submit(o.MouseButtons,default);
                keys.Submit(Up with{Bits=i&3},keyboard,true);
            }
        }
        Run(1000);
        long before=GC.GetAllocatedBytesForCurrentThread();
        Run(10000);
        long bytes=GC.GetAllocatedBytesForCurrentThread()-before;
        Console.WriteLine($"10000 touch, mapping and simulated output loops: {bytes} bytes");
        Assert.AreEqual(0L,bytes);
    }
}
