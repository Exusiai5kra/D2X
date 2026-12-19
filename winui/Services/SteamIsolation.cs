using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace D2X;

// Steam uses unpadded hexadecimal USB ids at the root of InstallConfigStore.
// Preserve all unrelated VDF bytes, including comments, whitespace and BOM.
internal static class SteamIsolation
{
    internal static readonly string[] Models=["54c/ce6","54c/df2","54c/5c4","54c/9cc","45e/28e","45e/2a1"];
    static readonly Regex Entry=new(@"^[ \t]*""controller_blacklist""[ \t]+""(?<ids>[^""\r\n]*)""[ \t]*(?://.*)?$",RegexOptions.IgnoreCase);
    static string Id(string item){
        var parts=item.Trim().Split('/');
        if(parts.Length!=2 || !ushort.TryParse(parts[0],System.Globalization.NumberStyles.HexNumber,null,out var vendor)
            || !ushort.TryParse(parts[1],System.Globalization.NumberStyles.HexNumber,null,out var product))return "";
        return $"{vendor:x}/{product:x}";
    }
    internal static (string text,string[] added) Edit(string source,bool enable,string[] owned){
        int depth=0,close=-1,start=-1,length=0;
        string list="";
        bool root=false;
        foreach(Match line in Regex.Matches(source,@"[^\r\n]+")){
            string s=line.Value.Trim().TrimStart('\uFEFF').Trim();
            if(s.StartsWith("//"))continue;
            if(s=="\"InstallConfigStore\"" && depth==0){root=true;continue;}
            if(s=="{"){depth++;continue;}
            if(s=="}"){
                if(--depth==0)close=line.Index;
                if(depth<0)throw new InvalidDataException("Steam 配置结构不完整，未更改。");
                continue;
            }
            if(!s.StartsWith("\"controller_blacklist\"",StringComparison.OrdinalIgnoreCase))continue;
            var m=Entry.Match(line.Value);
            if(!m.Success || depth!=1 || start>=0)throw new InvalidDataException("无法安全识别 Steam 忽略列表，未更改。");
            var ids=m.Groups["ids"];
            start=line.Index+ids.Index;length=ids.Length;list=ids.Value;
        }
        if(!root || depth!=0 || close<0 || source[close..].Trim()!="}")
            throw new InvalidDataException("无法识别 Steam 配置，未更改。");
        var values=list.Split(',',StringSplitOptions.RemoveEmptyEntries).ToList();
        var present=values.Select(Id).ToHashSet();
        var added=enable?Models.Where(id=>!present.Contains(id)).ToArray():Array.Empty<string>();
        if(enable && added.Length==0)return (source,added);
        if(!enable){
            if(start<0 || !values.Any(v=>owned.Contains(Id(v)) && Models.Contains(Id(v))))return (source,added);
            values.RemoveAll(v=>owned.Contains(Id(v)) && Models.Contains(Id(v)));
        }else values.AddRange(added);
        string joined=string.Join(",",values);
        string nl=source.Contains("\r\n")?"\r\n":"\n";
        return (start<0?source.Insert(close,"\t\"controller_blacklist\"\t\t\""+joined+"\""+nl):
            source.Remove(start,length).Insert(start,joined),added);
    }
    static void RequireClosed(){
        foreach(string name in new[]{"steam","steamwebhelper"}){
            var processes=Process.GetProcessesByName(name);
            foreach(var process in processes)process.Dispose();
            if(processes.Length!=0)throw new IOException("请先从 Steam 菜单选择「退出」，等完全退出后重试。");
        }
    }
    internal static void Commit(string file,bool enable,string[] owned,Action<string[]> save,Action closed){
        closed();
        byte[] before=File.ReadAllBytes(file);
        var utf8=new UTF8Encoding(false,true);
        var result=Edit(utf8.GetString(before),enable,owned);
        byte[] after=utf8.GetBytes(result.text);
        if(before.SequenceEqual(after)){save(result.added);return;}
        string dir=Path.GetDirectoryName(file)!;
        string backup=Path.Combine(dir,".backup",DateTime.Now.ToString("yyyyMMdd-HHmmss-fffffff"));
        Directory.CreateDirectory(backup);
        File.Copy(file,Path.Combine(backup,"config.vdf"));
        string temp=Path.Combine(dir,"d2x-"+Guid.NewGuid().ToString("N")+".tmp");
        try{
            File.WriteAllBytes(temp,after);
            closed();
            if(!before.SequenceEqual(File.ReadAllBytes(file)))throw new IOException("Steam 配置已变化，请重试。");
            File.Replace(temp,file,null);
            try{save(result.added);}
            catch{
                if(after.SequenceEqual(File.ReadAllBytes(file))){
                    File.WriteAllBytes(temp,before);
                    File.Replace(temp,file,null);
                }
                throw;
            }
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    internal static void Apply(bool enable,GeneralOptions options,Action<GeneralOptions> save){
        if(App.Testing){save(options with{SteamInputGuard=enable,SteamAdded=enable?Models:[]});return;}
        string? path=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath",null) as string;
        if(string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))throw new IOException("未检测到 Steam 安装目录。");
        string file=Path.GetFullPath(Path.Combine(path,"config","config.vdf"));
        if(!enable && options.SteamAdded is not {Length:>0}){
            save(options with{SteamInputGuard=false,SteamAdded=null,SteamConfig=null});return;
        }
        if(!enable && !string.Equals(file,options.SteamConfig,StringComparison.OrdinalIgnoreCase))
            throw new IOException("Steam 安装位置已变更，未修改其他安装的配置。");
        Commit(file,enable,options.SteamAdded??[],ids=>save(options with{
            SteamInputGuard=enable,SteamAdded=enable?ids:null,SteamConfig=enable?file:null}),RequireClosed);
    }
    internal const string Explanation="请先完全退出 Steam。确认后备份并修改 Steam 的手柄忽略列表，使其不再处理DualSense / Edge、DS4 和 Xbox 360 的桌面布局及 PS / Guide 键。会影响同型号设备和依赖 Steam Input 的游戏。关闭时仅移除本软件新增的条目。";
}

public sealed partial class Dashboard
{
    void SteamSwitch(){
        var toggle=GeneralSwitch("Steam Input 兼容",app.General.SteamInputGuard && app.General.SteamAdded!=null,_=>{});
        bool changing=false;
        toggle.Toggled+=async (_,_)=>{
            if(changing)return;
            changing=true;
            bool enable=toggle.IsOn;
            try{
                if(!App.Testing){
                    bool confirmed=false;
                    await Guard(async ()=>{confirmed=await Confirm(enable?"让 Steam 忽略手柄？":"恢复 Steam 手柄输入？",SteamIsolation.Explanation);});
                    if(!confirmed){toggle.IsOn=!enable;return;}
                }
                SteamIsolation.Apply(enable,app.General,app.SaveGeneral);
            }catch(Exception ex){
                toggle.IsOn=!enable;
                if(App.Testing)throw;
                Shell.MessageBox(App.Handle(window),ex.Message,"Steam 设置未完成",48);
            }finally{changing=false;}
        };
        Hint(Page,"退出 Steam 后切换。让 Steam 忽略支持的实体和虚拟手柄，包括桌面、PS 主页和大屏幕。设置在本程序退出后仍有效。");
    }
}
