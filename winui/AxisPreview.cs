using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace ControllerHelper;

public sealed partial class Dashboard
{
    internal AxisPreview? AxisView;
    internal bool TestingAxes {get;private set;}
    internal Button? AxisTest;
    TextBlock? testLabel;
    KeyLine? testHint;
    FontIcon? testIcon;
    void AddPreview(Profile p){
        AxisView=new AxisPreview(p);
        testIcon=new FontIcon{Glyph="\uE9D9",FontSize=15};
        testLabel=new TextBlock{Text="测试死区",VerticalAlignment=VerticalAlignment.Center};
        AxisTest=new Button{Content=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,Children={testIcon,testLabel}}};
        testHint=KeyLine.Hint("手柄导航已暂停",2,"或 Esc 返回");
        testHint.Wrap=true;testHint.Visibility=Visibility.Collapsed;
        Describe(AxisTest,"测试死区，按圆圈键或 Esc 返回");
        AxisTest.Click+=(_,_)=>SetAxisTest(!TestingAxes);
        var row=new Grid{ColumnSpacing=14};
        row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});row.ColumnDefinitions.Add(new());
        Grid.SetColumn(testHint,1);
        row.Children.Add(AxisTest);row.Children.Add(testHint);
        Page.Children.Add(new Border{Style=(Style)Resources["Card"],Child=new StackPanel{Spacing=10,Children={row,AxisView}}});
    }
    internal void SetAxisTest(bool enabled,bool focus=true){
        if(TestingAxes==enabled || AxisTest==null || AxisView==null || enabled && app.Paused)return;
        adjusting=null;
        TestingAxes=enabled;
        if(!enabled && fromOverviewTest){
            fromOverviewTest=false;
            if(focus){
                Navigate(OverviewPage);
                UpdateLayout();
                if(TestShortcut.IsEnabled)FocusItem(TestShortcut);else FocusHome();
                return;
            }
        }
        testIcon!.Glyph=enabled?"\uE72B":"\uE9D9";
        testLabel!.Text=enabled?"返回":"测试死区";
        testHint!.Visibility=enabled?Visibility.Visible:Visibility.Collapsed;
        AxisTest.Style=(Style)Application.Current.Resources[enabled?"AccentButtonStyle":"DefaultButtonStyle"];
        Describe(AxisTest,enabled?"返回":"测试死区，按圆圈键或 Esc 返回");
        if(enabled)Scroll.ChangeView(null,0,null,true);
        if(focus && AxisTest.IsLoaded)FocusItem(AxisTest);
        Rise(testHint);
        app.UpdatePadRouting();
    }
}

