using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace D2X;

internal static class ProjectLinks
{
    internal const string Slug="Exusiai5kra/D2X";
    internal const string Repository="https://github.com/"+Slug;
    internal const string NewIssue=Repository+"/issues/new";
    internal static string AppVersion=>System.Reflection.CustomAttributeExtensions
        .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(ProjectLinks).Assembly)?
        .InformationalVersion.Split('+')[0]??typeof(ProjectLinks).Assembly.GetName().Version!.ToString(3);
}

internal readonly record struct BuildId(Version Core,int Preview=0):IComparable<BuildId>
{
    internal static BuildId Current=>Read(ProjectLinks.AppVersion)??throw new InvalidDataException();
    internal static BuildId? Read(string text){
        var parts=text.Split("-preview.",StringSplitOptions.None);
        if(parts.Length>2 || !Version.TryParse(parts[0],out var core) || core.Build<0 ||
           core.Revision!=-1 || core.Major>65535 || core.Minor>65535 || core.Build>65535)return null;
        int n=0;
        if(parts.Length==2 && (!int.TryParse(parts[1],out n) || n is <1 or >65534))return null;
        var id=new BuildId(core,n);
        return id.ToString()==text?id:null;
    }
    public override string ToString()=>Preview==0?Core.ToString():Core+"-preview."+Preview;
    public int CompareTo(BuildId other){
        int result=Core.CompareTo(other.Core);
        if(result!=0)return result;
        return (Preview==0?int.MaxValue:Preview).CompareTo(other.Preview==0?int.MaxValue:other.Preview);
    }
}

// Shared by metadata, asset download and each explicitly followed redirect.
internal sealed class UpdateRound(HttpClient client)
{
    internal int Requests {get;private set;}
    internal async Task<HttpResponseMessage> Get(Uri url,CancellationToken token){
        token.ThrowIfCancellationRequested();
        if(Requests>=3)throw new InvalidOperationException("request limit");
        Requests++;
        return await client.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);
    }
    internal async Task<HttpResponseMessage> Open(Uri url,CancellationToken token){
        while(true){
            var response=await Get(url,token).ConfigureAwait(false);
            if(response.StatusCode==HttpStatusCode.OK)return response;
            using(response){
                if((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308) ||
                    response.Headers.Location is not {IsAbsoluteUri:true,Scheme:"https",IsDefaultPort:true,UserInfo:""} next ||
                    next.Host is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
                    throw new HttpRequestException();
                url=next;
            }
        }
    }
}

