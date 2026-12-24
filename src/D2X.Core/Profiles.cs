using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Encodings.Web;

namespace D2X;

// Display labels never participate in path matching or profile serialization.
internal static class ApplicationNames
{
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string,string> labels=new(StringComparer.OrdinalIgnoreCase);
    const int MaxLabels=1024;
    static readonly Queue<string> labelOrder=new();
    internal static string For(string path){
        if(string.IsNullOrWhiteSpace(path))return "未绑定应用";
        if(labels.TryGetValue(path,out var value))return value;
        var resolved=Resolve(path);
        lock(labelOrder){
            if(labels.TryGetValue(path,out value))return value;
            if(labelOrder.Count==MaxLabels)labels.TryRemove(labelOrder.Dequeue(),out _);
            labels[path]=resolved;
            labelOrder.Enqueue(path);
            return resolved;
        }
    }
    internal static string Folder(string path)=>Path.GetDirectoryName(path)??"";
    internal static string Choose(string path,string? description,string? product){
        string stem=Path.GetFileNameWithoutExtension(path);
        static string? Clean(string? value){
            var text=value?.Trim().Replace('\r',' ').Replace('\n',' ');
            if(string.IsNullOrWhiteSpace(text) || text.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) ||
                text is "Unreal Engine" or "UE4Game" or "UE5Game" or "Unity Player" or "BootstrapPackagedGame")return null;
            return text;
        }
        var title=Clean(description);
        var brand=Clean(product);
        if(title!=null && !title.Equals(stem,StringComparison.OrdinalIgnoreCase))return title;
        if(brand!=null && !brand.Equals("Microsoft® Windows® Operating System",StringComparison.OrdinalIgnoreCase) &&
           !brand.Contains("Windows® 操作系统",StringComparison.OrdinalIgnoreCase))return brand;
        if(title!=null)return title;
        var folder=Folder(path);
        while(folder.Length>0){
            string name=Path.GetFileName(folder);
            if(name.Length==0)break;
            if(name.ToLowerInvariant() is not ("win64" or "win32" or "binaries" or "bin" or "x64" or "x86" or "release" or "application" or "games" or "apps" or "program files" or "program files (x86)" or "windows" or "system32" or "demo" or "temp" or "library" or "desktop"))return name;
            folder=Folder(folder);
        }
        return "未命名应用";
    }
    static string Resolve(string path){
        if(Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\",StringComparison.Ordinal)){
            try{
                var info=System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
                return Choose(path,info.FileDescription,info.ProductName);
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.ComponentModel.Win32Exception){}
        }
        return Choose(path,null,null);
    }
}

enum OutputMode { Direct, XInput, DS4, DS5, DSE, Keyboard }
enum GuideMethod { Auto=0, Native=1, GameBar=2, Disabled=3 }

enum AudioRumbleSource { App, System }
enum AudioRumblePreset { Balanced, Bass, Crisp }

sealed record AudioRumbleSettings
{
    internal static readonly AudioRumbleSettings Default=new();
    public bool Enabled {get;init;}
    public AudioRumbleSource Source {get;init=>field=Enum.IsDefined(value)?value:AudioRumbleSource.App;}
    public AudioRumblePreset Preset {get;init=>field=Enum.IsDefined(value)?value:AudioRumblePreset.Balanced;}
    public int Gain {get;init=>field=Math.Clamp(value,0,100);} = 60;
    public int Threshold {get;init=>field=Math.Clamp(value,0,100);} = 15;
}

