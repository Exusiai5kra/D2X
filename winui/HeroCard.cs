using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System.Diagnostics;
using System.Collections.Generic;

namespace ControllerHelper;

public sealed partial class Dashboard
{
    internal DualCircleOrb? heroOrb;
    int heroDown;
    bool testingHaptics;
    (string Name,OutputMode Mode,bool Paused,bool Released,string Model)? heroSource;
    void ConnectHero(){
        var orb=heroOrb=new DualCircleOrb(OrbSize.Hero);
        (editor?LiveRoute:QuickRoute).Children.Add(orb);
        orb.InputClicked+=TestHero;
        orb.OutputClicked+=ToggleRoute;
        orb.ModeScrolled+=delta=>ScrollRoute(delta,Environment.TickCount64);
        KeyChips.SizeChanged+=(_,_)=>{
            KeyChips.Clip=new RectangleGeometry{Rect=new(0,0,KeyChips.ActualWidth,26)};
        };
        if(!editor){
            DeviceCard.Unloaded+=(_,_)=>ResetHero();
            return;
        }
        OverviewHistory.Click+=(_,_)=>app.ShowPreview();
        OverviewPause.Click+=(_,_)=>app.TogglePause();
        LiveCard.Unloaded+=(_,_)=>ResetHero();
        ResetHero();
    }
    Canvas KeyChips=>editor?HeldKeys:QuickHeld;
    sealed class PressChip(Border view,int key,double width,long now){
        internal readonly Border View=view;
        internal readonly int Key=key;
        internal readonly double Width=width;
        internal readonly long Born=now;
        internal long Shift=now,Exit;
        internal double From=-12,To,X=-12;
    }
    readonly List<PressChip> chips=new();
    internal int HeroPreviewCount=>chips.Count;
    internal int KeyAt(int index)=>chips[index].Key;
    internal double KeyLeft(int index)=>chips[index].X;
    internal string LatestPair=>HeroHistory.Children[0] is Grid row
        ?((KeyLine)row.Children[0]).Label+" → "+((KeyLine)row.Children[2]).Label:"";

