using System;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Threading;

namespace D2X;

internal static class PermissionsLogic
{
    internal static bool Elevated {get;}=IsElevated();
    static bool IsElevated(){
        using var identity=WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }
    // Never inherit an earlier per-launch UAC preference as consent to a persistent task.
    internal static string FilePath=>Path.Combine(Settings.Folder,ElevatedTask.ProtectedPath(Environment.ProcessPath)?
        "protected-permission.txt":"startup-permission.txt");
    internal static bool? ParsePermission(string? value)=>value switch{
        "ask-admin" or "ask-admin-login"=>true,"standard"=>false,_=>null
    };
    internal static bool AutoRequest(bool? preference,bool elevated,bool setup)=>
        preference==true && !elevated && !setup;
    internal static string ResumeFlags(bool tray,bool settings,bool paused)=>
        (tray?" --tray":settings?" --permissions":"")+(paused?" --paused":"");
    internal static string ReadyName(Guid ticket)=>@"Local\D2X.Relaunch."+ticket.ToString("N");

    internal static bool? Load(out bool login){
        login=false;
        try{
            if(File.Exists(FilePath)){
                string value=File.ReadAllText(FilePath);
                login=value=="ask-admin-login";
                return ParsePermission(value);
            }
        }
        catch(IOException e){Log.Write(e.Message);}
        return null;
    }

    internal static string Preference(bool value,bool login)=>value?(login?"ask-admin-login":"ask-admin"):"standard";
    internal static void Save(bool value,bool login=false){
        Directory.CreateDirectory(Settings.Folder);
        string temp=FilePath+"."+Guid.NewGuid().ToString("N");
        try{
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var writer=new StreamWriter(stream))writer.Write(Preference(value,login));
            File.Move(temp,FilePath,true);
        }finally{File.Delete(temp);}
    }

    internal static void AwaitPrevious(string[] args,string processPath){
        int idx=Array.IndexOf(args,"--restart-admin");
        if(!VirtualSense.Elevated || idx<0 || args.Length<idx+4
            || !Guid.TryParseExact(args[idx+1],"N",out var ticket)
            || !int.TryParse(args[idx+2],out int pid))throw new InvalidOperationException("重启参数无效。");
        using var user=System.Security.Principal.WindowsIdentity.GetCurrent();
        if(user.User?.Value!=args[idx+3])throw new InvalidOperationException("请使用同一 Windows 账户。");
        using var previous=Process.GetProcessById(pid);
        using var current=Process.GetCurrentProcess();
        if(previous.SessionId!=current.SessionId ||
           !string.Equals(previous.MainModule?.FileName,processPath,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("无法确认原程序。");
        using var ready=EventWaitHandle.OpenExisting(ReadyName(ticket));
        ready.Set();
        if(!previous.WaitForExit(15000))throw new TimeoutException("原程序尚未退出，已取消重启。");
    }
}