enum TriggerStyle { Off, Constant, Progressive, Pulse }
sealed record TriggerSetting(TriggerStyle Style=TriggerStyle.Off,int Start=20,int Strength=35,int Frequency=15)
{
    public bool Valid=>Enum.IsDefined(Style) && Start is >=0 and <=90 && Strength is >=1 and <=100 && Frequency is >=1 and <=40;
    public void Encode(Span<byte> effect){
        effect.Clear();
        if(!Valid || Style==TriggerStyle.Off){effect[0]=5;return;}
        int first=Start/10,mask=0;
        uint forces=0;
        for(int zone=first;zone<10;zone++){
            mask|=1<<zone;
            int strength=Style==TriggerStyle.Progressive?Strength*(zone-first+1)/(10-first):Strength;
            int step=Math.Clamp((strength*8+50)/100,1,8);
            forces|=(uint)(step-1)<<(zone*3);
        }
        effect[0]=Style==TriggerStyle.Pulse?(byte)0x26:(byte)0x21;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(effect[1..],(ushort)mask);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(effect[3..],forces);
        if(Style==TriggerStyle.Pulse)effect[9]=(byte)Frequency;
    }
}
sealed record TriggerPair(bool Enabled,TriggerSetting Left,TriggerSetting Right)
{
    public bool Synchronized {get;init;}
    public static readonly TriggerPair Default=new(false,new(),new());
    public bool Valid=>Left is {Valid:true} && Right is {Valid:true} && (!Synchronized || Left==Right);
    public static TriggerPair Parse(string value)=>JsonSerializer.Deserialize<TriggerPair>(value) is {Valid:true} pair?
        pair:throw new InvalidDataException("扳机设置无效");
}

