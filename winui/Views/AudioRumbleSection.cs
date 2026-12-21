using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace D2X;

public sealed partial class Dashboard
{
    AudioRumbleSection? audioRumble;

    // The editor and gallery share the same controls. Only the editor can persist
    // changes; the gallery's profile is private to its sample.
    internal sealed class AudioRumbleSection
    {
        readonly Dashboard owner;
        readonly Profile? demo;
        readonly Style minor;
        readonly StackPanel options=new(){Spacing=ControlMetrics.Gap};
        internal readonly StackPanel Root=new(){Spacing=ControlMetrics.Gap,Margin=new(0,ControlMetrics.GroupGap,0,0)};
        internal readonly ToggleSwitch Enable=new(){OnContent="",OffContent="",MinWidth=0,
            Width=ControlMetrics.CommandHeight,HorizontalAlignment=HorizontalAlignment.Right};
        internal readonly PageComboBox Source=new(){ItemsSource=new[]{"当前方案应用","全部系统音频"}};
        internal readonly PageComboBox Preset=new(){ItemsSource=new[]{"均衡","重低音冲击","细腻高频"}};
        internal readonly PageSlider Gain=new(),Threshold=new();
        internal readonly TextBlock Status=new(){TextWrapping=TextWrapping.Wrap};
        readonly TextBlock gainValue,thresholdValue;
        AudioRumbleSettings? shown;
        string? lastStatus;
        bool updating;
        Profile Profile=>demo??owner.Edited;

        internal AudioRumbleSection(Dashboard owner){
            this.owner=owner;
            if(App.GalleryMode)demo=new Profile{Mode=OutputMode.XInput};
            minor=(Style)owner.Resources["Minor"];
            var heading=new Grid{ColumnSpacing=ControlMetrics.Gap};
            heading.ColumnDefinitions.Add(new());
            heading.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            Header(heading,"音频模拟震动");
            var title=(TextBlock)heading.Children[0];
            title.VerticalAlignment=VerticalAlignment.Center;
            title.TextTrimming=TextTrimming.CharacterEllipsis;
            title.Margin=new(0);
            Grid.SetColumn(Enable,1);
            AutomationProperties.SetName(Enable,"音频模拟震动");
            heading.Children.Add(Enable);
            Root.Children.Add(heading);
            Hint(Root,"把声音的低频和瞬间冲击转为手柄震动。直连模式下不生效。");
            Root.Children.Add(options);
            AddRow("音频来源",Source);
            AddRow("震动风格",Preset);
            gainValue=AddLevel("灵敏度",Gain);
            thresholdValue=AddLevel("触发阈值",Threshold);
            Status.Style=minor;
            options.Children.Add(Status);
            Sync();
            Enable.Toggled+=(_,_)=>{
                if(!updating)Change(Profile.AudioRumble with{Enabled=Enable.IsOn});
            };
            Source.SelectionChanged+=(_,_)=>{
                if(!updating && Source.SelectedIndex>=0)
                    Change(Profile.AudioRumble with{Source=(AudioRumbleSource)Source.SelectedIndex});
            };
            Preset.SelectionChanged+=(_,_)=>{
                if(!updating && Preset.SelectedIndex>=0)
                    Change(Profile.AudioRumble with{Preset=(AudioRumblePreset)Preset.SelectedIndex});
            };
            Gain.ValueChanged+=(_,e)=>{
                if(!updating)Change(Profile.AudioRumble with{Gain=(int)Math.Round(e.NewValue)});
            };
            Threshold.ValueChanged+=(_,e)=>{
                if(!updating)Change(Profile.AudioRumble with{Threshold=(int)Math.Round(e.NewValue)});
            };
        }

        Grid AddRow(string name,Control control){
            control.HorizontalAlignment=HorizontalAlignment.Stretch;
            control.MinWidth=0;
            AutomationProperties.SetName(control,name);
            var row=owner.Row(options,name,96,control);
            ((TextBlock)row.Children[0]).Style=minor;
            return row;
        }
        TextBlock AddLevel(string name,PageSlider slider){
            slider.Minimum=0;slider.Maximum=100;slider.StepFrequency=1;
            var row=AddRow(name,slider);
            var value=new TextBlock{Style=minor,MinWidth=48,TextAlignment=TextAlignment.Right};
            row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            Grid.SetColumn(value,2);row.Children.Add(value);
            return value;
        }

        void Change(AudioRumbleSettings next){
            if(demo==null && (owner.syncing || owner.Tab!=SoundPage || owner.audioRumble!=this))return;
            if(Profile.AudioRumble==next)return;
            Profile.AudioRumble=next;
            Sync();
            if(demo==null)owner.app.Change();
        }

        internal void Sync(){
            var value=Profile.AudioRumble;
            if(shown!=value){
                updating=true;
                try{
                    Enable.IsOn=value.Enabled;
                    options.Visibility=value.Enabled?Visibility.Visible:Visibility.Collapsed;
                    Source.SelectedIndex=(int)value.Source;
                    Preset.SelectedIndex=(int)value.Preset;
                    Gain.Value=value.Gain;
                    Threshold.Value=value.Threshold;
                    if(shown?.Gain!=value.Gain)gainValue.Text=value.Gain+"%";
                    if(shown?.Threshold!=value.Threshold)thresholdValue.Text=value.Threshold+"%";
                    shown=value;
                }finally{updating=false;}
            }
            RefreshStatus();
        }

        internal void RefreshStatus(){
            string text=shown?.Enabled!=true?"":
                demo!=null?(shown.Source==AudioRumbleSource.App?"模拟 · 已锁定 竞速 音频":"模拟 · 系统音频运行中"):
                owner.app.active?.LayoutId!=Profile.LayoutId?"切换到此方案后生效":owner.app.AudioRumbleStatus;
            if(lastStatus==text)return;
            Status.Text=lastStatus=text;
            Status.Visibility=text.Length==0?Visibility.Collapsed:Visibility.Visible;
        }
    }
}
