using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;

namespace D2X;

internal interface IDaemonClient : IDisposable
{
    bool IsConnected {get;}
    event Action<DaemonSnapshot>? SnapshotReceived;
    event Action<StatusUpdatePacket>? StatusReceived;
    event Action<InputEntry[]>? OperationEntriesReceived;
    event Action<int,long>? PadCommandReceived;
    event Action<int>? ChordCapturedReceived;
    event Action<IpcProtocol.UiActionKind,int,bool>? UiActionReceived;
    event Action? Disconnected;

    void SendPresentation(UiPresentationState state,bool force=false);
    void NotifyUiHidden();
    void NotifyUiClosing(){}
    void SelectProfile(int index);
    void UseProfile(int? index);
    void SetAutomatic(bool automatic);
    void SetMode(int index,OutputMode mode,int? wheelLevel=null);
    void TogglePause();
    void SetManage(bool manage);
    void SyncConfig(Settings config,int editedIndex,bool clearManual);
    void SaveGeneral(GeneralOptions general);
    void UpdateAppearance(Appearance look,bool dark,bool save);
    void SetTriggers(TriggerPair triggers);
    Task<bool> SetPermission(bool alwaysAdmin);
    void SetUpdates(UpdateOptions updates);
    void TestRumble(int level);
    void SetRumblePreview(int level);
    void CloseRumblePreview();
    void Calibrate();
    void RestartEngine();
    void RefreshInfo();
    void RefreshFullscreen();
    void QuitDaemon();
    void TrayMenuResult(TrayMenuRequest request,bool shown);

    bool IsShortcutBound(int slot);
    string ChangeShortcut(int slot,Shortcut key,out GeneralOptions updated);
    void SetLogin(bool enable);
    Task<GeneralOptions> SetSilent(bool enable);
    GeneralOptions ApplySteamIsolation(bool enable);
    bool RequestAdmin(bool settings);
    Task RunUpdateAsync(bool install);
    Task<(InputEntry[] Rows,long Dropped)> GetArchiveSnapshotAsync();
    Task<string[]> ReadComponentsAsync(bool forceSony);
}

internal sealed class PipeDaemonClient : IDaemonClient
{
    readonly NamedPipeClientStream pipe;
    readonly CancellationTokenSource cts=new();
    readonly object writeLock=new();
    readonly object dispatchLock=new();
    readonly ConcurrentDictionary<string,TaskCompletionSource<IpcRpcReply>> pendingRpc=new();
    readonly TaskCompletionSource<DaemonSnapshot> initialSnapshot=new(TaskCreationOptions.RunContinuationsAsynchronously);
    DispatcherQueue? dispatcher;
    Queue<Action>? pendingEvents=new();
    UiPresentationState? lastPresentation;
    volatile bool[] boundShortcuts=new bool[Shortcut.Count];
    volatile bool connected=true;
    int disposed;

    public bool IsConnected=>connected && disposed==0;

    public event Action<DaemonSnapshot>? SnapshotReceived;
    public event Action<StatusUpdatePacket>? StatusReceived;
    public event Action<InputEntry[]>? OperationEntriesReceived;
    public event Action<int,long>? PadCommandReceived;
    public event Action<int>? ChordCapturedReceived;
    public event Action<IpcProtocol.UiActionKind,int,bool>? UiActionReceived;
    public event Action? Disconnected;
    internal event Action<TrayMenuRequest>? TrayMenuReceived;

