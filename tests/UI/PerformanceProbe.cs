using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace D2X;

public partial class App
{
    // Run with --smoke --perf-check. No engine, shell hook, actual tray icon or input injection.
    async Task MeasureResources(){
        using var log=new StreamWriter(FileInApp("performance.tsv")){AutoFlush=true};
        using var process=Process.GetCurrentProcess();
        log.WriteLine("phase\tcount\twall_ms\tcpu_ms\tallocated_B\tthread_B\tprivate_MiB\tworking_MiB\thandles\tthreads\tgen0\tgen2");
        void Sample(string name,int count,Action<int> run){
            for(int i=0;i<Math.Min(4,count);i++)run(i);
            var cpu=process.TotalProcessorTime;
            int g0=GC.CollectionCount(0),g2=GC.CollectionCount(2);
            long total=GC.GetTotalAllocatedBytes(true),thread=GC.GetAllocatedBytesForCurrentThread();
            long started=Stopwatch.GetTimestamp();
            for(int i=0;i<count;i++)run(i);
            Report(name,count,started,total,thread,cpu,g0,g2);
        }
        void Report(string name,int count,long started,long total,long thread,TimeSpan cpu,int g0,int g2){
            var elapsed=Stopwatch.GetElapsedTime(started);
            long local=GC.GetAllocatedBytesForCurrentThread()-thread,all=GC.GetTotalAllocatedBytes(true)-total;
            process.Refresh();
            var cost=process.TotalProcessorTime-cpu;
            log.WriteLine(FormattableString.Invariant($"{name}\t{count}\t{elapsed.TotalMilliseconds:F2}\t{cost.TotalMilliseconds:F2}\t{all}\t{local}\t{process.PrivateMemorySize64/1048576d:F2}\t{process.WorkingSet64/1048576d:F2}\t{process.HandleCount}\t{process.Threads.Count}\t{GC.CollectionCount(0)-g0}\t{GC.CollectionCount(2)-g2}"));
        }
        async Task Window(string name,int count,int delay,Action<int> run){
            await Task.Delay(850);
            process.Refresh();
            var cpu=process.TotalProcessorTime;
            int g0=GC.CollectionCount(0),g2=GC.CollectionCount(2);
            long total=GC.GetTotalAllocatedBytes(true),thread=GC.GetAllocatedBytesForCurrentThread();
            long started=Stopwatch.GetTimestamp();
            for(int i=0;i<count;i++){run(i);await Task.Delay(delay);}
            Report(name,count,started,total,thread,cpu,g0,g2);
        }
        var sample=Demo with{Mode=OutputMode.XInput,Xbox=true,Note="XInput · 已连接",Name=Config.Profiles[0].Title};
        var frame=sample.Raw!.Value;
        var pad=new PadInput();var mapper=new Mapper();var profile=new Profile();
        var events=new InputEvents();
        Sample("input",100000,i=>{
            pad.Read(frame,profile,true,false,i);
            var output=mapper.Apply(pad.OutputFrame,profile,.001);
            events.Push(new(frame,OutputMode.XInput,output));
        });
        var paths=new[]{Environment.ProcessPath!};
        await Task.Run(()=>{
            if(!ProcessCatalog.Any((pid,name)=>pid==Environment.ProcessId &&
                name.Equals(Path.GetFileName(paths[0]),StringComparison.OrdinalIgnoreCase)))
                throw new Exception("Missing current executable in process snapshot");
            Sample("window-scan",10,_=>{GamePicker.ScanWindows();});
            Sample("bound-scan",25,_=>{if(!Snapshot(paths).Contains(paths[0]))throw new Exception("Missing running profile");});
            Sample("bound-miss",20,_=>{Snapshot([@"Z:\missing\D2X.exe"]);});
            Sample("foreground-path",1000,_=>{Native.ImagePath(Environment.ProcessId);});
            Sample("fullscreen",25,_=>{FullscreenApp.Find();});
        });
        ShowLayout(true);Tick();
        await Window("compact-idle",100,40,_=>Tick());
        Sample("compact",1500,_=>compact.Render(sample,""));
        Sample("warning",1000,_=>compact.Render(sample,"检测到其他手柄"));
        ShowLayout(false);full.Navigate(Dashboard.OverviewPage);Tick();
        await Window("full-idle",100,40,_=>Tick());
        Sample("full",1500,_=>full.Render(sample,""));
        Sample("tick",1500,_=>Tick());
        for(int batch=0;batch<3;batch++)
            await Window("switch-"+batch,20,72,i=>{ShowLayout(i%2==0);Tick();});
        panelWindow.AppWindow.Hide();SyncPresentation();
        if(compact.Presenting || full.Presenting || logging)throw new Exception("Hidden work still active");
        await Window("tray-idle",20,250,_=>Tick());
        Sample("tray",1500,_=>Tick());
        if(Array.IndexOf(Environment.GetCommandLineArgs(),"--stress-panels")>=0){
            ShowLayout(false);full.Navigate(Dashboard.JournalPage);Tick();
            for(int i=0;i<InputEvents.Limit;i++)Events.Preview("× 叉","A",OutputMode.XInput);
            full.Journal!.Drain();
            if(full.Journal.Displayed!=InputEvents.Limit)throw new Exception("Missing journal rows");
            panelWindow.AppWindow.Hide();SyncPresentation();
            if(full.Journal.Displayed!=0 || Events.Entries.Count!=0)throw new Exception("Retained journal view");
            full.Navigate(Dashboard.OverviewPage);
            for(int batch=0;batch<5;batch++){
                await Window("cycle-"+batch,40,85,i=>{
                    if(i%2==0)ShowLayout(i%4==0);
                    else{panelWindow.AppWindow.Hide();SyncPresentation();}
                    Tick();
                });
                if(full.Presenting || compact.Presenting || logging || full.RadarPhase!=0 || compact.RadarPhase!=0)
                    throw new Exception("Work continued while hidden");
            }
        }
        log.WriteLine("complete");
    }
}