// Display the profile's transfer function before button mapping and axis swaps.
// Only the live markers move when a report arrives. Rebuild curves on edits.
internal sealed class AxisPreview : StackPanel
{
    readonly Profile profile;
    readonly Brush ink;
    readonly Brush[] colors;
    readonly Ellipse[] zones=new Ellipse[2],raw=new Ellipse[2],mapped=new Ellipse[2],markers=new Ellipse[2];
    readonly Polyline[] curves=new Polyline[2];
    readonly TextBlock[] values=new TextBlock[2],travel=new TextBlock[2];
    readonly Grid[] tracks=new Grid[2];
    readonly Border[] bars=new Border[2],limits=new Border[2],ticks=new Border[2];
    readonly TextBlock legend=new(){FontSize=12,Opacity=.82,TextWrapping=TextWrapping.Wrap};
    AxisSample? current;
    int triggerBits;
    readonly bool direct;
    internal string StickReadout(int side)=>values[side].Text;
    internal bool MappedVisible=>!keyboard && mapped[0].Visibility==Visibility.Visible;
    readonly bool keyboard;
    internal bool Live=>current!=null;
    internal string TriggerReadout(int side)=>travel[side].Text;
    static void At(UIElement element,double x,double y){Canvas.SetLeft(element,x);Canvas.SetTop(element,y);}
    static TextBlock Label(string text)=>new(){Text=text,FontSize=12,HorizontalAlignment=HorizontalAlignment.Center};
    static Line Rule(Canvas c,Brush ink,double x,double y,double a,double b,double opacity=.2){
        var rule=new Line{X1=x,Y1=y,X2=a,Y2=b,Stroke=ink,StrokeThickness=1,Opacity=opacity};
        c.Children.Add(rule);
        return rule;
    }
    static Ellipse Circle(Canvas c,Brush color,double diameter,bool solid,double opacity=1){
        var dot=new Ellipse{Width=diameter,Height=diameter,Opacity=opacity,Stroke=color,
            StrokeThickness=solid?1:1.6,Fill=solid?color:null};
        c.Children.Add(dot);
        return dot;
    }
    internal AxisPreview(Profile p,bool compact=false){
        profile=p;keyboard=p.Mode==OutputMode.Keyboard;direct=p.Mode==OutputMode.Direct;Spacing=6;
        ink=new SolidColorBrush();
        colors=[new SolidColorBrush(),new SolidColorBrush()];
        void Theme(){
            bool dark=ActualTheme==ElementTheme.Dark;
            ((SolidColorBrush)ink).Color=dark?Microsoft.UI.Colors.White:Microsoft.UI.Colors.Black;
            ((SolidColorBrush)colors[0]).Color=dark?Windows.UI.Color.FromArgb(255,99,207,255):Windows.UI.Color.FromArgb(255,0,102,175);
            ((SolidColorBrush)colors[1]).Color=dark?Windows.UI.Color.FromArgb(255,255,187,110):Windows.UI.Color.FromArgb(255,163,74,0);
        }
        ActualThemeChanged+=(_,_)=>Theme();Theme();
        if(!keyboard){
            var charts=new Grid{ColumnSpacing=6};
            charts.ColumnDefinitions.Add(new());charts.ColumnDefinitions.Add(new());
            charts.ColumnDefinitions.Add(new(){Width=new(1.35,GridUnitType.Star)});
            charts.RowDefinitions.Add(new(){Height=GridLength.Auto});
            charts.RowDefinitions.Add(new(){Height=GridLength.Auto});
            Children.Add(charts);
            var graph=new Canvas{Width=154,Height=106,HorizontalAlignment=HorizontalAlignment.Center};
            for(int j=0;j<=4;j++){
                Rule(graph,ink,7+j*35,5,7+j*35,101,j==0?.45:.13);
                Rule(graph,ink,7,101-j*24,147,101-j*24,j==0?.45:.13);
            }
            Rule(graph,ink,7,101,147,5,.4).StrokeDashArray=new(){3,3};
            var response=new StackPanel{Spacing=3,Opacity=direct?.55:1,Children={Label("响应曲线"),graph,Label(direct?"未启用":"输入 / 输出")}};
            Grid.SetColumn(response,2);charts.Children.Add(response);
            charts.SizeChanged+=(_,e)=>{
                bool narrow=e.NewSize.Width<405;
                charts.ColumnDefinitions[2].Width=narrow?new(0):new(1.35,GridUnitType.Star);
                if(compact){
                    response.Visibility=narrow?Visibility.Collapsed:Visibility.Visible;
                    return;
                }
                Grid.SetColumn(response,narrow?0:2);Grid.SetColumnSpan(response,narrow?2:1);
                Grid.SetRow(response,narrow?1:0);
                charts.RowSpacing=narrow?10:0;
            };
            for(int i=0;i<2;i++){
                var pad=new Canvas{Width=106,Height=106,HorizontalAlignment=HorizontalAlignment.Center};
                At(Circle(pad,ink,96,false,.35),5,5);
                Rule(pad,ink,5,53,101,53);Rule(pad,ink,53,5,53,101);
                zones[i]=Circle(pad,direct?ink:colors[i],0,true,direct?.1:.25);
                mapped[i]=Circle(pad,colors[i],7,true);
                raw[i]=Circle(pad,direct?colors[i]:ink,12,direct,.95);
                var name=Label(i==0?"左摇杆":"右摇杆");name.Foreground=colors[i];
                values[i]=Label("");
                var stack=new StackPanel{Spacing=3,Children={name,pad,values[i]}};
                Grid.SetColumn(stack,i);charts.Children.Add(stack);
                curves[i]=new Polyline{Stroke=direct?ink:colors[i],StrokeThickness=2.3,StrokeLineJoin=PenLineJoin.Round};
                if(i==1)curves[i].StrokeDashArray=new(){3,3};
                graph.Children.Add(curves[i]);
            }
            for(int i=0;i<2;i++)markers[i]=Circle(graph,colors[i],i==0?10:6,true);
        }
        for(int i=0;i<2;i++){
            var strip=new Grid{ColumnSpacing=10};
            strip.ColumnDefinitions.Add(new(){Width=new(24)});
            strip.ColumnDefinitions.Add(new());strip.ColumnDefinitions.Add(new(){Width=new(106)});
            var name=KeyLine.Picture(Profile.Sources[14+i],false,21);
            var track=tracks[i]=new Grid{Height=14,VerticalAlignment=VerticalAlignment.Center};
            track.Children.Add(new Border{Height=6,CornerRadius=new(3),Background=ink,Opacity=.12});
            Border Bar(Brush color,double h,double opacity){
                var b=new Border{Height=h,Background=color,CornerRadius=new(2),Opacity=opacity,HorizontalAlignment=HorizontalAlignment.Left};
                track.Children.Add(b);return b;
            }
            bars[i]=Bar(colors[i],6,.95);
            limits[i]=Bar(direct?ink:colors[i],12,direct?.1:.28);
            ticks[i]=Bar(ink,14,.9);ticks[i].Width=2;
            travel[i]=Label("");travel[i].HorizontalAlignment=HorizontalAlignment.Right;
            Grid.SetColumn(track,1);Grid.SetColumn(travel[i],2);
            strip.Children.Add(name);strip.Children.Add(track);strip.Children.Add(travel[i]);
            Children.Add(strip);
            int side=i;
            track.SizeChanged+=(_,_)=>DrawTrigger(side,track.ActualWidth);
        }
        Children.Add(legend);
        Refresh();
    }
    internal void Refresh(){
        if(!keyboard)for(int i=0;i<2;i++){
            int dead=i==0?profile.Left:profile.Right;
            double r=48*dead*.01;
            zones[i].Width=zones[i].Height=r*2;At(zones[i],53-r,53-r);
            var points=new PointCollection();
            for(int j=0;j<=100;j++)points.Add(new(7+j*1.4,101-96*Mapper.Response(j*.01,dead,profile.Curve)));
            curves[i].Points=points;
        }
        Draw();
    }
    internal void Render(Status state,bool paused){
        AxisSample? sample=paused?null:state.Released?(direct?state.DirectAxes:null):
            state.Raw is Frame report?AxisSample.From(report):null;
        int bits=keyboard && !paused && !state.Released?(state.Raw?.Bits??0)&(3<<14):0;
        if(current==sample && triggerBits==bits)return;
        triggerBits=bits;
        current=sample;
        Draw();
    }
    void DrawTrigger(int i,double width){
        var f=current.GetValueOrDefault();
        byte v=i==0?f.LT:f.RT;
        limits[i].Width=width*profile.Trigger/100;
        int result=direct?v:keyboard?((triggerBits&(1<<(14+i)))!=0 && KeyboardOutput.PastThreshold(v,profile.Trigger)?255:0):Mapper.TriggerValue(v,profile.Trigger);
        bars[i].Width=width*result/255;
        ticks[i].Margin=new(Math.Max(0,width-2)*v/255,0,0,0);
        ticks[i].Visibility=current==null || direct?Visibility.Collapsed:Visibility.Visible;
        travel[i].Text=direct?(current==null?"—":$"{v/255d:P0}"):current==null?$"死区 {profile.Trigger}%":$"{v/255d:P0} → "+(keyboard?(result>0?"触发":"松开"):$"{result/255d:P0}");
    }
    void Draw(){
        var f=current.GetValueOrDefault();
        legend.Text=direct?(current==null?"暂无输入":"直连，仅显示手柄输入"):current==null?"暂无输入":keyboard?"竖线为行程，色块为死区":"空心点和竖线为输入，实心点和彩条为输出";
        for(int i=0;i<2;i++){
            DrawTrigger(i,tracks[i].ActualWidth);
            if(keyboard)continue;
            int dead=i==0?profile.Left:profile.Right;
            raw[i].Visibility=current==null?Visibility.Collapsed:Visibility.Visible;
            mapped[i].Visibility=markers[i].Visibility=current==null || direct?Visibility.Collapsed:Visibility.Visible;
            if(current==null){values[i].Text=direct?"—":$"死区 {dead}%";continue;}
            byte x=i==0?f.LX:f.RX,y=i==0?f.LY:f.RY;
            var input=Mapper.Stick(x,y,0,100);
            double a=Math.Sqrt(input.x*input.x+input.y*input.y);
            At(raw[i],47+48*input.x,47-48*input.y);
            if(direct){values[i].Text=$"{a:P0}";continue;}
            var output=Mapper.Stick(x,y,dead,profile.Curve);
            double b=Math.Sqrt(output.x*output.x+output.y*output.y);
            At(mapped[i],49.5+48*output.x,49.5-48*output.y);
            At(markers[i],7+140*a-markers[i].Width/2,101-96*b-markers[i].Width/2);
            values[i].Text=$"{a:P0} → {b:P0}";
        }
    }
}