    void AddPress(int key,long now){
        const double width=24;
        var chip=new Border{Width=width,Height=24,Opacity=0,
            Child=KeyLine.Picture(Profile.Sources[key],false,24)};
        Canvas.SetTop(chip,1);
        if(chips.Count==0)CompositionTarget.Rendering+=AnimatePresses;
        // Bound memory even when a whole report arrives between two render frames.
        if(chips.Count>=32)RemovePress(chips.Count-1);
        foreach(var older in chips){
            older.From=older.X;
            older.To+=width+6;
            older.Shift=now;
        }
        chips.Insert(0,new(chip,key,width,now));
        KeyChips.Children.Add(chip);
    }
    void RemovePress(int i){
        KeyChips.Children.Remove(chips[i].View);
        chips.RemoveAt(i);
    }
    void AnimatePresses(object? sender,object args){
        long now=Stopwatch.GetTimestamp();
        double width=KeyChips.ActualWidth;
        bool motion=ProtocolVisual.Motion;
        for(int i=chips.Count-1;i>=0;i--){
            var chip=chips[i];
            double age=Stopwatch.GetElapsedTime(chip.Born,now).TotalMilliseconds;
            bool end=width>0 && chip.To+chip.Width>=width-2;
            if(chip.Exit==0 && (end || age>=1550))chip.Exit=now;
            double exit=chip.Exit==0?0:motion?Math.Min(1,Stopwatch.GetElapsedTime(chip.Exit,now).TotalMilliseconds/430):1;
            if(exit>=1){RemovePress(i);continue;}
            double t=motion?Math.Min(1,Stopwatch.GetElapsedTime(chip.Shift,now).TotalMilliseconds/205):1;
            double dest=end?Math.Min(chip.To,Math.Max(chip.From,width-chip.Width)):chip.To;
            chip.X=dest+(chip.From-dest)*(1-t)*(1-t)*(1-t);
            Canvas.SetLeft(chip.View,chip.X);
            double enter=motion?Math.Min(1,age/145):1;
            chip.View.Opacity=enter*(1-exit*exit*(3-2*exit));
        }
        if(chips.Count==0)CompositionTarget.Rendering-=AnimatePresses;
    }
    void ResetHero(){
        CompositionTarget.Rendering-=AnimatePresses;
        chips.Clear();
        KeyChips.Children.Clear();
        heroDown=0;
        heroSource=null;
        if(!editor)return;
        HeroHistory.Children.Clear();
        HeroHistory.Children.Add(new TextBlock{Text="等待按键输出",Style=(Style)Resources["Minor"],VerticalAlignment=VerticalAlignment.Center});
    }
    async void TestHero(){
        if(app.Busy || app.WheelOpen || testingHaptics)return;
        bool direct=!app.Paused && lastOverviewStatus.Released;
        heroOrb!.FireSignalPulse(!direct);
        if(!direct){
            Feedback(app.Pulse());
            if(!app.Paused && lastOverviewStatus.Virtual && app.engine?.Desired.Rumble>0)heroOrb.TriggerRumbleShake(240);
            return;
        }
        int strength=(app.active??app.Config.Profiles[0]).Rumble;
        if(strength==0){Feedback("震动已关闭 · 0%");return;}
        if(App.Testing){Feedback("直连 · 四声道触觉测试");return;}
        testingHaptics=true;
        try{
            Feedback("正在测试左右触觉…");
            Feedback(await Task.Run(()=>QuadHaptics.PlayQuadHapticsTest(strength)));
        }catch(Exception ex){Feedback("触觉测试失败 · "+ex.Message);}
        finally{testingHaptics=false;}
    }
    void RenderHero(Status s,int bits,int[]? order){
        var source=(s.Name,s.Mode,app.Paused,s.Released,s.Model);
        bool changed=heroSource!=source;
        if(changed){
            ResetHero();
            heroSource=source;
        }
        var orb=heroOrb!;
        orb.Update(s,app.Paused,ActualTheme==ElementTheme.Dark);
        string actual=s.Managed?"已隐藏":app.Manage?"已启用 · 未隐藏":"隐藏实体手柄";
        if(editor && ManagedStatus.Text!=actual){
            ManagedStatus.Text=actual;
            ToolTipService.SetToolTip(ManageDevice,app.Manage?"关闭 HidHide 全局接管":"点击启用 HidHide 全局接管。虚拟输出时隐藏实体手柄，白名单应用仍可访问。再点一次关闭。");
        }
        if(app.Paused || (s.Raw==null && !s.PanelInput))bits=0;
        int down=bits & ~heroDown;
        if(bits!=0 && (down!=0 || order is {Length:>0})){
            long now=Stopwatch.GetTimestamp();
            void Push(int mask){
                while(mask!=0){
                    int key=System.Numerics.BitOperations.TrailingZeroCount((uint)mask);
                    if(key<Profile.Sources.Length)AddPress(key,now);
                    mask&=mask-1;
                }
            }
            if(order!=null)foreach(int mask in order){
                Push(mask);
                down&=~mask;
            }
            Push(down);
            orb.FireSignalPulse(s.Virtual && OutputReady);
        }
        heroDown=bits;
        if(editor && app.buttonPairs is {} pairs){
            while(pairs.Take(out var pair))
                if(!app.Paused && !s.Released && s.Mode==pair.Mode)AddPair(pair);
        }
    }
    void AddPair(ButtonPairs.Pair pair){
        var row=new Grid{ColumnSpacing=8,Height=20};
        row.ColumnDefinitions.Add(new());
        row.ColumnDefinitions.Add(new(){Width=new GridLength(16)});
        row.ColumnDefinitions.Add(new());
        row.ColumnDefinitions.Add(new(){Width=new GridLength(54)});
        void Cell(int column,string value){
            if(column is 0 or 2){
                var prompts=new KeyLine{IconSize=19};
                prompts.Events(value,column==2?pair.Mode:null);
                Grid.SetColumn(prompts,column);
                row.Children.Add(prompts);
                return;
            }
            var cell=new TextBlock{Text=value,TextTrimming=TextTrimming.CharacterEllipsis,
                FontSize=column==3?12:13,Opacity=column==3?.72:1,VerticalAlignment=VerticalAlignment.Center};
            if(column==3)cell.HorizontalAlignment=HorizontalAlignment.Right;
            Grid.SetColumn(cell,column);
            row.Children.Add(cell);
        }
        Cell(0,pair.Input);Cell(1,"→");Cell(2,pair.Output);Cell(3,pair.At.ToLocalTime().ToString("HH:mm:ss"));
        var rows=HeroHistory.Children;
        if(rows.Count>0 && rows[0] is TextBlock)rows.Clear();
        if(rows.Count==2)rows.RemoveAt(1);
        rows.Insert(0,row);
    }
}
