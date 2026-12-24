using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;

namespace D2X;

// Let unhandled wheel input bubble to the surrounding ScrollViewer. The open
// popup owns its own ScrollViewer, so long lists can still scroll.
public sealed class PageComboBox : ComboBox
{
    public PageComboBox(){
        DefaultStyleKey=typeof(ComboBox);
        Style=(Style)Application.Current.Resources["ActionChoice"];
        CornerRadius=new(ControlMetrics.Radius);
        MinHeight=ControlMetrics.CommandHeight;
        Padding=new(14,0,32,0);
        VerticalContentAlignment=VerticalAlignment.Center;
        DropDownOpened+=(_,_)=>{
            if(GetTemplateChild("PopupBorder") is Border border)border.CornerRadius=new(14);
            // Reused containers may have been prepared before the font changed.
            for(int i=0;i<Items.Count;i++)
                if(ContainerFromIndex(i) is ComboBoxItem row)row.FontFamily=FontFamily;
        };
    }
    protected override void PrepareContainerForItemOverride(DependencyObject element,object item){
        base.PrepareContainerForItemOverride(element,item);
        if(element is ComboBoxItem row){
            row.FontFamily=FontFamily;
            row.MinHeight=ControlMetrics.RowHeight;
            row.CornerRadius=new(ControlMetrics.Radius);
            row.Margin=new(3,2,3,2);
        }
    }
    protected override void OnPointerWheelChanged(PointerRoutedEventArgs e) { }
}
// Both focus effects advance on the same XAML frames. Reverse from the painted
// level rather than the previous destination when the pad moves rapidly.
internal sealed class FocusLight
{
    Action<double>? paint;
    long start;
    double from,goal,duration;
    internal void Fade(double current,double target,int ms,Action<double> draw,bool instant=false){
        if(!instant && paint!=null && goal==target)return;
        Stop();
        goal=target;
        if(instant || !ProtocolVisual.Motion || Math.Abs(current-target)<.005){draw(target);return;}
        from=current;duration=ms;paint=draw;
        start=System.Diagnostics.Stopwatch.GetTimestamp();
        CompositionTarget.Rendering+=Render;
    }
    internal void Stop(){
        if(paint!=null)CompositionTarget.Rendering-=Render;
        paint=null;
    }
    void Render(object? sender,object args){
        if(paint is not {} draw)return;
        double t=System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds/duration;
        if(t>=1){Stop();draw(goal);return;}
        draw(from+(goal-from)*t*t*(3-2*t));
    }
}

public sealed class PageSlider : Slider
{
    public PageSlider(){
        DefaultStyleKey=typeof(Slider);
        Unloaded+=(_,_)=>SetPadGlow(false);
    }
    Grid? trackGlow,thumbGlow;
    int glowState;
    readonly FocusLight focusLight=new();
    internal bool Glowing=>glowState!=0;
    internal double GlowLevel=>thumbGlow?.Opacity??0;
    void PaintGlow(double level){
        thumbGlow!.Opacity=level;
        trackGlow!.Opacity=level*(glowState==2?1:.92);
        if(level==0 && glowState==0)trackGlow.Visibility=thumbGlow.Visibility=Visibility.Collapsed;
    }
    internal double GlowOffset(){
        if(trackGlow==null || thumbGlow==null || GetTemplateChild("HorizontalThumb") is not FrameworkElement thumb)return double.PositiveInfinity;
        Windows.Foundation.Point Center(FrameworkElement e)=>e.TransformToVisual(this).TransformPoint(new(e.ActualWidth/2,e.ActualHeight/2));
        var p=Center(thumb);var q=Center(thumbGlow);
        return Math.Max(Math.Abs(Center(trackGlow).Y-p.Y),Math.Max(Math.Abs(q.X-p.X),Math.Abs(q.Y-p.Y)));
    }
    internal bool SetPadGlow(bool visible,bool editing=false){
        if(visible && trackGlow==null){
            ApplyTemplate();
            if(GetTemplateChild("HorizontalThumb") is not Microsoft.UI.Xaml.Controls.Primitives.Thumb thumb ||
               VisualTreeHelper.GetParent(thumb) is not Grid grid)return false;
            // Use the native track's own grid. The thumb column moves with the
            // value, including RTL, so the halo needs no per-frame coordinates.
            Brush ink=GetTemplateChild("HorizontalDecreaseRect") is Microsoft.UI.Xaml.Shapes.Shape {Fill:SolidColorBrush brush}
                ?brush:thumb.Background??Foreground;
            Grid Glow(bool knob){
                var layer=new Grid{Opacity=0,IsHitTestVisible=false,VerticalAlignment=VerticalAlignment.Center,
                    HorizontalAlignment=knob?HorizontalAlignment.Center:HorizontalAlignment.Stretch,
                    Height=knob?Math.Max(thumb.ActualHeight,18):4};
                if(knob)layer.Width=Math.Max(thumb.ActualWidth,6);
                Grid.SetRow(layer,Grid.GetRow(thumb));
                Grid.SetRowSpan(layer,Grid.GetRowSpan(thumb));
                Grid.SetColumn(layer,knob?Grid.GetColumn(thumb):0);
                if(!knob)Grid.SetColumnSpan(layer,Math.Max(1,grid.ColumnDefinitions.Count));
                for(int spread=12;spread>=1;spread--){
                    double strength=(knob?.17:.12)*Math.Exp(-spread*.24);
                    layer.Children.Add(new Border{Margin=new(-spread),CornerRadius=new(32),Background=ink,Opacity=strength});
                }
                grid.Children.Insert(0,layer);
                return layer;
            }
            trackGlow=Glow(false);thumbGlow=Glow(true);
        }
        if(trackGlow==null || thumbGlow==null)return false;
        int next=visible?(editing?2:1):0;
        if(next==glowState && IsLoaded)return visible;
        glowState=next;
        trackGlow.Visibility=thumbGlow.Visibility=Visibility.Visible;
        focusLight.Fade(thumbGlow.Opacity,visible?(editing?1:.84):0,visible?215:175,PaintGlow,!IsLoaded);
        return visible;
    }
    protected override void OnPointerWheelChanged(PointerRoutedEventArgs e) { }
}

