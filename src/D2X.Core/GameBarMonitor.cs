using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace D2X;

// Game Bar activation can stall inside the Windows loader, even preventing
// unrelated threads (including HID initialization) from starting. Keep WinRT
// out of the mapping process. One probe per session, no unbounded retries.
internal sealed class GameBarMonitor : IDisposable
{
    internal const string Switch="--gamebar-monitor";
    internal static bool ShouldMonitor(bool paused,Status status)=>
        !paused && status.Raw!=null && !status.Released && (status.Xbox || status.Mode==OutputMode.XInput);
    readonly CancellationTokenSource stop=new();
    internal Task Completion {get;}
    internal GameBarMonitor(Action<bool> changed,Action<string> log,string arguments="",int timeoutMs=3000){
        Completion=Task.Run(()=>Monitor(changed,log,arguments,timeoutMs,stop.Token));
    }
    public void Dispose()=>stop.Cancel();

    static async Task Monitor(Action<bool> changed,Action<string> log,string arguments,int timeoutMs,CancellationToken token){
        bool ready=false,active=false;
        try{
            if(token.IsCancellationRequested)return;
            using var job=CreateKillOnCloseJob();
            using var child=Process.Start(new ProcessStartInfo(Environment.ProcessPath!,Switch+arguments){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true
            })??throw new IOException("无法启动监听进程");
            // The child waits for our handshake. If the parent disappears before
            // job assignment it receives EOF, otherwise closing the job reaps it.
            if(!AssignProcessToJobObject(job,child.SafeHandle))throw new Win32Exception();
            try{
                child.StandardInput.WriteLine("start");
                child.StandardInput.Close();
                while(!token.IsCancellationRequested){
                    var line=await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromMilliseconds(timeoutMs),token);
                    if(line is not ("0" or "1"))throw new IOException("监听进程已退出或响应无效");
                    if(token.IsCancellationRequested)break;
                    if(!ready){ready=true;log("Game Bar 监听已就绪");}
                    bool redirected=line=="1";
                    if(active==redirected)continue;
                    active=redirected;
                    changed(active);
                }
            }finally{
                // Break any pending pipe read before disposing its stream. Never
                // wait for a stuck WinRT call or unsubscription on the UI thread.
                if(active)changed(false);
                job.Dispose();
                child.WaitForExit(1500);
            }
        }catch(Exception ex){
            if(!token.IsCancellationRequested){
                string stage=ready?"状态读取":"初始化";
                string reason=ex is TimeoutException?"超时":"失败："+ex.Message;
                log($"Game Bar {stage}{reason}，本次改用前台窗口检测");
            }
        }
    }

    // Only this child touches Game Bar. The event wakes a single MTA reader;
    // periodic samples cover missed notifications and act as a heartbeat.
    internal static int Run(Func<int>? fixture=null){
        try{
            if(!Console.IsInputRedirected || !Console.IsOutputRedirected || Console.ReadLine()!="start")return 87;
            return Task.Run(fixture??Watch).GetAwaiter().GetResult();
        }catch(Exception){return 1;}
    }
    static int Watch(){
        using var wake=new AutoResetEvent(false);
        void Changed(object? sender,object? args)=>wake.Set();
        Windows.Gaming.UI.GameBar.IsInputRedirectedChanged+=Changed;
        try{
            while(true){
                bool redirected=Windows.Gaming.UI.GameBar.IsInputRedirected;
                Console.WriteLine(redirected?"1":"0");
                wake.WaitOne(redirected?100:750);
            }
        }finally{Windows.Gaming.UI.GameBar.IsInputRedirectedChanged-=Changed;}
    }

    // JOBOBJECT_EXTENDED_LIMIT_INFORMATION on the win-x64 target.
    [StructLayout(LayoutKind.Explicit,Size=144)]
    struct Limits { [FieldOffset(16)] internal uint LimitFlags; }
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern SafeFileHandle CreateJobObjectW(nint attributes,nint name);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool SetInformationJobObject(SafeFileHandle job,int kind,ref Limits limits,int length);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool AssignProcessToJobObject(SafeFileHandle job,SafeProcessHandle process);
    static SafeFileHandle CreateKillOnCloseJob(){
        var job=CreateJobObjectW(0,0);
        var limits=new Limits{LimitFlags=0x2000}; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        if(!job.IsInvalid && SetInformationJobObject(job,9,ref limits,Marshal.SizeOf<Limits>()))return job;
        var error=new Win32Exception();
        job.Dispose();
        throw error;
    }
}
