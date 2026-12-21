using System;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace D2X;

[TestClass]
public sealed class ElevatedTaskTests
{
    const string Sid="S-1-5-21-111-222-333-1001";
    const string PathA=@"C:\应用 & Games\D2X.exe";
    static readonly XNamespace Ns="http://schemas.microsoft.com/windows/2004/02/mit/task";
    static string Xml(bool login)=>ElevatedTask.BuildTaskXml(Sid,PathA,ElevatedTask.Mode,login);

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void SingleInteractiveAction(bool login){
        string xml=Xml(login);
        StringAssert.Contains(xml,"&amp;");
        var task=XElement.Parse(xml);
        var principal=task.Descendants(Ns+"Principal").Single();
        Assert.AreEqual(Sid,principal.Element(Ns+"UserId")!.Value);
        Assert.AreEqual("InteractiveToken",principal.Element(Ns+"LogonType")!.Value);
        Assert.AreEqual("HighestAvailable",principal.Element(Ns+"RunLevel")!.Value);
        var triggers=task.Element(Ns+"Triggers")!.Elements().ToArray();
        Assert.AreEqual(login?1:0,triggers.Length);
        if(login){
            Assert.AreEqual(Ns+"LogonTrigger",triggers[0].Name);
            Assert.AreEqual(Sid,triggers[0].Element(Ns+"UserId")!.Value);
            Assert.AreEqual("true",triggers[0].Element(Ns+"Enabled")!.Value);
        }
        var settings=task.Element(Ns+"Settings")!;
        foreach(string name in new[]{"DisallowStartIfOnBatteries","StopIfGoingOnBatteries","AllowHardTerminate"})
            Assert.AreEqual("false",settings.Element(Ns+name)!.Value);
        Assert.AreEqual("true",settings.Element(Ns+"AllowStartOnDemand")!.Value);
        Assert.AreEqual("true",settings.Element(Ns+"Enabled")!.Value);
        Assert.AreEqual("PT0S",settings.Element(Ns+"ExecutionTimeLimit")!.Value);
        Assert.AreEqual("IgnoreNew",settings.Element(Ns+"MultipleInstancesPolicy")!.Value);
        Assert.AreEqual(login,ElevatedTask.Match(xml,Sid,PathA));
        Assert.AreEqual(PathA,task.Descendants(Ns+"Command").Single().Value);
        Assert.AreEqual(Path.GetDirectoryName(PathA),task.Descendants(Ns+"WorkingDirectory").Single().Value);
    }
    [TestMethod]
    public void WindowsAcceptsBothDefinitionsInMemory(){
        if(!OperatingSystem.IsWindows())return;
        using var current=System.Security.Principal.WindowsIdentity.GetCurrent();
        string sid=current.User!.Value;
        dynamic scheduler=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true)!)!;
        scheduler.Connect();
        foreach(bool login in new[]{false,true}){
            dynamic definition=scheduler.NewTask(0);
            definition.XmlText=ElevatedTask.BuildTaskXml(sid,PathA,ElevatedTask.Mode,login);
            string roundtrip=definition.XmlText;
            Assert.AreEqual(login,ElevatedTask.Match(roundtrip,sid,PathA),roundtrip.Replace(sid,"[account]"));
        }
    }
    [TestMethod]
    public void RejectForeignActionAndUnexpectedArguments(){
        var xml=Xml(true);
        foreach(string changed in new[]{xml.Replace("D2X.exe","D2X.UI.exe"),xml.Replace("InteractiveToken","Password"),
            xml.Replace("HighestAvailable","LeastPrivilege"),xml.Replace(ElevatedTask.Mode,"--login"),
            xml.Replace("</Actions>","<Exec /></Actions>"),xml.Replace("</Triggers>","<BootTrigger /></Triggers>"),
            xml.Replace("</WorkingDirectory>","\\sub</WorkingDirectory>"),xml.Replace(Sid,Sid+"0"),"<invalid>",""}){
            Assert.IsNull(ElevatedTask.Match(changed,Sid,PathA),changed);
        }
        Assert.IsNull(ElevatedTask.Match(xml,Sid,@"D:\D2X.exe"));
        Assert.ThrowsExactly<ArgumentException>(()=>ElevatedTask.BuildTaskXml(Sid,PathA,"--custom",true));
        Assert.ThrowsExactly<ArgumentException>(()=>ElevatedTask.BuildTaskXml(Sid,"D2X.exe",ElevatedTask.Mode,true));
    }
    [TestMethod]
    public void TaskNameScopesPathAndUser(){
        string name=ElevatedTask.TaskName(PathA,Sid);
        Assert.AreEqual(name,ElevatedTask.TaskName(PathA.ToLowerInvariant(),Sid));
        Assert.AreNotEqual(name,ElevatedTask.TaskName(@"D:\Games\D2X.exe",Sid));
        Assert.AreNotEqual(name,ElevatedTask.TaskName(PathA,Sid+"0"));
        Assert.IsFalse(ElevatedTask.Eligible(PathA));
        Assert.IsFalse(ElevatedTask.ProtectedPath(null));
        Assert.IsTrue(GeneralStorage.IsInstalled(ElevatedTask.InstalledExe));
        Assert.IsFalse(ElevatedTask.ProtectedPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","D2X","D2X.exe")));
    }
    [TestMethod]
    public void WritableFilesOrOwnersCannotBeAuthorized(){
        var acl=new FileSecurity();
        acl.SetSecurityDescriptorSddlForm("O:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;FRFX;;;BU)");
        Assert.IsTrue(ElevatedTask.SecureAcl(acl));
        foreach(string sddl in new[]{"O:BUD:P(A;;FA;;;BA)","O:BAD:P(A;;FA;;;BU)","O:BAD:P(A;;GW;;;AU)",
            "O:BAD:P(A;;WD;;;WD)","O:BAD:P(A;;DC;;;BU)","O:BAD:P(A;;FW;;;"+Sid+")"}){
            acl.SetSecurityDescriptorSddlForm(sddl);
            Assert.IsFalse(ElevatedTask.SecureAcl(acl),sddl);
        }
    }
    [TestMethod]
    [DataRow(true,true,true,0)]
    [DataRow(true,false,true,1)]
    [DataRow(true,false,false,1)]
    [DataRow(false,true,false,1)]
    public void HandoffFallsBackAtMostOnce(bool managed,bool accepted,bool consent,int expectedRequests){
        int attempts=0,requests=0;
        bool next=AdminStartup.Relaunch(managed,()=>{attempts++;return accepted;},()=>{requests++;return consent;});
        Assert.AreEqual(managed?1:0,attempts);
        Assert.AreEqual(expectedRequests,requests);
        Assert.AreEqual((managed && accepted) || consent,next);
    }

    [TestMethod]
    public void RegistrationFailureLeavesRunIntact(){
        int writes=0;
        Assert.ThrowsExactly<IOException>(()=>AdminStartup.Commit(true,false,true,_=>throw new IOException(),
            ()=>writes++,_=>writes++,()=>writes++));
        Assert.AreEqual(0,writes);
    }

    [TestMethod]
    public void LoginChangesAreTransactional(){
        var steps=new System.Collections.Generic.List<string>();
        void Run(bool login,bool wasEnabled,bool fail)=>AdminStartup.Commit(login,wasEnabled,true,
            on=>steps.Add("task "+on),()=>steps.Add("remove"),on=>steps.Add("run "+on),
            ()=>{steps.Add("save");if(fail)throw new IOException();});
        Run(true,false,false);
        CollectionAssert.AreEqual(new[]{"task True","run False","save"},steps);
        steps.Clear();
        Assert.ThrowsExactly<IOException>(()=>Run(true,false,true));
        CollectionAssert.AreEqual(new[]{"task True","run False","save","remove","run True"},steps);
        steps.Clear();
        Assert.ThrowsExactly<IOException>(()=>Run(false,true,true));
        CollectionAssert.AreEqual(new[]{"task False","save","task True"},steps);
    }

    [TestMethod]
    public void DisabledConsentSurvivesDeferredRemoval(){
        var steps=new System.Collections.Generic.List<string>();
        Assert.IsTrue(AdminStartup.Revoke(true,()=>steps.Add("saved"),()=>throw new UnauthorizedAccessException(),
            ()=>steps.Add("restored"),_=>steps.Add("deferred")));
        CollectionAssert.AreEqual(new[]{"saved","deferred","restored"},steps);
        steps.Clear();
        Assert.IsFalse(AdminStartup.Revoke(false,()=>steps.Add("saved"),()=>steps.Add("removed"),
            ()=>steps.Add("restored"),_=>steps.Add("deferred")));
        CollectionAssert.AreEqual(new[]{"saved","removed"},steps);
    }
    [TestMethod]
    public void OptInAndInstallModesStaySeparate(){
        Assert.IsNull(PermissionsLogic.ParsePermission(null));
        Assert.IsTrue(PermissionsLogic.ParsePermission("ask-admin")==true);
        Assert.AreEqual("ask-admin-login",PermissionsLogic.Preference(true,true));
        Assert.IsTrue(PermissionsLogic.ParsePermission(PermissionsLogic.Preference(true,true))==true);
        Assert.IsFalse(PermissionsLogic.ParsePermission(PermissionsLogic.Preference(false,true))==true);
        Assert.IsFalse(PermissionsLogic.AutoRequest(true,true,false));
        Assert.IsFalse(PermissionsLogic.AutoRequest(true,false,true));
        Assert.IsTrue(PermissionsLogic.AutoRequest(true,false,false));
        Assert.AreEqual("/S /PROTECTED",Release.SetupStart(PathA,true).Arguments);
        Assert.AreEqual("/S",Release.SetupStart(PathA,false).Arguments);
    }
}
