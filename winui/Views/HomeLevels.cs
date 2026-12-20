using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NAudio.CoreAudioApi;

namespace D2X;

public sealed partial class Dashboard
{

    bool updatingLevels;
    DispatcherQueueTimer? micMonitor;
    bool micBusy;
    string? micId;
    int? queuedMic;
    void ConnectHomeLevels(){

        HomeRumble.ValueChanged+=(_,e)=>{
            if(updatingLevels || syncing)return;
            int level=(int)Math.Round(e.NewValue);
            if(LiveScheme.Rumble==level)return;
            LiveScheme.Rumble=level;
            RumbleText.Text=level+"%";
            app.Change();
        };
        HomeMic.ValueChanged+=(_,e)=>{
            if(updatingLevels || micId==null || !HomeMic.IsEnabled)return;
            queuedMic=(int)Math.Round(e.NewValue);
            MicText.Text=queuedMic+"%";
            _=UpdateMic();
        };
        ToolTipService.SetToolTip(HomeMic,"调整 Windows 中的 DualSense 麦克风输入音量，不会解除静音。需要唯一的手柄录音设备。");
    }
    void SyncHomeLevels(){
        if(HomeRumble==null || RumbleText==null)return;
        updatingLevels=true;
        try{

            HomeRumble.Value=LiveScheme.Rumble;
            RumbleText.Text=LiveScheme.Rumble+"%";
        }finally{updatingLevels=false;}
    }
    void UpdateMicMonitor(bool visible){
        if(App.Testing)return;
        if(!visible){micMonitor?.Stop();return;}
        if(micMonitor==null){
            micMonitor=DispatcherQueue.CreateTimer();
            micMonitor.Interval=TimeSpan.FromSeconds(3);
            micMonitor.Tick+=(_,_)=>{_=UpdateMic();if(editor)_=UpdateSpeaker();};
        }
        if(!micMonitor.IsRunning){micMonitor.Start();_=UpdateMic();}
    }
    // No default microphone fallback. Re-check identity on each write so a
    // disconnect or a second USB pad cannot redirect the volume change.
    static (string? id,int level,string note) Mic(string? expected,int? level){
        using var devices=new MMDeviceEnumerator();
        MMDevice? mic=null;
        try{
            foreach(var item in devices.EnumerateAudioEndPoints(DataFlow.Capture,DeviceState.Active)){
                try{
                    if(!item.FriendlyName.Contains("DualSense",StringComparison.OrdinalIgnoreCase))continue;
                    if(mic!=null)return (null,0,"多设备");
                    mic=item;
                }finally{if(!ReferenceEquals(item,mic))item.Dispose();}
            }
            if(mic==null || level!=null && expected!=mic.ID)return (null,0,"未连接");
            var volume=mic.AudioEndpointVolume;
            if(level is int set)volume.MasterVolumeLevelScalar=Math.Clamp(set,0,100)/100f;
            return (mic.ID,(int)Math.Round(volume.MasterVolumeLevelScalar*100),"");
        }finally{mic?.Dispose();}
    }
    async Task UpdateMic(){
        if(micBusy || App.Testing)return;
        micBusy=true;
        try{
            do{
                int? request=queuedMic;queuedMic=null;
                string? expected=micId;
                var result=await Task.Run(()=>Mic(expected,request));
                if(queuedMic!=null)continue;
                updatingLevels=true;
                micId=result.id;
                HomeMic.IsEnabled=micId!=null;
                HomeMic.Value=result.level;
                MicText.Text=micId==null?result.note:result.level+"%";
                updatingLevels=false;
            }while(queuedMic!=null);
        }catch(Exception){
            queuedMic=null;micId=null;
            HomeMic.IsEnabled=false;MicText.Text="不可用";
        }finally{updatingLevels=false;micBusy=false;}
    }
}
