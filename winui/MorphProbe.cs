using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace D2X;

// Explicit opt-in display test. --morph-frames also records the card inside
// our test backdrop. Never sample outside that rectangle.
public partial class App
{
    [DllImport("user32.dll")] static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(nint hwnd,nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateDIBSection(nint dc,int[] info,int usage,out nint bits,nint section,int offset);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc,nint obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();
    [DllImport("gdi32.dll")] static extern bool BitBlt(nint dest,int x,int y,int w,int h,nint src,int sx,int sy,uint rop);
    Status ProbeStatus=Demo with{Mode=OutputMode.XInput,Xbox=true,Note="XInput · 已连接"};
    readonly record struct Scan(double Time,int Edge,int Right,int Outside,int Inside,int Black,int Contrast,bool Active,bool Held);
    static List<Scan> ReadEdges(nint hwnd,int x,int y,int width,bool vertical,Func<bool> held,CancellationToken token){
        var results=new List<Scan>();
        var screen=GetDC(0);
        var dc=CreateCompatibleDC(screen);
        var bitmap=CreateDIBSection(screen,[40,vertical?1:width,vertical?-width:-1,0x200001,0,0,0,0,0,0,0],0,out var bits,0,0);
        var old=SelectObject(dc,bitmap);
        try{
            if(bits==0)throw new InvalidOperationException("DIB allocation");
            var line=new int[width];
            var clock=Stopwatch.StartNew();
            while(!token.IsCancellationRequested && clock.ElapsedMilliseconds<3000){
                if(!BitBlt(dc,0,0,vertical?1:width,vertical?width:1,screen,x,y,0x40cc0020))throw new InvalidOperationException("display capture");
                GdiFlush();Marshal.Copy(bits,line,0,width);
                int edge=-1,far=-1,black=0;
                for(int i=0;i<width;i++){
                    int pixel=line[i];
                    if((pixel&0xffffff)<0x080808 && (pixel&255)<8 && ((pixel>>8)&255)<8)black++;
                    // Identify the aqua background (including its darkened shadow).
                    // A textured card contains tinted highlights and colored buttons.
                    if((pixel&255)-((pixel>>16)&255)<90 || ((pixel>>8)&255)-((pixel>>16)&255)<80){
                        if(edge<0)edge=i;
                        far=i;
                    }
                }
                int min=255,max=0;
                for(int i=edge+9;i<far-9;i++){
                    int value=(line[i]>>8)&255;
                    min=Math.Min(min,value);max=Math.Max(max,value);
                }
                int origin=vertical?y:x;
                results.Add(new(clock.Elapsed.TotalMilliseconds,origin+edge,origin+far,line[0]&0xffffff,line[^1]&0xffffff,
                    black,max-min,Native.GetForegroundWindow()==hwnd,held()));

            }
        }finally{
            SelectObject(dc,old);DeleteObject(bitmap);DeleteDC(dc);ReleaseDC(0,screen);
        }
        return results;
    }
    async Task ProbeDisplay(StreamWriter log,Action<bool,string> check){
        var host=panelWindow.AppWindow;
        var hwnd=Handle(panelWindow);
        var backdrop=new Window{Content=new Grid{Background=new SolidColorBrush(Windows.UI.Color.FromArgb(255,18,192,210))}};
        int lost=0;
        panelWindow.Activated+=(_,e)=>{if(e.WindowActivationState==WindowActivationState.Deactivated)lost++;};
        try{
            backdrop.AppWindow.IsShownInSwitchers=false;
            ((OverlappedPresenter)backdrop.AppWindow.Presenter).SetBorderAndTitleBar(false,false);
            backdrop.Activate();
            await Task.Delay(120);
            ShowQuick();Tick();compact.Render(ProbeStatus,"");
            if(recordFrames){
                var display=DisplayArea.Primary;
                if(Array.IndexOf(Environment.GetCommandLineArgs(),"--second-display")>=0){
                    var all=DisplayArea.FindAll();
                    for(int i=0;i<all.Count;i++)if(!all[i].IsPrimary){display=all[i];break;}
                    if(display.IsPrimary)throw new InvalidOperationException("未找到第二块显示器");
                }
                var dest=display.WorkArea;
                host.Move(new(dest.X+50,dest.Y+50));
                await Task.Delay(180);
                // Minimum sizes are physical pixels: refresh after moving from
                // a higher-DPI monitor before anchoring the smaller test HWND.
                SizeLimits(true);
                var bounds=Shell.Bounds(panelWindow,miniSize.width,miniSize.height,true,false,panelWindow);
                var corner=Shell.Corner(dest,bounds.Width,bounds.Height);
                host.MoveAndResize(new(corner.X,corner.Y,bounds.Width,bounds.Height));
                await Task.Delay(120);
            }
            var area=DisplayArea.GetFromWindowId(host.Id,DisplayAreaFallback.Primary).WorkArea;
            log.WriteLine($"Display scale={Shell.WindowScale(panelWindow):F2}");
            backdrop.AppWindow.MoveAndResize(area);
            await Task.Delay(150);
            backdrop.AppWindow.MoveAndResize(area);
            var pos=host.Position;
            host.Move(new PointInt32(pos.X-55,pos.Y-55));
            await Task.Delay(420);
            check(ProtocolVisual.Motion && Native.GetForegroundWindow()==hwnd && host.IsShownInSwitchers,"visible panel starts active, switcher enabled");
            foreach(bool night in new[]{false,true}){
                SetTheme(night,false);await Task.Delay(180);
                foreach(bool small in new[]{false,true}){
                    var start=MorphWindow.Frame(hwnd);
                    var selected=small?miniSize:largeSize;
                    var end=Shell.Bounds(panelWindow,selected.width,selected.height,true,false,panelWindow);
                    int x=Math.Max(area.X+8,Math.Min(start.Left,end.X)-32);
                    int y=start.Bottom-(int)Math.Round(30*Shell.WindowScale(panelWindow));
                    int width=start.Right+34-x;
                    int top=Math.Max(area.Y+12,Math.Min(start.Top,end.Y)-32);
                    int height=start.Bottom+34-top;
                    if(x<area.X || top<area.Y || x+width>area.X+area.Width || top+height>area.Y+area.Height)
                        throw new InvalidOperationException("测试面板越界");
                    int prior=lost;
                    using var cancel=new CancellationTokenSource();
                    var samples=Task.Run(()=>ReadEdges(hwnd,x,y,width,false,()=>morph?.Running==true,cancel.Token));
                    var vertical=Task.Run(()=>ReadEdges(hwnd,start.Right-105,top,height,true,()=>morph?.Running==true,cancel.Token));
                    await Task.Delay(65);
                    var watch=Stopwatch.StartNew();
                    long firstMotion=0;
                    if(recordFrames)framePrefix=(night?"dark":"light")+(small?"-shrink":"-grow");
                    Task<OrbFrame[]>? grab=null;
                    var action=Transition(small,Dashboard.OverviewPage,false);
                    await Transition(!small,Dashboard.OverviewPage,false); // rapid second click while fading
                    var bg=MorphWindow.Frame(Handle(backdrop));
                    log.WriteLine($"area={area.X},{area.Y},{area.Width},{area.Height} backdrop={bg.Left},{bg.Top},{bg.Right},{bg.Bottom} start={start.Left},{start.Top},{start.Right},{start.Bottom} y={y} x={x}");
                    bool seen=false,shown=true,held=false;
                    while(!action.IsCompleted){
                        if(morph is {Running:true} m){
                            if(!seen)log.WriteLine(m.Trace());
                            if(m.Textured && firstMotion==0){
                                firstMotion=watch.ElapsedMilliseconds;
                                if(recordFrames){
                                    int left=start.Left,right=m.Expected.Left;
                                    grab=Task.Run(()=>GrabOrbFrames(x,top,width,height,left,right));
                                }
                            }
                            seen|=m.Visible;
                            held|=m.CloakedNow || m.Method=="layered";
                            shown&=host.IsVisible && host.IsShownInSwitchers;
                        }
                        await Task.WhenAny(action,Task.Delay(4));
                    }
                    await action;
                    watch.Stop();
                    await Task.Delay(55);cancel.Cancel();
                    check(CurrentPanel.heroOrb!.GlowVisualOpacity>.99f,
                        $"orb glow restored after fade dark={night} small={small} op={CurrentPanel.heroOrb.GlowVisualOpacity:F2}");
                    var lines=await samples;
                    var columns=await vertical;
                    if(recordFrames){
                        await SaveOrbFrames(await grab!,log,check,start.Left-x,start.Top-top,start.Right-x,start.Bottom-top,morph!.Expected.Left-x,morph.Expected.Top-top,night);
                        framePrefix=null;
                    }
                    var frame=MorphWindow.Frame(hwnd);
                    var expected=morph!.Expected;
                    var inside=lines.Where(s=>s.Held).ToArray();
                    int lo=Math.Min(start.Left,frame.Left),hi=Math.Max(start.Left,frame.Left);
                    var middle=lines.Where(s=>s.Edge>lo+3 && s.Edge<hi-3).ToArray();
                    var distinct=middle.DistinctBy(s=>s.Edge).ToArray();
                    int jumps=lines.Zip(lines.Skip(1),(a,b)=>(b.Edge-a.Edge)*(small?1:-1)).Count(delta=>delta < -3);
                    jumps+=columns.Zip(columns.Skip(1),(a,b)=>(b.Edge-a.Edge)*(small?1:-1)).Count(delta=>delta < -3);
                    int invalid=lines.Count(s=>s.Edge<lo-3 || s.Edge>hi+3 || Math.Abs(s.Right+1-start.Right)>3);
                    invalid+=columns.Count(s=>s.Edge<Math.Min(start.Top,frame.Top)-3 || s.Edge>Math.Max(start.Top,frame.Top)+3 ||
                        Math.Abs(s.Right+1-start.Bottom)>3);
                    var all=lines.Concat(columns).ToArray();
                    int outer=all.Count(s=>Math.Abs((s.Outside&255)-(s.Outside>>16))<130 || Math.Abs((s.Inside&255)-(s.Inside>>16))<130);
                    int black=all.Count(s=>s.Black>2);
                    // Every moving frame must show only the themed card, never either panel's text.
                    int residue=middle.Count(s=>s.Contrast>8);
                    log.WriteLine($"texture upload={morph.UploadBytes} moving={middle.Length} residue={residue} {morph.SceneInfo} released={morph.TextureCount}");
                    var gaps=distinct.Zip(distinct.Skip(1),(a,b)=>b.Time-a.Time).ToArray();
                    log.WriteLine($"dark={night} small={small} {morph.Method} elapsed={watch.ElapsedMilliseconds}ms setup={firstMotion}ms samples={lines.Count} vertical={columns.Count} held={inside.Length} frames={distinct.Length} medianGap={gaps.Order().ElementAtOrDefault(gaps.Length/2):F1}ms maxGap={gaps.DefaultIfEmpty().Max():F1}ms start={start.Left} end={frame.Left} expected={expected.Left} jumps={jumps} invalid={invalid} outer={outer} black={black} lost={lost-prior} active={lines.Count(l=>l.Active)} native={NativeResizes} stage={stageCount} layout={layoutTime}");
                    foreach(var series in new[]{lines,columns})
                        log.WriteLine(string.Join(" ",series.Select(s=>$"{s.Time:F1}:{s.Edge}-{s.Right}/{s.Outside:x6}/{s.Inside:x6}/{s.Black}/{s.Contrast}"+(s.Held?"*":""))));
                    check(seen && held && morph.Completed && !morph.Running && !morph.Visible && !morph.CloakedNow,"transparent target presented and restored");
                    check(morph.PixelAligned && completedFades==0 && panelOrder==">move(1)>stage" &&
                        Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(SharedSurface).Opacity==1,
                        "1:1 full-frame textures, single compositor timeline");
                    check(morph.Textured && morph.TextureCount==0 && residue==0 && inside.Length>=8 &&
                        lines.TakeWhile(s=>s.Edge==start.Left).Any(s=>s.Contrast>12) && lines.TakeLast(6).Any(s=>s.Contrast>12),
                        "whole UI disappears during resize and returns at destination; textures released");
                    check(shown && host.IsShownInSwitchers && prior==lost && all.All(s=>s.Active) && Handle(panelWindow)==hwnd,"foreground, activation and switcher stable");
                    check(NativeResizes==1 && stageCount==1 && stagedAtSize && frame.Equals(expected),"one resize, DWM frame aligned");
                    check(inside.Length>0 && distinct.Length>=7 && columns.Select(s=>s.Edge).Distinct().Count()>=7 && invalid==0 && jumps==0 && black==0 && outer==0,"continuous monotonic card, no sampled black or opaque margin");
                }
            }
            if(recordFrames)return;
            foreach(var mode in new[]{OutputMode.DS4,OutputMode.Direct,OutputMode.XInput,OutputMode.DS4,OutputMode.Direct,OutputMode.XInput}){
                ProbeStatus=Demo with{Mode=mode,Released=mode==OutputMode.Direct,Xbox=mode==OutputMode.XInput};
                CurrentPanel.Render(ProbeStatus,"");
                CurrentPanel.heroOrb!.Sweep(1);
                await Transition(!smallLayout,Dashboard.OverviewPage,false);
                var orb=CurrentPanel.heroOrb!;
                check(orb.MorphMode==mode && orb.MorphSettled && orb.Exchange==(mode==OutputMode.Direct?1:0) &&
                    morph is {Completed:true,Textured:true,TextureCount:0} && NativeResizes==1,
                    $"instant switch steady {mode} small={smallLayout}");
            }
            await ExpandQuick(Dashboard.OverviewPage,false);
            ((OverlappedPresenter)host.Presenter).Maximize();await Task.Delay(260);
            await CollapseFull(false);
            check(QuickVisible && !morph!.Running && MorphWindow.Frame(hwnd).Equals(morph.Expected) && NativeResizes==1,"maximized restore aligns after cloaking");
            long retained=0,warm=0;
            using(var proc=Process.GetCurrentProcess()){
                for(int i=0;i<12;i++){
                    await Transition(i%2==1,Dashboard.OverviewPage,false);
                    check(!morph!.Running && morph.Textured && morph.Completed && morph.TextureCount==0 && !morph.Visible && !morph.CloakedNow &&
                        NativeResizes==1 && host.IsShownInSwitchers && Native.GetForegroundWindow()==hwnd,"cycle released "+i);
                    if(i is 1 or 11){
                        GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
                        await Task.Delay(150);proc.Refresh();
                        if(i==1)warm=proc.PrivateMemorySize64;else retained=proc.PrivateMemorySize64-warm;
                    }
                }
            }
            check(retained<32*1024*1024,$"10 cycles private bytes change={retained} warm={warm}");
            await ExpandQuick(7,false);
            check(morph!.PixelAligned && morph.Textured && morph.TextureCount==0 && full.Tab==7,"settings uses full frames only");
            await CollapseFull(false);
            var pending=ExpandQuick(Dashboard.OverviewPage,false);
            for(int i=0;i<180 && morph is not {Running:true,Textured:true} && !pending.IsCompleted;i++)await Task.Delay(5);
            check(morph is {Running:true,Textured:true},"interrupt during GPU morph");
            ShowQuick();await pending;
            check(compact.heroOrb!.GlowVisualOpacity>.99f && compact.heroOrb.GlowPlane.Opacity==1 && full.heroOrb!.GlowPlane.Opacity==1,"cancel keeps orb glow steadily lit");
            check(!morph!.Running && !morph.CloakedNow && !morph.Visible && morph.TextureCount==0 && !Expanding && panelHost.IsHitTestVisible &&
                Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(panelContent).Opacity==1,"cancel restores HWND and XAML");
        }finally{FinishExpansion();backdrop.Close();}
    }
}
