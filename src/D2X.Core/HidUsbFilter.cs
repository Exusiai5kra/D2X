using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace D2X;

internal static class HidUsbFilter
{
    // LordOfMice/hidusbf: hidusbf.zip / DRIVER/AMD64_AS/NoPatch/hidusbf.sys 1.2.0.12.
    // Pin the Microsoft-signed file, never load an arbitrary .sys from a user-writable directory.
    const string Digest="2F82CDEB36BDAA42EA1933A9B11F3B8E1BDB28E6D3E3DA7E65B4631B3375412D";
    const string Service=@"SYSTEM\CurrentControlSet\Services\HIDUSBF";
    const string Name="hidusbf.sys";
    static string Destination=>Path.Combine(Environment.SystemDirectory,"drivers",Name);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern nint OpenSCManager(string? machine,string? database,int access);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern nint CreateService(nint scm,string service,string display,int access,int type,int start,int error,
        string binary,string? group,nint tag,string? dependencies,string? account,string? password);
    [DllImport("advapi32.dll")] static extern bool CloseServiceHandle(nint handle);

    internal static bool Installed{
        get{
            using var key=Registry.LocalMachine.OpenSubKey(Service);
            return key!=null && File.Exists(Destination);
        }
    }
    internal static bool Supported(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes))==Digest;
    static byte[] Read(string path){
        using var input=File.OpenRead(path);
        if(input.Length!=40672)throw new InvalidDataException("请选择官方 AMD64_AS / NoPatch 版 hidusbf.sys（1.2.0.12）");
        byte[] bytes=new byte[40672];
        input.ReadExactly(bytes);
        if(!Supported(bytes))throw new InvalidDataException("驱动校验失败，请使用官方 AMD64_AS / NoPatch 版");
        return bytes;
    }
    internal static void EnsureInstalled(string? source=null,bool allowInstall=true){
        string destination=Destination;
        using var key=Registry.LocalMachine.OpenSubKey(Service);
        if(!allowInstall && (key==null || !File.Exists(destination)))throw new IOException("驱动状态已变化，请刷新设备诊断");
        if(key!=null){
            string binary=key.GetValue("ImagePath") as string??"";
            if(key.GetValue("Type") is not 1 || key.GetValue("Start") is 4 ||
               !(binary.Equals(@"\SystemRoot\system32\drivers\hidusbf.sys",StringComparison.OrdinalIgnoreCase) ||
                 binary.Equals(@"system32\drivers\hidusbf.sys",StringComparison.OrdinalIgnoreCase) ||
                 binary.Equals(destination,StringComparison.OrdinalIgnoreCase)))
                throw new IOException("已有服务配置不兼容，请使用官方工具检查 hidusbf");
        }
        if(File.Exists(destination)){
            Read(destination); // Never replace an existing system driver.
            if(source!=null)Read(source);
        }else{
            source??=new[]{AppContext.BaseDirectory,Settings.Folder}.Select(p=>Path.Combine(p,"drivers",Name))
                .FirstOrDefault(File.Exists);
            if(source==null)throw new FileNotFoundException("未安装 hidusbf 驱动，请在设备诊断中导入");
            var bytes=Read(source);
            string temp=destination+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))output.Write(bytes);
                File.Move(temp,destination);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        if(key!=null)return;
        var manager=OpenSCManager(null,null,3);
        if(manager==0)throw new Win32Exception(Marshal.GetLastWin32Error());
        try{
            var driver=CreateService(manager,"hidusbf","USB Mouse Rate Adjuster Lower Filter by SweetLow",
                4,1,3,1,@"\SystemRoot\System32\drivers\hidusbf.sys",null,0,null,null,null);
            if(driver==0)throw new Win32Exception(Marshal.GetLastWin32Error());
            CloseServiceHandle(driver);
        }finally{CloseServiceHandle(manager);}
    }
}
