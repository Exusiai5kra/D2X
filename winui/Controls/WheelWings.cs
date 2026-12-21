using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace D2X;

internal sealed partial class OutputWheel
{
    const double WingSpan=720, Arm=62, Face=ControlMetrics.CommandHeight;
    static readonly string[] SideLabels=["小面板","快捷添加","取消","主面板","+10%","−10%","左震动","右震动"];
    readonly Button[] actions=new Button[8];
    readonly Image[] prompts=new Image[8];
    readonly Ellipse[] halos=new Ellipse[8];
    readonly Border[] faces=new Border[8];
    readonly TextBlock[] captions=new TextBlock[8];
    int held;
    internal Button Side(int index)=>actions[index];
    internal int Held=>held;
#if D2X_CHECKS
    internal bool PromptReady(int i,bool night)=>actions[i].IsLoaded && captions[i].ActualWidth>0 &&
        !captions[i].IsTextTrimmed && prompts[i].Source is Microsoft.UI.Xaml.Media.Imaging.BitmapImage bitmap &&
        bitmap.PixelHeight>0 && bitmap.UriSource.LocalPath.EndsWith("ps"+i+(night?"":"-light")+".png");
    internal bool Highlighted(int i)=>accessibility.HighContrast?faces[i].BorderThickness.Top==3:
        halos[i].Opacity>.9 && (!ProtocolVisual.Motion || faces[i].Scale.X>1.05f);
#endif
    internal static string PulseLabel(int action,int value)=>
        (action==WheelGesture.TestLeft?"左马达":action==WheelGesture.TestRight?"右马达":"双侧震动")+" · "+value+"%";

    void BuildWing(Grid row,bool left){
        const double width=200;
        var wing=new Canvas{Width=width,Height=240,VerticalAlignment=VerticalAlignment.Center,
            HorizontalAlignment=left?HorizontalAlignment.Left:HorizontalAlignment.Right};
        row.Children.Add(wing);
        for(int i=left?4:0;i<(left?8:4);i++){
            int slot=i;
            double x=width/2+(i switch{0 or 6=>-Arm,2 or 7=>Arm,_=>0});
            double y=wing.Height/2+(i switch{3 or 4=>-Arm-ControlMetrics.Gap,1 or 5=>Arm+ControlMetrics.Gap,_=>0});
            var halo=halos[i]=new Ellipse{Width=94,Height=94,IsHitTestVisible=false,Opacity=0};
            Canvas.SetLeft(halo,x-halo.Width/2);Canvas.SetTop(halo,y-halo.Height/2);
            wing.Children.Add(halo);
            var icon=prompts[i]=new Image{Width=22,Height=22,Stretch=Stretch.Uniform,IsHitTestVisible=false};
            var face=faces[i]=new Border{Width=Face,Height=Face,CornerRadius=new(ControlMetrics.Radius),
                BorderThickness=new(1),Child=icon,CenterPoint=new((float)Face/2,(float)Face/2,0)};
            var caption=captions[i]=new TextBlock{Text=SideLabels[i],FontSize=13,TextAlignment=TextAlignment.Center,
                TextTrimming=TextTrimming.CharacterEllipsis,HorizontalAlignment=HorizontalAlignment.Stretch};
            var content=new StackPanel{Spacing=ControlMetrics.Tight,Children={face,caption},Width=76,IsHitTestVisible=false};
            var button=actions[i]=new Button{Content=content};
            ControlMetrics.RoundIcon(button);
            button.Width=76;button.Height=68;button.CornerRadius=new(ControlMetrics.GroupGap);
            button.VerticalContentAlignment=VerticalAlignment.Top;
            button.UseSystemFocusVisuals=accessibility.HighContrast;
            AutomationProperties.SetName(button,caption.Text);
            if(ProtocolVisual.Motion && !accessibility.HighContrast){
                face.ScaleTransition=new Vector3Transition{Duration=TimeSpan.FromMilliseconds(115)};
                halo.OpacityTransition=new ScalarTransition{Duration=TimeSpan.FromMilliseconds(105)};
            }
            button.RegisterPropertyChangedCallback(Button.IsPressedProperty,(_,_)=>PaintHold(slot));
            button.Click+=(_,_)=>wheelAction(WheelGesture.ActionFor(slot));
            Canvas.SetLeft(button,x-button.Width/2);Canvas.SetTop(button,y-Face/2);
            wing.Children.Add(button);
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
        for(int i=0;i<8;i++){
            prompts[i].Source=KeyVisual.InputPromptIcon(model,i,dark);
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
        face.BorderThickness=new(down?contrast?3:2:1);
        if(contrast){
            face.ClearValue(Border.BackgroundProperty);
            face.BorderBrush=actions[i].Foreground;
            return;
        }
        var tone=WingTone(i);
        var surface=ProtocolTheme.CapsuleSurface(dark);
        face.Background=new SolidColorBrush(down?ProtocolTheme.Mix(surface,tone,dark?.32:.16):surface);
        face.BorderBrush=new SolidColorBrush(down?tone:ProtocolTheme.CapsuleBorder(dark));
    }
}
