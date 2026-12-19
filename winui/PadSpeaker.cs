using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NAudio.CoreAudioApi;

namespace D2X;

// DualSense USB quad: front L/R are audio, rear L/R carry the two actuators.
// Never use endpoint mute or master volume, including as a stereo fallback.
internal static class PadSpeaker
{
    internal readonly record struct State(string? Id,int Level,string Note);
    internal static bool Supported(int count,uint mask,int controls)=>
        count==4 && controls==4 && mask is 0x33 or 0x603;

    internal static int FrontPair(Func<int,float> read,Action<int,float> write,int? request){
        float left=read(0),right=read(1);
        if(request is int n){
            float rearL=read(2),rearR=read(3);
            float value=Math.Clamp(n,0,100)/100f;
            try{
                write(0,value);write(1,value);
                if(Math.Abs(read(2)-rearL)>.001 || Math.Abs(read(3)-rearR)>.001 ||
                   Math.Abs(read(0)-value)>.015 || Math.Abs(read(1)-value)>.015)
                    throw new InvalidOperationException("设备不支持独立调节前置声道");
            }catch{
                try{write(0,left);}finally{write(1,right);}
                throw;
            }
            left=read(0);right=read(1);
        }
        return (int)Math.Round(Math.Max(left,right)*100);
    }
    internal static State Access(string? expected,int? request){
        var (device,error)=QuadHaptics.FindUniqueRenderEndpoint();
        using var endpoint=device;
        if(endpoint==null)return new(null,0,error??"未连接手柄扬声器。");
        string id=endpoint.ID;
        if(request!=null && expected!=id)return new(null,0,"手柄已变化，请重新调节。");
        using var client=endpoint.AudioClient;
        var format=client.MixFormat;
        var volume=endpoint.AudioEndpointVolume;
        var channels=volume.Channels;
        if(!Supported(format.Channels,QuadHaptics.ReadChannelMask(format),channels.Count))
            return new(null,0,"无法确认独立的四声道布局，已停用扬声器控制以保护触觉反馈。");
        int level=FrontPair(i=>channels[i].VolumeLevelScalar,(i,v)=>channels[i].VolumeLevelScalar=v,request);
        return new(id,level,volume.Mute?"Windows 已静音手柄音频，未更改系统静音设置。":"仅调节前置声道，保留左右触觉反馈。");
    }
}

public sealed partial class Dashboard
{
    internal readonly ToggleSwitch SpeakerSwitch=new(){OffContent="",OnContent="",Width=40,MinWidth=0,
        HorizontalAlignment=HorizontalAlignment.Right,IsEnabled=false};
    internal readonly PageSlider SpeakerLevel=new(){Maximum=100,Minimum=1,StepFrequency=1,MinWidth=40,IsEnabled=false};
    readonly TextBlock speakerValue=new(){Width=48,TextAlignment=TextAlignment.Right,VerticalAlignment=VerticalAlignment.Center};
    readonly TextBlock speakerNote=new(){FontSize=13,Opacity=.72,TextWrapping=TextWrapping.Wrap};
    StackPanel? speakerPanel;
    string? speakerId;
    int rememberedSpeaker=50;
    bool speakerSync,speakerBusy;
    int? requestedSpeaker;
    void AddSpeakerControls(){
        if(speakerPanel==null){
            speakerPanel=new StackPanel{Spacing=8,Margin=new(0,4,0,0)};
            var toggle=Row(speakerPanel,"手柄扬声器",96,SpeakerSwitch);
            var labelStyle=(Style)Resources["Minor"];
            ((TextBlock)toggle.Children[0]).Style=labelStyle;
            speakerValue.Style=labelStyle;
            var row=Row(speakerPanel,"扬声器音量",96,SpeakerLevel);
            ((TextBlock)row.Children[0]).Style=labelStyle;
            row.ColumnSpacing=10;
            row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            Grid.SetColumn(speakerValue,2);row.Children.Add(speakerValue);
            speakerPanel.Children.Add(speakerNote);
            SpeakerSwitch.Toggled+=(_,_)=>{
                if(speakerSync || speakerId==null)return;
                SpeakerLevel.IsEnabled=SpeakerSwitch.IsOn;
                requestedSpeaker=SpeakerSwitch.IsOn?rememberedSpeaker:0;
                _=UpdateSpeaker();
            };
            SpeakerLevel.ValueChanged+=(_,e)=>{
                if(speakerSync || speakerId==null || !SpeakerSwitch.IsOn)return;
                rememberedSpeaker=(int)Math.Round(e.NewValue);
                speakerValue.Text=rememberedSpeaker+"%";
                requestedSpeaker=rememberedSpeaker;
                _=UpdateSpeaker();
            };
        }
        Page.Children.Add(speakerPanel);
        _=UpdateSpeaker();
    }
    void PresentSpeaker(PadSpeaker.State state){
        speakerSync=true;
        try{
            if(state.Id!=null && speakerId!=state.Id)rememberedSpeaker=50;
            speakerId=state.Id;
            bool connected=speakerId!=null;
            if(state.Level>0)rememberedSpeaker=state.Level;
            SpeakerSwitch.IsEnabled=connected;
            SpeakerSwitch.IsOn=SpeakerLevel.IsEnabled=connected && state.Level>0;
            SpeakerLevel.Value=connected?rememberedSpeaker:1;
            speakerValue.Text=!connected?"不可用":state.Level==0?"已关闭":state.Level+"%";
            speakerNote.Text=state.Note;
        }finally{speakerSync=false;}
    }
    async Task UpdateSpeaker(){
        if(speakerBusy || speakerPanel==null)return;
        speakerBusy=true;
        try{
            do{
                int? request=requestedSpeaker;requestedSpeaker=null;
                var expected=speakerId;
                var state=App.Testing || App.GalleryMode
                    ?new PadSpeaker.State("demo",request??(speakerId==null?65:SpeakerSwitch.IsOn?rememberedSpeaker:0),"仅调节前置声道，保留左右触觉反馈。")
                    :await Task.Run(()=>PadSpeaker.Access(expected,request));
                if(requestedSpeaker==null)PresentSpeaker(state);
            }while(requestedSpeaker!=null);
        }catch(Exception){
            requestedSpeaker=null;
            PresentSpeaker(new(null,0,"无法独立调节手柄扬声器，请检查 USB 连接及四声道设置。"));
        }finally{speakerBusy=false;}
    }
}
