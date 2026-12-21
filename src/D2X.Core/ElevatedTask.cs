using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;

namespace D2X;

// Only the opt-in, administrator-maintained distribution can register an action.
// A path match alone is insufficient: the host loads native and managed siblings.
internal static class ElevatedTask
{
    internal const string Mode="--authorized-task";
    internal const string RegisterFlag="--register-admin-task";
    internal const string Marker="protected.install";
    internal static readonly string InstallRoot=Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"D2X");
    internal static readonly string InstalledExe=Path.Combine(InstallRoot,"D2X.exe");
    internal static bool ProtectedPath(string? path)=>string.Equals(path,InstalledExe,StringComparison.OrdinalIgnoreCase);
    static readonly XNamespace Ns="http://schemas.microsoft.com/windows/2004/02/mit/task";
    static string Sid(){
        using var user=WindowsIdentity.GetCurrent();
        return user.User?.Value??throw new InvalidOperationException("无法读取当前账户。");
    }
    internal static string TaskName(string path,string sid){
        string key=sid+"|"+Path.GetFullPath(path).ToUpperInvariant();
        return "D2X-Elevated-"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)).AsSpan(0,8));
    }
    internal static string TaskName(string path)=>TaskName(path,Sid());

    static bool Trusted(string? sid)=>sid is "S-1-5-18" or "S-1-5-32-544" or
        "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";
    internal static bool SecureAcl(FileSystemSecurity acl){
        if(!Trusted(acl.GetOwner(typeof(SecurityIdentifier))?.Value) ||
           new RawSecurityDescriptor(acl.GetSecurityDescriptorBinaryForm(),0).DiscretionaryAcl==null)
            return false;
        const FileSystemRights write=FileSystemRights.Write|FileSystemRights.Delete|FileSystemRights.DeleteSubdirectoriesAndFiles|
            FileSystemRights.ChangePermissions|FileSystemRights.TakeOwnership|(FileSystemRights)0x50000000;
        foreach(FileSystemAccessRule rule in acl.GetAccessRules(true,true,typeof(SecurityIdentifier)))
            if(rule.AccessControlType==AccessControlType.Allow && (rule.PropagationFlags&PropagationFlags.InheritOnly)==0 &&
               !Trusted(rule.IdentityReference.Value) && (rule.FileSystemRights&write)!=0)return false;
        return true;
    }
    static bool Secure(FileSystemInfo item){
        if((item.Attributes&FileAttributes.ReparsePoint)!=0)return false;
        if(item is FileInfo file)return SecureAcl(file.GetAccessControl());
        var dir=(DirectoryInfo)item;
        return SecureAcl(dir.GetAccessControl()) && dir.EnumerateFileSystemInfos().All(Secure);
    }
    internal static bool Eligible(string? path){
        if(!ProtectedPath(path) || !File.Exists(path) || !File.Exists(Path.Combine(InstallRoot,Marker)) ||
           File.Exists(Path.Combine(InstallRoot,"portable.flag")))return false;
        try{
            var dir=new DirectoryInfo(InstallRoot);
            return dir.Parent is {} parent && (parent.Attributes&FileAttributes.ReparsePoint)==0 &&
                SecureAcl(parent.GetAccessControl()) && Secure(dir);
        }catch(Exception e){Log.Write("检查受保护安装："+e.Message);return false;}
    }

    internal static string BuildTaskXml(string userSid,string exePath,string arguments,bool onLogon){
        if(!Path.IsPathFullyQualified(exePath) || Path.GetFileName(exePath)!="D2X.exe" || arguments!=Mode)
            throw new ArgumentException("无效的 D2X 启动命令。");
        var task=new XElement(Ns+"Task",new XAttribute("version","1.2"),
            new XElement(Ns+"Triggers",onLogon?new XElement(Ns+"LogonTrigger",
                new XElement(Ns+"Enabled",true),new XElement(Ns+"UserId",userSid)):null),
            new XElement(Ns+"Principals",new XElement(Ns+"Principal",new XAttribute("id","Author"),
                new XElement(Ns+"UserId",userSid),new XElement(Ns+"LogonType","InteractiveToken"),
                new XElement(Ns+"RunLevel","HighestAvailable"))),
            new XElement(Ns+"Settings",new XElement(Ns+"MultipleInstancesPolicy","IgnoreNew"),
                new XElement(Ns+"DisallowStartIfOnBatteries",false),new XElement(Ns+"StopIfGoingOnBatteries",false),
                new XElement(Ns+"AllowHardTerminate",false),new XElement(Ns+"AllowStartOnDemand",true),
                new XElement(Ns+"Enabled",true),new XElement(Ns+"ExecutionTimeLimit","PT0S")),
            new XElement(Ns+"Actions",new XAttribute("Context","Author"),
                new XElement(Ns+"Exec",new XElement(Ns+"Command",exePath),new XElement(Ns+"Arguments",arguments),
                    new XElement(Ns+"WorkingDirectory",Path.GetDirectoryName(exePath)))));
        return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n"+task;
    }
    // Null means foreign or malformed, false means on-demand only.
    internal static bool? Match(string xml,string sid,string path){
        if(xml.Length>65536)return null;
        try{
            using var input=System.Xml.XmlReader.Create(new StringReader(xml),new System.Xml.XmlReaderSettings{DtdProcessing=System.Xml.DtdProcessing.Prohibit});
            var root=XElement.Load(input);
            if(root.Name!=Ns+"Task")return null;
            var exec=root.Elements(Ns+"Actions").Single().Elements().Single();
            var principal=root.Elements(Ns+"Principals").Single().Elements().Single();
            var trigger=root.Elements(Ns+"Triggers").SingleOrDefault()?.Elements().SingleOrDefault();
            string? Value(XElement parent,string name)=>parent.Elements(Ns+name).SingleOrDefault()?.Value;
            if(exec.Name!=Ns+"Exec" || principal.Name!=Ns+"Principal" ||
               Value(principal,"UserId")!=sid || Value(principal,"RunLevel")!="HighestAvailable" ||
               Value(principal,"LogonType")!="InteractiveToken" || Value(exec,"Arguments")!=Mode ||
               !string.Equals(Value(exec,"Command"),path,StringComparison.OrdinalIgnoreCase) ||
               !string.Equals(Value(exec,"WorkingDirectory"),Path.GetDirectoryName(path),StringComparison.OrdinalIgnoreCase))
                return null;
            if(trigger==null)return false;
            return trigger.Name==Ns+"LogonTrigger" && Value(trigger,"Enabled")!="false" &&
                Value(trigger,"UserId")==sid?true:null;
        }catch(Exception e) when(e is System.Xml.XmlException or InvalidOperationException){return null;}
    }

    static int Run(params string[] args){
        var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"schtasks.exe")){
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Environment.SystemDirectory};
        foreach(string arg in args)info.ArgumentList.Add(arg);
        using var process=Process.Start(info)??throw new IOException("无法启动 Windows 任务计划程序。");
        if(!process.WaitForExit(8000))throw new TimeoutException("Windows 任务计划程序响应超时。");
        return process.ExitCode;
    }
    // Read registered XML through the Unicode API (no console code-page conversion).
    // Never replace or remove a task belonging to a different application or user.
    static dynamic? Find(string path){
        dynamic scheduler=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true)!)!;
        scheduler.Connect();
        try{return scheduler.GetFolder(@"\").GetTask(TaskName(path));}
        catch(Exception e) when(e.HResult==unchecked((int)0x80070002)){return null;}
    }
    internal static bool? QueryRegisteredCommand(string path){
        if(!ProtectedPath(path))return null;
        dynamic? task=Find(path);
        if(task==null)return null;
        return Match((string)task.Xml,Sid(),path)??throw new InvalidDataException("同名计划任务不属于当前 D2X，未更改。");
    }
    internal static void Register(string path,bool onLogon){
        if(!PermissionsLogic.Elevated || !Eligible(path))throw new UnauthorizedAccessException("需要受保护安装及管理员权限。");
        string sid=Sid(),name=TaskName(path,sid);
        bool existing=QueryRegisteredCommand(path).HasValue;
        string xml=Path.Combine(InstallRoot,Guid.NewGuid().ToString("N")+".xml");
        try{
            using(var file=new FileStream(xml,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var writer=new StreamWriter(file,Encoding.Unicode))writer.Write(BuildTaskXml(sid,path,Mode,onLogon));
            string[] create=["/Create","/TN",name,"/XML",xml];
            if(Run(existing?[..create,"/F"]:create)!=0)throw new IOException("未能注册 D2X 计划任务。");
            dynamic task=Find(path)??throw new IOException("未能读取 D2X 计划任务。");
            if(QueryRegisteredCommand(path)!=onLogon)throw new IOException("计划任务校验失败。");
            // Grant the interactive owner read/run, never change or delete.
            task.SetSecurityDescriptor("O:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;GRGX;;;"+sid+")",0x10);
        }finally{File.Delete(xml);}
    }
    internal static void Unregister(string path){
        if(QueryRegisteredCommand(path)==null)return;
        if(Run("/Delete","/TN",TaskName(path),"/F")!=0 && QueryRegisteredCommand(path)!=null)
            throw new IOException("无法删除计划任务，下次使用管理员权限时重试。");
    }
    internal static bool TryRun(string path){
        try{
            return Eligible(path) && QueryRegisteredCommand(path)!=null && Run("/Run","/TN",TaskName(path))==0;
        }catch(Exception e){Log.Write("启动计划任务："+e.Message);return false;}
    }
}