public sealed class KeyVisual
{
    public string Name { get; }
    readonly string path;
    internal Microsoft.UI.Xaml.Shapes.Path CreatePath()=>(Microsoft.UI.Xaml.Shapes.Path)XamlReader.Load(
        $"<Path xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Width='20' Height='20' StrokeThickness='1.8' StrokeLineJoin='Round' StrokeStartLineCap='Round' StrokeEndLineCap='Round' Data='{path}'/>");
    public Brush? Color { get; }
    static readonly System.Collections.Generic.Dictionary<string,KeyVisual> names=new();
    internal static KeyVisual For(string name){
        if(!names.TryGetValue(name,out var visual))names[name]=visual=new KeyVisual(name);
        return visual;
    }
    public KeyVisual(string name){
        Name=name;
        const string circle="M10,2 A8,8 0 1 1 10,18 A8,8 0 1 1 10,2 Z";
        path=(name.StartsWith("Fn ")?name:name.Split(' ')[0]) switch {
            "□"=>"M3,3 H17 V17 H3 Z",
            "×"=>"M3,3 L17,17 M17,3 L3,17",
            "○"=>circle,
            "△"=>"M10,2 L18,17 H2 Z",
            "↑"=>"M4,17 V8 L10,2 L16,8 V17 Z M7.5,11 L10,8.5 L12.5,11",
            "↓"=>"M4,3 V12 L10,18 L16,12 V3 Z M7.5,9 L10,11.5 L12.5,9",
            "←"=>"M17,4 H8 L2,10 L8,16 H17 Z M11,7.5 L8.5,10 L11,12.5",
            "→"=>"M3,4 H12 L18,10 L12,16 H3 Z M9,7.5 L11.5,10 L9,12.5",
            "静音键"=>"M4,9 Q4,16 10,16 H12 M10,16 V19 M7,6 V5 A3,3 0 0 1 13,5 V9 M2,2 L18,18",
            "触板左按"=>"M1,4 H19 L17,16 H3 Z M6,7 V13",
            "触板右按"=>"M1,4 H19 L17,16 H3 Z M14,7 V13",
            "触板按下"=>"M1,4 H19 L17,16 H3 Z M8,10 H12",
            "创建"=>"M10,2 V11 M2,6 L6,12 M18,6 L14,12",
            "选项"=>"M3,5 H17 M3,10 H17 M3,15 H17",
            "无长按"=>"M5,5 A7,7 0 1 0 16,6 M10,1 V3 M10,7 V11 L13,13 M2,2 L18,18",
            "关闭组合层"=>"M2,7 L10,2 L18,7 L10,12 Z M2,12 L10,17 L18,12 M2,2 L18,18",
            "沿用普通"=>"M3,9 H13 A4,4 0 0 1 13,17 H9 M8,4 L3,9 L8,14",
            _=>circle+" M5,15 L15,5"
        };

        uint rgb=name.Split(' ')[0] switch {
            "□"=>0xe163a9,"×" or "X"=>0x428cee,"○" or "B"=>0xf05c5c,
            "△" or "A"=>0x15ab87,"Y"=>0xd79b15,_=>0u
        };
        if(rgb!=0)Color=new SolidColorBrush(Windows.UI.Color.FromArgb(255,(byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb));
    }
    // A cached key can be shown in windows with different themes.
    Brush? SymbolInk(FrameworkElement host){
        if(Color is not SolidColorBrush ink)return null;
        return new SolidColorBrush(ProtocolTheme.Symbol(ink.Color,host.ActualTheme==ElementTheme.Dark));
    }
    // These codepoints are documented in Microsoft's Segoe Fluent Icons table.
    // Use the installed Windows font; no vendor font or logo is embedded here.
    internal string? SystemGlyph=>Name switch {
        "A"=>"\uF093","B"=>"\uF094","X"=>"\uF096","Y"=>"\uF095",
        "Back"=>"\uEECA","Start"=>"\uEDE3",
        "↑" or "↓" or "←" or "→"=>"\uF10E",
        "LS"=>"\uF108","RS"=>"\uF109","LT"=>"\uF10A","RT"=>"\uF10B",
        "LB"=>"\uF10C","RB"=>"\uF10D",_=>null
    };
    // The same prompt may appear hundreds of times in a log. Decode each
    // theme variant once on the UI thread, and share it across the views.
    static readonly System.Collections.Generic.Dictionary<string,Microsoft.UI.Xaml.Media.Imaging.BitmapImage> bitmaps=new();
    internal static void ClearCaches(){
        bitmaps.Clear();
        names.Clear();
    }
    static void LoadImage(FrameworkElement sender,object? args){
        var image=(Image)sender;
        string file=(string)image.Tag;
        image.Source=PromptBitmap(file,image.ActualTheme==ElementTheme.Dark);
    }
    // Physical button positions, independent of the selected virtual output.
    internal static ImageSource InputPromptIcon(string? model,int buttonIndex,bool dark){
        bool xbox=model?.StartsWith("Xbox",StringComparison.OrdinalIgnoreCase)==true;
        int slot=buttonIndex switch{0=>3,1=>1,2=>2,_=>4};
        return PromptBitmap(xbox?"xb"+slot:"ps"+buttonIndex,dark,true);
    }
    static ImageSource PromptBitmap(string file,bool dark,bool fullSize=false){
        if(!dark && file is not ("xb1" or "xb2" or "xb3" or "xb4"))file+="-light";
        string key=fullSize?file+"@wheel":file;
        if(!bitmaps.TryGetValue(key,out var source)){
            source=new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(App.FileInApp("Prompts/"+file+".png"))){
                DecodePixelType=Microsoft.UI.Xaml.Media.Imaging.DecodePixelType.Logical,
                DecodePixelHeight=fullSize?0:22
            };
            bitmaps.Add(key,source);
        }
        return source;
    }
    // Use the actual path bounds so asymmetric symbols also sit on the tile centre.
    internal static string MouseCaption(string name)=>name switch{
        "鼠标左键"=>"鼠左","鼠标右键"=>"鼠右","鼠标中键"=>"鼠中",
        "鼠标侧键 4"=>"鼠侧4","鼠标侧键 5"=>"鼠侧5",_=>name
    };
    internal static FontIcon MouseIcon(int size)=>new(){Glyph="\uE962",
        FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),FontSize=size,Width=22,
        Height=size,IsTextScaleFactorEnabled=false,IsHitTestVisible=false};
    internal Canvas Icon(bool xbox=false){
        var canvas=new Canvas{Width=22,Height=22,IsHitTestVisible=false};
        int src=Array.IndexOf(Profile.Sources,Name),target=Array.IndexOf(Profile.Targets,Name);
        if(target>=Profile.MouseStart){
            // Inherit the host foreground in light, dark and contrast themes.
            var mouse=MouseIcon(13);
            var label=new TextBlock{Text=MouseCaption(Name)[1..],Width=22,FontSize=10,LineHeight=11,
                LineStackingStrategy=LineStackingStrategy.BlockLineHeight,IsTextScaleFactorEnabled=false,TextAlignment=TextAlignment.Center};
            Canvas.SetTop(label,12);
            canvas.Children.Add(mouse);canvas.Children.Add(label);
            return canvas;
        }
        bool useXbox=target>0 && (xbox || src<0);
        if(useXbox || src>=0){
            string file=useXbox?"xb"+target:"ps"+src;
            var image=new Image{Width=22,Height=22,Stretch=Stretch.Uniform,Tag=file};
            image.ActualThemeChanged+=LoadImage;
            LoadImage(image,null);canvas.Children.Add(image);
            return canvas;
        }
        bool direction=SystemGlyph=="\uF10E";
        if((!direction || xbox) && SystemGlyph is string glyph){
            var icon=new FontIcon{Glyph=glyph,FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize=21,Width=22,Height=22,IsTextScaleFactorEnabled=false,MirroredWhenRightToLeft=false};
            if(Color!=null){
                canvas.ActualThemeChanged+=(_,_)=>icon.Foreground=SymbolInk(canvas);
                icon.Foreground=SymbolInk(canvas);
            }
            canvas.Children.Add(icon);
            if(direction){
                var cue=new Border{Width=5,Height=5,CornerRadius=new(1)};
                void PaintDirection()=>cue.Background=new SolidColorBrush(canvas.ActualTheme==ElementTheme.Dark?Microsoft.UI.Colors.White:Microsoft.UI.Colors.Black);
                canvas.ActualThemeChanged+=(_,_)=>PaintDirection();PaintDirection();
                Canvas.SetLeft(cue,Name=="←"?3:Name=="→"?14:8.5);
                Canvas.SetTop(cue,Name=="↑"?3:Name=="↓"?14:8.5);
                canvas.Children.Add(cue);
            }
            return canvas;
        }
        string? marking=Name switch{
            "L1" or "L2" or "R1" or "R2" or "L3" or "R3"=>Name,
            "Share"=>"SHARE","Options"=>"OPTIONS","Guide"=>"XB","Fn 左" or "Fn 右"=>"Fn",
            "左背键"=>"LB","右背键"=>"RB",_=>null
        };
        if(marking!=null){
            var text=new TextBlock{Text=marking,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,
                FontSize=marking=="OPTIONS"?6.5:marking=="SHARE"?8:10,TextAlignment=TextAlignment.Center,
                VerticalAlignment=VerticalAlignment.Center,IsTextScaleFactorEnabled=false};
            var cap=new Border{Child=text,Width=marking is "SHARE" or "OPTIONS"?34:22,Height=Name.EndsWith("3") || Name=="Guide"?22:17,
                CornerRadius=Name.EndsWith("3") || Name=="Guide"?new(11):Name.EndsWith("2")?new(8,8,4,4):new(5),
                BorderThickness=new(1.35),Margin=new(0)};
            void Tint()=>cap.BorderBrush=new SolidColorBrush(canvas.ActualTheme==ElementTheme.Dark?Microsoft.UI.Colors.White:Microsoft.UI.Colors.Black);
            canvas.ActualThemeChanged+=(_,_)=>Tint();Tint();
            Canvas.SetLeft(cap,(22-cap.Width)/2);Canvas.SetTop(cap,(22-cap.Height)/2);
            canvas.Children.Add(cap);
            if(Name.StartsWith("Fn ")){
                var indicator=new Border{Width=8,Height=2,CornerRadius=new(1),Background=cap.BorderBrush};
                canvas.ActualThemeChanged+=(_,_)=>indicator.Background=cap.BorderBrush;
                Canvas.SetLeft(indicator,Name.EndsWith("左")?1:13);Canvas.SetTop(indicator,21);
                canvas.Children.Add(indicator);
            }
            return canvas;
        }
        var shape=CreatePath();
        var bounds=shape.Data.Bounds;
        Canvas.SetLeft(shape,11-bounds.X-bounds.Width/2);
        Canvas.SetTop(shape,11-bounds.Y-bounds.Height/2);
        canvas.Children.Add(shape);
        void Paint()=>shape.Stroke=SymbolInk(canvas)??new SolidColorBrush(canvas.ActualTheme==ElementTheme.Dark?Microsoft.UI.Colors.White:Microsoft.UI.Colors.Black);
        canvas.ActualThemeChanged+=(_,_)=>Paint();
        Paint();
        return canvas;
    }
    public override string ToString()=>Name;
}
