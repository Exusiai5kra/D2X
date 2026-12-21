using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace D2X;

// Run only on a configuration worker. Neither probing nor restarting opens a HID stream.
internal sealed class UsbOverclockDevice(string id) : DualSenseOverclock.IDevice
{
    public bool IsEdge {get;}=DualSenseOverclock.IsEdge(id);
    const string Cfg="cfgmgr32.dll";
    const int PresentUsb=0x101,LowerFilters=0x13;
    [DllImport(Cfg,CharSet=CharSet.Unicode)] static extern int CM_Get_Device_ID_List_SizeW(out int size,string filter,int flags);
    [DllImport(Cfg,CharSet=CharSet.Unicode)] static extern int CM_Get_Device_ID_ListW(string filter,[Out] char[] ids,int length,int flags);
    [DllImport(Cfg,CharSet=CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint node,string instance,int flags);
    [DllImport(Cfg)] static extern int CM_Get_Parent(out uint parent,uint child,int flags);
    [DllImport(Cfg,CharSet=CharSet.Unicode)] static extern int CM_Get_Device_IDW(uint node,StringBuilder name,int length,int flags);
    [DllImport(Cfg)] static extern int CM_Get_DevNode_Status(out uint status,out uint problem,uint node,int flags);
    [DllImport(Cfg)] static extern int CM_Open_DevNode_Key(uint node,int access,int profile,int disposition,out SafeRegistryHandle key,int flags);
    [DllImport(Cfg)] static extern int CM_Set_DevNode_Registry_PropertyW(uint node,int property,byte[]? data,int bytes,int flags);
    [DllImport(Cfg)] static extern int CM_Disable_DevNode(uint node,int flags);
    [DllImport(Cfg)] static extern int CM_Enable_DevNode(uint node,int flags);

    static void Check(int code){
        if(code!=0)throw new IOException($"USB 设备操作失败 (CM 0x{code:X})");
    }
    static uint Node(string instance){
        Check(CM_Locate_DevNodeW(out var node,instance,0));
        return node;
    }
    static IEnumerable<string> Ancestors(uint node){
        var name=new StringBuilder(512);
        for(int i=0;i<16 && CM_Get_Parent(out var parent,node,0)==0;i++){
            node=parent;
            name.Clear();
            if(CM_Get_Device_IDW(node,name,name.Capacity,0)!=0)yield break;
            yield return name.ToString();
        }
    }
    internal static bool Physical(string instance,string? service,string? classGuid,IEnumerable<string> ancestors){
        const StringComparison comparison=StringComparison.OrdinalIgnoreCase;
        if(!DualSenseOverclock.SonyUsb(instance) ||
            !(string.Equals(service,"HidUsb",comparison) ||
              string.Equals(classGuid,"{745a17a0-74d3-11d0-b6fe-00a0c90f57da}",comparison)))return false;
        // The immediate parent must be the matching composite device. External USB hubs
        // may sit between it and the host controller; reject software/virtual buses.
        string composite=instance[..instance.IndexOf("&MI_",comparison)]+@"\";
        using var chain=ancestors.GetEnumerator();
        if(!chain.MoveNext() || !chain.Current.StartsWith(composite,comparison))return false;
        while(chain.MoveNext()){
            string id=chain.Current;
            if(id.StartsWith(@"USB\ROOT_HUB",comparison))
                return chain.MoveNext() && chain.Current.StartsWith(@"PCI\",comparison);
            if(!id.StartsWith(@"USB\",comparison))return false;
        }
        return false;
    }
    internal static IEnumerable<string> Connected(){
        Check(CM_Get_Device_ID_List_SizeW(out int size,"USB",PresentUsb));
        var buffer=new char[size];
        Check(CM_Get_Device_ID_ListW("USB",buffer,size,PresentUsb));
        foreach(var instance in new string(buffer).Split('\0',StringSplitOptions.RemoveEmptyEntries))
        {
            if(!DualSenseOverclock.SonyUsb(instance))continue;
            using var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\"+instance);
            if(key!=null && Physical(instance,key.GetValue("Service") as string,key.GetValue("ClassGUID") as string,
                Ancestors(Node(instance))))yield return instance;
        }
    }
    internal static bool BluetoothConnected()=>HidSharp.DeviceList.Local.GetHidDevices(0x054c)
        .Any(d=>d.ProductID is 0x0ce6 or 0x0df2 && d.GetMaxInputReportLength()>64 && Reports.IsPhysical(d.DevicePath));

    internal bool Attached=>CM_Get_DevNode_Status(out var flags,out _,Node(id),0)==0 && (flags&8)!=0 &&
        Reports.FilterAttached(id,@"\Driver\hidusbf");
    public string[] Lower{
        get{
            using var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\"+id)
                ??throw new IOException("找不到 USB 设备配置");
            return key.GetValue("LowerFilters") switch{
                null=>[],string[] list=>list,_=>throw new IOException("设备过滤器格式异常，已取消操作")
            };
        }
        set{
            byte[]? bytes=value.Length==0?null:Encoding.Unicode.GetBytes(string.Join('\0',value)+"\0\0");
            Check(CM_Set_DevNode_Registry_PropertyW(Node(id),LowerFilters,bytes,bytes?.Length??0,0));
        }
    }
    // CM_REGISTRY_SOFTWARE + OpenExisting: same per-device key as SetupDiOpenDevRegKey(DIREG_DRV).
    public int? PollInterval{
        get{
            Check(CM_Open_DevNode_Key(Node(id),1,0,1,out var handle,1));
            using var key=RegistryKey.FromHandle(handle);
            return key.GetValue("bInterval") switch{
                null=>null,int value=>value,_=>throw new IOException("bInterval 格式异常，已取消操作")
            };
        }
        set{
            Check(CM_Open_DevNode_Key(Node(id),2,0,1,out var handle,1));
            using var key=RegistryKey.FromHandle(handle);
            if(value.HasValue)key.SetValue("bInterval",value.Value,RegistryValueKind.DWord);
            else key.DeleteValue("bInterval",false);
        }
    }

    public void Restart(){
        uint node=Node(id);
        // No forced or persistent disable. A veto must not leave the controller switched off.
        Check(CM_Disable_DevNode(node,4));
        int result=CM_Enable_DevNode(node,0);
        if(result!=0)Check(CM_Enable_DevNode(Node(id),0));
    }
    public bool Verified(bool enable,int? interval){
        for(int i=0;i<30;i++){
            if(CM_Locate_DevNodeW(out var node,id,0)==0 && CM_Get_DevNode_Status(out var flags,out _,node,0)==0 &&
               (flags&8)!=0 && Attached==enable && Lower.Any(DualSenseOverclock.IsFilter)==enable && PollInterval==interval)
                return true;
            Thread.Sleep(100);
        }
        return false;
    }
}
