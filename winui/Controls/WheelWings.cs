using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace D2X;

internal sealed partial class OutputWheel
{
    const double WingSpan=800, WingWidth=248;
    readonly Ellipse padBase=new(){Width=142,Height=142,StrokeThickness=1,IsHitTestVisible=false};
    readonly Polygon[] directions=new Polygon[4];
    static readonly string[] SideLabels=["小面板","快捷添加","取消","主面板","+10%","−10%","左震动","右震动"];
    readonly Button[] actions=new Button[8];
    readonly Image[] prompts=new Image[4];
    readonly Ellipse[] halos=new Ellipse[8];
    readonly Grid[] faces=new Grid[8];
    readonly TextBlock[] captions=new TextBlock[8];
    int held;
    internal Button Side(int index)=>actions[index];
    internal int Held=>held;
#if D2X_CHECKS
    internal bool PromptReady(int i,bool night)=>actions[i].IsLoaded && captions[i].ActualWidth>0 &&
        !captions[i].IsTextTrimmed && (i>=4?
            padBase.IsLoaded && directions[i-4].IsLoaded && directions[i-4].Fill!=null:
            prompts[i].Source is Microsoft.UI.Xaml.Media.Imaging.BitmapImage bitmap &&
            bitmap.PixelHeight>=40 && bitmap.UriSource.LocalPath.EndsWith("ps"+i+(night?"":"-light")+".png"));
    internal bool Highlighted(int i)=>accessibility.HighContrast?captions[i].TextDecorations!=0:
        halos[i].Opacity>.9 && (!ProtocolVisual.Motion || faces[i].Scale.X>1.05f);
    internal bool GlowClearance(){
        static bool Inside(Ellipse light)=>light.Parent is Canvas c && Canvas.GetLeft(light)>=6 && Canvas.GetTop(light)>=6 &&
            Canvas.GetLeft(light)+light.ActualWidth<=c.ActualWidth-6 && Canvas.GetTop(light)+light.ActualHeight<=c.ActualHeight-6;
        return Array.TrueForAll(lights,Inside) && Array.TrueForAll(halos,Inside);
    }
#endif
    internal static string PulseLabel(int action,int value)=>
        (action==WheelGesture.TestLeft?"左马达":action==WheelGesture.TestRight?"右马达":"双侧震动")+" · "+value+"%";

    void BuildWing(Grid row,bool left){
        var wing=new Canvas{Width=WingWidth,Height=280,VerticalAlignment=VerticalAlignment.Center,
            HorizontalAlignment=left?HorizontalAlignment.Left:HorizontalAlignment.Right};
        row.Children.Add(wing);
        void Place(FrameworkElement item,double dx,double dy){
            Canvas.SetLeft(item,(WingWidth-item.Width)/2+dx);
            Canvas.SetTop(item,(wing.Height-item.Height)/2+dy);
            wing.Children.Add(item);
        }
        if(left)Place(padBase,0,0);
        for(int i=left?4:0;i<(left?8:4);i++){
            int slot=i;
            int dx=i switch{0 or 6=>-1,2 or 7=>1,_=>0};
            int dy=i switch{3 or 4=>-1,1 or 5=>1,_=>0};
            double x=dx*(left?33:64),y=dy*(left?33:68);
            double size=left?40:44,diameter=left?78:104;
            var halo=halos[i]=new Ellipse{Width=diameter,Height=diameter,IsHitTestVisible=false,Opacity=0};
            Place(halo,x,y);
            // Keep the highlight and scale outside the button template's content clip.
            var face=faces[i]=new Grid{Width=size,Height=size,IsHitTestVisible=false,
                CenterPoint=new((float)size/2,(float)size/2,0)};
            if(left){
                var key=directions[i-4]=new Polygon{
                    Points=new PointCollection{new(4,3),new(36,3),new(36,23),new(20,39),new(4,23)},
                    StrokeThickness=3,StrokeLineJoin=PenLineJoin.Round,
                    RenderTransformOrigin=new(.5,.5),RenderTransform=new RotateTransform{Angle=i switch{4=>0,5=>180,6=>270,_=>90}}};
                face.Children.Add(key);
            }else face.Children.Add(prompts[i]=new Image{Stretch=Stretch.Uniform});
            Place(face,x,y);
            var caption=captions[i]=new TextBlock{Text=SideLabels[i],FontSize=13,TextAlignment=TextAlignment.Center,
                TextTrimming=TextTrimming.CharacterEllipsis,Width=left?56:76,Height=22,IsHitTestVisible=false};
            Place(caption,left?dx*94:x,left?dy*88:y+37);
            var button=actions[i]=new Button();
            ControlMetrics.RoundIcon(button);
            button.Width=left?(dx==0?44:100):68;
            button.Height=left?(dy==0?44:78):68;
            button.CornerRadius=new(ControlMetrics.GroupGap);
            button.UseSystemFocusVisuals=accessibility.HighContrast;
            AutomationProperties.SetName(button,caption.Text);
            if(ProtocolVisual.Motion && !accessibility.HighContrast){
                face.ScaleTransition=new Vector3Transition{Duration=TimeSpan.FromMilliseconds(115)};
                halo.OpacityTransition=new ScalarTransition{Duration=TimeSpan.FromMilliseconds(105)};
            }
            button.RegisterPropertyChangedCallback(Button.IsPressedProperty,(_,_)=>PaintHold(slot));
            button.Click+=(_,_)=>wheelAction(WheelGesture.ActionFor(slot));
            Place(button,left?dx*72:x,left?dy*61:y+11);
        }
    }
    internal void OfferMerge(bool merge){
        captions[1].Text=merge?"加入当前":SideLabels[1];
        AutomationProperties.SetName(actions[1],captions[1].Text);
    }
    internal void Hold(int bits){
        int changed=held^bits;
        held=bits;
        for(int i=0;i<8;i++)if((changed&(1<<i))!=0)PaintHold(i);
    }
    void PaintWings(){
        padBase.Fill=accessibility.HighContrast?null:new SolidColorBrush(ProtocolTheme.CapsuleSurface(dark));
        padBase.Stroke=accessibility.HighContrast?actions[4].Foreground:new SolidColorBrush(ProtocolTheme.CapsuleBorder(dark));
        for(int i=0;i<8;i++){
            if(i<4)prompts[i].Source=KeyVisual.InputPromptIcon(model,i,dark);
            halos[i].Fill=Diffuse(ProtocolTheme.Glow(WingTone(i),dark),dark?(byte)207:(byte)132);
            PaintHold(i);
        }
    }
    static Windows.UI.Color WingTone(int i)=>i switch{
        2=>ProtocolTheme.DS4,3=>ProtocolTheme.XInput,0=>ProtocolTheme.DSE,_=>ProtocolTheme.DS5
    };
    void PaintHold(int i){
        var face=faces[i];
        bool down=(held&(1<<i))!=0 || actions[i].IsPressed;
        bool contrast=accessibility.HighContrast;
        halos[i].Opacity=down && !contrast?1:0;
        face.Scale=down && !contrast && ProtocolVisual.Motion?new(1.10f,1.10f,1):System.Numerics.Vector3.One;
        captions[i].TextDecorations=down && contrast?Windows.UI.Text.TextDecorations.Underline:Windows.UI.Text.TextDecorations.None;
        if(i<4)return;
        var key=directions[i-4];
        var color=down?WingTone(i):dark?ProtocolTheme.Rgb(213,217,226):ProtocolTheme.Rgb(68,75,88);
        key.Fill=key.Stroke=contrast?actions[i].Foreground:new SolidColorBrush(color);
    }
}