    PipeDaemonClient(int daemonPid){
        using(var proc=Process.GetProcessById(daemonPid)){
            if(proc.HasExited)throw new IOException($"守护进程 {daemonPid} 已退出。");
        }
        pipe=new NamedPipeClientStream(".",IpcProtocol.PipeName(daemonPid),PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try{
            pipe.Connect(5000);
            if(!IpcProtocol.VerifyServer(pipe,daemonPid))
                throw new UnauthorizedAccessException("无法验证守护进程身份。");
        }catch{
            pipe.Dispose();
            throw;
        }
        _=Task.Run(ReadLoopAsync);
    }

    internal PipeDaemonClient(int daemonPid,DispatcherQueue dispatcher):this(daemonPid){
        AttachDispatcher(dispatcher);
    }

    internal static Task<PipeDaemonClient> BeginPreconnect(int daemonPid)=>Task.Run(async ()=>{
        var client=new PipeDaemonClient(daemonPid);
        try{
            await client.WaitForInitialSnapshotAsync(5000).ConfigureAwait(false);
            return client;
        }catch{
            client.Dispose();
            throw;
        }
    });

    internal void AttachDispatcher(DispatcherQueue queue){
        lock(dispatchLock){
            dispatcher=queue;
            if(pendingEvents is {Count:>0} queued){
                pendingEvents=null;
                queue.TryEnqueue(()=>{
                    while(queued.TryDequeue(out var action))action();
                });
            }else{
                pendingEvents=null;
            }
        }
    }

    void Dispatch(Action action){
        DispatcherQueue? target;
        lock(dispatchLock){
            if(dispatcher==null){
                pendingEvents?.Enqueue(action);
                return;
            }
            target=dispatcher;
        }
        target.TryEnqueue(()=>action());
    }

    internal async Task<DaemonSnapshot> WaitForInitialSnapshotAsync(int timeoutMs=5000){
        try{
            return await initialSnapshot.Task.WaitAsync(TimeSpan.FromMilliseconds(timeoutMs)).ConfigureAwait(false);
        }catch(TimeoutException){
            throw new TimeoutException("等待守护进程状态超时。");
        }
    }

    internal DaemonSnapshot WaitForInitialSnapshot(int timeoutMs=5000){
        if(!initialSnapshot.Task.Wait(timeoutMs))throw new TimeoutException("等待守护进程状态超时。");
        return initialSnapshot.Task.Result;
    }

    async Task ReadLoopAsync(){
        try{
            while(!cts.Token.IsCancellationRequested && pipe.IsConnected){
                var frame=await IpcProtocol.ReadFrameAsync(pipe,cts.Token).ConfigureAwait(false);
                if(frame==null)break;
                HandleFrame(frame.Value.Kind,frame.Value.Payload);
            }
        }catch(OperationCanceledException){
        }catch(Exception ex){
            if(disposed==0)Log.Write("UI IPC 断开："+ex.Message);
        }finally{
            connected=false;
            foreach(var kv in pendingRpc){
                if(pendingRpc.TryRemove(kv.Key,out var tcs))
                    tcs.TrySetException(new IOException("与守护进程的连接已断开。"));
            }
            initialSnapshot.TrySetException(new IOException("与守护进程的连接已断开。"));
            if(disposed==0)Dispatch(()=>Disconnected?.Invoke());
        }
    }

    void HandleFrame(IpcProtocol.Kind kind,byte[] payload){
        switch(kind){
            case IpcProtocol.Kind.Snapshot:{
                var snap=IpcProtocol.ReadJson<DaemonSnapshot>(payload);
                if(snap==null)return;
                if(snap.BoundShortcuts is {Length:>0} bound)boundShortcuts=bound;
                if(!initialSnapshot.TrySetResult(snap))
                    Dispatch(()=>SnapshotReceived?.Invoke(snap));
                break;
            }
            case IpcProtocol.Kind.StatusUpdate:{
                var packet=IpcProtocol.DecodeStatusUpdate(payload);
                Dispatch(()=>StatusReceived?.Invoke(packet));
                break;
            }
            case IpcProtocol.Kind.OperationEntries:{
                var entries=IpcProtocol.ReadJson<InputEntry[]>(payload);
                if(entries!=null)Dispatch(()=>OperationEntriesReceived?.Invoke(entries));
                break;
            }
            case IpcProtocol.Kind.PadCommand:{
                var (button,sampledAt)=IpcProtocol.DecodePadCommand(payload);
                Dispatch(()=>PadCommandReceived?.Invoke(button,sampledAt));
                break;
            }
            case IpcProtocol.Kind.ChordCaptured:{
                int bits=IpcProtocol.DecodeInt32(payload);
                Dispatch(()=>ChordCapturedReceived?.Invoke(bits));
                break;
            }
            case IpcProtocol.Kind.TrayMenu:{
                var request=IpcProtocol.ReadJson<TrayMenuRequest>(payload);
                Dispatch(()=>TrayMenuReceived?.Invoke(request));
                break;
            }
            case IpcProtocol.Kind.UiAction:{
                var (action,arg1,arg2)=IpcProtocol.DecodeUiAction(payload);
                Dispatch(()=>UiActionReceived?.Invoke(action,arg1,arg2));
                break;
            }
            case IpcProtocol.Kind.RpcReply:{
                var reply=IpcProtocol.ReadJson<IpcRpcReply>(payload);
                if(reply!=null && pendingRpc.TryRemove(reply.RequestId,out var tcs))tcs.TrySetResult(reply);
                break;
            }
        }
    }

    void SendFrame(IpcProtocol.Kind kind,ReadOnlySpan<byte> payload){
        if(!IsConnected)return;
        lock(writeLock){
            if(!IsConnected)return;
            try{IpcProtocol.WriteFrame(pipe,kind,payload);}
            catch{connected=false;}
        }
    }

    void SendJson<T>(IpcProtocol.Kind kind,T value){
        if(!IsConnected)return;
        lock(writeLock){
            if(!IsConnected)return;
            try{IpcProtocol.WriteJson(pipe,kind,value);}
            catch{connected=false;}
        }
    }

    public void SendPresentation(UiPresentationState state,bool force=false){
        if(!force && Equals(lastPresentation,state))return;
        lastPresentation=state;
        SendJson(IpcProtocol.Kind.UiPresentation,state);
    }

    public void NotifyUiHidden(){
        lastPresentation=null;
        SendFrame(IpcProtocol.Kind.UiHidden,[]);
    }

    public void NotifyUiClosing()=>SendFrame(IpcProtocol.Kind.UiClosing,[]);

    void SendCommand(DaemonCommand cmd)=>SendJson(IpcProtocol.Kind.Command,cmd);

    public void SelectProfile(int index)=>SendCommand(new("SelectProfile",Index:index));
    public void UseProfile(int? index)=>SendCommand(new("UseProfile",OptionalIndex:index));
    public void SetAutomatic(bool automatic)=>SendCommand(new("SetAutomatic",Flag:automatic));
    public void SetMode(int index,OutputMode mode,int? wheelLevel=null)=>
        SendCommand(new("SetMode",Index:index,Mode:mode,Flag:wheelLevel.HasValue,Value:wheelLevel??0));
    public void TogglePause()=>SendCommand(new("TogglePause"));
    public void SetManage(bool manage)=>SendCommand(new("SetManage",Flag:manage));
    public void SyncConfig(Settings config,int editedIndex,bool clearManual)=>
        SendCommand(new("SyncConfig",Index:editedIndex,Flag2:clearManual,Config:config));
    public void SaveGeneral(GeneralOptions general)=>SendCommand(new("SaveGeneral",General:general));
    public void UpdateAppearance(Appearance look,bool dark,bool save)=>
        SendCommand(new("UpdateAppearance",Flag:dark,Flag2:save,Look:look));
    public void SetTriggers(TriggerPair triggers)=>SendCommand(new("SetTriggers",Triggers:triggers));
    public async Task<bool> SetPermission(bool alwaysAdmin)=>
        (await RpcAsync(new(Guid.NewGuid().ToString("N"),"SetPermission",Flag:alwaysAdmin))).Flag;
    public void SetUpdates(UpdateOptions updates)=>SendCommand(new("SetUpdates",Updates:updates));
    public void TestRumble(int level)=>SendCommand(new("TestRumble",Value:level));
    public void SetRumblePreview(int level)=>SendCommand(new("SetRumblePreview",Value:level));
    public void CloseRumblePreview()=>SendCommand(new("CloseRumblePreview"));
    public void Calibrate()=>SendCommand(new("Calibrate"));
    public void RestartEngine()=>SendCommand(new("RestartEngine"));
    public void RefreshInfo()=>SendCommand(new("RefreshInfo"));
    public void RefreshFullscreen()=>SendCommand(new("RefreshFullscreen"));
    public void TrayMenuResult(TrayMenuRequest request,bool shown)=>
        SendJson(IpcProtocol.Kind.TrayMenu,new TrayMenuResult(request,shown));
    public void QuitDaemon()=>SendCommand(new("QuitDaemon"));

    async Task<IpcRpcReply> RpcAsync(IpcRpcCall call,CancellationToken token=default){
        if(!IsConnected)throw new IOException("守护进程未连接。");
        var tcs=new TaskCompletionSource<IpcRpcReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        pendingRpc[call.RequestId]=tcs;
        try{
            SendJson(IpcProtocol.Kind.RpcCall,call);
            using var timeoutCts=CancellationTokenSource.CreateLinkedTokenSource(cts.Token,token);
            timeoutCts.CancelAfter(35000);
            using var reg=timeoutCts.Token.Register(()=>tcs.TrySetCanceled(timeoutCts.Token));
            var reply=await tcs.Task.ConfigureAwait(false);
            if(!reply.Ok)throw new IOException(reply.Message??"操作失败。");
            return reply;
        }finally{
            pendingRpc.TryRemove(call.RequestId,out _);
        }
    }

    IpcRpcReply RpcSync(IpcRpcCall call)=>Task.Run(()=>RpcAsync(call)).GetAwaiter().GetResult();

    public bool IsShortcutBound(int slot)=>slot>=0 && slot<boundShortcuts.Length && boundShortcuts[slot];

    public string ChangeShortcut(int slot,Shortcut key,out GeneralOptions updated){
        var reply=RpcSync(new(Guid.NewGuid().ToString("N"),"ChangeShortcut",Slot:slot,Shortcut:key));
        if(reply.BoundShortcuts is {Length:>0} bound)boundShortcuts=bound;
        updated=reply.General??new GeneralOptions{PadBindings=Shortcut.Defaults()};
        return reply.Message??"";
    }

    public async Task<GeneralOptions> SetSilent(bool enable)=>
        (await RpcAsync(new(Guid.NewGuid().ToString("N"),"SetSilent",Flag:enable))).General
            ??throw new IOException("未返回启动设置。");

    public void SetLogin(bool enable)=>
        RpcSync(new(Guid.NewGuid().ToString("N"),"SetLogin",Flag:enable));

    public GeneralOptions ApplySteamIsolation(bool enable){
        var reply=RpcSync(new(Guid.NewGuid().ToString("N"),"SteamApply",Flag:enable));
        return reply.General??throw new IOException("未返回通用设置。");
    }

    public bool RequestAdmin(bool settings){
        var reply=RpcSync(new(Guid.NewGuid().ToString("N"),"RequestAdmin",Flag:false,Flag2:settings));
        return reply.Flag;
    }

    public async Task RunUpdateAsync(bool install)=>
        await RpcAsync(new(Guid.NewGuid().ToString("N"),"RunUpdate",Flag:install));

    public async Task<(InputEntry[] Rows,long Dropped)> GetArchiveSnapshotAsync(){
        var reply=await RpcAsync(new(Guid.NewGuid().ToString("N"),"GetArchiveSnapshot"));
        return (reply.ArchiveRows??Array.Empty<InputEntry>(),reply.Dropped);
    }

    public async Task<string[]> ReadComponentsAsync(bool forceSony){
        var reply=await RpcAsync(new(Guid.NewGuid().ToString("N"),"ReadComponents",Flag:forceSony));
        return reply.Components??Array.Empty<string>();
    }

    public void Dispose(){
        if(Interlocked.Exchange(ref disposed,1)!=0)return;
        connected=false;
        lock(dispatchLock){pendingEvents?.Clear();pendingEvents=null;}
        cts.Cancel();
        pipe.Dispose();
        cts.Dispose();
    }
}
