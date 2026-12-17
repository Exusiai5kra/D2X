using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ControllerHelper;

public sealed partial class Dashboard
{
    static OutputMode[] OverviewModes=>WheelGesture.Modes;
    internal InputPreview Journal=null!;
    internal AxisPreview? Gauge;
    (Profile?,OutputMode,int,int,int,int) gaugeSettings;
    bool updatingOverview;
    bool fromOverviewTest;
    Status lastOverviewStatus=new();
    void ReturnFromSettings(bool pad){
        Navigate(SchemePage);
        UpdateLayout();
        if(pad)FocusItem(SectionLink(SchemePage));
        else SectionLink(SchemePage).Focus(FocusState.Programmatic);
    }

    static readonly (string id,string name)[] CardTypes=[
        ("device","设备与输出"),("scheme","方案管理"),("shortcuts","快捷入口"),("journal","操作日志"),("axes","死区预览")];
    internal static string[] DefaultCards()=>["device","scheme"];
    internal static string[] ValidCards(string[]? cards){
        var known=(cards??[]).Where(id=>CardTypes.Any(c=>c.id==id)).Distinct().ToArray();
        return known.Length>0?known:DefaultCards();
    }
    internal bool JournalVisible=>LogHost.Visibility==Visibility.Visible;
    string[] visibleCards=[];
    Border Card(string id)=>id switch{
        "device"=>LiveCard,"scheme"=>SchemeCard,"shortcuts"=>ShortcutCard,"journal"=>LogHost,"axes"=>AxisHost,
        _=>throw new ArgumentOutOfRangeException(nameof(id))
    };
    Control FirstCardControl()=>visibleCards.FirstOrDefault()=="device"?OverviewMode:visibleCards.SelectMany(id=>PadControls(Card(id))).FirstOrDefault()??Customize;
    void LayoutCards(string[] cards){
        if(cards.SequenceEqual(visibleCards))return;
        visibleCards=cards;
        foreach(var type in CardTypes)Card(type.id).Visibility=Visibility.Collapsed;
        Overview.RowDefinitions.Clear();
        for(int i=0;i<cards.Length;i++){
            var id=cards[i];
            bool pair=(id is "journal" or "axes") && i+1<cards.Length && (cards[i+1] is "journal" or "axes");
            int row=Overview.RowDefinitions.Count;
            Overview.RowDefinitions.Add(new(){Height=GridLength.Auto});
            void Place(Border card,int column){
                Grid.SetRow(card,row);Grid.SetColumn(card,column);Grid.SetColumnSpan(card,pair?1:2);
                card.Visibility=Visibility.Visible;
            }
            Place(Card(id),0);
            if(pair)Place(Card(cards[++i]),1);
        }
        if(!JournalVisible)Journal.ResetView();
        if(AxisHost.Visibility==Visibility.Collapsed){GaugeHost.Children.Clear();Gauge=null;gaugeSettings=default;}
        if(Tab==OverviewPage)Scroll.ChangeView(null,0,null,true);
    }
    internal void SetCards(string[] cards){
        app.Look.Cards=ValidCards(cards);
        app.ApplyAppearance();
        app.Tick();
        if(Tab==OverviewPage)Rise(Overview);
    }
    internal readonly StackPanel CardMenu=new(){Width=284,Spacing=4};
    internal readonly Button ResetCards=new(){Content="恢复默认布局",HorizontalAlignment=HorizontalAlignment.Stretch};
    void ConnectCards(){
        var flyout=new Flyout{ShouldConstrainToRootBounds=true,Content=CardMenu,Placement=Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight};
        Customize.Flyout=flyout;
        flyout.Opening+=(_,_)=>BuildCardMenu();
        flyout.Closed+=(_,_)=>{if(UsingPad && Tab==OverviewPage)FocusItem(Customize);};
        ResetCards.Click+=(_,_)=>{SetCards(DefaultCards());BuildCardMenu();ResetCards.Focus(FocusState.Programmatic);};
        LayoutCards(app.Look.Cards);
        void Go(int page){Navigate(page);if(UsingPad){UpdateLayout();FocusHome();}}
        GoMapping.Click+=(_,_)=>Go(0);
        GoSticks.Click+=(_,_)=>Go(1);
        GoTest.Click+=(_,_)=>Go(8);
    }
    void BuildCardMenu(string focusId="",int action=0){
        CardMenu.Children.Clear();
        var list=visibleCards.ToList();
        Button? next=null;
        foreach(var id in list.Concat(CardTypes.Select(c=>c.id).Except(list))){
            int index=list.IndexOf(id);
            bool shown=index>=0;
            string name=CardTypes.First(c=>c.id==id).name;
            var row=new Grid{ColumnSpacing=4};
            row.ColumnDefinitions.Add(new());
            row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            void Command(int column,string glyph,string label,bool enabled,Action click){
                var icon=new FontIcon{Glyph=glyph,FontSize=14};
                var b=new Button{Style=(Style)Application.Current.Resources["SubtleButtonStyle"],Content=icon,
                    IsEnabled=enabled,Height=36,MinWidth=32,Padding=new(8,0,8,0)};
                if(column==0){
                    b.Content=null;
                    var line=new StackPanel{Orientation=Orientation.Horizontal,Spacing=12};
                    line.Children.Add(icon);line.Children.Add(new TextBlock{Text=name,VerticalAlignment=VerticalAlignment.Center});
                    b.Content=line;b.HorizontalAlignment=HorizontalAlignment.Stretch;b.HorizontalContentAlignment=HorizontalAlignment.Left;
                }
                Describe(b,label+name);
                b.Click+=(_,_)=>{click();SetCards(list.ToArray());BuildCardMenu(id,column);};
                Grid.SetColumn(b,column);row.Children.Add(b);
                if(id==focusId && enabled && (column==action || next==null))next=b;
            }
            Command(0,shown?"\uE73E":"\uE710",shown?"隐藏":"添加",!shown || list.Count>1,()=>{
                if(shown)list.Remove(id);else list.Add(id);
            });
            if(shown){
                void Swap(int other)=>(list[index],list[other])=(list[other],list[index]);
                Command(1,"\uE74A","上移",index>0,()=>Swap(index-1));
                Command(2,"\uE74B","下移",index<list.Count-1,()=>Swap(index+1));
            }
            CardMenu.Children.Add(row);
        }
        CardMenu.Children.Add(ResetCards);
        InterfaceFont.Apply(CardMenu,FontFamily);
        if(focusId!=""){
            CardMenu.UpdateLayout();
            (next??ResetCards).Focus(FocusState.Programmatic);
        }
    }
    void ConnectOverview(){
        BuildProtocolStrip();
        OverviewAuto.Toggled+=(_,_)=>{
            if(!updatingOverview && Tab==OverviewPage)Auto.IsOn=OverviewAuto.IsOn;
        };
        SmoothSwitches(SchemeCard);
        Journal=new InputPreview(app.Events,true);
        LogHost.Child=Journal;
        Journal.PopOut.Click+=(_,_)=>app.ShowPreview();
        TestShortcut.Click+=(_,_)=>{
            if(app.Paused)return;
            Navigate(1);
            UpdateLayout();
            fromOverviewTest=true;
            SetAxisTest(true);
        };
        ConnectCards();
        void Fit(){
            bool compactHeight=Root.ActualHeight<670;
            Overview.RowSpacing=compactHeight?10:14;
            LiveCard.Padding=compactHeight?new(14,10,14,10):new(20,18,20,18);
            bool narrow=Overview.ActualWidth<700;
            DeviceLine.ColumnSpacing=narrow?8:16;
            DeviceIdentity.Width=narrow?180:224;
            OutputChoice.Spacing=compactHeight?8:14;
            InputModel.FontSize=OutputModel.FontSize=narrow?18:21;
            LogHost.Height=AxisHost.Height=compactHeight?300:340;
        }
        Scroll.SizeChanged+=(_,_)=>Fit();
        LiveCard.SizeChanged+=(_,_)=>Fit();
        Overview.SizeChanged+=(_,_)=>Fit();
    }
    void SyncOverview(){
        updatingOverview=true;
        try{
            Heading();
            SyncProtocolStrip();
            RefreshQuickBind(force:true);
            EditModeCaption.Text="切换输出";
            OverviewPause.Content=app.Paused?"恢复":"暂停";
            OverviewAuto.IsOn=app.AutomaticProfiles;
            TestShortcut.IsEnabled=!app.Paused;
        }finally{updatingOverview=false;}
    }
    void RenderOverview(Status s,string current,string profile){
        var live=app.active??app.Config.Profiles[0];
        var settings=(live,live.Mode,live.Left,live.Right,live.Curve,live.Trigger);
        if(AxisHost.Visibility==Visibility.Visible && gaugeSettings!=settings){
            gaugeSettings=settings;
            GaugeHost.Children.Clear();
            Gauge=new AxisPreview(live,compact:true);
            GaugeHost.Children.Add(Gauge);
        }
        Gauge?.Render(s,app.Paused);
        if(JournalVisible)Journal.Drain();
        bool input=!app.Paused && (s.Raw!=null || s.PanelInput || s.DirectAxes!=null);
        InputModel.Text=app.Paused?"已暂停":input?(s.Model==""?"已连接":s.Model):"等待手柄";
        InputDetails.Text=app.Paused?"恢复后读取手柄":!input?"通过 USB 或蓝牙连接":
            s.Raw is Frame f?(f.BT?"蓝牙":"USB")+(s.Rate>0?"  ·  "+s.Rate+" Hz":"")+
                (f.Battery>=0?"  ·  "+(f.Charging?"充电中 ":"")+f.Battery+"%":""):"直连模式";
        OutputSymbol.Glyph=TargetIcon.Glyph;
        var liveTone=app.Paused || !input || !OutputReady && !s.Released?ProtocolTheme.MutedGray:
            ProtocolVisual.Tone(s.Released?OutputMode.Direct:s.Mode,s.Model);
        if(access.HighContrast)LiveDot.Fill=OutputModel.Foreground;
        else if(LiveDot.Fill is not SolidColorBrush ink || ink.Color!=liveTone)LiveDot.Fill=new SolidColorBrush(liveTone);
        if(!ReferenceEquals(displayedLive,live) || previousSelection!=live.Mode || ProfileTitle.Text!=live.Title){
            displayedLive=live;
            Heading();
            SyncProtocolStrip();
        }
        RefreshQuickBind();
        OutputModel.Text=app.Paused?"已暂停":!input?"无输出":s.Released?"直连":
            OutputReady?OutputName(s.Mode):s.Mode==OutputMode.Keyboard?"键盘":"未就绪";
        OutputDetails.Text=app.Paused?"转换已暂停":!input?"等待连接":s.Released?"游戏直接读取手柄":
            current.Contains(" · ")?current[(current.IndexOf(" · ",StringComparison.Ordinal)+3)..]:current;
    }
    Profile? displayedLive;
}
