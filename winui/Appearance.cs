using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.UI;
namespace ControllerHelper;

internal sealed class Appearance
{
    public string Picture{get;set;}="";
    public int PictureMode{get;set;}
    public string Font{get;set;}="";
    public int Palette{get;set;}
    public uint Custom{get;set;}=0x6374ed;
    public bool FollowSystem{get;set;}
    public int Transparency{get;set;}=32;
    public int Frost{get;set;}=25;
    public string[] Cards{get;set;}=Dashboard.DefaultCards();
    public bool AutoDim{get;set;}=true;
    public int Dim{get;set;}=42;
    public static Appearance Parse(string json){
        var a=JsonSerializer.Deserialize<Appearance>(json)??new();
        a.Picture??="";a.Font??="";a.Palette=Math.Clamp(a.Palette,0,3);
        if(a.PictureMode is <0 or >5)a.PictureMode=0;
        a.Transparency=Math.Clamp(a.Transparency,0,100);
        a.Frost=Math.Clamp(a.Frost,0,100);
        a.Dim=Math.Clamp(a.Dim,0,100);
        a.Cards=Dashboard.ValidCards(a.Cards);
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
    internal byte[] Blur(int strength){
        if(strength==0)return Pixels;
        int radius=Math.Max(1,Math.Max(Width,Height)*strength/5000);
        var a=(byte[])Pixels.Clone();var b=new byte[a.Length];
        for(int i=0;i<3;i++){
            Pass(a,b,Width,Height);Pass(b,a,Height,Width);
        }
        return a;
        void Pass(byte[] src,byte[] dest,int w,int h){
            int span=2*radius+1;
            for(int y=0;y<h;y++){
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
    public ThemeSurface(){Children.Add(Photo);Children.Add(Shade);Children.Add(veil);}
    internal void Apply(Appearance a,bool dark,ImageSource? image){
        Photo.Show(image as WriteableBitmap,a.PictureMode);
        Shade.Opacity=dark && a.AutoDim && image!=null?a.Dim/100d:0;
        veil.Background=new SolidColorBrush(dark?Microsoft.UI.Colors.Black:Microsoft.UI.Colors.White);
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
    int generation;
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
        int ticket=++generation;
        try{
            var decoded=path.Length==0?null:await Wallpaper.Read(path);
            if(ticket!=generation)return;
            original=decoded;pictureColor=decoded==null?null:Extract(decoded);Look.Picture=path;PictureError="";
            await BlurPicture(false);
            ApplyAppearance(save);
        }catch(Exception e){
            if(ticket!=generation)return;
            PictureError="背景图无法读取，请重新选择";
            if(!Testing)Log.Write(e.Message);
        }
        if(full!=null && full.Tab==5)full.BuildEditor();
    }
    internal async Task BlurPicture(bool delay){
        int ticket=++generation;
        if(delay)await Task.Delay(130);
        if(ticket!=generation)return;
        if(original is {} photo){
            int strength=Look.Frost;
            var data=await Task.Run(()=>photo.Blur(strength));
            if(ticket!=generation)return;
            var bmp=BackgroundPhoto is {} current && current.PixelWidth==photo.Width && current.PixelHeight==photo.Height
                ?current:new WriteableBitmap(photo.Width,photo.Height);
            using(var output=bmp.PixelBuffer.AsStream())output.Write(data);
            bmp.Invalidate();BackgroundPhoto=bmp;
        }else BackgroundPhoto=null;
        if(compact!=null && full!=null)ApplyAppearance(false);
    }
    internal void ApplyAppearance(bool save=true){
        if(save && !Testing)themeDue=Environment.TickCount64+350;
        var family=Look.Font==""?FontFamily.XamlAutoFontFamily:new FontFamily(Look.Font);
        if(Resources["ContentControlThemeFontFamily"] is not FontFamily current || current.Source!=family.Source)
            Resources["ContentControlThemeFontFamily"]=family;
        var brush=ThemeSurface.Panel(Look,dark,BackgroundPhoto!=null);
        compact.ApplyLook(Look,dark,BackgroundPhoto,family,brush);
        full.ApplyLook(Look,dark,BackgroundPhoto,family,brush);
        preview?.ApplyLook(Look,dark,BackgroundPhoto,family,brush);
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
    internal WallpaperLayer BackgroundLayer=>Surface.Photo;
    internal double Dimming=>Surface.Shade.Opacity;
    internal void ApplyLook(Appearance a,bool dark,ImageSource? image,FontFamily family,Brush brush){
        if(appliedFont!=a.Font){
            appliedFont=a.Font;
            FontFamily=family;
            InterfaceFont.Apply(Content,family);
            foreach(var item in new[]{NewScheme,Import,Export,Reset})item.FontFamily=family;
        }
        foreach(var menu in new[]{ActionsMenu,MoreModes.Flyout as MenuFlyout,SchemeList,LiveMenu})
            if(menu!=null)foreach(var item in menu.Items)item.FontFamily=family;
        Surface.MinVeil=editor ? .55 : 0;
        Surface.Apply(a,dark,image);
        if(editor){LayoutCards(a.Cards);if(lastOverviewStatus is {} status)UpdatePauseColors(status);}
        DeviceScroll.Background=editor?null:brush;
        if(editor){
            // Tint the backdrop separately so the header and side pane remain legible over photos.
            RailSelectionBrush.Color=dark?Color.FromArgb(26,255,255,255):Color.FromArgb(18,0,0,0);
            var tint=dark?Color.FromArgb(255,29,29,31):Color.FromArgb(255,247,247,249);
            if(access.HighContrast){
                RailGlass.Background=null;
                RailSelectionBrush.Color=Microsoft.UI.Colors.Transparent;
            }else{
                var glass=RailGlass.Background as AcrylicBrush ?? new AcrylicBrush();
                glass.TintColor=glass.FallbackColor=tint;
                glass.TintOpacity=image==null ? .74 : 1-a.Transparency*.005;
                RailGlass.Background=glass;
            }
        }
        DeviceScroll.CornerRadius=new(8);
        Editor.Background=null;
        Footer.Background=brush;
        ApplyAccent();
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
            look.FollowSystem=mode.SelectedIndex==2;app.ApplyAppearance();
            await app.SwitchTheme(look.FollowSystem?app.SystemDark:mode.SelectedIndex==1);
        };
        Row(Page,"明暗模式",128,mode);
        PaletteControls();
        var names=Fonts.Value;
        var font=new PageComboBox{ItemsSource=names,SelectedIndex=Math.Max(0,Array.IndexOf(names,look.Font)),HorizontalAlignment=HorizontalAlignment.Stretch};
        font.SelectionChanged+=(_,_)=>{look.Font=font.SelectedIndex<=0?"":names[font.SelectedIndex];app.ApplyAppearance();};
        Row(Page,"界面字体",128,font);
        Header(Page,"背景与材质");
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};
        var choose=new Button{Content="选择背景图…"};
        var remove=new Button{Content="移除",IsEnabled=look.Picture!=""};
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
            row.ColumnDefinitions.Add(new(){Width=new(48)});Grid.SetColumn(number,2);row.Children.Add(number);
            slider.ValueChanged+=(_,e)=>{int n=(int)e.NewValue;number.Text=n+"%";change(n);app.ApplyAppearance();};
            return slider;
        }
        Range("界面透明度",look.Transparency,n=>look.Transparency=n);
        Range("磨砂强度",look.Frost,n=>{look.Frost=n;_=app.BlurPicture(true);});
        var dim=new ToggleSwitch{OnContent="深色模式自动压暗背景",OffContent="深色模式自动压暗背景",IsOn=look.AutoDim};
        Page.Children.Add(dim);
        var amount=Range("压暗强度",look.Dim,n=>look.Dim=n);
        amount.IsEnabled=look.AutoDim;
        dim.Toggled+=(_,_)=>{amount.IsEnabled=look.AutoDim=dim.IsOn;app.ApplyAppearance();};
        var reset=new Button{Content="恢复默认主题"};
        reset.Click+=async (_,_)=>{
            app.Look=new(){Cards=app.Look.Cards};await app.LoadPicture("");app.SetTheme(app.RequestedTheme==ApplicationTheme.Dark);
        };
        Page.Children.Add(reset);
    }
}
