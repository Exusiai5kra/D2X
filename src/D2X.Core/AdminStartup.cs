using System;
using System.Threading;

namespace D2X;

// An on-demand launch uses a fixed action. Never forward a caller-supplied
// executable, command line or script to the elevated process.
internal static class AdminStartup
{
    static string Event(string id)=>@"Local\"+ElevatedTask.TaskName(ElevatedTask.InstalledExe)+"."+id;
    internal static bool TryHandoff(bool tray,bool paused){
        try{
            using var ready=new EventWaitHandle(false,EventResetMode.ManualReset,Event("Ready"),out bool mine);
            if(!mine)return false;
            using var hidden=new EventWaitHandle(tray,EventResetMode.ManualReset,Event("Tray"));
            using var resume=new EventWaitHandle(paused,EventResetMode.ManualReset,Event("Paused"));
            return ElevatedTask.TryRun(ElevatedTask.InstalledExe) && ready.WaitOne(10000);
        }catch(Exception e){Log.Write("计划任务交接："+e.Message);return false;}
    }
    internal static bool Accept(bool login,out bool tray,out bool paused){
        tray=true;paused=false;
        if(!EventWaitHandle.TryOpenExisting(Event("Ready"),out var ready))return login;
        using(ready)
        using(var hidden=EventWaitHandle.OpenExisting(Event("Tray")))
        using(var resume=EventWaitHandle.OpenExisting(Event("Paused"))){
            tray=hidden.WaitOne(0);
            paused=resume.WaitOne(0);
            ready.Set();
        }
        // The launcher holds the two instance locks until it observes Ready.
        for(int i=0;i<200;i++){
            if(!Mutex.TryOpenExisting(@"Local\D2X.Desktop",out var mutex))return true;
            mutex.Dispose();
            Thread.Sleep(25);
        }
        return false;
    }

    internal static bool Relaunch(bool managed,Func<bool> handoff,Func<bool> request)=>
        (managed && handoff()) || request();

    internal static void Enable(string path,bool login,bool wasEnabled,bool wasLogin)=>
        Commit(login,wasEnabled,wasLogin,on=>ElevatedTask.Register(path,on),()=>ElevatedTask.Unregister(path),
            on=>GeneralStorage.SetLogin(on,true,path),()=>PermissionsLogic.Save(true,login));

    // Keep the old startup route until task registration has been verified.
    internal static void Commit(bool login,bool wasEnabled,bool wasLogin,Action<bool> register,
        Action remove,Action<bool> setLogin,Action save){
        bool changed=false;
        try{
            register(login);
            changed=true;
            if(login)setLogin(false);
            save();
        }catch{
            if(!changed)throw;
            try{
                if(wasEnabled)register(wasLogin);
                else{
                    remove();
                    if(wasLogin)setLogin(true);
                }
            }catch(Exception e){Log.Write("回退登录设置："+e.Message);}
            throw;
        }
    }
    internal static bool Disable(string path,bool login)=>Revoke(login,()=>PermissionsLogic.Save(false),
        ()=>ElevatedTask.Unregister(path),()=>GeneralStorage.SetLogin(true,true,path),Log.Write);

    internal static bool Revoke(bool login,Action save,Action remove,Action restore,Action<string> log){
        // Revoke consent first: even a pending task must no longer start the daemon.
        save();
        try{remove();}
        catch(Exception e){log("计划任务待清理："+e.Message);}
        if(login)try{restore();}
        catch(Exception e){log("未能恢复普通登录启动："+e.Message);return false;}
        return login;
    }
}
