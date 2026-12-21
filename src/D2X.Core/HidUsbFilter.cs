using System;
using System.ComponentModel;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace D2X;

internal static class HidUsbFilter
{
    // LordOfMice/hidusbf: hidusbf.zip / DRIVER/AMD64_AS/NoPatch/hidusbf.sys 1.2.0.12.
    // Pin the Microsoft-signed file, never load an arbitrary .sys from a user-writable directory.
    internal const string Digest="2F82CDEB36BDAA42EA1933A9B11F3B8E1BDB28E6D3E3DA7E65B4631B3375412D";
    const string Service=@"SYSTEM\CurrentControlSet\Services\HIDUSBF";
    const string Name="hidusbf.sys";
    const int Size=40672;
    const int ArchiveLimit=4*1024*1024;
    internal const string ArchiveEntry="DRIVER/AMD64_AS/NoPatch/hidusbf.sys";
    internal static string Bundled=>Path.Combine(AppContext.BaseDirectory,"drivers",Name);
    static readonly Uri Archive=new("https://github.com/LordOfMice/hidusbf/raw/master/hidusbf.zip");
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
    internal static bool Supported(byte[] bytes)=>bytes.Length==Size && Convert.ToHexString(SHA256.HashData(bytes))==Digest;
    static byte[] Validate(Stream input){
        byte[] bytes=new byte[Size];
        input.ReadExactly(bytes);
        if(input.ReadByte()!=-1 || !Supported(bytes))throw new InvalidDataException("驱动校验失败，请使用官方 AMD64_AS / NoPatch 版 1.2.0.12。");
        return bytes;
    }
    static byte[] Read(string path){
        using var input=File.OpenRead(path);
        if(input.Length!=Size)throw new InvalidDataException("请选择官方 AMD64_AS / NoPatch 版 hidusbf.sys（1.2.0.12）");
        return Validate(input);
    }
    internal static byte[] Extract(Stream archive){
        if(!archive.CanSeek || archive.Length>ArchiveLimit)throw new InvalidDataException("驱动压缩包大小异常。");
        using var zip=new ZipArchive(archive,ZipArchiveMode.Read,leaveOpen:true);
        ZipArchiveEntry? match=null;
        foreach(var entry in zip.Entries){
            if(entry.FullName!=ArchiveEntry)continue;
            if(match!=null || entry.Length!=Size)throw new InvalidDataException("驱动压缩包内容异常。");
            match=entry;
        }
        if(match==null)throw new InvalidDataException("未找到官方 x64 NoPatch 驱动。");
        using var data=match.Open();
        return Validate(data);
    }
    internal static bool AllowedRedirect(Uri uri)=>uri is {IsAbsoluteUri:true,Scheme:"https",IsDefaultPort:true,
        Host:"raw.githubusercontent.com",UserInfo:"",Query:"",Fragment:""} &&
        uri.AbsolutePath is "/LordOfMice/hidusbf/master/hidusbf.zip" or "/LordOfMice/hidusbf/refs/heads/master/hidusbf.zip";
    internal static async Task<byte[]> Download(HttpClient client,CancellationToken token){
        var uri=Archive;
        for(int attempt=0;attempt<2;attempt++){
            using var response=await client.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);
            if(attempt==0 && (int)response.StatusCode is 301 or 302 or 303 or 307 or 308 &&
                response.Headers.Location is {} next && AllowedRedirect(next)){
                uri=next;continue;
            }
            if(response.StatusCode!=System.Net.HttpStatusCode.OK || response.Content.Headers.ContentLength>ArchiveLimit)
                throw new HttpRequestException("无法获取官方驱动包。");
            await response.Content.LoadIntoBufferAsync(ArchiveLimit,token).ConfigureAwait(false);
            using var data=await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            return Extract(data);
        }
        throw new HttpRequestException("驱动下载重定向异常。");
    }
    static byte[] DownloadOfficial(){
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false});
        client.DefaultRequestHeaders.UserAgent.ParseAdd("D2X/"+ProjectLinks.AppVersion);
        try{return Download(client,timeout.Token).GetAwaiter().GetResult();}
        catch(Exception e) when(e is HttpRequestException or OperationCanceledException){
            throw new IOException("官方驱动下载失败，请检查网络或在设备诊断中手动导入。",e);
        }
    }
    internal static byte[] Resolve(string? source,string bundled,Func<byte[]> download){
        if(source!=null)return Read(source);
        try{return Read(bundled);}
        catch(Exception e) when(e is FileNotFoundException or DirectoryNotFoundException){
            var bytes=download();
            if(!Supported(bytes))throw new InvalidDataException("下载的驱动校验失败。");
            return bytes;
        }
    }
    internal static void EnsureInstalled(string? source=null,bool allowInstall=false){
        if(!VirtualSense.Elevated)throw new UnauthorizedAccessException("安装驱动需要管理员权限。");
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
            if(!allowInstall)throw new IOException("驱动状态已变化，请刷新设备诊断。");
            var bytes=Resolve(source,Bundled,DownloadOfficial);
            string temp=destination+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))output.Write(bytes);
                Read(temp);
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
