using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.UI;
namespace D2X;

internal readonly record struct BranchPosition(bool Right,double Reach,double Height);

internal sealed class Appearance
{
    public System.Collections.Generic.Dictionary<string,BranchPosition> Branches{get;set;}=new();
    public string Picture{get;set;}="";
    public int PictureMode{get;set;}
    public string Font{get;set;}="";
    public int Palette{get;set;}
    public uint Custom{get;set;}=0x6374ed;
    public bool FollowSystem{get;set;}
    public bool FlowLight{get;set;}
    public int FlowPalette{get;set;}
    public int FlowSpeed{get;set;}=1;
    public int Transparency{get;set;}=32;
    public int Frost{get;set;}=25;

    public bool AutoDim{get;set;}=true;
    public int Dim{get;set;}=42;
    public static Appearance Parse(string json){
        var a=JsonSerializer.Deserialize<Appearance>(json)??new();
        a.Branches??=new();
        a.Picture??="";a.Font??="";a.Palette=Math.Clamp(a.Palette,0,3);
        if(a.PictureMode is <0 or >5)a.PictureMode=0;
        a.Transparency=Math.Clamp(a.Transparency,0,100);
        a.Frost=Math.Clamp(a.Frost,0,100);
        if(a.FlowPalette<0 || a.FlowPalette>=ThemeSurface.Palettes.Length)a.FlowPalette=0;
        if(a.FlowSpeed is <0 or >2)a.FlowSpeed=1;
        a.Dim=Math.Clamp(a.Dim,0,100);

        return a;
    }
}

// Decode once for all windows. Three sliding box passes approximate a Gaussian
// without an extra graphics runtime. Only the wallpaper is filtered.
internal sealed record Wallpaper(int Width,int Height,byte[] Pixels)
{
    internal static async Task<Wallpaper> Read(string path){
        using var stream=File.OpenRead(path);
        using var input=stream.AsRandomAccessStream();
        var decoder=await BitmapDecoder.CreateAsync(input);
        double scale=Math.Min(1,1600d/Math.Max(decoder.PixelWidth,decoder.PixelHeight));
        var transform=new BitmapTransform{ScaledWidth=Math.Max(1,(uint)(decoder.PixelWidth*scale)),
            ScaledHeight=Math.Max(1,(uint)(decoder.PixelHeight*scale))};
        using var bitmap=await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Premultiplied,
            transform,ExifOrientationMode.RespectExifOrientation,ColorManagementMode.ColorManageToSRgb);
        var pixels=new byte[bitmap.PixelWidth*bitmap.PixelHeight*4];
        bitmap.CopyToBuffer(pixels.AsBuffer());
        return new(bitmap.PixelWidth,bitmap.PixelHeight,pixels);
    }
    internal void Blur(int strength,byte[] output,byte[] scratch,CancellationToken token){
        token.ThrowIfCancellationRequested();
        int radius=Math.Max(1,Math.Max(Width,Height)*strength/5000);
        for(int i=0;i<3;i++){
            Pass(i==0?Pixels:output,scratch,Width,Height);
            Pass(scratch,output,Height,Width);
        }
        void Pass(byte[] src,byte[] dest,int w,int h){
            int span=2*radius+1;
            for(int y=0;y<h;y++){
                if((y&15)==0)token.ThrowIfCancellationRequested();
                int row=y*w*4;
                for(int c=0;c<4;c++){
                    int sum=0;
                    for(int j=-radius;j<=radius;j++)sum+=src[row+4*Math.Clamp(j,0,w-1)+c];
                    for(int x=0;x<w;x++){
                        dest[(x*h+y)*4+c]=(byte)(sum/span);
                        sum+=src[row+4*Math.Min(w-1,x+radius+1)+c]-src[row+4*Math.Max(0,x-radius)+c];
                    }
                }
            }
        }
    }
}

