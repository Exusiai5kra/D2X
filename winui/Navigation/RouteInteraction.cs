using System;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace D2X;

public partial class App
{
    sealed class PreviousOutput { internal OutputMode Value=OutputMode.XInput; }
    readonly ConditionalWeakTable<Profile,PreviousOutput> remembered=new();
    void RememberMode(Profile profile,OutputMode next){
        var last=remembered.GetOrCreateValue(profile);
        if(next!=OutputMode.Direct)last.Value=next;
        else if(profile.Mode!=OutputMode.Direct)last.Value=profile.Mode;
    }
    internal OutputMode PreviousMode(Profile p)=>remembered.GetOrCreateValue(p).Value;
    internal string Pulse(){
        if(Paused)return "已暂停，请先恢复转换";
        if(engine is not {Current:{Virtual:true,Raw:not null}} device || !device.Desired.Virtual)
            return "震动测试需要已连接的虚拟手柄";
        int level=device.Rumble.Level(device.Desired);
        if(level==0)return "震动已关闭 · 0%";
        device.TestRumble(0x6565);
        return "双侧震动 · "+level+"%";
    }
}

public sealed partial class Dashboard
{
    int wheelDelta;
    long lastScroll,feedbackUntil,keysUntil;
    string feedback="",keys="";
    int previewBits,outputBits;
    OutputMode previewMode;
    internal string RouteLabel=>editor?LiveKeys.Label:QuickFeedback.Text;
    void ConnectRoute(){
        BindOutputViewport(editor?PriorOutputViewport:MiniPriorOutputViewport);
        ConnectHero();
    }
    void ChooseOutput(OutputMode mode){
        if(app.Busy || app.WheelOpen)return;
        if(LiveScheme.Mode!=mode){
            requestedSlide=mode;
            outputDirection=Math.Sign(Array.IndexOf(OverviewModes,mode)-Array.IndexOf(OverviewModes,LiveScheme.Mode));
            heroOrb?.Sweep(outputDirection);
            app.Mode(mode,LiveScheme);
        }
        heroOrb?.FireSignalPulse(false);
    }
    internal void ScrollRoute(int delta,long now){
        if(app.Busy || app.WheelOpen || delta==0)return;
        if(now-lastScroll>400 || Math.Sign(delta)!=Math.Sign(wheelDelta))wheelDelta=0;
        lastScroll=now;
        wheelDelta+=delta;
        if(Math.Abs(wheelDelta)<120)return;
        int step=-(wheelDelta/120);
        wheelDelta%=120;
        var modes=OverviewModes;
        int from=Array.IndexOf(modes,LiveScheme.Mode);
        int to=(from+step%modes.Length+modes.Length)%modes.Length;
        if(to==from)return;
        var next=modes[to];
        requestedSlide=next;
        outputDirection=Math.Sign(step);
        heroOrb?.Sweep(outputDirection);
        var profile=LiveScheme;
        app.Mode(next,profile);
        heroOrb?.FireSignalPulse(false);
    }
    internal void ToggleRoute(){
        if(app.Busy || app.WheelOpen)return;
        if(app.Paused){app.TogglePause();Feedback("已恢复转换");return;}
        ChooseOutput(LiveScheme.Mode==OutputMode.Direct?app.PreviousMode(LiveScheme):OutputMode.Direct);
        heroOrb?.ExchangeTo(LiveScheme.Mode==OutputMode.Direct);
    }
    internal void Feedback(string text){
        keysUntil=0;
        feedback=text;
        feedbackUntil=Environment.TickCount64+1300;
        if(!editor){
            QuickFeedback.Text=text;
            SlideCaption(true);
        }
    }
    void RenderKeys(Status status,int presses,int[]? order){
        long now=Environment.TickCount64;
        var view=LiveKeys;
        int bits=(status.Raw is Frame raw?PadInput.Buttons(raw):status.DirectButtons)|presses;
        if(!editor || LiveCard.Visibility==Visibility.Visible)RenderHero(status,bits,order);
        if(!editor){
            if(now>=feedbackUntil && captionOpen)SlideCaption(false);
            return;
        }
        if(app.Paused || status.Raw==null && !status.PanelInput)keysUntil=0;
        else if(bits!=0){
            feedbackUntil=0;
            keysUntil=now+240;
            int mapped=status.Virtual && status.Raw is Frame source && bits==PadInput.Buttons(source)?
                InputEvents.Project(source,new Operation(source,status.Mode,status.Mapped,status.TouchClick)).Bits:0;
            if(previewBits!=bits || outputBits!=mapped || previewMode!=status.Mode){
                previewBits=bits;outputBits=mapped;previewMode=status.Mode;
                keys="按下   "+InputEvents.ButtonNames(bits,false);
                if(mapped!=0)keys+="   →   "+InputEvents.ButtonNames(mapped,previewMode==OutputMode.XInput);
            }
        }
        var text=now<keysUntil?keys:now<feedbackUntil?feedback:app.Paused?"已暂停":"";
        if(view.Label==text)return;
        view.Reset(text);
        if(now<keysUntil){
            if(editor){
                view.Caption("按下");
                view.AppendEvents(InputEvents.ButtonNames(previewBits,false));
            }
            if(outputBits!=0){
                view.Link();
                view.AppendEvents(InputEvents.ButtonNames(outputBits,previewMode==OutputMode.XInput),previewMode);
            }
        }else view.Caption(text);
    }
}
