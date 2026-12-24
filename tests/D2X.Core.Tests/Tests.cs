using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Diagnostics;
using System.Collections.Generic;

namespace D2X;

static class Tests
{
    public static int Run(string mode)
    {
        var output=new List<string>();
        void Check(bool ok,string test){
            if(!ok)throw new Exception("FAIL: "+test);
            output.Add("PASS "+test);
        }
        try{
            byte[] b=new byte[64];b[0]=1;b[1]=b[2]=b[3]=b[4]=128;b[8]=8;b[33]=b[37]=128;
            var p=new Profile();
            var m=new Mapper();
            Output Read(){
                if(!Frame.Parse(b,out var f))throw new Exception("USB parse");
                return m.Apply(f,p,.004);
            }
            Check(Read()==default,"neutral");
            var migration=Directory.CreateTempSubdirectory("D2X-import-");
            try{
                string old=migration.CreateSubdirectory("old").FullName, dest=migration.CreateSubdirectory("new").FullName;
                File.WriteAllText(Path.Combine(old,"profiles.json"),"legacy");
                File.WriteAllText(Path.Combine(old,"theme.json"),"old");
                File.WriteAllText(Path.Combine(dest,"theme.json"),"custom");
                File.WriteAllText(Path.Combine(old,"takeover.enabled"),"");
                File.WriteAllText(Path.Combine(old,"startup-permission.txt"),"admin");
                Settings.ImportPrevious(old,dest);
                Check(File.ReadAllText(Path.Combine(dest,"profiles.json"))=="legacy" && File.Exists(Path.Combine(old,"profiles.json")),"copy old profiles without moving them");
                Check(File.ReadAllText(Path.Combine(dest,"theme.json"))=="custom" && !File.Exists(Path.Combine(dest,"takeover.enabled")) &&
                      !File.Exists(Path.Combine(dest,"startup-permission.txt")),"preserve D2X preferences, do not migrate privileges");
                File.Delete(Path.Combine(dest,"profiles.json"));
                Settings.ImportPrevious(old,dest);
                Check(!File.Exists(Path.Combine(dest,"profiles.json")),"do not reimport removed data");
            }finally{migration.Delete(true);}
            {
                var pulse=QuadHaptics.BuildQuadHapticPcm();
                var half=QuadHaptics.BuildQuadHapticPcm(percent:50);
                Check(QuadHaptics.BuildQuadHapticPcm(percent:0).All(v=>v==0),"quad rumble mute");
                Check(Enumerable.Range(0,pulse.Length/2).All(i=>
                    Math.Abs(BitConverter.ToInt16(half,i*2)*2-BitConverter.ToInt16(pulse,i*2))<=1),"quad rumble scales both channels");
                Check(pulse.Length==20160*8 && pulse.Where((_,i)=>i%8<4).All(x=>x==0),"USB haptics keeps front speakers silent");
                Check(pulse.Where((_,i)=>i%8==4).Any(x=>x!=0) && pulse.Where((_,i)=>i%8==6).Any(x=>x!=0),"USB haptics emits left and right PCM");
                Check(QuadHaptics.ReadChannelMask(new QuadHaptics.QuadPcmWaveFormat(48000))==0x33u &&
                    !QuadHaptics.IsQuadraphonic(2,3),"USB haptics quad mask and stereo rejection");
            }
            {
                var pad_nav=new PadInput();
                // Exercise the controller wheel independently of window focus.
                var pad_events=new List<int>();
                var normal=new Profile{Xbox=true};
                var pad_idle=new Frame(128,128,128,128,0,0,0,0,0,100,false,true,false);
                bool Pad(int bits=0,long time=0,bool edge=true,bool overlay=false)=>pad_nav.Read(pad_idle with{Bits=bits},normal,edge,overlay,time);
                pad_nav.Route=new(false,false,true,pad_events.Add);
                {
                    var keys=Shortcut.Defaults();
                    keys[Shortcut.Mini]=1<<10;
                    Check(!PadShortcuts.Valid(keys),"reserve single L1 for navigation");
                    keys[Shortcut.Mini]=1<<11;
                    Check(!PadShortcuts.Valid(keys),"reserve single R1 for navigation");
                    keys[Shortcut.Mini]=(1<<10)|(1<<8);
                    Check(PadShortcuts.Valid(keys),"allow shoulder chord and wheel test");
                    keys=Shortcut.Defaults();
                    var routed=new List<int>();
                    var input=new PadInput();
                    bool ReadAction(int mask,long at)=>input.Read(pad_idle with{Bits=mask},normal,false,false,at);
                    input.Route=new(true,false,false,routed.Add,Cursor:true,FullPanel:true,Bindings:keys);
                    ReadAction(0,0);ReadAction(8,10);ReadAction(12,60);ReadAction(4,90);ReadAction(0,120);
                    ReadAction(4,155);ReadAction(0,180);ReadAction(8,200);ReadAction(0,220);
                    Check(routed.SequenceEqual([PadShortcuts.Command+Shortcut.Return,2,PadShortcuts.Command+Shortcut.Gear]),"bound return chord preserves individual keys");
                    routed.Clear();
                    ReadAction(1<<9,300);ReadAction(0,340);
                    Check(routed.SequenceEqual([PadShortcuts.Command+Shortcut.Resize]),"Options tap with wheel prefix still resizes");
                    keys=Shortcut.Defaults();keys[Shortcut.Resize]=1<<13;keys[Shortcut.Free]=1<<12;
                    input.Route=new(true,false,false,routed.Add,Cursor:true,FullPanel:true,Bindings:keys);
                    routed.Clear();ReadAction(0,350);ReadAction(1<<9,370);ReadAction(0,390);
                    ReadAction(1<<13,400);ReadAction(0,460);ReadAction(1<<12,470);ReadAction(0,520);
                    Check(routed.SequenceEqual([PadShortcuts.Command+Shortcut.Resize,PadInput.SquareDown,PadInput.SquareUp]),"custom resize and free cursor ignore old key");
                    routed.Clear();
                    keys=Shortcut.Defaults();keys[Shortcut.Pause]=(1<<16)|(1<<8);
                    input.Route=new(false,false,false,routed.Add,SteamGuard:true,Bindings:keys);
                    ReadAction(0,600);ReadAction(1<<16,650);
                    Check(!input.OutputFrame.Held(16),"bound Steam prefix withheld");
                    ReadAction(keys[Shortcut.Pause],700);ReadAction(keys[Shortcut.Pause],870);ReadAction(keys[Shortcut.Pause],1100);
                    Check(routed.SequenceEqual([PadShortcuts.Command+Shortcut.Pause]),"bound pause fires once while held");
                    routed.Clear();ReadAction(0,1200);
                    ReadAction(keys[Shortcut.Wheel],1300);ReadAction(keys[Shortcut.Wheel],1465);
                    Check(routed.SequenceEqual([PadShortcuts.Command+Shortcut.Wheel]),"bound wheel opens from game");
                    routed.Clear();keys=Shortcut.Defaults();keys[Shortcut.Test]=1<<10;
                    input.Route=new(true,false,false,routed.Add,Wheel:true,Bindings:keys);
                    ReadAction(0,1600);ReadAction(1<<11,1610);ReadAction(0,1620);ReadAction(1<<10,1640);
                    Check(routed.SequenceEqual([WheelGesture.Test]),"wheel test uses changed shoulder");
                    keys=Shortcut.Defaults();keys[Shortcut.Mini]=(1<<17)|(1<<4);
                    input.Route=new(true,false,false,routed.Add,Cursor:true,FullPanel:true,Bindings:keys);
                    routed.Clear();ReadAction(0,1700);ReadAction(1024,1710);ReadAction(0,1720);ReadAction(2048,1730);ReadAction(0,1740);
                    Check(routed.SequenceEqual([10,11]),"binding route delivers both shoulders");
                    routed.Clear();ReadAction(16,1800);ReadAction(16,1960);ReadAction(16,2200);ReadAction(0,2210);
                    Check(routed.SequenceEqual([4,4]),"dpad chord prefix resumes repeat");
                    routed.Clear();int click=(1<<17)|(1<<23);
                    ReadAction(click,2300);ReadAction(click,2340);ReadAction(click|16,2370);ReadAction(click|16,2540);
                    Check(routed.SequenceEqual([PadShortcuts.Command+Shortcut.Mini]),"touchpad zone preserves physical chord timing");
                }
                var wheelPad=new PadInput();
                var inputs=new List<int>();
                wheelPad.Route=new(false,false,true,inputs.Add,Shortcut:WheelShortcut.PsOptions);
                bool WheelFrame(int bits,long time,byte x=128,byte y=128,byte right=128)=>
                    wheelPad.Read(pad_idle with{Bits=bits,LX=x,LY=y,RY=right},normal,true,false,time);
                const int wheelChord=(1<<16)|(1<<9);
                Check(!WheelFrame(0,0) && WheelFrame(wheelChord,1) && WheelFrame(wheelChord,119) && inputs.Count==0,"wheel wheelChord debounce");
                Check(WheelFrame(wheelChord,121) && WheelFrame(wheelChord,160) && inputs.SequenceEqual([WheelGesture.Open]),"wheel shortcut once");
                wheelPad.Route=wheelPad.Route with{Panel=true,Wheel=true};
                Check(WheelFrame(2,161) && WheelFrame(0,162) && inputs.Count==1,"wheel ignores held opening keys");
                WheelFrame(0,170,128,0);WheelFrame(0,180,128,0);WheelFrame(0,190);
                Check(inputs.Skip(1).SequenceEqual([WheelGesture.Select,WheelGesture.Aim,WheelGesture.Confirm]),"wheel stick up and neutral commits once");
                wheelPad.Route=wheelPad.Route with{};WheelFrame(0,195);
                WheelFrame(0,200,240,190);WheelFrame(4,201);
                Check(inputs[^3]==WheelGesture.Select+2 && (inputs[^2]&WheelGesture.Aim)!=0 && inputs[^1]==(WheelGesture.HoldMask|4),"wheel cancel overrides return");
                WheelFrame(0,202);
                Check(inputs[^2]==WheelGesture.HoldMask && inputs[^1]==WheelGesture.Cancel,"wheel exits on circle release");
                wheelPad.Route=wheelPad.Route with{};WheelFrame(0,290);
                WheelFrame(0,300,right:0);WheelFrame(0,330,right:0);
                Check(inputs.Count(v=>v==WheelGesture.Louder)==1,"wheel level rate limit");
                wheelPad.Route=wheelPad.Route with{Panel=false,Wheel=false,Shortcut=WheelShortcut.Off};
                Check(WheelFrame(4,380) && !WheelFrame(0,390) && !WheelFrame(wheelChord,400) && !WheelFrame(wheelChord,800),
                    "wheel drains held keys and honors disabled shortcut");
                var steamPad=new PadInput();
                var steamActions=new List<int>();
                const int psBit=1<<16;
                steamPad.Route=new(false,false,false,steamActions.Add,Shortcut:WheelShortcut.PsOptions,
                    QuickMask:psBit|1<<8,SteamGuard:true);
                bool SteamFrame(int bits,long time,byte rx=128,byte lt=0)=>
                    steamPad.Read(pad_idle with{Bits=bits,RX=rx,LT=lt},normal,false,false,time);
                Check(!SteamFrame(0,0) && !SteamFrame(psBit,10,168) && !steamPad.OutputFrame.Held(16) &&
                    steamPad.OutputFrame.RX==168,"Steam: PS prefix withheld without freezing sticks");
                Check(SteamFrame(wheelChord,250) && SteamFrame(wheelChord,390) && SteamFrame(psBit,420) &&
                    !SteamFrame(0,470) && !steamPad.OutputFrame.Held(16) && steamActions.SequenceEqual([WheelGesture.Open]),
                    "Steam: slow PS then Options opens only wheel and consumes release");
                SteamFrame(psBit,500);SteamFrame(0,520);
                var steamMap=new Mapper();
                Check(steamPad.OutputFrame.Held(16) && (steamMap.Apply(steamPad.OutputFrame,normal,.004).Buttons&0x400)!=0 &&
                    !SteamFrame(0,600) && !steamPad.OutputFrame.Held(16),"Steam: single PS tap sent on release then released");
                Check(!SteamFrame(psBit,700) && SteamFrame(psBit|1<<8,735) && SteamFrame(psBit|1<<8,930) &&
                    steamActions.SequenceEqual([WheelGesture.Open,PadInput.Quick]),"Steam: custom PS panel chord isolated");
                steamPad.Route=steamPad.Route with{Panel=true};
                SteamFrame(0,950);Check(SteamFrame(2,960,183),"Steam: panel owns input");
                steamPad.Route=steamPad.Route with{Panel=false};
                Check(SteamFrame(0,970,165) && SteamFrame(0,980,128,70) && !SteamFrame(0,990) && !SteamFrame(2,1000),
                    "Steam: stick and triggers must return before game resumes");
                SteamFrame(0,1010);SteamFrame(psBit,1020);SteamFrame(psBit|2,1040);
                Check(steamPad.OutputFrame.Bits==(psBit|2),"Steam: unrelated PS combination preserved");
                steamPad.Route=steamPad.Route with{SteamGuard=false};
                SteamFrame(0,1060);SteamFrame(psBit,1070);
                Check(steamPad.OutputFrame.Held(16),"Steam: opt out restores immediate PS");
                var quickInput=new PadInput();
                int quickChord=PadInput.QuickBits(17,8,WheelShortcut.PsOptions);
                var quickEvents=new List<int>();
                quickInput.Route=new(false,false,false,quickEvents.Add,QuickMask:quickChord);
                bool QuickFrame(int bits,long tick,bool bar=false)=>quickInput.Read(pad_idle with{Bits=bits},normal,false,bar,tick);
                Check(quickChord==(1<<17|1<<8) && PadInput.QuickBits(16,9,WheelShortcut.PsOptions)==0 &&
                    PadInput.QuickBits(17,17,WheelShortcut.Off)==0 && PadInput.QuickBits(18,7,WheelShortcut.MuteHold)==0,
                    "quick chord rejects duplicate and wheel conflicts");
                Check(!QuickFrame(quickChord,0) && !QuickFrame(0,5) && !QuickFrame(1<<17,10) &&
                    QuickFrame(quickChord,30) && QuickFrame(quickChord,110) && !QuickFrame(0,120) && quickEvents.Count==0,
                    "quick chord requires neutral then deliberate hold on standard pad");
                Check(QuickFrame(quickChord|1<<23,200) && QuickFrame(quickChord|1<<23,360) && QuickFrame(quickChord,650) &&
                    QuickFrame(1<<8,680) && !QuickFrame(0,700) && quickEvents.SequenceEqual([PadInput.Quick]),
                    "quick chord handles touch zones fires once and drains release");
                QuickFrame(quickChord,710);QuickFrame(quickChord,890,true);QuickFrame(quickChord,1100);QuickFrame(0,1110);
                Check(quickEvents.Count==1,"quick chord does not leak through overlay");
                quickInput.Route=quickInput.Route with{Panel=true,Cursor=true};
                QuickFrame(0,1120);QuickFrame(quickChord,1150);QuickFrame(quickChord,1350);QuickFrame(0,1400);
                Check(quickEvents.SequenceEqual([PadInput.Quick,PadInput.Quick]),"quick chord closes without second button action");
                quickInput.Route=quickInput.Route with{Listen=true};
                QuickFrame(0,1410);QuickFrame(quickChord,1430);QuickFrame(quickChord,2000);
                Check(quickEvents[^1]==PadInput.Ambiguous,"mapping listener owns quick chord");
                b[10]=0x10;
                Check(Frame.Parse(b,out var fn) && fn.Held(19),"USB Edge left Fn");
                b[10]=0x20;
                Check(Frame.Parse(b,out var rightFn) && rightFn.Held(20),"USB Edge right Fn");
                b[10]=0;
                Check(!Pad() && Pad(fn.Bits) && Pad(fn.Bits) && pad_events.SequenceEqual([PadInput.Quick]),"Fn press once");
                Check(!Pad() && !Pad(rightFn.Bits,edge:false) && pad_events.Count==1,"ignore non-Edge Fn");
                normal.Keys[19]=1;
                Check(!Pad() && !Pad(fn.Bits) && pad_events.Count==1,"respect custom Fn");
                normal.Keys[19]=0;
                Check(!Pad() && !Pad(fn.Bits,overlay:true) && pad_events.Count==1,"Game Bar retains control");
                pad_nav.Route=new(true,false,true,pad_events.Add);
                Check(Pad(2) && Pad() && Pad(2) && pad_events.Last()==1,"ignore held cross until release");
                pad_events.Clear();
                Pad();Pad(1<<8,0,false);Pad(1<<8,550,false);Pad();Pad(1<<8,700);
                Check(pad_events.SequenceEqual([8,8]),"Create only once per press on DualSense and Edge");
                pad_events.Clear();
                Pad();Pad(32);Pad(32,300);Pad(32,390);
                Check(pad_events.SequenceEqual([5,5]),"repeat directions only");
                pad_events.Clear();
                pad_nav.Route=new(true,false,false,pad_events.Add,Cursor:true);
                void PointStick(byte x,byte y,long time)=>pad_nav.Read(pad_idle with{LX=x,LY=y},normal,true,false,time);
                PointStick(245,128,0);PointStick(230,128,1);PointStick(128,128,2);PointStick(147,127,3);
                Check(pad_events.Count==0,"cursor arms from neutral and ignores drift");
                PointStick(245,41,5);PointStick(246,41,7);PointStick(128,128,9);
                Check(pad_events.SequenceEqual([PadInput.StickSample+(41<<8)+245,PadInput.StickSample+0x8080]),
                    "cursor samples preserve diagonal and neutral without dpad repeats");
                Pad(1<<7,20);Pad(0,22);
                Check(pad_events.Last()==7,"cursor route keeps dpad");
                pad_events.Clear();
                Pad(1,30);Pad(1,70);Pad(0,320);
                Check(pad_events.SequenceEqual([PadInput.SquareDown,PadInput.SquareUp]),"square sends one press and release");
                Pad(1,350);Pad(1,355,overlay:true);
                Check(pad_events.Last()==PadInput.SquareCancel,"square cancels on overlay");
                pad_events.Clear();
                pad_nav.Route=new(true,false,false,pad_events.Add,Cursor:true,FullPanel:true,Preview:true);
                Pad();Pad(8,10);Pad(12,60);Pad(12,200);Pad(4,210);Pad(0,220);
                Pad(4,250);Pad(12,280);Pad(0,300);
                Pad(12,330);Pad(0,350);
                Check(pad_events.SequenceEqual([PadInput.ReturnToGame,PadInput.ReturnToGame,PadInput.ReturnToGame]),
                    "return chord both orders and simultaneous fire once without singles");
                Check(pad_nav.TakePresses(out var orderedTaps)==12 && orderedTaps.SequenceEqual([8,4,4,8,12]),
                    "ordered taps between preview frames preserve repeated buttons");
                pad_events.Clear();
                Pad(4,360);Pad(0,380);Pad(8,400);Pad(8,560);Pad(0,570);
                Check(pad_events.SequenceEqual([2,3]),"return chord keeps individual circle and triangle");
                pad_nav.Route=new(true,false,false,pad_events.Add,Cursor:true);
                Pad();Pad(12,580);Pad(0,590);
                Check(pad_events.Last()==2,"return chord disabled on compact panel");
                pad_nav.Route=new(true,false,false,pad_events.Add,Cursor:true);
                pad_events.Clear();
                void ScrollStick(byte y,long time)=>pad_nav.Read(pad_idle with{RY=y},normal,true,false,time);
                ScrollStick(250,400);ScrollStick(128,410);ScrollStick(150,420);
                Check(pad_events.Count==0,"right stick waits for neutral and ignores drift");
                ScrollStick(250,430);ScrollStick(250,432);ScrollStick(5,440);ScrollStick(127,441);
                Check(pad_events.SequenceEqual([PadInput.ScrollSample+250,PadInput.ScrollSample+5,PadInput.ScrollSample+128]),
                    "right stick scroll samples preserve direction and stop");
                pad_events.Clear();
                pad_nav.Route=new(true,false,false,pad_events.Add,Preview:true,TestSticks:true);
                Pad();pad_nav.Read(pad_idle with{LX=0,RY=255},normal,true,false,10);
                Check(pad_events.Count==0,"axis preview ignores stick navigation");
                Pad(16);Check(pad_events.SequenceEqual([4]),"axis preview retains d-pad");
                pad_events.Clear();
                pad_nav.Route=new(true,false,true,pad_events.Add,Preview:true,TestSticks:true,PreviewOnly:true);
                Pad();Pad(1<<19);Pad(1<<10);Pad(32);Pad(1<<8);
                var heldAxes=pad_idle with{LT=255,RT=255,LX=0,RY=255};
                Check(pad_nav.Read(heldAxes,normal,true,false,42) && pad_events.Count==0,"exclusive preview blocks navigation and Fn");
                pad_nav.Read(heldAxes with{Bits=4},normal,true,false,50);
                pad_nav.Read(heldAxes with{Bits=4},normal,true,false,61);
                Check(pad_events.SequenceEqual([2]),"circle returns once while holding both triggers");
                pad_nav.Route=new(true,false,true,pad_events.Add);
                Pad(4);Pad();Pad(32);
                Check(pad_events.SequenceEqual([2,5]),"navigation resumes after release");
                Check(AxisSample.From(pad_idle with{LX=0,LY=47,RX=255,RY=58,LT=61,RT=180,Bits=123})==
                    new AxisSample(0,47,255,58,61,180),"preview forwards only six analog channels");
                pad_events.Clear();
                pad_nav.Route=new(true,false,true,pad_events.Add,Preview:true,PreviewOnly:true,FullPanel:true,KeyTest:true);
                Pad();Pad(2);Pad(12);Pad(1<<19);Pad(0);Pad(4,10);Pad(4,650);
                Check(pad_events.Count==0 && (pad_nav.TakePresses(out _) & 14)==14,"preview records buttons but blocks hotkeys and short circle");
                Pad(4,760);Pad(4,1800);
                Check(pad_events.SequenceEqual([2]),"hold circle exits key preview once");
                pad_events.Clear();
                pad_nav.Route=new(true,true,true,pad_events.Add);
                Pad(2);Pad();Pad(4);Pad(4);
                Check(pad_events.SequenceEqual([2]),"listen physical Circle without capturing confirm");
                Pad();Pad(1<<8);Check(pad_events.Last()==8,"listen to Create without toggling rail");
                Pad();Pad(6);
                Check(pad_events.Last()==PadInput.Ambiguous,"reject ambiguous chords");
                Pad();Pad((1<<17)|(1<<23));
                Check(pad_events.Last()==23,"identify touch zone");
                Check(PadInput.Buttons(pad_idle with{LT=12,RT=150,Bits=3<<14})==1<<15,"analog trigger threshold");
                pad_nav.Route=new(false,false,true,pad_events.Add);
                Check(Pad(2) && !Pad() && !Pad(2),"drain held input before game resumes");
            }
            var startLight=BranchLight.At(0);
            var q1Light=BranchLight.At(70);
            var q2Light=BranchLight.At(140);
            var q3Light=BranchLight.At(210);
            var arrivedLight=BranchLight.At(280);
            double firstStep=q1Light.advance-startLight.advance;
            double midStep=q3Light.advance-q2Light.advance;
            double endStep=arrivedLight.advance-q3Light.advance;
            Check(startLight==(0d,1d,0d,0d) && firstStep<endStep && endStep<midStep && q2Light.textMix==0 &&
                arrivedLight.advance==1 && arrivedLight.textMix>.99,
                "branch slow-fast-gently-slower sweep with end faster than start");
            var dark1=BranchLight.At(345);var peak1=BranchLight.At(420);
            var dark2=BranchLight.At(500);var peak2=BranchLight.At(580);
            var restLight=BranchLight.At(640);
            Check(Math.Abs(dark1.lit-.75)<.01 && dark1.flash<.01 && dark1.textMix>.99 &&
                peak1.lit>.99 && peak1.flash>.34 && peak1.textMix>.99 &&
                Math.Abs(dark2.lit-.75)<.01 && dark2.flash<.01 && dark2.textMix>.99 &&
                peak2.lit>.99 && peak2.flash>.34 && peak2.textMix>.99 &&
                restLight.lit>.99 && restLight.flash<.001 && restLight.textMix>.99,
                "branch two 75%-100% flashes and lit rest");
            Check(BranchMath.NearestBranchSlots([52d,212d],[50d,130d,210d]).SequenceEqual([1,2]) &&
                BranchMath.NearestBranchSlots([125d],[50d,130d,210d]).SequenceEqual([1]) &&
                BranchMath.NearestBranchSlots([48d,132d,268d],[50d,128d,206d,284d]).SequenceEqual([0,1,2]),
                "branch packing never leaves a gap within a column");
            Check(BranchMath.NearestBranchSlots([129d,215d],[50d,130d,210d]).SequenceEqual([1,2]) &&
                BranchMath.NearestBranchSlots([50d,285d],[91d,169d]).SequenceEqual([0,1]),
                "nearest contiguous block retains lower placement and pairs two rows");
            foreach(var sonyMode in new[]{OutputMode.DSE,OutputMode.DS5}){
                var requestedSony=new Profile{Mode=sonyMode};
                var denied=new VirtualSense.ElevationRequired();
                Check(Status.AdminFailure(requestedSony,denied,OutputMode.Direct)==sonyMode,"admin missing target "+sonyMode);
                var managedSony=requestedSony.Effective(manage:true,paused:false);
                Check(managedSony.Managed && !Engine.CanFallback(managedSony,denied) &&
                    Status.AdminFailure(managedSony,denied,OutputMode.Direct)==sonyMode &&
                    Status.AdminFailure(managedSony,denied,OutputMode.XInput)==null,"admin denial never creates Xbox "+sonyMode);
                Check(Engine.CanFallback(managedSony,new IOException("HIDMaestro")) &&
                    !Engine.CanFallback(requestedSony,new IOException("HIDMaestro")),"driver fallback requires management "+sonyMode);
                Check(Status.AdminFailure(requestedSony,new IOException(denied.Message),OutputMode.Direct)==null &&
                    Status.AdminFailure(requestedSony with{Managed=true},new IOException("HIDMaestro"),OutputMode.XInput)==null,
                    "elevated driver failure is not elevation denial "+sonyMode);
                Check(Status.AdminFailure(requestedSony,denied,sonyMode)==null &&
                    Status.AdminFailure(requestedSony.Effective(true,true),denied,OutputMode.Direct)==null,"admin ready or paused "+sonyMode);
                var deniedState=new Status(Raw:new Frame()){AdminMode=sonyMode};
                Check(deniedState.DisplayMode==sonyMode && !deniedState.Virtual &&
                    ProtocolColors.TrayIconName(deniedState,false)=="Waiting","admin Sony icon with waiting tray "+sonyMode);
                Check(deniedState.NeedsAdmin && !(deniedState with{Raw=null}).NeedsAdmin &&
                    !(deniedState with{Released=true}).NeedsAdmin,"admin requires connected, unreleased input "+sonyMode);
            }
            Check(!new Status().NeedsAdmin && new[]{OutputMode.XInput,OutputMode.DS4,OutputMode.Direct,OutputMode.Keyboard}
                .All(x=>Status.AdminFailure(new Profile{Mode=x},new VirtualSense.ElevationRequired(),OutputMode.Direct)==null),
                "no admin notification for non-Sony targets");
            foreach(bool lampBt in new[]{false,true}){
                int seqLamp=0;
                var lamp=new ModeLamp();
                var writes=new System.Collections.Generic.List<int>();
                void CaptureLed(byte[] data){
                    int offset=lampBt?3:1;
                    if(data[offset]!=0 || data[offset+1]!=4 || data.Length!=(lampBt?78:48) ||
                        lampBt && BitConverter.ToUInt32(data,74)!=Reports.Crc(0xa2,data.AsSpan(0,74)))
                        throw new InvalidDataException("lamp packet");
                    writes.Add((data[offset+44]<<16)|(data[offset+45]<<8)|data[offset+46]);
                }
                long stamp=0;
                foreach(var lampMode in new[]{OutputMode.Direct,OutputMode.XInput,OutputMode.DS4,OutputMode.DS5,OutputMode.DSE,OutputMode.Keyboard,OutputMode.Direct}){
                    writes.Clear();
                    for(int i=0;i<1000;i++)lamp.Update(lampMode,true,lampBt,stamp++,CaptureLed,ref seqLamp);
                    int color=ModeLamp.Color(lampMode,true);
                    Check(writes.SequenceEqual(stamp==1000?new[]{color}:new[]{color,0,color,0,color}) && !lamp.Pending(lampMode,stamp),
                        $"lampMode lighting {lampMode} BT={lampBt} steady after two flashes");
                }
                writes.Clear();
                lamp.Update(OutputMode.DS4,false,lampBt,stamp++,CaptureLed,ref seqLamp);
                for(int i=0;i<1000;i++)lamp.Update(OutputMode.XInput,false,lampBt,stamp++,CaptureLed,ref seqLamp);
                Check(writes.SequenceEqual([0xF47F82,0x16AF57,0,0x16AF57,0,0x16AF57]),"lamp cancels obsolete flash sequence");
                writes.Clear();lamp.RetrySteady(OutputMode.Direct,stamp);
                lamp.Update(OutputMode.Direct,true,lampBt,stamp+1499,CaptureLed,ref seqLamp);
                lamp.Update(OutputMode.Direct,true,lampBt,stamp+1500,CaptureLed,ref seqLamp);
                Check(writes.SequenceEqual([0x9750ED]) && !lamp.Pending(OutputMode.Direct,stamp+2000),"lamp retry backoff returns to steady violet");
            }
            Check(ModeLamp.Color(OutputMode.Direct,false)==0x9750ED && ModeLamp.Color(OutputMode.Direct,true)==0x9750ED &&
                ModeLamp.Color(OutputMode.DS5,false)==0x2882ED,"direct light stays violet and DS5 stays blue");
            var timedOut=new System.Threading.CancellationTokenSource();
            timedOut.Cancel();InputStream.Rearm(ref timedOut);
            Check(!timedOut.IsCancellationRequested && timedOut.TryReset(),"cancelled HID timeout replaced");timedOut.Dispose();
            Check(!DirectPanelReader.Stalled(0,60) && !DirectPanelReader.Stalled(0,749) && DirectPanelReader.Stalled(0,750),"direct ignores isolated timeout");
            Check(Engine.BluetoothDelay(100,100)==6 && Engine.BluetoothDelay(103,100)==3 && Engine.BluetoothDelay(106,100)==0,"bluetooth lamp and feedback spacing");
            Check(Takeover.Obsolete(2,false,72,72) && Takeover.Obsolete(3,false,0,72) && !Takeover.Obsolete(2,true,72,72) &&
                !Takeover.Obsolete(32,false,72,72) && !Takeover.Obsolete(2,false,72,99),"only missing uninstalled HidHide driver and matching owner permit stale journal cleanup");
            Check(!DirectPanelReader.NeedShared(true,50,0) && DirectPanelReader.NeedShared(false,0,0) &&
                DirectPanelReader.NeedShared(true,96,0) && !DirectPanelReader.NeedShared(true,120,100),"direct shared fallback on stalled input and registration failure");
            var directCommands=new List<int>();
            var directPad=new PadInput{Route=new(true,false,false,directCommands.Add,Preview:true,Cursor:true,FullPanel:true)};
            var native=new Profile{Mode=OutputMode.Direct};
            var neutralDirect=new Frame(128,128,128,128,0,0,0,0,0,86,false,true,false);
            directPad.Read(neutralDirect,native,true,false,0);
            directPad.Read(neutralDirect with{Bits=2},native,true,false,16);
            directPad.Read(neutralDirect,native,true,false,32);
            directPad.Read(neutralDirect with{LX=240},native,true,false,55);
            Check(directCommands.Contains(1) && directCommands.Any(i=>(i&PadInput.StickSample)!=0),"direct panel confirm and pointer without mapped output");
            var original=new Profile{Exclusive=true,Left=23};
            var managed=original.Effective(true,false);
            Check(!managed.Managed && managed.Mode==OutputMode.Direct && !managed.Exclusive && managed.Left==23 && !original.Virtual && original.Exclusive,"direct overrides takeover, preserve profile");
            using(var releasedEngine=new Engine()){
                releasedEngine.Desired=managed;
                Check(SpinWait.SpinUntil(()=>releasedEngine.Current.Released,1500) && releasedEngine.Current.Raw==null && !releasedEngine.Current.Managed && !releasedEngine.Current.Virtual,"direct engine releases device without opening HID");
            }
            Check(!original.Effective(true,true).Managed && !original.Effective(true,true).Virtual,"pause bypasses filter");
            foreach(var protocol in new[]{OutputMode.DS4,OutputMode.DS5,OutputMode.DSE,OutputMode.XInput})
                Check((original with{Mode=protocol}).Effective(true,false).Mode==protocol,"managed "+protocol);
            const string id=@"HID\VID_054C&PID_0DF2&MI_03\9&AB&0&0000";
            Check(Takeover.DeviceId(@"\\?\hid#vid_054c&pid_0df2&mi_03#9&ab&0&0000#{guid}")==id,"HID instance selection");
            var owned=HideChange.Plan(id,"app",["other"],[],false,false);
            Check(owned.AddApp && owned.Activate && owned.Remove(["other",id,"new"],id).SequenceEqual(["other","new"]),"remove own rule only");
            var shared=HideChange.Plan(id,"app",["APP"],["other"],true,false);
            Check(!shared.AddApp && !shared.Activate,"preserve previous app and active flag");
            bool Rejected(string[] ids,bool active,bool inverse){
                try{HideChange.Plan(id,"app",[],ids,active,inverse);return false;}catch(IOException){return true;}
            }
            Check(Rejected(["other"],false,false) && Rejected([],true,true) && Rejected([id+"!1"],true,false),"reject inactive rules, inverse and session conflict");
            b[8]=0x21;b[5]=255;b[9]=0x11;
            Check(Read()==new Output(0x1129,255,0,0,0,0,0),"USB Cross, diagonal, Create, LB, LT");
            p.Keys[1]=2;
            Check(Read().Buttons==0x2129,"remap");
            b[1]=0;b[2]=0;b[3]=255;
            Check(Read().LX< -23000 && Read().LY>23000 && Read().RX==32767,"radial dead zone and axes");
            b[18]=64;b[19]=6;p.Gyro=1;
            Check(Read().RX<21000,"gyro stick");
            p.Gyro=3;Check(Read().DX<0,"gyro mouse");
            b[10]=0xc0;p.Keys[21]=4;p.Keys[22]=3;
            Check((Read().Buttons&0xc000)==0xc000,"Edge paddles");
            var bt=new byte[78];bt[0]=0x31;b.AsSpan(1).CopyTo(bt.AsSpan(2));
            BitConverter.GetBytes(Reports.Crc(0xa1,bt.AsSpan(0,74))).CopyTo(bt,74);
            Check(Frame.Parse(bt,out var f)&&f.BT&&f.Full&&f.Held(1)&&f.LT==255,"Bluetooth full report");
            bt[11]^=1;Check(!Frame.Parse(bt,out _) && !Frame.Parse(b.AsSpan(0,5),out _),"corrupt and short packets");
            Array.Clear(bt);bt[0]=1;bt[5]=0x28;bt[8]=187;
            Check(Frame.Parse(bt,out f)&&!f.Full&&f.Held(1)&&f.LT==187 && Frame.Parse(bt.AsSpan(0,10),out f) && f.BT,"Bluetooth simple report");
            Check(Reports.Crc((byte)'1',"23456789"u8)==0xcbf43926u,"CRC32 reference");
            var data=Reports.Make(true,1,p,0xffff,true,true,true);
            Check(data.Length==78 && data[5]==204 && data[6]==204 && data[1]==16,"BT feedback");
            var triggerPair=new TriggerPair(true,new(TriggerStyle.Progressive,20,100),new(TriggerStyle.Pulse,50,60,17));
            var game=new Profile{Mode=OutputMode.XInput,Resistance=2,Rumble=100};
            {
                var mixer=new RumbleFeedback();
                var owner=game with{Rumble=0};
                var other=game with{Rumble=60};
                const int rawMotors=0xc864;
                Check(mixer.Output(owner,rawMotors,0)==0,"rumble saved zero suppresses game");
                foreach(int percent in new[]{0,5,25,50,80,100}){
                    mixer.SetPreview(owner,percent);
                    int scaled=mixer.Output(owner,rawMotors,1);
                    var usbReport=Reports.MakeScaled(false,0,owner,scaled,false,false,true);
                    var btReport=Reports.MakeScaled(true,0,owner,scaled,false,false,true);
                    Check(usbReport[3]==percent && usbReport[4]==2*percent &&
                        btReport[5]==percent && btReport[6]==2*percent &&
                        Reports.Crc(0xa2,btReport.AsSpan(0,74))==BitConverter.ToUInt32(btReport,74),
                        "rumble USB and BT "+percent+"%");
                }
                mixer.SetPreview(owner,25);
                mixer.Test(owner,0x6565,1000);
                Check(mixer.Output(owner,rawMotors,1001)==0x1919 && owner.Rumble==0,"rumble R1 uses unsaved wheel level");
                mixer.SetPreview(owner,80);
                Check(mixer.Output(owner,rawMotors,1349)==0x5050 && mixer.Output(owner,rawMotors,1350)==0xa050,
                    "rumble pulse tracks changes and returns to game");
                Check(mixer.Output(other,rawMotors,1100)==0x783c,"rumble preview stays with current snapshot");
                mixer.SetPreview(owner,0);
                Check(mixer.Output(owner,rawMotors,1100)==0,"rumble preview zero stops pulse");
                mixer.ClosePreview();
                mixer.SetPreview(game,20);
                mixer.Test(game,0x6565,1500);
                mixer.ClosePreview();
                Check(mixer.Output(game,rawMotors,1501)==rawMotors,"rumble cancel restores game immediately");
            }
            var custom=game with{TriggerEffects=triggerPair};
            var savedEffects=System.Text.Json.JsonSerializer.Deserialize<Profile>(System.Text.Json.JsonSerializer.Serialize(custom,Settings.Format))!;
            savedEffects.Validate();
            Check(savedEffects.Effective(false,false).Adaptive==triggerPair && game.TriggerEffects==null,"per-profile triggers saved independently");
            var overridePair=triggerPair with{Left=new(TriggerStyle.Constant)};
            Check(custom.Effective(true,false,overridePair).Adaptive==overridePair && custom.Effective(true,false,TriggerPair.Default).Adaptive==triggerPair,"trigger override priority and restore");
            Check(custom.Effective(false,true).Adaptive==null && (custom with{Mode=OutputMode.Keyboard}).Effective(false,false).Adaptive==null,"profile triggers released");
            var on=game.Effective(true,false,triggerPair);
            Check(on.HasResistance && game.Adaptive==null && TriggerPair.Parse(System.Text.Json.JsonSerializer.Serialize(triggerPair))==triggerPair,"trigger preference round trip and profile isolation");
            var effect=Reports.Make(false,0,on,0x7500,false,true,true);
            Check(effect[11]==0x26 && effect[12]==224 && effect[13]==3 && effect[20]==17,"right pulse zones and Hz");
            Check(effect[22]==0x21 && effect[23]==252 && effect[24]==3 && (effect[28]&56)==56,"left progressive ramp");
            Check(effect[3]==0 && effect[4]==117 && Reports.Make(false,0,on,0x0075,false,false,true)[3]==117,"isolated test motors");
            var wire=Reports.Make(true,2,on,0x7500,false,true,true);
            Check(wire.AsSpan(3,47).SequenceEqual(effect.AsSpan(1)) && Reports.Crc(0xa2,wire.AsSpan(0,74))==BitConverter.ToUInt32(wire,74),"trigger BT framing and checksum");
            var off=Reports.Make(false,0,game.Effective(false,false,TriggerPair.Default with{Enabled=true}),0,false,true,false);
            Check(off[11]==5 && off[22]==5,"global off overrides local resistance");
            Check(Reports.Make(false,0,game.Effective(false,false,TriggerPair.Default),0,false,true,false)[13]==120,"restore per application resistance");
            Check(game.Effective(true,true,triggerPair).Adaptive==null && new Profile().Effective(true,false,triggerPair).Adaptive==null &&
                new Profile{Mode=OutputMode.Keyboard}.Effective(false,false,triggerPair).Adaptive==null,"pause direct keyboard no trigger override");
            Check(!(triggerPair.Left with{Strength=255}).Valid && !(triggerPair.Right with{Frequency=0}).Valid,"invalid trigger bounds");
            const string gameBin=@"D:\Games\极光远征\Binaries\Win64\Aurora-Win64-Shipping.exe";
            Check(ApplicationNames.Choose(gameBin,"极光远征","Studio")=="极光远征","prefer application description");
            Check(ApplicationNames.Choose(gameBin,"Aurora-Win64-Shipping.exe","Aurora")=="Aurora","replace process filename with product");
            Check(ApplicationNames.Choose(gameBin,null,null)=="极光远征","game directory fallback skips binary folders");
            var s=new Settings();s.Profiles.Add(new(){Exe=@"C:\Games\Test.exe",Xbox=true});
            Check(s.Match(@"c:\games\TEST.exe").Xbox && !s.Match(@"D:\Games\Test.exe").Xbox,"exact path / fallback");
            s.KeepRunning=true;
            Check(s.Resolve("",s.Profiles[1],_=>true).Xbox && !s.Resolve("",s.Profiles[1],_=>false).Xbox,"process lifetime");
            s.Auto=false;
            Check(!s.Resolve(s.Profiles[1].Exe,s.Profiles[1],_=>true).Xbox,"disabled auto");
            var layers=new Profile{Shift=11};
            layers.Alternate[1]=4;layers.Keys[10]=0;
            var layered=new Mapper();
            var cross=new Frame(128,128,128,128,0,0,2,0,0,100,false,true,false);
            Check(layered.Apply(cross with {Bits=1026},layers,.002).Buttons==0x8000,"shift chord");
            layers.Hold[1]=3;
            Check(layered.Apply(cross,layers,.1).Buttons==0 && layered.Apply(cross,layers,.31).Buttons==0x4000 &&
                  layered.Apply(cross with {Bits=0},layers,.01).Buttons==0,"hold without extra tap");
            layered.Apply(cross,layers,.06);
            Check(layered.Apply(cross with {Bits=0},layers,.01).Buttons==0x1000,"short tap");
            var keysProfile=new Profile{Mode=OutputMode.Keyboard,Exclusive=true,Trigger=10};
            keysProfile.KeyboardKeys[0]=keysProfile.KeyboardKeys[1]='K';
            keysProfile.KeyboardKeys[14]=32;
            var kb=keysProfile.Effective(true,false);
            Check(!kb.Managed && !kb.Virtual && !kb.Exclusive && kb.Mode==OutputMode.Keyboard && kb.Effective(true,true).Mode==OutputMode.Direct,"keyboard and pause outside virtual takeover");
            keysProfile.KeyboardKeys[1]='P';
            Check(kb.KeyboardKeys[1]=='K' && kb.Keys[1]==1,"independent keyboard and controller mappings");
            var events=new List<int>();
            var neutral=cross with{Bits=0};
            using(var writer=new KeyboardOutput((k,down)=>{events.Add(down?k:-k);return true;})){
                writer.Submit(cross,kb,true);
                writer.Submit(neutral,kb,true);
                Check(events.Count==0,"ignore buttons held when switching");
                writer.Submit(cross,kb,true);writer.Submit(cross,kb,true);
                writer.Submit(cross with{Bits=3},kb,true);
                writer.Submit(cross with{Bits=1},kb,true);
                Check(events.SequenceEqual(new[]{75}),"one down, two sources share one key");
                writer.Submit(neutral,kb,true);
                Check(events.SequenceEqual(new[]{75,-75}),"last source releases key");
                events.Clear();
                writer.Submit(cross with{Bits=1<<14,LT=25},kb,true);
                Check(events.Count==0,"trigger within dead zone");
                writer.Submit(cross with{Bits=1<<14,LT=26},kb,true);
                writer.Submit(cross,kb,false);writer.Submit(cross,kb,true);
                Check(events.SequenceEqual(new[]{32,-32}),"focus loss releases and held input stays blocked");
                events.Clear();
                writer.Submit(neutral,kb,true);writer.Submit(cross,kb,true);
                writer.Submit(cross,original,true);
                Check(events.SequenceEqual(new[]{75,-75}),"direct transition releases keys");
                events.Clear();
                writer.Submit(neutral,kb,true);writer.Submit(cross,kb,true);
            }
            Check(events.SequenceEqual(new[]{75,-75}),"keyboard dispose releases on disconnect");
            var restoredKeys=System.Text.Json.JsonSerializer.Deserialize<Profile>(System.Text.Json.JsonSerializer.Serialize(kb,Settings.Format))!;
            restoredKeys.Validate();
            Check(restoredKeys.KeyboardKeys.SequenceEqual(kb.KeyboardKeys) && restoredKeys.Mode==OutputMode.Keyboard,"keyboard profile round trip");
            foreach(int[] invalid in new[]{new int[2],Enumerable.Repeat(999,25).ToArray()}){
                try{(kb with{KeyboardKeys=invalid}).Validate();throw new Exception("invalid keyboard map accepted");}
                catch(InvalidDataException){Check(true,"reject invalid keyboard map "+invalid.Length);}
            }
            var touch=new Profile {TouchMouse=true};
            var firstContact=new Frame(128,128,128,128,0,0,0,0,0,100,false,true,false,500,500,1);
            var tm=new Mapper();
            Check(tm.Apply(firstContact,touch,.001).DX==0 && tm.Apply(firstContact with {TouchX=522},touch,.001).DX==29,"touch delta");
            Check(f.Contacts==0,"basic Bluetooth has no touch contacts");
            var pad=new byte[64];pad[0]=1;pad[8]=8;pad[10]=2;
            void Point(int offset,int id,int x,int y){
                pad[offset]=(byte)id;pad[offset+1]=(byte)x;
                pad[offset+2]=(byte)((x>>8)|(y<<4));pad[offset+3]=(byte)(y>>4);
            }
            Point(33,0,411,941);Point(37,127,1901,1033);
            Check(Frame.Parse(pad,out var pair) && pair is {Contacts:2,Finger:0,TouchX:411,TouchY:941,Finger2:127,TouchX2:1901,TouchY2:1033}
                && pair.Held(17) && pair.Held(23) && pair.Held(24),"USB two contacts and both click zones");
            Array.Clear(bt);bt[0]=0x31;pad.AsSpan(1).CopyTo(bt.AsSpan(2));
            BitConverter.GetBytes(Reports.Crc(0xa1,bt.AsSpan(0,74))).CopyTo(bt,74);
            Check(Frame.Parse(bt,out var wireless) && wireless==(pair with{BT=true}),"Bluetooth two contact coordinates");
            pad[33]=128;
            Check(Frame.Parse(pad,out var solo) && solo.Contacts==1 && solo.Finger==-1 && solo.Finger2==127
                && !solo.Held(23) && solo.Held(24),"second slot only");
            var pointer=new Mapper();
            Check(pointer.Apply(pair,touch,.01).DX==0 && pointer.Apply(solo,touch,.01).DX==0,"no jump on finger handoff");
            Check(pointer.Apply(solo with{TouchX2=1885},touch,.01).DX==-16,"second slot mouse motion");
            Point(33,127,1873,1033);Point(37,5,300,400);
            Check(Frame.Parse(pad,out var swap) && pointer.Apply(swap,touch,.01).DX==-12,"track pointer by ID across slots");
            pad[33]=pad[37]=128;
            Check(Frame.Parse(pad,out var up) && up.Contacts==0 && !up.Held(23) && !up.Held(24) &&
                pointer.Apply(up,touch,.01).DX==0 && pointer.Apply(solo,touch,.01).DX==0,"release and retouch");
            var released=firstContact with{Finger=-1};
            Mapper Flick(Profile profile,int step){
                var pointerMap=new Mapper();
                for(int ms=0;ms<=80;ms+=step)
                    pointerMap.Apply(firstContact with{TouchX=500+ms,TouchY=500-ms},profile,step*.001);
                return pointerMap;
            }
            int Distance(int amount,int step){
                var profile=touch with{TouchInertia=amount};
                var glide=Flick(profile,step);
                int total=0;
                for(int ms=0;ms<2000;ms+=step){
                    var motion=glide.Apply(released,profile,step*.001);
                    if(motion.DX<0 || motion.DX!=-motion.DY || (ms>=1900 && motion.DX!=0))throw new Exception("inertia direction or settling");
                    total+=motion.DX;
                }
                return total;
            }
            int shortRoll=Distance(35,1),longRoll=Distance(100,1);
            Check(Distance(0,1)==0 && shortRoll>0 && longRoll>shortRoll,"inertia off and strength");
            Check(Math.Abs(shortRoll-Distance(35,4))<=1 && Math.Abs(longRoll-Distance(100,8))<=1,"inertia 1/4/8ms "+shortRoll+" / "+longRoll);
            var moving=Flick(touch,4);
            Check(moving.Apply(released,touch,.008).DX>0 && moving.Apply(firstContact,touch,.008).DX==0 &&
                moving.Apply(released,touch,.008).DX==0,"touch cancels glide");
            moving=Flick(touch,4);
            for(int i=0;i<15;i++)moving.Apply(firstContact with{TouchX=580,TouchY=420},touch,.004);
            Check(moving.Apply(released,touch,.008).DX==0,"no glide after resting");
            foreach(var halt in new[]{released with{Bits=1<<17},pair,firstContact with{Finger=55}}){
                moving=Flick(touch,4);
                moving.Apply(halt,touch,.004);
                Check(moving.Apply(released,touch,.008).DX==0,"glide cancel on click, multi-touch or handoff "+halt.Bits);
            }
            moving=Flick(touch,4);
            Check(moving.Apply(released,touch,.1).DX==0 && moving.Apply(released,touch,.008).DX==0,"no stale report glide");
            moving=Flick(touch,4);
            Check(moving.Apply(released,touch with{TouchMouse=false},.008).DX==0 && moving.Apply(released,touch,.008).DX==0,"disabled stops glide");
            var appConfig=new Settings();
            var first=appConfig.Profiles[appConfig.Bind(@"C:\One\App.exe")];
            var second=appConfig.Profiles[appConfig.Bind(@"C:\Two\App.exe")];
            first.Mode=OutputMode.DSE;first.Left=32;first.Right=38;first.Trigger=52;
            second.Mode=OutputMode.DS4;second.Left=1;second.Right=1;second.Trigger=1;
            var running=new HashSet<string>{first.Exe};
            Check(appConfig.Resolve("",null,running.Contains)==first,"launch in background applies DSE");
            running.Add(second.Exe);
            Check(appConfig.Resolve("",first,running.Contains)==second,"newly launched DS4 takes priority");
            Check(appConfig.Resolve(first.Exe,second,running.Contains)==first,"foreground overrides startup");
            Check(appConfig.Resolve("",first,running.Contains)==first,"background retention");
            running.Remove(first.Exe);
            Check(appConfig.Resolve("",first,running.Contains)==second,"exit restores previous app");
            second.WhileRunning=false;
            Check(appConfig.Resolve("",second,running.Contains)==appConfig.Profiles[0],"foreground only");
            second.Mode=OutputMode.XInput;
            Check(appConfig.Resolve(@"C:\WindowsApps\GameBar.exe",second,running.Contains)==second,"Game Bar retains XInput");
            running.Clear();
            Check(appConfig.Resolve("GameBar.exe",second,running.Contains)==appConfig.Profiles[0],"exit during overlay");
            var offset=cross with{LX=147,RX=154,LT=103,RT=80,Bits=0xc000};
            var near=new Mapper().Apply(offset,first,.004);
            var far=new Mapper().Apply(offset,second,.004);
            Check(near==default && far.LX>0 && far.RX>0 && far.LT>0 && far.RT>0,"independent stick and trigger dead zones");
            var ps=new Mapper().Apply(cross with{Bits=1<<16},second,.004);
            var key=new GuideSwitch();
            Check(ps.Buttons==0x400 && key.Rising(ps) && !key.Rising(ps) && !key.Rising(default) && key.Rising(ps),"PS -> Guide once per press");
            Check(GuideSwitch.NeedsShortcut(GuideMethod.Auto,false) && !GuideSwitch.NeedsShortcut(GuideMethod.Auto,true)
                && !GuideSwitch.NeedsShortcut(GuideMethod.Native,false) && GuideSwitch.NeedsShortcut(GuideMethod.GameBar,true),"Guide auto and override");
            var navigation=GuideSwitch.Navigation();
            Check(new Mapper().Apply(cross with{Bits=0,LX=127,RY=127},navigation,.004)==default,"Game Bar centered sticks stay neutral");
            var nav=new Mapper().Apply(cross with{Bits=2|4|16|128|1024|2048},navigation,.004);
            var chord=nav with{Buttons=(ushort)(nav.Buttons|0x400)};
            Check(GuideSwitch.Report(chord,GuideMethod.Auto)==chord && GuideSwitch.Report(chord,GuideMethod.Native)==chord &&
                GuideSwitch.Report(chord,GuideMethod.GameBar)==nav,"Guide chord routed without duplicate system calls");
            var disabled=new GuideSwitch();
            Check(new Profile().Guide==GuideMethod.Disabled && !disabled.Pressed(chord,GuideMethod.Disabled) &&
                !GuideSwitch.NeedsShortcut(GuideMethod.Disabled,false) && !GuideSwitch.NeedsShortcut(GuideMethod.Disabled,true) &&
                GuideSwitch.Report(ps,GuideMethod.Disabled)==default,"default Guide never opens Game Bar");
            Check(GuideSwitch.Report(chord,GuideMethod.Disabled)==nav && !disabled.Pressed(chord,GuideMethod.GameBar) &&
                !disabled.Pressed(default,GuideMethod.GameBar) && disabled.Pressed(chord,GuideMethod.GameBar),"disabled preserves chords and requires a new press to open");
            var mappedPS=new Profile{Xbox=true};
            mappedPS.Keys[16]=1;
            Check(GuideSwitch.Report(new Mapper().Apply(cross with{Bits=1<<16},mappedPS,.004),mappedPS.Guide).Buttons==0x1000,
                "PS remapped to A remains usable");
            var bindDefault=new Settings();
            bindDefault.Profiles[0].Guide=GuideMethod.Native;
            Check(bindDefault.Profiles[bindDefault.Bind(@"C:\Test\Guide.exe")].Guide==GuideMethod.Disabled,"new bindings default to no Guide");
            byte[] packet=new byte[8+2*64],copy=new byte[64];
            packet[0]=64;packet[4]=2;packet[8]=packet[72]=1;packet[80]=0x22;
            Check(GameBarInput.CopyReport(packet,copy)==64 && Frame.Parse(copy,out var barFrame) &&
                new Mapper().Apply(barFrame,navigation,.004).Buttons==0x1008,"Game Bar USB report forwards right and A");
            Check(GameBarInput.CopyReport(packet.AsSpan(0,packet.Length-1),copy)==0 &&
                GameBarInput.CopyReport(packet,new byte[10])==0 && GameBarInput.CopyReport(packet.AsSpan(0,7),copy)==0,"reject truncated Raw Input");
            packet[72]=0;
            Check(GameBarInput.CopyReport(packet,copy)==0,"reject unexpected Raw Input ID");
            var heldGuide=new GuideSwitch();
            Check(Enumerable.Range(0,1500).Count(_=>heldGuide.Rising(chord))==1 && !heldGuide.Rising(nav) && heldGuide.Rising(chord),"Guide hold and release");
            var analog=new Mapper().Apply(firstContact with{Bits=(1<<14)|(1<<15),LT=6,RT=255,LX=190,RY=80},navigation,.004);
            Check(analog.LT==6 && analog.RT==255 && analog.LX>0 && analog.RY>0 && analog.DX==0 && analog.DY==0,"overlay analog and mouse isolation");
            Check(nav.Buttons==0x3309,"Game Bar A B dpad and bumpers");
            Check(SonyReport.Buttons(default)==8 && SonyReport.Buttons(nav)==0x361 && SonyReport.Buttons(new(0xf3f0,1,1,0,0,0,0))==0xfff8,
                "DS4 neutral, diagonal, face buttons, shoulders, triggers and clicks");
            Check(SonyReport.Special(ps,true)==3 && SonyReport.Axis(0)==128 && SonyReport.Axis(-32767)==0 && SonyReport.Axis(32767)==255,"Sony PS touch and axis limits");
            byte[] sony=new byte[64];sony[0]=1;
            var extreme=new Output(0x1409,3,171,-32767,32767,32767,-32767);
            bt[11]=0xf4;
            SonyReport.Pack(sony.AsSpan(1),extreme,bt,true,37,true);
            Check(Frame.Parse(sony,out var edge) && edge.LX==0 && edge.LY==0 && edge.RX==255 && edge.RY==255 && edge.LT==3 &&
                edge.RT==171 && edge.Held(1) && edge.Held(16) && edge.Held(17) && edge.Held(21) && edge.Contacts==2 &&
                edge.TouchX2==pair.TouchX2 && sony[7]==37,"BT to DSE USB body with both touches and Edge keys");
            SonyReport.Pack(sony.AsSpan(1),ps,bt,false,38,false);
            Check(Frame.Parse(sony,out var ds5) && !ds5.Held(21) && ds5.Held(16) && ds5.Held(18) && ds5.Contacts==2,"DS5 drops Edge-only bits");
            SonyReport.Pack(sony.AsSpan(1),default,default,false,39,false);
            Check(Frame.Parse(sony,out var idle) && idle.Contacts==0 && idle.Bits==0 && idle.LX==128,"neutral Sony report clears contacts");
            using(var context=new HIDMaestro.HMContext()){
                context.LoadDefaultProfiles();
                Check(VirtualSense.Persona(context,true).Id=="dualsense-edge" && VirtualSense.Persona(context,false).Id=="dualsense","HIDMaestro DSE and DS5 profiles + USB IDs");
            }
            var legacy=System.Text.Json.JsonSerializer.Deserialize<Profile>("{\"Xbox\":true}")!;
            Check(legacy.Mode==OutputMode.XInput && !new Profile().Virtual,"migrate 2.2 Xbox flag");
            Check(legacy.Guide==GuideMethod.Disabled,"old profile without Guide uses disabled");
            foreach(var method in new[]{GuideMethod.Auto,GuideMethod.Native,GuideMethod.GameBar,GuideMethod.Disabled}){
                var choice=System.Text.Json.JsonSerializer.Deserialize<Profile>("{\"Guide\":"+(int)method+"}")!;
                choice.Validate();
                Check(choice.Guide==method,"saved Guide mode "+method);
            }
            Check(legacy.TouchInertia==35 && !legacy.TouchMouse && legacy.KeyboardKeys.All(k=>k==0),"legacy defaults without keyboard output");
            first.TouchInertia=71;
            Check(second.TouchInertia==35,"independent inertia");
            foreach(int bad in new[]{-1,101}){
                try{(first with{TouchInertia=bad}).Validate();throw new Exception("invalid inertia accepted");}
                catch(InvalidDataException){Check(true,"invalid inertia rejected "+bad);}
            }
            foreach(var modeValue in Enum.GetValues<OutputMode>()){
                first.Mode=modeValue;
                var json=System.Text.Json.JsonSerializer.Serialize(first,Settings.Format);
                var saved=System.Text.Json.JsonSerializer.Deserialize<Profile>(json)!;
                saved.Validate();
                Check(saved.Mode==modeValue && saved.TouchInertia==71 && saved.Left==32 && saved.WhileRunning==true && !json.Contains("\"Xbox\""),"round trip "+modeValue);
            }
            string temp=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json");
            try{
                var fresh=Settings.Load(temp).Profiles[0];
                Check(fresh.Mode==OutputMode.Direct && fresh.Guide==GuideMethod.Disabled && !fresh.Managed && !fresh.Exclusive,"first run direct without hiding the controller or Guide");
                var group=new Settings();
                int groupId=group.Bind(@"C:\Games\One.exe");
                var sharedProfile=group.Profiles[groupId];
                const string extra=@"D:\Store\Two.exe";
                group.Attach(groupId,extra);group.Attach(groupId,extra.ToUpperInvariant());
                Check(group.Profiles.Count==2 && sharedProfile.Apps.Count()==2 && group.Bind(extra)==groupId,"attach reuses profile and deduplicates");
                Check(sharedProfile.KeyboardAllowed(extra) && !sharedProfile.KeyboardAllowed(@"C:\Store\Two.exe"),"keyboard matches secondary path only");
                Check(group.Resolve(extra,null,_=>false)==sharedProfile && group.Resolve("",sharedProfile,file=>file==extra)==sharedProfile,"secondary foreground and background");
                Check(group.Resolve("",sharedProfile,_=>false).Global,"last bound process exits to global");
                sharedProfile.AppTiming[extra]=false;
                Check(group.Resolve(extra,null,_=>false)==sharedProfile &&
                    group.Resolve("",sharedProfile,file=>file==extra).Global,"foreground-only secondary releases independently");
                Check(group.Resolve("",null,file=>file==sharedProfile.Exe)==sharedProfile,"original binding keeps legacy lifetime");
                var copyTiming=sharedProfile.Copy();
                copyTiming.AppTiming[extra]=true;
                Check(!sharedProfile.RunsInBackground(extra.ToUpperInvariant(),true),"independent path timing copy");
                group.Save(temp);
                var savedGroup=Settings.Load(temp);
                Check(!savedGroup.Profiles[groupId].RunsInBackground(extra.ToUpperInvariant(),true) &&
                    savedGroup.Resolve("",null,file=>file==extra).Global,"per-app timing survives reload and case changes");
                Check(savedGroup.Owner(extra)==groupId,"secondary binding saved");
                Check(savedGroup.Profiles[groupId].LayoutId==sharedProfile.LayoutId &&
                    sharedProfile.LayoutId!=group.Profiles[0].LayoutId,"scheme layout identities persist independently");
                savedGroup.Profiles[groupId].LayoutId=savedGroup.Profiles[0].LayoutId;
                savedGroup.Save(temp);
                var repaired=Settings.Load(temp);
                Check(repaired.Profiles[groupId].LayoutId!=repaired.Profiles[0].LayoutId &&
                    repaired.Profiles[groupId].LayoutId!=Guid.Empty,"repair duplicate layout ids on import");
                sharedProfile.Detach(sharedProfile.Exe);
                Check(sharedProfile.Exe==extra && sharedProfile.AdditionalApps.Length==0,"primary unbind promotes secondary");
                Check(!sharedProfile.RunsInBackground(sharedProfile.Exe,true),"promotion preserves per-app rule");
                group.Attach(0,extra);
                Check(sharedProfile.AppTiming.Count==0 && !group.Profiles[0].RunsInBackground(extra,true),"timing moves with application");
                Check(sharedProfile.Detached && !sharedProfile.KeyboardAllowed(extra) && group.Owner(extra)==0,"move binding keeps empty profile isolated");
                group.Save(temp);
                Check(Settings.Load(temp).Profiles[1].Detached,"detached profile saved");
                group.Attach(groupId,extra);
                Check(!sharedProfile.Detached && group.Owner(extra)==groupId && !group.Profiles[0].Apps.Any(),"rebind detached profile");
                sharedProfile.Detach(extra);
                Check(sharedProfile.AppTiming.Count==0,"unbind clears lifetime override");
                group.Attach(groupId,extra);
                sharedProfile.AdditionalApps=[extra.ToUpperInvariant()];
                group.Save(temp);
                try{Settings.Load(temp);throw new Exception("duplicate accepted");}
                catch(InvalidDataException){Check(true,"reject duplicate paths on import");}
                s.Save(temp);
                var loaded=Settings.Load(temp);
                Check(!loaded.Profiles[0].Virtual && loaded.Profiles[1].Xbox,"settings roundtrip preserves direct and Xbox");
            }finally{File.Delete(temp);}
            p.Keys[0]=Profile.Targets.Length;try{p.Validate();throw new Exception("bad map accepted");}catch(InvalidDataException){output.Add("PASS invalid map rejected");}
            if(mode=="--direct-panel-test"){
                int before=Native.Count();
                using var directEngine=new Engine();
                directEngine.Desired=new Profile{Mode=OutputMode.Direct};
                directEngine.Pad.Route=new(false,false,true,_=>{});
                Check(SpinWait.SpinUntil(()=>directEngine.Current.PanelInput,4000),"direct physical panel input with Fn enabled");
                var state=directEngine.Current;
                Check(state.Released && !state.Managed && !state.Virtual && state.Raw==null && Native.Count()==before,
                    "direct "+state.Model+" without output, raw history or takeover");
                directEngine.Pad.Route=new(false,false,false,_=>{},Preview:true);
                Check(SpinWait.SpinUntil(()=>directEngine.Current.DirectAxes!=null,1500) &&
                    directEngine.Current.Raw==null && directEngine.Current.Released && Native.Count()==before,"preview without navigation or Fn");
                directEngine.Pad.Route=null;
                Check(SpinWait.SpinUntil(()=>!directEngine.Current.PanelInput && directEngine.Current.DirectAxes==null,1000),"pause stops direct panel input");
                directEngine.Pad.Route=new(true,false,false,_=>{});
                Check(SpinWait.SpinUntil(()=>directEngine.Current.PanelInput,4000),"direct navigation with Fn disabled");
            }
            if(mode=="--gamebar-test"){
                // Interactive hardware regression. The operator opens and closes
                // the overlay. Do not read profiles or synthesize any button presses.
                using var engine=new Engine();
                int frames=0,losses=0;
                engine.ObserveInput=op=>{
                    if(op.Raw==null)Interlocked.Increment(ref losses);
                    else Interlocked.Increment(ref frames);
                };
                engine.Desired=new Profile{Xbox=true,Rumble=0};
                using var monitor=new GameBarMonitor(value=>engine.InputRedirected=value,Console.WriteLine);
                Check(SpinWait.SpinUntil(()=>engine.Current.Xbox,5000),"live game bar target connected");
                var timer=Stopwatch.StartNew();
                int begin=-1,end=-1;
                long started=0;
                bool viaRaw=false;
                string last="";
                while(timer.ElapsedMilliseconds<20000){
                    engine.OverlayForeground=Settings.IsOverlay(Native.Foreground());
                    bool focus=engine.GameBarFocused;
                    var state=engine.Current;
                    int count=Volatile.Read(ref frames);
                    string stage=$"redirected={focus} Xbox={state.Xbox} rawInput={state.OverlayInput}";
                    if(stage!=last){
                        output.Add($"{timer.ElapsedMilliseconds}ms {stage} frames={count}");
                        last=stage;
                        File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"test-results.txt"),output);
                    }
                    if(focus){
                        if(begin<0){begin=count;started=timer.ElapsedMilliseconds;}
                        viaRaw|=state.OverlayInput;
                    }else if(begin>=0){
                        end=count;
                        break;
                    }
                    Thread.Sleep(15);
                }
                long duration=timer.ElapsedMilliseconds-started;
                Check(begin>=0 && duration>=1000 && end-begin>duration/20,$"live Game Bar reports={end-begin} in {duration}ms fallback={viaRaw}");
                Check(SpinWait.SpinUntil(()=>engine.Current.Xbox && !engine.Current.OverlayInput &&
                    Volatile.Read(ref frames)>end+40,2000),"HID resumed after overlay");
                Check(Volatile.Read(ref losses)==0,"same XInput session throughout");
            }
            if(mode=="--device" || mode=="--loopback"){
                var d=Reports.Find();using var stream=Reports.Open(d);
                var raw=new byte[d.GetMaxInputReportLength()];
                var sw=Stopwatch.StartNew();int n=0,peak=0;
                do{
                    int len=stream.Read(raw,0,raw.Length);
                    if(Frame.Parse(raw.AsSpan(0,len),out f)){n++;peak=Math.Max(peak,f.Contacts);}
                }while(sw.ElapsedMilliseconds<1050);
                Check(n>0,$"HID PID={d.ProductID:X4} frames={n} peakContacts={peak} in {sw.ElapsedMilliseconds}ms length={raw.Length} full={f.Full} BT={f.BT} battery={f.Battery} axes={f.LX},{f.LY},{f.RX},{f.RY}");
                output.Add("Audio: "+AudioScope.Describe());
                int before=Native.Count();
                output.Add("Existing XInput devices: "+before);
                if(mode=="--loopback"){
                    using(var xbox=new Xbox()){
                        xbox.Submit(default);
                        Thread.Sleep(450);
                        int slot=xbox.Slot;
                        var available=SpinWait.SpinUntil(()=>Native.Count()==before+1,5500);
                        var sample=m.Apply(f,new Profile(),.001);
                        xbox.Submit(sample with {Buttons=0,LT=0,RT=0,LX=121,LY=-234,RX=345,RY=-456});
                        Thread.Sleep(40);
                        Native.XInputGetState(slot,out var echo);
                        Check(echo.LX==121 && echo.LY==-234 && echo.RX==345 && echo.RY==-456,$"XInput axis loopback {echo.LX},{echo.LY},{echo.RX},{echo.RY}");
                        xbox.Submit(default);
                        Thread.Sleep(40);
                        var rc=Native.XInputGetState(slot,out var state);
                        Check(available && rc==0 && state.Buttons==0 && state.RX==0,$"ViGEm neutral -> XInput slot {slot}, count={Native.Count()}, rc={rc}, buttons={state.Buttons}, RX={state.RX}");
                        uint motors=0x80004000;
                        try{
                            Check(Native.XInputSetState(slot,ref motors)==0 && SpinWait.SpinUntil(()=>xbox.Motors!=0,1000),"XInput feedback -> ViGEm callback (physical rumble disabled)");
                        }finally{motors=0;Native.XInputSetState(slot,ref motors);}
                    }
                    Check(SpinWait.SpinUntil(()=>Native.Count()==before,5500),"virtual unplug");
                    using var engine=new Engine();
                    Check(SpinWait.SpinUntil(()=>engine.Current.Released,3000),"engine native");
                    engine.Desired=new Profile{Xbox=true,Rumble=0};
                    Check(SpinWait.SpinUntil(()=>engine.Current.Xbox && Native.Count()==before+1,5500),"live DualSense -> engine -> XInput");
                    Thread.Sleep(550);
                    var snapshot=engine.Current;
                    output.Add("Expected "+snapshot.Mapped.ToString());
                    for(int i=0;i<4;i++)if(Native.XInputGetState(i,out var actual)==0)output.Add($"Slot {i} packet {actual.Packet}: {actual.LX},{actual.LY},{actual.RX},{actual.RY}, triggers {actual.LT}/{actual.RT}");
                    Check(Enumerable.Range(0,4).Any(i=>Native.XInputGetState(i,out var actual)==0 &&
                        actual.LX==snapshot.Mapped.LX && actual.RY==snapshot.Mapped.RY && actual.LT==snapshot.Mapped.LT &&
                        actual.RX==snapshot.Mapped.RX && actual.LY==snapshot.Mapped.LY && actual.RT==snapshot.Mapped.RT),"live axes & triggers match");
                    engine.Desired=new Profile();
                    Check(SpinWait.SpinUntil(()=>engine.Current.Released && Native.Count()==before,5500),"engine return to native");
                }
            }
            return 0;
        }catch(Exception e){output.Add(e.ToString());return 1;}
        finally{File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"test-results.txt"),output);}
    }
}