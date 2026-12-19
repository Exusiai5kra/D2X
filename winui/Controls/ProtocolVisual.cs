using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace D2X;

internal static class ProtocolVisual
{
    static readonly UISettings ui=new();
    static readonly AccessibilitySettings access=new();
    internal static bool Motion=>ui.AnimationsEnabled && !access.HighContrast;
    internal static Color Tone(OutputMode mode,string? model=null)=>ProtocolTheme.OutputColor(mode,model,false,false);
    internal static Color Tint(Color c,byte alpha)=>Color.FromArgb(alpha,c.R,c.G,c.B);
    internal static Ellipse Dot(OutputMode mode,double size){
        var ink=new SolidColorBrush(Tone(mode));
        return new Ellipse{Width=size,Height=size,Stroke=ink,StrokeThickness=size>10?2.6:1.7,
            Fill=mode==OutputMode.Direct?null:ink,HorizontalAlignment=HorizontalAlignment.Center,
            VerticalAlignment=VerticalAlignment.Center};
    }
    internal static StackPanel Face(OutputMode mode,string label,bool radial=false,bool compact=false){
        var face=new StackPanel{Orientation=radial?Orientation.Vertical:Orientation.Horizontal,
            Spacing=radial?3:5,VerticalAlignment=VerticalAlignment.Center};
        face.Children.Add(Dot(mode,radial?24:compact?10:14));
        face.Children.Add(new TextBlock{Text=label,FontSize=radial?11:12,VerticalAlignment=VerticalAlignment.Center,
            HorizontalAlignment=HorizontalAlignment.Center});
        return face;
    }
    internal static void Select(Button button,OutputMode mode,bool selected,bool animate,string? model,bool dark){
        var tone=Tone(mode,model);
        var symbol=ProtocolTheme.Symbol(tone,dark);
        var face=(StackPanel)button.Content;
        var dot=(Ellipse)face.Children[0];
        if(dot.Stroke is SolidColorBrush stroke && stroke.Color!=symbol)stroke.Color=symbol;
        var label=(TextBlock)face.Children[1];
        label.Opacity=selected || access.HighContrast?1:.78;
        bool strip=face.Orientation==Orientation.Horizontal;
        if(strip && !access.HighContrast){
            if(button.Background is not SolidColorBrush {Color.A:0})
                button.Background=new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            if(button.BorderBrush is not SolidColorBrush {Color.A:0})
                button.BorderBrush=new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        }else if(selected && !access.HighContrast){
            button.Background=new SolidColorBrush(Tint(tone,dark?(byte)56:(byte)42));
            button.BorderBrush=new SolidColorBrush(Tint(tone,180));
        }else{
            button.ClearValue(Control.BackgroundProperty);
            button.ClearValue(Control.BorderBrushProperty);
        }
        button.BorderThickness=new Thickness(strip && !access.HighContrast?0:selected && access.HighContrast?2:1);
        button.FontWeight=selected?Microsoft.UI.Text.FontWeights.SemiBold:Microsoft.UI.Text.FontWeights.Normal;
        AutomationProperties.SetItemStatus(button,selected?"已选中":"");
        if(!strip && animate && selected)Pop(button);
    }
    // One highlight beneath the buttons. A second selection picks up where
    // the last transition is currently drawn, even on rapid wheel changes.
    internal sealed class Marker
    {
        readonly Border plate=new(){CornerRadius=new CornerRadius(ControlMetrics.Icon/2),IsHitTestVisible=false,
            HorizontalAlignment=HorizontalAlignment.Left};
        readonly TranslateTransform offset=new();
        readonly SolidColorBrush ink=new();
        readonly Storyboard tint=new();
        readonly ColorAnimation blend=new(){
            Duration=TimeSpan.FromMilliseconds(215),
            EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}};
        Color? destination;
        internal Color CurrentColor=>ink.Color;
        readonly Storyboard slide=new();
        readonly DoubleAnimation x=new(){
            Duration=new Duration(TimeSpan.FromMilliseconds(215)),
            EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}};
        readonly Grid strip;
        Button? target;
        internal Marker(Grid host){
            strip=host;
            plate.RenderTransform=offset;
            plate.Background=ink;
            Storyboard.SetTarget(blend,ink);
            Storyboard.SetTargetProperty(blend,"Color");
            tint.Children.Add(blend);
            Grid.SetColumnSpan(plate,6);
            host.Children.Insert(0,plate);
            Storyboard.SetTarget(x,offset);
            Storyboard.SetTargetProperty(x,"X");
            slide.Children.Add(x);
            host.SizeChanged+=(_,_)=>Position(false);
            host.Loaded+=(_,_)=>Position(false);
        }
        internal void Move(Button button,OutputMode mode,string? model,bool dark){
            bool changed=target!=null && target!=button;
            target=button;
            plate.Visibility=access.HighContrast?Visibility.Collapsed:Visibility.Visible;
            var color=Tint(Tone(mode,model),dark?(byte)62:(byte)44);
            if(destination!=color){
                var from=ink.Color;
                tint.Stop();
                destination=ink.Color=color;
                if(changed && Motion && strip.IsLoaded && from.A!=0){
                    blend.From=from;
                    blend.To=color;
                    tint.Begin();
                }
            }
            if(changed || plate.ActualWidth==0)Position(changed);
        }
        void Position(bool animate){
            if(target==null || target.ActualWidth<=0 || !strip.IsLoaded)return;
            double from=offset.X,to=target.TransformToVisual(strip).TransformPoint(default).X;
            slide.Stop();
            plate.Width=target.ActualWidth;
            plate.Height=target.ActualHeight;
            plate.CornerRadius=target.CornerRadius;
            offset.X=to;
            if(animate && Motion && Math.Abs(from-to)>.5){
                x.From=from;x.To=to;
                slide.Begin();
            }
        }
    }
    internal static void Pop(FrameworkElement item){
        if(!item.IsLoaded || !Motion || item.ActualWidth<=0)return;
        var v=ElementCompositionPreview.GetElementVisual(item);
        v.CenterPoint=new((float)item.ActualWidth/2,(float)item.ActualHeight/2,0);
        using var scale=v.Compositor.CreateVector3KeyFrameAnimation();
        scale.InsertKeyFrame(0,new(.94f,.94f,1));
        scale.InsertKeyFrame(.56f,new(1.035f,1.035f,1));
        scale.InsertKeyFrame(1,new(1,1,1));
        scale.Duration=TimeSpan.FromMilliseconds(175);
        v.StartAnimation("Scale",scale);
    }
}