public sealed class ThemeSurface : Grid
{
    internal readonly WallpaperLayer Photo=new();
    internal readonly Border Shade=new(){Background=new SolidColorBrush(Microsoft.UI.Colors.Black)};
    readonly Border veil=new();
    internal double MinVeil;
    readonly Grid flow=new(){IsHitTestVisible=false};
    internal bool FlowEnabled=>flow.Children.Count>0;
    internal UIElement? FlowOrigin=>FlowEnabled?flow.Children[0]:null;
    public ThemeSurface(){
        Children.Add(Photo);Children.Add(Shade);Children.Add(veil);Children.Add(flow);
        SizeChanged+=(_,_)=>flow.Clip=new RectangleGeometry{Rect=new(0,0,ActualWidth,ActualHeight)};
    }
    internal static readonly string[] Palettes=["极光","海盐","晚霞","青竹","紫藤","琥珀"];
    internal static readonly string[] Speeds=["舒缓","自然","轻快"];
    static readonly uint[][] colors=[
        [0x3c89ff,0xab5bf9,0x1ebfa3],[0x247ef2,0x37cdd6,0x547cff],
        [0xff7865,0xe055a4,0xffb54a],[0x19ae78,0x8ecd55,0x20bdb9],
        [0x8965ed,0xdd6bd2,0x6068eb],[0xf69925,0xff7356,0xe8bf3e]
    ];
    static Color Tone(int palette,int i,byte alpha){
        var rgb=colors[palette][i];
        return Color.FromArgb(alpha,(byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb);
    }
    internal static PageComboBox Picker(bool speed,int index,Action<int> set){
        var picker=new PageComboBox{ItemsSource=speed?Speeds:Palettes,SelectedIndex=index,HorizontalAlignment=HorizontalAlignment.Stretch};
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(picker,speed?"流光速度":"流光配色");
        picker.SelectionChanged+=(_,_)=>{if(picker.SelectedIndex>=0)set(picker.SelectedIndex);};
        return picker;
    }
    bool flowDark,flowRequested,motionActive;
    int palette,speed=1;
    internal void SetMotionActive(bool active){
        if(active==motionActive)return;
        motionActive=active;
        UpdateFlow(flowRequested,flowDark);
    }
    void UpdateFlow(bool on,bool dark,bool retime=false){
        flowRequested=on;
        on&=motionActive;
        if(on==FlowEnabled && !retime){
            if(on && flowDark!=dark)foreach(Border layer in flow.Children)layer.Opacity=dark?.19:.135;
            flowDark=dark;
            return;
        }
        foreach(Border layer in flow.Children)
            Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(layer).StopAnimation("Translation");
        flow.Children.Clear();
        flowDark=dark;
        if(!on)return;
        void Glow(int i,double x,double y,double seconds){
            var brush=Halo(i,new(x,y));
            // Leave room for the entire translation so a moving edge never crosses the viewport.
            var layer=new Border{Background=brush,Opacity=dark?.19:.135,Margin=new Thickness(-80,-50,-80,-50)};
            flow.Children.Add(layer);
            Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetIsTranslationEnabled(layer,true);
            var visual=Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(layer);
            var c=visual.Compositor;
            using var animation=c.CreateVector3KeyFrameAnimation();
            using var ease=c.CreateCubicBezierEasingFunction(new(.42f,0),new(.58f,1));
            // Close each orbit smoothly and keep all glow edges outside the window.
            float dx=i==1?-68:68,dy=i==2?-42:42;
            animation.InsertKeyFrame(0,new(-dx,0,0));
            animation.InsertKeyFrame(.33f,new(dx,dy,0),ease);
            animation.InsertKeyFrame(.67f,new(dx*.35f,-dy,0),ease);
            animation.InsertKeyFrame(1,new(-dx,0,0),ease);
            animation.Duration=TimeSpan.FromSeconds(seconds*(speed==0?1.7:speed==2?.58:1));
            animation.IterationBehavior=Microsoft.UI.Composition.AnimationIterationBehavior.Forever;
            visual.StartAnimation("Translation",animation);
        }
        Glow(0,.28,.31,11);
        Glow(1,.72,.39,14);
        Glow(2,.52,.67,17);
    }
    RadialGradientBrush Halo(int i,Windows.Foundation.Point center){
        var brush=new RadialGradientBrush{Center=center,GradientOrigin=center,RadiusX=.52,RadiusY=.63};
        brush.GradientStops.Add(new(){Offset=0,Color=Tone(palette,i,255)});
        brush.GradientStops.Add(new(){Offset=1,Color=Tone(palette,i,0)});
        return brush;
    }
    internal void Apply(Appearance a,bool dark,ImageSource? image,int version=0){
        Photo.Show(image as WriteableBitmap,a.PictureMode,version);
        bool retime=speed!=a.FlowSpeed;
        speed=a.FlowSpeed;
        if(palette!=a.FlowPalette){
            palette=a.FlowPalette;
            for(int i=0;i<flow.Children.Count;i++){
                var layer=(Border)flow.Children[i];
                layer.Background=Halo(i,((RadialGradientBrush)layer.Background).Center);
            }
        }
        UpdateFlow(a.FlowLight && ProtocolVisual.Motion,dark,retime);
        Shade.Opacity=dark && a.AutoDim && image!=null?a.Dim/100d:0;
        veil.Background=new SolidColorBrush(dark?Microsoft.UI.Colors.Black:Microsoft.UI.Colors.White);
        UpdateVeil(a,image);
    }
    internal void UpdateVeil(Appearance a,ImageSource? image){
        veil.Opacity=image==null?0:.82-(.82-MinVeil)*a.Transparency/100d;
    }
    internal static Brush Panel(Appearance a,bool dark,bool photo){
        byte tint=dark?(byte)42:(byte)255;
        double alpha=photo?1-a.Transparency*.0085:dark?.88-a.Transparency*.006:.85-a.Transparency*.007;
        return new SolidColorBrush(Color.FromArgb((byte)(255*alpha),tint,tint,tint));
    }
}

public partial class App
{
    internal Appearance Look=new();
    internal WriteableBitmap? BackgroundPhoto;
    Wallpaper? original;
    long themeDue;
    int loadGeneration,blurVersion;
    CancellationTokenSource? pendingBlur;
    readonly SemaphoreSlim blurSlot=new(1,1);
    internal string PictureError="";
    static string LookFile=>Path.Combine(Settings.Folder,"theme.json");
    void LoadAppearance(){
        if(Testing)return;
        try{if(File.Exists(LookFile))Look=Appearance.Parse(File.ReadAllText(LookFile));}
        catch(Exception e){Log.Write("主题："+e.Message);}
        if(Look.FollowSystem)dark=SystemDark;
        if(Look.Picture.Length>0)_=LoadPicture(Look.Picture,false);
    }
    internal async Task LoadPicture(string path,bool save=true){
        int ticket=++loadGeneration;
        try{
            var decoded=path.Length==0?null:await Wallpaper.Read(path);
            if(ticket!=loadGeneration || quitting)return;
            original=decoded;pictureColor=decoded==null?null:Extract(decoded);Look.Picture=path;PictureError="";
            await BlurPicture(false);
            if(ticket!=loadGeneration || quitting)return;
            ApplyAppearance(save);
        }catch(Exception e){
            if(ticket!=loadGeneration)return;
            PictureError="背景图无法读取，请重新选择";
            if(!Testing)Log.Write(e.Message);
        }
        if(full!=null && full.Tab==5)full.BuildEditor();
    }
    // Keep scratch space reusable during a drag without pinning two full-size
    // images in memory while the app is idle. The slot also protects the UI copy.
    sealed class BlurBuffers(int length){
        internal readonly byte[] Result=new byte[length],Scratch=new byte[length];
    }
    WeakReference<BlurBuffers>? blurBuffers;
    internal async Task BlurPicture(bool delay){
        pendingBlur?.Cancel();
        if(original is not {} photo){BackgroundPhoto=null;blurBuffers=null;return;}
        using var job=pendingBlur=new CancellationTokenSource();
        var token=job.Token;
        try{
            if(delay)await Task.Delay(32,token);
            await blurSlot.WaitAsync(token);
            try{
                token.ThrowIfCancellationRequested();
                int strength=Look.Frost;
                byte[] data=photo.Pixels;
                if(strength>0){
                    if(blurBuffers==null || !blurBuffers.TryGetTarget(out var pair) || pair.Result.Length!=data.Length){
                        pair=new BlurBuffers(data.Length);
                        blurBuffers=new(pair);
                    }
                    await Task.Run(()=>photo.Blur(strength,pair.Result,pair.Scratch,token),token);
                    token.ThrowIfCancellationRequested();
                    data=pair.Result;
                }
                var bmp=BackgroundPhoto is {} current && current.PixelWidth==photo.Width && current.PixelHeight==photo.Height
                    ?current:new WriteableBitmap(photo.Width,photo.Height);
                using(var output=bmp.PixelBuffer.AsStream())output.Write(data);
                bmp.Invalidate();blurVersion++;BackgroundPhoto=bmp;
                if(delay)SharedSurface.Photo.Show(bmp,Look.PictureMode,blurVersion);
            }finally{blurSlot.Release();}
        }catch(OperationCanceledException) when(token.IsCancellationRequested){}
        finally{if(ReferenceEquals(pendingBlur,job))pendingBlur=null;}
    }
    internal void ApplyAppearance(bool save=true){
        if(save && !Testing)themeDue=Environment.TickCount64+350;
        var family=Look.Font==""?FontFamily.XamlAutoFontFamily:new FontFamily(Look.Font);
        if(Resources["ContentControlThemeFontFamily"] is not FontFamily current || current.Source!=family.Source)
            Resources["ContentControlThemeFontFamily"]=family;
        var brush=ThemeSurface.Panel(Look,dark,BackgroundPhoto!=null);
        SharedSurface.MinVeil=smallLayout?0:.55;
        SharedSurface.Apply(Look,dark,BackgroundPhoto,blurVersion);
        compact.ApplyLook(Look,dark,BackgroundPhoto,family,brush);
        full.ApplyLook(Look,dark,BackgroundPhoto,family,brush);

    }
    internal void QueueBranchSave(){
        if(!Testing)themeDue=Environment.TickCount64+350;
    }
    void SaveAppearance(){
        if(Testing || themeDue==0)return;
        themeDue=0;
        try{
            Directory.CreateDirectory(Settings.Folder);
            File.WriteAllText(LookFile+".tmp",JsonSerializer.Serialize(Look));
            File.Move(LookFile+".tmp",LookFile,true);
        }catch(Exception e){Log.Write("主题保存失败："+e.Message);}
    }
}

public sealed partial class Dashboard
{
    string? appliedFont;
    Brush? preferenceGlass,toolGlass;
    internal WallpaperLayer BackgroundLayer=>app.SharedSurface.Photo;
    internal double Dimming=>app.SharedSurface.Shade.Opacity;
    internal bool FlowVisible=>app.SharedSurface.FlowEnabled;
    internal void ApplyLook(Appearance a,bool dark,ImageSource? image,FontFamily family,Brush brush){
        if(appliedFont!=a.Font){
            appliedFont=a.Font;
            FontFamily=family;
            InterfaceFont.Apply(Content,family);
            foreach(var item in new[]{Import,Export,Reset})item.FontFamily=family;
        }
        foreach(var item in ActionsMenu.Items)item.FontFamily=family;

        DeviceScroll.Background=null;
        ToolSelectionBrush.Color=access.HighContrast?Microsoft.UI.Colors.Transparent:
                dark?Color.FromArgb(41,255,255,255):Color.FromArgb(26,0,0,0);
        double frost=a.Frost/100d,opacity=1-a.Transparency/100d;
        byte shade=(byte)Math.Round(90+115*opacity+42*frost);
        var sheet=new SolidColorBrush(dark?Color.FromArgb(shade,40,40,42):Color.FromArgb(shade,251,251,252));
        if(editor){
            preferenceGlass=access.HighContrast?brush:new AcrylicBrush{
                TintColor=dark?Color.FromArgb(255,26,26,28):Color.FromArgb(255,245,245,248),
                TintOpacity=(dark?.20:.26)+.57*opacity+.12*frost,
                TintLuminosityOpacity=(dark?.27:.35)+.44*frost+.19*opacity,
                FallbackColor=dark?Color.FromArgb(shade,28,28,30):Color.FromArgb(shade,246,246,248)
            };
            // The five tool pages use the former standalone mapping card material.
            toolGlass=access.HighContrast?brush:new AcrylicBrush{
                TintColor=dark?ProtocolTheme.Rgb(42,42,46):ProtocolTheme.Rgb(250,250,251),
                TintOpacity=Math.Clamp(.82+.42*(opacity-.68)+.12*(frost-.25),.36,.98),
                FallbackColor=dark?ProtocolTheme.Rgb(49,49,53):ProtocolTheme.Rgb(249,249,250)
            };
            Editor.Background=preferences?preferenceGlass:toolGlass;
            Quick.Background=ExpandedSurface.Background=DockPill.Background=image==null || access.HighContrast?brush:sheet;
            ToolStandby.Background=ToolsExpanded?null:DockPill.Background;
            if(shieldState is not {Managed:true} && hideFailure==null)ManageDevice.Background=DockPill.Background;

        }else{
            CompactDockPill.Background=Full.Background=image==null || access.HighContrast?brush:sheet;
            PaintCompactTheme(dark);
        }

        Footer.Background=null;
        ApplyAccent();
        PaintHero(lastOverviewStatus,dark);
        PaintAdminIsland(dark);
        PaintComponents(dark);
        Map?.RepaintTheme();
        AxisView?.ApplyTheme(dark);
        if(editor){
            if(shieldState is {} shield)PaintShield(shield.Managed,dark);
            PaintLive(lastOverviewStatus,dark);

            SyncLinks(true);
        }
    }
    static readonly Lazy<string[]> Fonts=new(()=>new[]{"系统默认"}.Concat(
        SystemFonts()).ToArray());
    static string[] SystemFonts(){
        var list=new System.Collections.Generic.SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
        using var key=Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts");
        foreach(var entry in key?.GetValueNames()??[]){
            string name=entry.Split(" (")[0];
            if(name.Contains(" & ") || name.Contains(" Bold") || name.Contains(" Italic") || name.StartsWith("@"))continue;
            list.Add(name);
        }
        list.UnionWith(new[]{"Microsoft YaHei UI","Microsoft YaHei","Segoe UI","Segoe UI Variable","SimSun","SimHei"});
        return list.ToArray();
    }
    internal static readonly string[] PictureTypes=[".jpg",".jpeg",".png",".bmp",".webp"];
    void ThemePage(){
        var look=app.Look;
        var mode=new PageComboBox{ItemsSource=new[]{"浅色","深色","跟随 Windows"},SelectedIndex=look.FollowSystem?2:RequestedTheme==ElementTheme.Dark?1:0,HorizontalAlignment=HorizontalAlignment.Stretch};
        mode.SelectionChanged+=async (_,_)=>{
            if(mode.SelectedIndex<0)return;
            look.FollowSystem=mode.SelectedIndex==2;app.QueueBranchSave();
            await app.SwitchTheme(look.FollowSystem?app.SystemDark:mode.SelectedIndex==1);
        };
        Row(Page,"明暗模式",128,mode);
        var flow=new ToggleSwitch{OnContent="",OffContent="",IsOn=look.FlowLight,MinWidth=0,Width=40,HorizontalAlignment=HorizontalAlignment.Right};
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(flow,"背景流光");
        var palette=ThemeSurface.Picker(false,look.FlowPalette,i=>{look.FlowPalette=i;app.ApplyAppearance();});
        var speed=ThemeSurface.Picker(true,look.FlowSpeed,i=>{look.FlowSpeed=i;app.ApplyAppearance();});
        Row(Page,"背景流光",128,flow);
        var choices=new StackPanel{Spacing=8,Visibility=flow.IsOn?Visibility.Visible:Visibility.Collapsed};
        Row(choices,"流光配色",128,palette);
        Row(choices,"流光速度",128,speed);
        Page.Children.Add(choices);
        flow.Toggled+=(_,_)=>{
            look.FlowLight=flow.IsOn;
            choices.Visibility=flow.IsOn?Visibility.Visible:Visibility.Collapsed;
            app.ApplyAppearance();
        };
        PaletteControls();
        var names=Fonts.Value;
        var font=new PageComboBox{ItemsSource=names,SelectedIndex=Math.Max(0,Array.IndexOf(names,look.Font)),HorizontalAlignment=HorizontalAlignment.Stretch};
        font.SelectionChanged+=(_,_)=>{look.Font=font.SelectedIndex<=0?"":names[font.SelectedIndex];app.ApplyAppearance();};
        Row(Page,"界面字体",128,font);
        Header(Page,"背景与材质");
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};
        var choose=ControlMetrics.Command("选择背景图…");
        var remove=ControlMetrics.Command("移除");remove.IsEnabled=look.Picture!="";
        choose.Click+=async (_,_)=>await Guard(async ()=>{
            var file=await Open(PictureTypes);
            if(!string.IsNullOrEmpty(file))await app.LoadPicture(file);
        });
        remove.Click+=async (_,_)=>await app.LoadPicture("");
        buttons.Children.Add(choose);buttons.Children.Add(remove);
        Row(Page,"背景图片",128,buttons);
        Hint(Page,app.PictureError!=""?app.PictureError:look.Picture==""?"支持 JPG、PNG、BMP 和 WebP。":Path.GetFileName(look.Picture));
        var fit=new PageComboBox{ItemsSource=new[]{"填充","适应","拉伸","平铺","居中","跨区"},
            SelectedIndex=look.PictureMode,HorizontalAlignment=HorizontalAlignment.Stretch};
        fit.SelectionChanged+=(_,_)=>{
            if(fit.SelectedIndex<0)return;
            look.PictureMode=fit.SelectedIndex;
            app.ApplyAppearance();
        };
        ToolTipService.SetToolTip(fit,"跨区按所有屏幕的总范围铺图，窗口移动时显示对应区域");
        Row(Page,"显示方式",128,fit);
        PageSlider Range(string label,int current,Action<int> change){
            var slider=new PageSlider{Maximum=100,StepFrequency=1,Value=current};
            var row=Row(Page,label,128,slider);
            var number=new TextBlock{Text=current+"%",VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Right};
            row.ColumnDefinitions.Add(new(){Width=new(54)});Grid.SetColumn(number,2);row.Children.Add(number);
            slider.ValueChanged+=(_,e)=>{int n=(int)e.NewValue;number.Text=n+"%";change(n);app.ApplyAppearance();};
            return slider;
        }
        Range("界面透明度",look.Transparency,n=>look.Transparency=n);
        Range("磨砂强度",look.Frost,n=>{look.Frost=n;_=app.BlurPicture(true);});
        PageSlider? amount=null;
        GeneralSwitch("深色模式自动压暗背景",look.AutoDim,v=>{look.AutoDim=v;if(amount!=null)amount.IsEnabled=v;app.ApplyAppearance();});
        amount=Range("压暗强度",look.Dim,n=>look.Dim=n);
        amount.IsEnabled=look.AutoDim;
        var reset=ControlMetrics.Command("恢复默认主题");reset.HorizontalAlignment=HorizontalAlignment.Left;
        reset.Click+=async (_,_)=>{
            app.CancelThemeReveal();app.Look=new();await app.LoadPicture("");await app.SwitchTheme(app.RequestedTheme==ApplicationTheme.Dark);
        };
        Page.Children.Add(reset);
    }
}