internal sealed record Release(BuildId Version,Uri Url,long Size,string Hash)
{
    internal const string Latest=ProjectLinks.Repository+"/releases";
    internal const string Api="https://api.github.com/repos/"+ProjectLinks.Slug+"/releases";
    internal static readonly HttpClient Client=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){
        Timeout=TimeSpan.FromSeconds(15),DefaultRequestHeaders={{"User-Agent","D2X/"+ProjectLinks.AppVersion}}};
    internal static Release? Parse(string json,BuildId current,bool preview=false){
        using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;
        JsonElement selected=default;
        var highest=current;
        foreach(var item in root.ValueKind==JsonValueKind.Array?root.EnumerateArray().ToArray():new[]{root}){
            if(item.GetProperty("draft").GetBoolean())continue;
            string tag=item.GetProperty("tag_name").GetString()??"";
            bool pre=item.GetProperty("prerelease").GetBoolean();
            if(pre && !preview || !tag.StartsWith('v') || BuildId.Read(tag[1..]) is not BuildId candidate ||
                pre!=(candidate.Preview>0) || candidate.CompareTo(highest)<=0)continue;
            highest=candidate;
            selected=item;
        }
        if(selected.ValueKind==JsonValueKind.Undefined)return null;
        string name=$"D2X-{highest}-Setup.exe";
        var asset=selected.GetProperty("assets").EnumerateArray().Single(a=>a.GetProperty("name").GetString()==name);
        string url=ProjectLinks.Repository+"/releases/download/v"+highest+"/"+name;
        var size=asset.GetProperty("size").GetInt64();
        string hash=asset.GetProperty("digest").GetString()??"";
        if(asset.GetProperty("browser_download_url").GetString()!=url || size is <=0 or >268435456 ||
            !hash.StartsWith("sha256:",StringComparison.Ordinal) || hash.Length!=71 || !hash.Skip(7).All(Uri.IsHexDigit))
            throw new InvalidDataException();
        return new(highest,new Uri(url),size,hash[7..]);
    }
    internal static async Task<Release?> Check(UpdateRound round,bool preview,CancellationToken token){
        using var response=await round.Get(new Uri(Api+(preview?"?per_page=100":"/latest")),token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(8388608,token).ConfigureAwait(false);
        return Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false),BuildId.Current,preview);
    }
    internal async Task VerifyCopy(Stream source,Stream dest,CancellationToken token){
        using var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer=new byte[81920];
        long received=0;
        while(true){
            int length=await source.ReadAsync(buffer,token).ConfigureAwait(false);
            if(length==0)break;
            if((received+=length)>Size)throw new InvalidDataException();
            sha.AppendData(buffer,0,length);
            await dest.WriteAsync(buffer.AsMemory(0,length),token).ConfigureAwait(false);
        }
        if(received!=Size || !Convert.ToHexString(sha.GetHashAndReset()).Equals(Hash,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
    }
    internal async Task<string> Download(UpdateRound round,CancellationToken token){
        using var response=await round.Open(Url,token).ConfigureAwait(false);
        using var source=await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        Directory.CreateDirectory(Cache);
        string file=Path.Combine(Cache,Guid.NewGuid().ToString("N")+".exe");
        try{
            using var output=new FileStream(file+".partial",FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true);
            await VerifyCopy(source,output,token).ConfigureAwait(false);
        }catch{File.Delete(file+".partial");throw;}
        File.Move(file+".partial",file);
        return file;
    }
    internal static System.Diagnostics.ProcessStartInfo SetupStart(string path,bool managed)=>new(path,managed?"/S /PROTECTED":"/S"){
        UseShellExecute=managed,Verb=managed?"runas":"",WorkingDirectory=managed?ElevatedTask.InstallRoot:Cache
    };
    internal static string Cache=>Path.Combine(Settings.Folder,"updates");
    internal static void Cleanup(){
        try{
            if(!Directory.Exists(Cache))return;
            foreach(var path in Directory.EnumerateFiles(Cache)){
                var name=Path.GetFileName(path);
                if(name.Length>32 && Guid.TryParseExact(name[..32],"N",out _) && name[32..] is ".exe" or ".exe.partial")
                    try{File.Delete(path);}catch(IOException){}
            }
        }catch(Exception e){Log.Write("更新缓存："+e.GetType().Name);}
    }
}

internal sealed record UpdateOptions(bool Startup=true,bool Automatic=false,bool Preview=false)
{
    internal static UpdateOptions Parse(string json)=>JsonSerializer.Deserialize<UpdateOptions>(json)??new();
}

internal static class UpdateLogic
{
    internal const long Interval=12*60*60*1000L;
    internal static string OptionsFile=>Path.Combine(Settings.Folder,"updates.json");
    internal static long NextCheck(long now,UpdateOptions prefs,bool start)=>
        start && prefs.Startup?now+5000:prefs.Automatic?now+Interval:long.MaxValue;
    internal static long RetryCheck(long now,UpdateOptions prefs,Exception error)=>
        prefs.Automatic && error is HttpRequestException or OperationCanceledException or TimeoutException
            ?now+6*60*60*1000L:NextCheck(now,prefs,false);
    internal static bool SafeToRestart(bool visible,bool busy,bool hasApp,bool connected,bool paused,bool direct)=>
        !visible && !busy && !hasApp && !connected && (paused || direct);
}
