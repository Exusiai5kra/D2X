using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace D2X;

// One presentation layer for the mapping prompts. Diagnostic and accessibility
// labels remain available even when the visible row contains only pictures.
public sealed class KeyLine : Panel
{
    internal string Label {get;private set;}="";
    internal bool Wrap;
    internal double IconSize=20;
    internal double TextSize=13;
    internal double Gap=5;
    internal int Icons {get;private set;}
    OutputMode? mode;
    public KeyLine(){
        VerticalAlignment=VerticalAlignment.Center;
    }
    internal static FrameworkElement Picture(string name,bool xbox,double size){
        var icon=KeyVisual.For(name).Icon(xbox);
        var box=new Viewbox{Width=size,Height=size,Child=icon,Stretch=Stretch.Uniform,VerticalAlignment=VerticalAlignment.Center};
        AutomationProperties.SetName(box,name);
        return box;
    }
    int reuseIndex=-1;
    internal void Key(string name,bool xbox=false){
        if(reuseIndex>=0 && reuseIndex<Children.Count && Children[reuseIndex] is Viewbox box &&
           box.Tag is ValueTuple<string,bool> key && key==(name,xbox)){reuseIndex++;Icons++;return;}
        var picture=Picture(name,xbox,IconSize);
        picture.Tag=(name,xbox);
        Put(picture);
        Icons++;
    }
    void Put(FrameworkElement part){
        if(reuseIndex>=0 && reuseIndex<Children.Count)Children[reuseIndex]=part;
        else Children.Add(part);
        if(reuseIndex>=0)reuseIndex++;
    }
    internal void Caption(string value){
        if(value.Length==0)return;
        if(reuseIndex>=0 && reuseIndex<Children.Count && Children[reuseIndex] is TextBlock label){
            label.Text=value;reuseIndex++;return;
        }
        Put(new TextBlock{Text=value,FontSize=TextSize,VerticalAlignment=VerticalAlignment.Center,
            TextWrapping=Wrap?TextWrapping.Wrap:TextWrapping.NoWrap,TextTrimming=TextTrimming.CharacterEllipsis});
    }
    internal void Link(bool plus=false){
        Children.Add(new FontIcon{Glyph=plus?"\uE710":"\uE72A",FontSize=plus?11:13,Opacity=.72,VerticalAlignment=VerticalAlignment.Center});
    }
    internal void Reset(string label){
        Children.Clear();Icons=0;
        Label=label;
        AutomationProperties.SetName(this,label);
    }
    internal static KeyLine Hint(params object[] parts){
        var line=new KeyLine();
        foreach(var part in parts){
            if(part is int index)line.Key(Profile.Sources[index]);
            else if(part is string text){
                if(text=="+")line.Link(true);
                else line.Caption(text);
            }
        }
        return line;
    }
    internal void Wheel(WheelShortcut shortcut){
        int[] ids=shortcut switch{
            WheelShortcut.PsOptions=>[16,9],WheelShortcut.PsCreate=>[16,8],
            WheelShortcut.TouchOptions=>[17,9],WheelShortcut.ShouldersOptions=>[10,11,9],
            WheelShortcut.MuteHold=>[18],_=>[]
        };
        if(ids.Length==0)Caption("关闭");
        if(shortcut==WheelShortcut.MuteHold)Caption("长按");
        for(int i=0;i<ids.Length;i++){
            if(i!=0)Link(true);
            Key(Profile.Sources[ids[i]]);
        }
    }
    // Only the leading field in a controller event is a prompt. Keyboard
    // output, coordinates, durations and other notes stay literal.
    internal void Events(string value,OutputMode? output=null){
        if(Label==value && mode==output)return;
        mode=output;
        Label=value;
        AutomationProperties.SetName(this,value);
        Icons=0;reuseIndex=0;
        AppendEvents(value,output);
        while(Children.Count>reuseIndex)Children.RemoveAt(Children.Count-1);
        reuseIndex=-1;
    }
    internal void AppendEvents(string value,OutputMode? output=null){
        if(output==OutputMode.Keyboard){Caption(value);return;}
        bool xbox=output==OutputMode.XInput;
        foreach(string item in value.Split(" · ",StringSplitOptions.RemoveEmptyEntries)){
            string? name=null;
            foreach(string key in xbox?Profile.Targets:Profile.Sources)
                if(item.StartsWith(key,StringComparison.Ordinal) && (item.Length==key.Length || item[key.Length]==' ')){
                    name=key;break;
                }
            if(name==null && item.StartsWith("触控板 ",StringComparison.Ordinal))name="触控板";
            if(name==null){Caption(item);continue;}
            string icon=name=="触控板"?"触板按下":name;
            if(output==OutputMode.DS4)icon=icon switch{"创建"=>"Share","选项"=>"Options",_=>icon};
            Key(icon,xbox);
            Caption(item[name.Length..].TrimStart());
        }
    }
    protected override Size MeasureOverride(Size availableSize){
        double width=availableSize.Width;
        double x=0,y=0,max=0,height=0;
        foreach(FrameworkElement child in Children){
            child.Measure(new(width,double.PositiveInfinity));
            var size=child.DesiredSize;
            if(Wrap && x>0 && x+size.Width>width){x=0;y+=height+3;height=0;}
            height=Math.Max(height,size.Height);
            max=Math.Max(max,x+size.Width);
            x+=size.Width+Gap;
        }
        return new(Math.Min(width,max),y+height);
    }
    protected override Size ArrangeOverride(Size finalSize){
        double x=0,y=0,height=0;
        int first=0;
        void FinishLine(int end){
            double pos=0;
            for(int i=first;i<end;i++){
                var child=(FrameworkElement)Children[i];
                child.Arrange(new(pos,y,child.DesiredSize.Width,height));
                pos+=child.DesiredSize.Width+Gap;
            }
            first=end;y+=height+3;height=0;x=0;
        }
        for(int i=0;i<Children.Count;i++){
            var size=((FrameworkElement)Children[i]).DesiredSize;
            if(Wrap && x>0 && x+size.Width>finalSize.Width+.1)FinishLine(i);
            height=Math.Max(height,size.Height);
            x+=size.Width+Gap;
        }
        FinishLine(Children.Count);
        if(!Wrap && (Clip==null || Clip.Rect.Width!=finalSize.Width || Clip.Rect.Height!=finalSize.Height))
            Clip=new RectangleGeometry{Rect=new(0,0,finalSize.Width,finalSize.Height)};
        return finalSize;
    }
}
