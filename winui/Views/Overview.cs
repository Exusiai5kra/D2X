using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace D2X;

public sealed partial class Dashboard
{
    // Keep radial stick sectors independent of the scroll order.
    internal static readonly OutputMode[] OverviewModes=ProtocolColors.OverviewModes;
    internal static readonly OutputMode[] OrbScrollModes=ProtocolColors.OrbScrollModes;

    Status lastOverviewStatus=new();
    void ReturnFromSettings(bool pad){
        int origin=SelectedTool;
        if(pad && !preferences)padTools=true;
        Navigate(preferences?SchemePage:OverviewPage);
        UpdateLayout();
        if(pad && Tab==OverviewPage && !padTools)StandbyTools();
        else if(pad)FocusItem(SectionLink(origin));
        else if(ToolsExpanded)SectionLink(origin).Focus(FocusState.Programmatic);
        else ToolStandby.Focus(FocusState.Programmatic);
    }

    Control FirstCardControl()=>ManageDevice;
    void ConnectOverview(){
        BuildHomeActions();
        InitLineCommands();
        ConnectHomeLevels();
        Sky.AddHandler(UIElement.PointerPressedEvent,new Microsoft.UI.Xaml.Input.PointerEventHandler((_,e)=>{
            if(e.Handled || !e.GetCurrentPoint(Sky).Properties.IsMiddleButtonPressed || grabbed!=null || app.Busy)return;
            e.Handled=true;
            TidyBranches();
        }),true);
        Sky.Loaded+=(_,_)=>UpdateRadar(Tab==OverviewPage);
        Sky.SizeChanged+=(_,_)=>{UpdateRadar(Tab==OverviewPage);SyncLinks();};
        ActualThemeChanged+=(_,_)=>SyncLinks();
        Unloaded+=(_,_)=>UpdateRadar(false);
        void Fit(){
            bool compactHeight=Root.ActualHeight<670;
            Overview.RowSpacing=0;
            LiveCard.Padding=compactHeight?new(14,6,14,6):new(20,10,20,8);
            double inset=HomeScroll.Margin.Left+LiveCard.Padding.Left;
            DockPill.Margin=new(inset,0,0,0);
            Quick.Margin=new(0,0,inset,14);
            bool narrow=Overview.ActualWidth<700;
            DeviceLine.Spacing=compactHeight?10:14;
            double below=IdentityBand.ActualHeight+DeviceLine.Spacing;
            double room=HomeScroll.ActualHeight-LiveCard.Padding.Top-LiveCard.Padding.Bottom-below-1;
            Sky.Height=Math.Max(compactHeight?180:192,Math.Floor(room));
            OrbBox.Height=Math.Min(narrow?174:232,Sky.Height*.81);
            InputModel.FontSize=OutputModel.FontSize=narrow?16:21;
            InputDetails.FontSize=OutputDetails.FontSize=narrow?12:13;
            SyncLinks();
        }

        IdentityBand.SizeChanged+=(_,_)=>Fit();
        Columns.SizeChanged+=(_,_)=>Fit();
        HomeScroll.SizeChanged+=(_,_)=>Fit();
        LiveCard.SizeChanged+=(_,_)=>Fit();
        Overview.SizeChanged+=(_,_)=>Fit();
    }
    void SyncOverview(){
        Heading();

    }
    (bool Paused,bool Input,string Model,bool? Bluetooth,int? Battery,bool? Charging,int Rate,int Boost)? inputSummary;
    (bool Paused,bool Input,bool Released,bool Ready,OutputMode Mode,string Current)? outputSummary;
    void RenderOverview(Status s,string current,string profile){
        var live=app.active??app.Config.Profiles[0];

        bool input=!app.Paused && (s.Raw!=null || s.PanelInput || s.DirectAxes!=null);
        int boostHz=app.ClockState.PollingTarget(s);
        var summary=(app.Paused,input,s.Model,s.Raw?.BT,s.Raw?.Battery,s.Raw?.Charging,s.Rate,boostHz);
        if(summary!=inputSummary){
            inputSummary=summary;
            InputModel.Text=app.Paused?"已暂停":input?(s.Model==""?"已连接":s.Model):"等待手柄";
            InputDetails.Text=app.Paused?"恢复后读取手柄":!input?"通过 USB 或蓝牙连接":
                s.Raw is Frame f?(f.BT?"蓝牙":"USB")+(s.Rate>0?" · "+s.Rate+" Hz":"")+
                    (boostHz>0?" · Boost "+boostHz+" Hz":"")+
                    (f.Battery>=0?" · "+(f.Charging?"充电中 ":"")+f.Battery+"%":""):"直连模式";
        }
        PaintLive(s,app.Dark);
        if(!ReferenceEquals(displayedLive,live) || previousSelection!=live.Mode || displayedTitle!=live.Title || displayedModel!=s.Model){
            displayedLive=live;displayedTitle=live.Title;displayedModel=s.Model;
            previousSelection=live.Mode;
            SyncLinks();
        }
        var output=(app.Paused,input,s.Released,OutputReady,s.Mode,current);
        if(outputSummary==output)return;
        outputSummary=output;
        OutputSymbol.Glyph=OutputGlyph(s);
        int split=current.IndexOf(" · ",StringComparison.Ordinal);
        PresentOutput(OutputModel,PriorOutput,app.Paused?"已暂停":s.Released?"直连":!input?"无输出":
            OutputReady?OutputName(s.Mode):s.Mode==OutputMode.Keyboard?"键盘":"未就绪",s.Released?OutputMode.Direct:s.Mode);
        OutputDetails.Text=app.Paused?"转换已暂停":s.Released?"游戏直接读取手柄":!input?"等待连接":
            split<0?current:current[(split+3)..];
    }
    void PaintLive(Status s,bool dark){
        bool input=s.Raw!=null || s.PanelInput || s.DirectAxes!=null;
        var tone=app.Paused || !s.Released && (!input || !OutputReady)?ProtocolTheme.MutedGray:
            ProtocolVisual.Tone(s.Released?OutputMode.Direct:s.Mode,s.Model);
        var liveTone=ProtocolTheme.Symbol(tone,dark);
        if(access.HighContrast)LiveDot.Fill=OutputModel.Foreground;
        else if(LiveDot.Fill!=liveInk || liveInk.Color!=liveTone){liveInk.Color=liveTone;LiveDot.Fill=liveInk;}
    }
    internal Windows.UI.Color? LiveColor=>(LiveDot.Fill as SolidColorBrush)?.Color;
    internal Windows.UI.Color? ShieldColor=>(ShieldIcon.Foreground as SolidColorBrush)?.Color;
    readonly SolidColorBrush liveInk=new();
    string? displayedTitle,displayedModel;
    Profile? displayedLive;
    OutputMode? previousSelection;
}