sealed record Profile
{
    // Keep Exe for existing configuration files. The global profile always leaves it empty.
    public string Exe { get; set; } = "";
    public string[] AdditionalApps { get; set; } = [];
    public bool Detached { get; set; }
    public Guid LayoutId {get;set;}=Guid.NewGuid();
    internal bool Global=>Exe.Length==0 && !Detached;
    internal IEnumerable<string> Apps=>Exe.Length==0?AdditionalApps:AdditionalApps.Prepend(Exe);
    internal string AppHint=>Detached?"未绑定应用":string.Join("\n",Apps);
    internal bool Includes(string path)=>path.Length!=0 && (Exe.Equals(path,StringComparison.OrdinalIgnoreCase)
        || AdditionalApps.Contains(path,StringComparer.OrdinalIgnoreCase));
    internal bool KeyboardAllowed(string path)=>Global || Includes(path);
    internal void Detach(string path){
        bool global=Global;
        AppTiming.Remove(path);
        var remaining=Apps.Where(x=>!x.Equals(path,StringComparison.OrdinalIgnoreCase)).ToArray();
        if(!global && remaining.Length==0 && Name=="")Name=DefaultTitle[..Math.Min(DefaultTitle.Length,MaxNameLength)];
        Exe=global?"":remaining.FirstOrDefault()??"";
        AdditionalApps=global?remaining:remaining.Skip(1).ToArray();
        Detached=!global && Exe=="";
    }
    public bool Exclusive { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Managed { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public TriggerPair? Adaptive {get;init;}
    public TriggerPair? TriggerEffects {get;set;}
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasResistance=>Adaptive is {Enabled:true} pair?
        pair.Left.Style!=TriggerStyle.Off || pair.Right.Style!=TriggerStyle.Off:Resistance!=0;
    public Profile Effective(bool manage,bool paused,TriggerPair? adaptive=null){
        if(paused)return new();
        var pair=adaptive is {Enabled:true,Valid:true}?adaptive:TriggerEffects;
        var output=Copy() with{Adaptive=Virtual && pair is {Enabled:true,Valid:true}?pair:null};
        if(!Virtual)return output with{Managed=false,Exclusive=false};
        return manage?output with{Managed=true,Exclusive=false}:output;
    }
    // Read the old bool, but only persist the unambiguous output mode.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Xbox { get=>Mode==OutputMode.XInput; set=>Mode=value?OutputMode.XInput:OutputMode.Direct; }
    [System.Text.Json.Serialization.JsonPropertyName("Xbox")]
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? LegacyXbox { get=>null; set { if(value is bool x)Xbox=x; } }
    public OutputMode Mode { get; set; } = OutputMode.Direct;
    public bool Virtual => Mode is not (OutputMode.Direct or OutputMode.Keyboard);
    public string ModeName => Mode switch {OutputMode.Direct=>"直连",OutputMode.Keyboard=>"键盘",_=>Mode.ToString()};
    public int[] KeyboardKeys { get; set; } = new int[Sources.Length];
    // Legacy profile and global defaults still apply to every uncustomized binding.
    public bool? WhileRunning { get; set; }
    public Dictionary<string,bool> AppTiming {get;set;}=new(StringComparer.OrdinalIgnoreCase);
    internal bool RunsInBackground(string path,bool fallback)=>
        AppTiming.TryGetValue(path,out bool value)?value:WhileRunning??fallback;
    public GuideMethod Guide { get; set; } = GuideMethod.Disabled;
    public int[] Keys { get; set; } = [3,1,2,4, 5,6,7,8, 9,10,11,12, 13,14,15,16, 17,9,0,0,0,0,0,0,0];
    public int Left { get; set; } = 8;
    public int Right { get; set; } = 8;
    public int Trigger { get; set; } = 3;
    public int Curve { get; set; } = 100;
    public bool Flip { get; set; }
    public bool Swap { get; set; }
    public int Shift { get; set; }
    public int[] Alternate { get; set; } = Enumerable.Repeat(-1,25).ToArray();
    public int[] Hold { get; set; } = Enumerable.Repeat(-1,25).ToArray();
    public int HoldMs { get; set; } = 400;
    public bool TouchMouse { get; set; }
    public int TouchSensitivity { get; set; } = 100;
    public int TouchInertia { get; set; } = 35;
    public bool TouchTapClick { get; set; } = true;
    public bool TouchTwoFingerGestures { get; set; } = true;
    public bool TouchNaturalScroll { get; set; } = true;
    public int Gyro { get; set; }
    public int Gain { get; set; } = 100;
    public bool InvertGyro { get; set; }
    public int Smooth { get; set; } = 20;
    public int Rumble { get; set; } = 80;
    public AudioRumbleSettings AudioRumble {
        get;set=>field=value??AudioRumbleSettings.Default;
    }=AudioRumbleSettings.Default;
    [System.Text.Json.Serialization.JsonIgnore]
    internal bool ModeLighting {get;init;}
    [System.Text.Json.Serialization.JsonIgnore]
    internal bool NativePs {get;init;}
    public int Light { get; set; }
    public int Resistance { get; set; }
    public int Speaker { get; set; } = -1;
    public bool MuteMic { get; set; }
    public const int MaxNameLength=32;
    public string Name {get;set;}="";
    public string DefaultTitle=>Global?"全局默认":Detached?"未绑定方案":ApplicationNames.For(Exe);
    public string Title=>Name.Length==0?DefaultTitle:Name;
    public Profile Copy() => this with { AppTiming=new(AppTiming,StringComparer.OrdinalIgnoreCase), AdditionalApps=(string[])AdditionalApps.Clone(), KeyboardKeys=(int[])KeyboardKeys.Clone(), Keys = (int[])Keys.Clone(), Alternate=(int[])Alternate.Clone(), Hold=(int[])Hold.Clone() };
    public static readonly string[] Sources = ["□ 方块","× 叉","○ 圆圈","△ 三角","↑ 上","↓ 下","← 左","→ 右","创建","选项","L1","R1","L3","R3","L2","R2","PS","触板按下","静音键","Fn 左","Fn 右","左背键","右背键","触板左按","触板右按"];
    internal static readonly string[] MouseNames=["鼠标左键","鼠标右键","鼠标中键","鼠标侧键 4","鼠标侧键 5"];
    internal const int MouseStart=18;
    internal bool UsesMouse=>TouchMouse || Array.Exists(Keys,MouseTarget) || Array.Exists(Alternate,MouseTarget) || Array.Exists(Hold,MouseTarget);
    static bool MouseTarget(int t)=>t>=MouseStart;
    public static readonly string[] Targets = ["不输出","A","B","X","Y","↑","↓","←","→","Back","Start","LB","RB","LS","RS","LT","RT","Guide",..MouseNames];
    internal static bool ValidApp(string path)=>!string.IsNullOrWhiteSpace(path) && !path.Any(char.IsControl)
        && Path.IsPathFullyQualified(path) && path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase);
    public void Validate()
    {
        if(Exe==null || AdditionalApps==null || (Detached && (Exe!="" || AdditionalApps.Length!=0))
            || Apps.Any(x=>!ValidApp(x)))throw new InvalidDataException("方案应用路径无效");
        if (Name==null || Name.Length>MaxNameLength || Name.Any(char.IsControl))throw new InvalidDataException("方案名称无效");
        if(AppTiming==null || AppTiming.Keys.Any(path=>!Includes(path)) ||
            AppTiming.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=AppTiming.Count)
            throw new InvalidDataException("应用生效时机与绑定不匹配");
        AppTiming=new(AppTiming,StringComparer.OrdinalIgnoreCase);
        Name=Name.Trim();
        if (!Enum.IsDefined(Mode) || !Enum.IsDefined(Guide)
            || KeyboardKeys==null || KeyboardKeys.Length!=Sources.Length || KeyboardKeys.Any(key=>!KeyboardOutput.Labels.ContainsKey(key))
            || Keys == null || Keys.Length != Sources.Length || Keys.Any(x => x < 0 || x >= Targets.Length)
            || Alternate==null || Hold==null || Alternate.Length!=Keys.Length || Hold.Length!=Keys.Length
            || Alternate.Concat(Hold).Any(x=>x< -1 || x>=Targets.Length) || Shift<0 || Shift>Sources.Length || HoldMs is <150 or >1200
            || Left is <0 or >50 || Right is <0 or >50 || Trigger is <0 or >90 || Curve is <50 or >250
            || TouchSensitivity is <20 or >300 || TouchInertia is <0 or >100 || Gyro is <0 or >4 || Gain is <1 or >400 || Smooth is <0 or >95 || Rumble is <0 or >100
            || TriggerEffects is {Valid:false} || Light is <0 or >5 || Resistance is <0 or >3 || Speaker is <-1 or >100)
            throw new InvalidDataException("配置内容无效或版本不匹配");
    }
}
sealed class Settings
{
    public static readonly string Folder = File.Exists(Path.Combine(AppContext.BaseDirectory,"portable.flag"))
        ? Path.Combine(AppContext.BaseDirectory,"Data")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"D2X");
    public static readonly string FileName = Path.Combine(Folder,"profiles.json");

