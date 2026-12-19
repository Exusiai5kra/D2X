using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace D2X;

// Same XamlRoot and input route as the page. The card never participates in the
// originating stack's measure pass; only its own viewport is allowed to scroll.
internal sealed partial class FloatingCard : Grid
{
    readonly FrameworkElement anchor;
    internal readonly Border surface;
    readonly UIElement? behind;
    readonly bool previousHit;
    readonly Grid root;
    readonly Action dismiss;
    readonly double width;
    readonly CardMotion? shade;
    readonly Border veil;
    internal readonly ScrollViewer View=new(){HorizontalScrollMode=ScrollMode.Disabled,
        HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    internal FloatingCard(FrameworkElement source,FrameworkElement content,Action cancel,double preferredWidth){
        anchor=source;dismiss=cancel;width=preferredWidth;
        Grid? host=null;
        for(DependencyObject? p=source;p!=null;p=VisualTreeHelper.GetParent(p)){
            if(p is Grid grid)host=grid;
            if(p is Grid {Name:"PanelLayers"} || p is UserControl)break;
        }
        root=host??throw new InvalidOperationException("无法定位浮卡容器");
        RequestedTheme=source.ActualTheme;
        SetRowSpan(this,Math.Max(1,root.RowDefinitions.Count));
        SetColumnSpan(this,Math.Max(1,root.ColumnDefinitions.Count));
        // Keep the visual order and hit-test order identical, including nested cards.
        Canvas.SetZIndex(this,80+root.Children.OfType<FloatingCard>().Count());
        behind=root.Children.OfType<FloatingCard>().LastOrDefault() ??
            (UIElement?)root.Children.OfType<Grid>().FirstOrDefault(g=>g.Name=="Root");
        previousHit=behind?.IsHitTestVisible==true;
        if(behind!=null)behind.IsHitTestVisible=false;
        View.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        if(content is GamePicker {Creating:true})shade=new();
        veil=new Border{Background=new SolidColorBrush(Windows.UI.Color.FromArgb(shade==null?(byte)48:(byte)18,0,0,0))};
        veil.PointerPressed+=(_,e)=>{e.Handled=true;dismiss();};
        Children.Add(veil);
        bool dark=source.ActualTheme==ElementTheme.Dark;
        View.Content=content;
        surface=new Border{CornerRadius=new(15),Padding=new(4),Child=View,
            HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,
            Background=new SolidColorBrush(dark?ProtocolTheme.Rgb(50,50,53):ProtocolTheme.Rgb(251,251,252)),
            BorderBrush=new SolidColorBrush(Windows.UI.Color.FromArgb(28,128,128,128)),BorderThickness=new(1),
            IsHitTestVisible=true};
        if(new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast)
            surface.Background=(Brush)Application.Current.Resources["SystemControlBackgroundAltHighBrush"];
        if(shade!=null){
            surface.CornerRadius=new(20);
            surface.Background=Dashboard.SchemeSurface(dark,new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast);
            surface.Shadow=new Microsoft.UI.Xaml.Media.ThemeShadow();
            surface.Translation=new(0,0,12);
        }
        Children.Add(surface);
        TabFocusNavigation=Microsoft.UI.Xaml.Input.KeyboardNavigationMode.Cycle;
        SizeChanged+=(_,_)=>Place();
        surface.SizeChanged+=(_,_)=>Place();
        anchor.Unloaded+=AnchorGone;
        root.Children.Add(this);
        root.UpdateLayout();Place();root.UpdateLayout();
        if(shade==null)Dashboard.Rise(surface);
        else shade.Run(surface,true,k=>veil.Opacity=k,()=>{});
    }
    internal async System.Threading.Tasks.Task Retract(){
        if(shade==null || !IsLoaded)return;
        var done=new System.Threading.Tasks.TaskCompletionSource();
        surface.IsHitTestVisible=false;
        shade.Run(surface,false,k=>veil.Opacity=k,()=>done.TrySetResult());
        await done.Task;
    }
    void AnchorGone(object sender,RoutedEventArgs e)=>dismiss();
    internal void Refresh(){
        View.ChangeView(null,0,null,true);
        root.UpdateLayout();Place();root.UpdateLayout();
    }
    void Place(){
        if(ActualWidth<48 || ActualHeight<80 || !anchor.IsLoaded || anchor.XamlRoot!=XamlRoot)return;
        double edge=12,top=ActualHeight>390?46:edge;
        double w=Math.Min(width,ActualWidth-2*edge);
        var a=anchor.TransformToVisual(this).TransformBounds(new Rect(0,0,anchor.ActualWidth,anchor.ActualHeight));
        double limit=ActualHeight-edge;
        double above=a.Top-top-8,below=limit-a.Bottom-8;
        double max=limit-top;
        if(surface.Width!=w)surface.Width=w;
        var content=(FrameworkElement)View.Content;
        content.Measure(new Size(w-10,double.PositiveInfinity));
        double h=Math.Min(max,content.DesiredSize.Height+10);
        // Keep search and footer visible: only the list shrinks in short windows.
        if(content is GamePicker {Creating:true} picker){
            double chrome=content.DesiredSize.Height+10-picker.Rows.Height;
            double available=Math.Max(88,max-chrome);
            picker.Rows.Height=Math.Min(182,Math.Floor(available));
            h=Math.Min(max,chrome+picker.Rows.Height);
        }
        double x=Math.Clamp(a.X+(a.Width-w)/2,edge,ActualWidth-w-edge);
        double y;
        if(below>=h)y=a.Bottom+8;
        else if(above>=h)y=a.Top-8-h;
        else if(ActualWidth-a.Right>=w+20 || a.Left>=w+20){
            x=ActualWidth-a.Right>=w+20?a.Right+8:a.Left-w-8;
            y=shade==null?a.Top:a.Top+(a.Height-h)/2;
        }else if(shade==null && Math.Max(above,below)>=Math.Min(260,max*.72)){
            max=Math.Min(max,Math.Max(above,below));
            y=below>=above?a.Bottom+8:top;
        }else y=a.Top+(a.Height-h)/2;
        surface.MaxHeight=max;
        var margin=new Thickness(Math.Round(x),Math.Round(Math.Clamp(y,top,Math.Max(top,limit-Math.Min(h,max)))),0,0);
        if(!surface.Margin.Equals(margin))surface.Margin=margin;
        if(shade!=null)surface.RenderTransformOrigin=new(Math.Clamp((a.X+a.Width*.5-margin.Left)/w,0,1),a.Top>=margin.Top+h*.5?1:0);
    }
    internal void Close(){
        shade?.Finish();
        anchor.Unloaded-=AnchorGone;
        if(behind!=null)behind.IsHitTestVisible=previousHit;
        root.Children.Remove(this);
        View.Content=null;
    }
}