    // Import only user preferences. Never inherit elevation, device takeover or recovery state.
    internal static void ImportPrevious(string source,string target){
        if(!Directory.Exists(source) || File.Exists(Path.Combine(target,".imported-v1")))return;
        Directory.CreateDirectory(target);
        foreach(string name in new[]{"profiles.json","appearance.txt","theme.json","adaptive-triggers.json","general.json","updates.json"}){
            string from=Path.Combine(source,name),to=Path.Combine(target,name);
            if(!File.Exists(from) || File.Exists(to))continue;
            string stage=to+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.Copy(from,stage);
                File.Move(stage,to);
            }finally{File.Delete(stage);}
        }
        File.WriteAllText(Path.Combine(target,".imported-v1"),"1");
    }
    public static readonly JsonSerializerOptions Format = new() { WriteIndented=true, IgnoreReadOnlyProperties=true, Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public bool KeepRunning { get; set; }
    public bool Auto { get; set; } = true;
    public List<Profile> Profiles { get; set; } = [new()];
    public int Owner(string path)=>Profiles.FindIndex(p=>p.Includes(path));
    public void Attach(int index,string path){
        if(!Profile.ValidApp(path))throw new InvalidDataException("请选择有效的应用程序");
        var target=Profiles[index];
        int owner=Owner(path);
        if(owner==index)return;
        if(owner>=0){
            var source=Profiles[owner];
            target.AppTiming[path]=source.RunsInBackground(path,KeepRunning);
            source.Detach(path);
        }
        if(target.Detached){target.Exe=path;target.Detached=false;}
        else target.AdditionalApps=[..target.AdditionalApps,path];
    }
    public (int Index,bool Merged) QuickBind(string path,Profile? active){
        if(!Profile.ValidApp(path))throw new InvalidDataException("请选择有效的应用程序");
        int existing=Owner(path);
        if(existing>=0)return (existing,false);
        if(active!=null && !active.Global){
            int activeIndex=Profiles.FindIndex(p=>ReferenceEquals(p,active));
            // A daemon snapshot can replace the instance without changing its identity.
            if(activeIndex<0)activeIndex=Profiles.FindIndex(p=>p.LayoutId==active.LayoutId);
            if(activeIndex>0){
                Attach(activeIndex,path);
                return (activeIndex,true);
            }
        }
        return (Bind(path),false);
    }
    public int Bind(string path){
        if(!Profile.ValidApp(path))throw new InvalidDataException("请选择有效的应用程序");
        int index=Owner(path);
        if(index<0){
            Profiles.Add(Profiles[0].Copy() with{LayoutId=Guid.NewGuid(),Exe=path,AdditionalApps=[],AppTiming=new(StringComparer.OrdinalIgnoreCase),Name="",Mode=OutputMode.Direct,WhileRunning=true,Guide=GuideMethod.Disabled});
            index=Profiles.Count-1;
        }
        Auto=true;
        return index;
    }
    public Profile Match(string path) => (Auto ? Profiles.FirstOrDefault(p=>p.Includes(path)) : null) ?? Profiles[0];
    readonly List<Profile> runningOrder=new();
    readonly HashSet<Profile> liveProfiles=new(ReferenceEqualityComparer.Instance);
    public static bool IsOverlay(string path)=>Path.GetFileName(path).ToLowerInvariant() is
        "gamebar.exe" or "gamebarftserver.exe" or "gamebarfullscreen.exe" or "xboxgamebarwidgets.exe" or "gamebarcompact.exe";
    public Profile Resolve(string foreground,Profile? previous,Func<string,bool> isRunning)
    {
        liveProfiles.Clear();
        if(!Auto || Profiles.Count==1){runningOrder.Clear();return Profiles[0];}
        bool overlay=IsOverlay(foreground);
        Profile? match=null;
        bool Background(Profile p,string path)=>p.RunsInBackground(path,KeepRunning) &&
            ((!overlay && path.Equals(foreground,StringComparison.OrdinalIgnoreCase)) || isRunning(path));
        // Reuse the identity set and walk bindings directly on the polling path.
        foreach(var p in Profiles){
            if(!overlay && match==null && p.Includes(foreground))match=p;
            bool live=p.Exe.Length!=0 && Background(p,p.Exe);
            if(!live)foreach(var path in p.AdditionalApps){
                if(Background(p,path)){live=true;break;}
            }
            if(!live)continue;
            liveProfiles.Add(p);
            if(!runningOrder.Contains(p))runningOrder.Add(p);
        }
        for(int i=runningOrder.Count-1;i>=0;i--)
            if(!liveProfiles.Contains(runningOrder[i]))runningOrder.RemoveAt(i);
        if(match!=null){
            if(runningOrder.Remove(match))runningOrder.Add(match);
            return match;
        }
        if(overlay && previous!=null && Profiles.Contains(previous) &&
           (previous.Global || liveProfiles.Contains(previous) || previous.Apps.Any(isRunning)))return previous;
        return runningOrder.Count>0?runningOrder[^1]:Profiles[0];
    }
    public static Settings Load(string file)
    {
        if (!File.Exists(file)) return new();
        if (new FileInfo(file).Length > 4_000_000) throw new InvalidDataException("配置文件过大");
        var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(file)) ?? throw new InvalidDataException();
        if(s.Profiles is not { Count: >0 })throw new InvalidDataException("缺少默认方案");
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var identities=new HashSet<Guid>();
        for(int i=0;i<s.Profiles.Count;i++){
            var profile=s.Profiles[i]??throw new InvalidDataException("方案为空");
            profile.Validate();
            while(profile.LayoutId==Guid.Empty || !identities.Add(profile.LayoutId))profile.LayoutId=Guid.NewGuid();
            if(profile.Global!=(i==0) || profile.Apps.Any(path=>!seen.Add(path)))
                throw new InvalidDataException("缺少默认方案或重复绑定");
        }
        return s;
    }
    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp=file+".new";
        File.WriteAllText(tmp,JsonSerializer.Serialize(this,Format));
        if(File.Exists(file)) File.Replace(tmp,file,file+".bak");
        else File.Move(tmp,file);
    }
}
