using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Storage.Pickers;
using Windows.UI;

namespace D2X;

public partial class App
{
    async Task VerifyGallery(Window host,ComponentGallery gallery){
        host.AppWindow.Show(false);
        await Task.Delay(400);
        using var log=new StreamWriter(FileInApp("gallery-results.txt")){AutoFlush=true};
        foreach(bool night in new[]{false,true}){
            gallery.Theme(night);
            await Task.Delay(280);
            await gallery.Verify(log,night,(name)=>Capture(gallery.Root,name,100));
        }
        if(shell!=null || engine!=null || timer!=null || mutex!=null)throw new Exception("Gallery has a live application service");
        log.WriteLine("PASS isolated gallery complete");
        host.Close();
    }
}

internal sealed partial class ComponentGallery
{
    internal void ProbeBrowseStep(int step){
        if(step<groups.Length)ShowGroup(step);
        else if(step==groups.Length){Theme(true);ShowIndex();}
        else{Theme(false);ShowIndex();}
        Root.UpdateLayout();
    }
    internal async Task Verify(TextWriter log,bool dark,Func<string,Task> capture){
        void Check(bool ok,string label){
            if(!ok)throw new Exception(label);
            log.WriteLine("PASS "+label);
        }
        static void Click(Button button){
            var peer=new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(button);
            ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer).Invoke();
        }
        static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject{
            int count=VisualTreeHelper.GetChildrenCount(root);
            for(int i=0;i<count;i++){
                var child=VisualTreeHelper.GetChild(root,i);
                if(child is T typed)yield return typed;
                foreach(var nested in Descendants<T>(child))yield return nested;
            }
        }
        void CheckPalette(Color expected,string phase){
            Check(accent.Color==expected,"gallery accent swatch "+phase);
            var ink=Dashboard.AccentInk(expected);
            foreach(string key in Dashboard.PaletteKeys){
                var target=key.StartsWith("ToggleSwitchKnob") || key.StartsWith("AccentButtonForeground")?ink:expected;
                if(Root.Resources[key] is not SolidColorBrush brush || brush.Color!=target)
                    throw new Exception($"palette mismatch {phase} key={key} got={(Root.Resources[key] as SolidColorBrush)?.Color} expected={target}");
            }
            log.WriteLine("PASS palette keys "+phase);
        }
        string suffix=dark?"-dark":"";
        bool highContrast=new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast;
        Check(Root.RequestedTheme==(dark?ElementTheme.Dark:ElementTheme.Light) &&
            Root.Background is SolidColorBrush rootBg && rootBg.Color==ProtocolTheme.SurfaceBase(dark),
            "gallery root background matches ProtocolTheme.SurfaceBase");
        Check(tile.Color==ProtocolTheme.CardSurface(dark) && cardStroke.Color==ProtocolTheme.CardBorder(dark),
            "gallery card surface and border match ProtocolTheme");
        Check(back.Style==(Style)Application.Current.Resources["SubtleButtonStyle"] &&
            back.BorderThickness==new Thickness(0) && back.Width==ControlMetrics.Icon &&
            back.Height==ControlMetrics.Icon && back.CornerRadius.TopLeft==ControlMetrics.Icon/2,
            "gallery back button uses SubtleButtonStyle without border");
        CheckPalette(app.Accent,"theme"+suffix);
        Check(accentPicker!=null && accentPicker.Color==app.Accent,"accent picker synced with app.Accent");
        int metricsIdx=titles.IndexOf(MetricsTitle),orbIdx=titles.IndexOf("双圆与协议切换"),
            toastIdx=titles.IndexOf("托盘输出提示"),surfaceIdx=titles.IndexOf("面板卡片与悬浮底栏"),
            roundIconsIdx=titles.IndexOf("圆形按钮与工具图标"),mapIdx=titles.IndexOf("映射列表与选键");
        Check(metricsIdx>=0 && orbIdx>=0 && toastIdx>=0 && surfaceIdx>=0 && roundIconsIdx>=0 && mapIdx>=0,"required gallery cards registered");
        ShowIndex();Root.UpdateLayout();await Task.Delay(160);
        Check(tiles.Count==cards.Count && tiles.All(b=>b.ActualWidth>0),"complete component index");
        Check(tiles.All(b=>b.CornerRadius.TopLeft==14 && b.BorderThickness==new Thickness(1) &&
            ReferenceEquals(b.Background,tile) && ReferenceEquals(b.BorderBrush,cardStroke)) &&
            Math.Abs(search.ActualHeight-theme.ActualHeight)<1,"catalog cards and toolbar sizing");
        await capture("gallery-index"+suffix);
        int wheelCard=titles.IndexOf("输出轮盘");
        Check(wheelCard>=0,"wheel wings registered");
        Inspect(wheelCard);Root.UpdateLayout();await Task.Delay(175);
        var simulate=Descendants<ToggleSwitch>(cards[detail].Part).Single();
        simulate.IsOn=true;await Task.Delay(185);
        Check(wheel.Held==72 && Enumerable.Range(0,8).All(i=>wheel.Side(i).IsLoaded && wheel.Side(i).ActualWidth>0) &&
            scroll.ScrollableWidth<1,"controller wing layout and simulated hold");
        Check(wheel.GlowClearance(),"gallery full glow bounds "+suffix);
        // Let WinUI finish asynchronous PNG decoding before capturing the wheel.
        for(int frame=0;frame<120 && !Enumerable.Range(0,8).All(i=>wheel.PromptReady(i,dark));frame++)
            await Task.Delay(16);
        await capture("gallery-wheel-wings"+suffix);
        for(int i=0;i<8;i++)Check(wheel.PromptReady(i,dark),"gallery side button ready "+i+suffix);
        simulate.IsOn=false;
        Check(wheel.Held==0,"gallery releases side prompts");
        Click(wheel.Side(4));await Task.Delay(90);
        Check(rumble==75,"wheel side preview up ten");
        Click(wheel.Side(5));await Task.Delay(90);
        Check(rumble==65,"wheel side preview down ten");
        BackToList();
        int menuIndex=titles.IndexOf("任务栏右键菜单");
        Check(menuIndex>=0 && cards[menuIndex].Group=="浮卡与快捷键","tray menu registered");
        Inspect(menuIndex);Root.UpdateLayout();await Task.Delay(350);
        Check(highContrast || menuSample.Matches(dark,false),"tray menu theme and outline "+suffix);
        await capture("gallery-tray-menu"+suffix);
        Click(menuSample.Item(2));
        Check(samplePaused && (highContrast || menuSample.Matches(dark,true)),"preview pause changes only gallery");
        Click(menuSample.Item(2));
        BackToList();
        int clockIdx=titles.IndexOf("DS USB 超频");
        Check(clockIdx>=0,"USB rate selector registered");
        Inspect(clockIdx);Root.UpdateLayout();await Task.Delay(170);
        var family=(PageComboBox)((StackPanel)cards[detail].Part).Children[0];
        var dse=app.full.EdgeClockRate!;
        var ds5=app.full.ClockRate!;
        var untouched=app.General;
        Check(dse.IsEnabled && !ds5.IsEnabled && dse.Items.Count==3 && dse.SelectedIndex==2,"DSE high-speed presets");
        dse.SelectedIndex=1;
        family.SelectedIndex=0;
        Check(!dse.IsEnabled && ds5.IsEnabled && ds5.Items.Count==2 && ds5.SelectedIndex==1,"DS5 full-speed presets");
        ds5.SelectedIndex=0;
        family.SelectedIndex=2;
        Root.UpdateLayout();
        Check(dse.IsEnabled && ds5.IsEnabled && dse.SelectedIndex==1 && ds5.SelectedIndex==0 &&
            dse.ActualWidth>0 && ds5.ActualWidth>0 && ReferenceEquals(app.General,untouched),"offline targets independent and preview only");
        await capture("gallery-clock-rates"+suffix);
        ds5.SelectedIndex=1;
        family.SelectedIndex=1;
        Check(dse.SelectedIndex==1 && !ds5.IsEnabled,"switching back restores DSE target");
        dse.SelectedIndex=2;
        BackToList();
        int permission=titles.IndexOf("自动管理员启动");
        Check(permission>=0,"permission preview registered");
        Inspect(permission);Root.UpdateLayout();await Task.Delay(180);
        var admin=Descendants<ToggleSwitch>(cards[detail].Part).Single();
        var originalPermission=app.AlwaysAdmin;
        admin.IsOn=true;
        Check(admin.IsEnabled && admin.IsOn && app.AlwaysAdmin==originalPermission &&
            Descendants<TextBlock>(cards[detail].Part).Any(t=>t.Text.Contains("免 UAC 启动已就绪") && !t.IsTextTrimmed),
            "protected startup preview isolated from user preferences");
        await capture("gallery-admin-startup"+suffix);
        admin.IsOn=false;
        BackToList();
        int oobe=titles.IndexOf("新手引导 · 驱动检测");
        Check(oobe>=0,"onboarding preview registered");
        Inspect(oobe);Root.UpdateLayout();await Task.Delay(180);
        var onboarding=(OobeDrivers)cards[detail].Part;
        Check(onboarding.Inventory.Length==4 && scroll.ScrollableWidth<1 &&
            Descendants<TextBlock>(onboarding).All(t=>!t.IsTextTrimmed),"onboarding labels and driver rows fit "+suffix);
        await capture("gallery-oobe"+suffix);
        if(!onboarding.Inventory[1].Installed){
            Click(Descendants<Button>(onboarding).Single(b=>b.Content is "安装驱动…"));
            Check(onboarding.Inventory[1].Installed,"onboarding gallery install simulated");
        }
        Click(onboarding.Refresh);
        Check(onboarding.Inventory[1].Installed,"onboarding gallery simulated refresh");
        BackToList();
        int guide=titles.IndexOf("新手引导 · 操作速查");
        Check(guide>=0,"onboarding guide registered");
        Inspect(guide);Root.UpdateLayout();await Task.Delay(210);
        var tips=cards[detail].Part;
        var keys=Descendants<Image>(tips).ToArray();
        Check(Descendants<Microsoft.UI.Xaml.Shapes.Ellipse>(tips).Count()==2 &&
            Descendants<FontIcon>(tips).Count()>=3 && keys.Select(k=>k.Tag).SequenceEqual(new object[]{"ps16","ps9"}) &&
            keys.All(k=>k.Source is Microsoft.UI.Xaml.Media.Imaging.BitmapImage bmp && bmp.PixelWidth>0 &&
                bmp.UriSource.LocalPath.EndsWith(k.Tag+(dark?".png":"-light.png"))),"guide pair, scroll and decoded PS + Options "+suffix);
        Check(scroll.ScrollableWidth<1 && Descendants<TextBlock>(tips).All(t=>!t.IsTextTrimmed),"guide labels fit "+suffix);
        await capture("gallery-guide"+suffix);
        BackToList();
        int usbDriver=titles.IndexOf("USB 超频驱动");
        Check(usbDriver>=0,"USB driver offer registered");
        Inspect(usbDriver);Root.UpdateLayout();await Task.Delay(170);
        var offer=cards[detail].Part;
        Check(Descendants<TextBlock>(offer).Any(t=>t.Text==Dashboard.DriverHint && t.ActualWidth>0 && !t.IsTextTrimmed),
            "automatic signed driver explanation fits");
        await capture("gallery-hidusbf"+suffix);
        Click(Descendants<Button>(offer).Single(b=>b.Content is "手动导入 hidusbf.sys…"));
        Check(Descendants<TextBlock>(offer).Any(t=>t.Text.StartsWith("模拟离线导入")),"offline import preview isolated");
        BackToList();
        int sound=titles.IndexOf("声音与反馈");
        Check(sound>=0,"bluetooth feedback sample registered");
        Inspect(sound);Root.UpdateLayout();await Task.Delay(180);
        var native=Descendants<ToggleSwitch>(cards[detail].Part).Single(t=>t.Header as string==Dashboard.NativePsLabel);
        bool initial=app.General.BluetoothNativePs;
        Check(native.IsOn && native.ActualWidth>0 && native.IsTabStop,"bluetooth feedback toggle visible");
        native.IsOn=false;
        Check(app.General.BluetoothNativePs==initial,"bluetooth gallery does not change real preferences");
        native.IsOn=true;
        await capture("gallery-bt-native"+suffix);
        Inspect(metricsIdx);Root.UpdateLayout();await Task.Delay(180);
        Check(back.ActualWidth==ControlMetrics.Icon && back.ActualHeight==ControlMetrics.Icon,"visible back button 32x32");
        var metricCombo=Descendants<PageComboBox>(cards[detail].Part).Single();
        var metricText=Descendants<TextBlock>(metricCombo).FirstOrDefault(t=>t.Text=="当前方案");
        Check(metricCombo.Width>=150 && metricCombo.ActualWidth>=150 && metricText!=null &&
            !metricText.IsTextTrimmed && metricText.ActualWidth>0 &&
            metricText.ActualWidth+metricCombo.Padding.Left+metricCombo.Padding.Right<=metricCombo.ActualWidth+1,
            $"metric PageComboBox fits 当前方案 width={metricCombo.ActualWidth:F1} text={metricText?.ActualWidth:F1}");
        var subtleStyle=(Style)Application.Current.Resources["SubtleButtonStyle"];
        var metricRoundIcons=Descendants<Button>(cards[detail].Part).Where(b=>b.Width==32 && b.Height==32).ToArray();
        Check(metricRoundIcons.Length>=7 && metricRoundIcons.All(b=>b.Style==subtleStyle &&
            b.BorderThickness==new Thickness(0) && b.CornerRadius.TopLeft==16),
            $"MetricSample 32x32 round icons use SubtleButtonStyle without border count={metricRoundIcons.Length}");
        Check(compareButtons.Select((button,i)=>VisualTreeHelper.GetChild(button,0) is FrameworkElement face &&
            VisualStateManager.GetVisualStateGroups(face).Any(g=>g.CurrentState?.Name==commandStates[i])).All(ok=>ok),
            "native command states visible");
        Check(compareButtons.Count==4 && compareButtons.All(b=>Math.Abs(b.ActualHeight-40)<1 && b.CornerRadius.TopLeft==20),
            "command geometry in four states");
        await capture("gallery-metrics"+suffix);
        sources[detail].IsExpanded=true;await Task.Delay(100);
        Check(sources[detail].Content is TextBlock src && src.Text.Contains("ControlMetrics.QuickAction"),"geometry sample source");
        sources[detail].IsExpanded=false;BackToList();

        int padIndex=titles.IndexOf("触控板");
        Check(padIndex>=0 && groups[3]=="摇杆与扳机与触控板","touchpad sample registered");
        Inspect(padIndex);Root.UpdateLayout();await Task.Delay(130);
        var padPanel=cards[padIndex].Part;
        var beforePad=app.Edited.Copy();
        var toggle=(ToggleSwitch)Dashboard.PadControls(padPanel).Single();
        Check(!toggle.IsOn,"touchpad options default collapsed");
        toggle.IsOn=true;Root.UpdateLayout();await Task.Delay(90);
        var controls=Dashboard.PadControls(padPanel).ToArray();
        Check(controls is [ToggleSwitch,PageSlider {Minimum:20,Maximum:300,Value:100},
            PageSlider {Minimum:0,Maximum:100,Value:35},ToggleSwitch {IsOn:true},ToggleSwitch {IsOn:true},ToggleSwitch {IsOn:true}],
            "touchpad controls, defaults and navigation");
        var gesture=(ToggleSwitch)controls[4];
        gesture.IsOn=false;
        Check(!controls[5].IsEnabled && Dashboard.PadControls(padPanel).Count()==5,"natural scroll depends on gestures");
        gesture.IsOn=true;
        ((PageSlider)controls[1]).Value=175;
        ((PageSlider)controls[2]).Value=57;
        Root.UpdateLayout();
        Check(Descendants<TextBlock>(padPanel).Any(t=>t.Text=="175%" && !t.IsTextTrimmed) &&
            Descendants<TextBlock>(padPanel).Any(t=>t.Text=="57%" && !t.IsTextTrimmed) && scroll.ScrollableWidth<1,
            "touchpad percentages fit");
        await capture("gallery-touchpad"+suffix);
        ((PageSlider)controls[1]).Value=100;((PageSlider)controls[2]).Value=35;
        toggle.IsOn=false;
        Check(app.Edited.TouchMouse==beforePad.TouchMouse && app.Edited.TouchSensitivity==beforePad.TouchSensitivity &&
            app.Edited.TouchInertia==beforePad.TouchInertia,"touchpad demo does not edit profile");
        BackToList();
        int soundIdx=titles.IndexOf("声音与反馈");
        Check(soundIdx>=0,"audio rumble sample registered");
        Inspect(soundIdx);Root.UpdateLayout();await Task.Delay(150);
        var audio=audioSample;
        var saved=app.Edited.AudioRumble;
        Check(!audio.Enable.IsOn && audio.Status.Text=="" &&
            Dashboard.PadControls(audio.Root).Single()==audio.Enable,"disabled audio hides options and pad stops");
        audio.Enable.IsOn=true;Root.UpdateLayout();await Task.Delay(120);
        Check(Dashboard.PadControls(audio.Root).SequenceEqual(new Control[]{
            audio.Enable,audio.Source,audio.Preset,audio.Gain,audio.Threshold}),"audio rumble keyboard and pad order");
        Check(audio.Source.SelectedIndex==0 && audio.Preset.SelectedIndex==0 &&
            audio.Gain.Value==60 && audio.Threshold.Value==15 && audio.Status.Text.Contains("竞速"),
            "audio app defaults and simulated target");
        audio.Source.SelectedIndex=1;audio.Preset.SelectedIndex=2;
        audio.Gain.Value=78;audio.Threshold.Value=23;
        Root.UpdateLayout();await Task.Delay(120);
        Check(audio.Status.Text.Contains("系统音频") && audio.Preset.SelectedIndex==2 &&
            Descendants<TextBlock>(audio.Root).Any(t=>t.Text=="78%") &&
            Descendants<TextBlock>(audio.Root).Any(t=>t.Text=="23%"),"audio system preview and live percentages");
        foreach(var box in new[]{audio.Source,audio.Preset}){
            var label=Descendants<TextBlock>(box).FirstOrDefault(t=>t.Text==box.SelectedItem?.ToString());
            Check(label is {IsTextTrimmed:false,ActualWidth:>0} &&
                label.ActualWidth+box.Padding.Left+box.Padding.Right<=box.ActualWidth+1,
                $"audio choice fits {box.SelectedItem} width={box.ActualWidth:F1}");
        }
        Check(scroll.ScrollableWidth<1 && audio.Status.ActualHeight>0 &&
            audio.Status.Style==(Style)app.full!.Resources["Minor"],"audio layout and secondary text");
        scroll.ChangeView(null,scroll.ScrollableHeight,null,true);
        await capture("gallery-audio-rumble"+suffix);
        audio.Enable.IsOn=false;
        Check(audio.Status.Text=="" && Dashboard.PadControls(audio.Root).Count()==1,"audio collapses and clears status");
        audio.Enable.IsOn=true;
        Check(audio.Source.SelectedIndex==1 && audio.Preset.SelectedIndex==2 &&
            audio.Gain.Value==78 && audio.Threshold.Value==23,"audio options retained after collapse");
        audio.Source.SelectedIndex=0;audio.Preset.SelectedIndex=0;
        audio.Gain.Value=60;audio.Threshold.Value=15;audio.Enable.IsOn=false;
        Check(ReferenceEquals(saved,app.Edited.AudioRumble),"audio preview isolated from edited profile");
        BackToList();
        ShowGroup(0);Root.UpdateLayout();await Task.Delay(230);
        Check(cards.Count>=25 && cards.All(c=>c.Part.ActualWidth>0 && c.Part.ActualHeight>0),"all component groups laid out "+cards.Count);
        Check(cards.All(c=>c.Row is Border row && row.BorderThickness==new Thickness(1) &&
            ReferenceEquals(row.Background,tile) && ReferenceEquals(row.BorderBrush,cardStroke)),
            "detail cards share unified 1px border and card surface");
        Check(app.full.RouteLinks.Children.Count==4 && app.full.ActiveLink.ActualWidth>0,"native scheme lines");
        foreach(var card in cards){
            var rect=card.Row.TransformToVisual(scroll).TransformBounds(new(0,0,card.Row.ActualWidth,card.Row.ActualHeight));
            if(rect.X< -1 || rect.Right>scroll.ActualWidth+1)throw new Exception($"{card.Title} outside {rect} viewport {scroll.ActualWidth}");
        }
        Check(scroll.ScrollableWidth<1,"no horizontal overflow "+scroll.ActualWidth);
        Check(journal.HasVisibleRows && axis.Live,"input and axes");
        await capture("gallery"+suffix);
        var clockButton=Descendants<Button>(cards[0].Part).Single(b=>b.Content is "模拟切换超频");
        Click(clockButton);await Task.Delay(170);
        Check(app.full.RadarOverclockTint && app.ClockState.Active && app.ClockState.TargetHz==8000 && (highContrast || !ProtocolVisual.Motion ||
            app.full.TakeoverMask.Visibility==Visibility.Visible),"gallery simulated USB overclock and wave");
        await capture("gallery-clock"+suffix);
        Click(clockButton);await Task.Delay(80);
        Check(!app.full.RadarOverclockTint && !app.ClockState.Active,"gallery restores neutral radar");
        Inspect(1);Root.UpdateLayout();
        SelectMode(1);await Task.Delay(520);
        void ArmBoost(int delta){
            for(int j=0;j<3;j++)hero.WheelAt(hero.ClockOnOutput?hero.OutputCenter:hero.InputCenter,delta);
        }
        ArmBoost(120);await Task.Delay(300);
        Check(hero.BoostArmed && hero.OriginalBoostFaces() && !app.ClockState.Active &&
            (highContrast || hero.BoostFacesRed),"gallery dual Boost requires click");
        await capture("gallery-boost"+suffix);
        hero.PressAt(hero.InputCenter);
        double peak=highContrast || !ProtocolVisual.Motion?0:ProtocolTheme.BoostOpacity(dark);
        for(int frame=0;frame<100 && Math.Abs(boostPreview.Opacity-peak)>.000001;frame++)await Task.Delay(16);
        Check(app.ClockState.Active && !hero.BoostArmed && Math.Abs(boostPreview.Opacity-peak)<.000001 &&
            app.full.InputDetails.Text.Contains("Boost 8000 Hz"),"gallery pulse peaks, identity shows USB polling target");
        for(int frame=0;frame<105 && boostPreview.Opacity>0;frame++)await Task.Delay(16);
        RefreshBoostPreview();
        await Task.Delay(100);
        Check(boostPreview.Opacity==0 && app.full.RadarOverclockTint && hero.BoostLevel==0 &&
            hero.OriginalBoostFaces() && (highContrast || hero.OutputAccent==ProtocolTheme.XInput),
            "gallery pulse clears once, original colors return and radar remains active");
        SelectMode(0);await Task.Delay(540);
        ArmBoost(-120);
        Check(hero.BoostArmed && hero.OriginalBoostFaces() && app.ClockState.Active,"gallery direct off requires click");
        hero.PressAt(hero.OutputCenter);
        await Task.Delay(510);
        Check(!app.ClockState.Active && boostPreview.Opacity==0 && hero.MorphMode==OutputMode.Direct,"gallery confirms without leaving direct");
        ArmBoost(120);
        Check(hero.BoostArmed && hero.OriginalBoostFaces(),"gallery direct ring stays hollow");
        hero.WheelAt(hero.OutputCenter,-120);
        Check(!hero.BoostArmed && !app.ClockState.Active,"gallery reverse cancels");
        BackToList();Root.UpdateLayout();
        for(int i=0;i<6;i++){
            SelectMode(i);WheelCommand(WheelGesture.Select+i);
            Check(hero.MorphMode==Dashboard.OverviewModes[i] && wheel.LitIndex==i,"mode "+i);
        }
        wheel.HandleMouseWheel(-120);Check(rumble==55,"wheel adjustment");wheel.HandleMouseWheel(120);
        for(int i=1;i<groups.Length;i++){
            ShowGroup(i);
            await Task.Delay(100);
            Check(cards.All(c=>(c.Row.Visibility==Visibility.Visible)==(c.Group==groups[i])),"filter "+groups[i]);
            if(i==1){
                app.compact.SetQuickSchemeOpen(true);await Task.Delay(255);
                Check(app.compact.QuickSchemeList.Children.Count==3 && app.compact.QuickSchemeShade.ActualHeight>100,"live scheme shade");
                Click((Button)app.compact.QuickSchemeList.Children[1]);await Task.Delay(220);
                Check(app.full.ActiveName=="竞速" && app.full.OutputModel.Text=="DualShock 4","scheme preview follows selection");
                app.full.GallerySelect!(app.Config.Profiles[0]);
            }
            if(i==2){
                var mapScroll=(ScrollViewer)cards[mapIdx].Part;
                var mapRows=(StackPanel)mapScroll.Content;
                var mapMeta=Descendants<TextBlock>(mapRows).FirstOrDefault(t=>t.Text.Contains("Xbox 360 ← 手柄按键"));
                Check(mapRows.Margin.Right>=12 && mapMeta!=null && !mapMeta.IsTextTrimmed && mapMeta.ActualWidth>0,
                    $"GalleryMap rows clear scrollbar marginR={mapRows.Margin.Right} meta={mapMeta?.Text}");
                var map=app.full.Map!;
                Click(map.Rows[0]);await Task.Delay(120);
                Check(map.Choosing && map.Options.Count==25 && map.InlineVisible && map.Rows.All(b=>b.IsLoaded),"open inline mapping row");
                Click(map.Options[1]);await Task.Delay(120);
                Check(map.Reviewing && !map.Listening,"simulated input review");
                map.Back();map.Back();Check(!map.Detail,"return from review");
                scroll.ChangeView(null,0,null,true);await Task.Delay(100);
            }
            if(i==6){
                Check(dialogs.Count>=5,"gallery dialog triggers present");
                foreach(int n in new[]{0,1,3,4}){
                    Click(dialogs[n]);
                    for(int j=0;j<25 && openDialog?.IsLoaded!=true;j++)await Task.Delay(40);
                    Check(openDialog?.IsLoaded==true,"dialog "+n+" "+summary.Text);
                    Check(openDialog!.Background==null && openDialog.BorderThickness==new Thickness(0) &&
                        openDialog.HostCard!=null && openDialog.HostCard.surface.BorderThickness==new Thickness(1),
                        "gallery dialog single outer border "+n);
                    if(openDialog is GamePicker picker){
                        Check(picker.Rows.Items.Count==2,"mock picker only");
                        await Task.Delay(300);
                        foreach(var name in new[]{"PrimaryButton","CloseButton"}){
                            var command=picker.Command(name)!;
                            Check(command.ActualHeight>=39.5 && command.CornerRadius.TopLeft==20,
                                $"picker {name} h={command.ActualHeight:F1}, min={command.MinHeight}, radius={command.CornerRadius.TopLeft}");
                        }
                    }
                    openDialog!.Hide();
                    for(int j=0;j<25 && openDialog!=null;j++)await Task.Delay(40);
                    Check(openDialog==null,"dismiss dialog "+n);
                }
            }
            if(i==4){
                var palette=((StackPanel)flowSample.Children[1]).Children.OfType<PageComboBox>().ToArray();
                palette[0].SelectedIndex=dark?2:3;palette[1].SelectedIndex=2;
                for(int w=0;w<20 && (!flow.IsLoaded || flow.FlowEnabled!=ProtocolVisual.Motion);w++)await Task.Delay(50);
                Check(flow.FlowEnabled==ProtocolVisual.Motion && palette[0].Items.Count==6 && palette[1].Items.Count==3,"interactive flow preview");
                var iconButtons=Descendants<Button>(cards[roundIconsIdx].Part).ToArray();
                Check(iconButtons.Length==14 && iconButtons.All(b=>b.Style==subtleStyle &&
                    b.BorderThickness==new Thickness(0) && b.Width==32 && b.Height==32 && b.CornerRadius.TopLeft==16),
                    $"圆形按钮与工具图标 use SubtleButtonStyle without border count={iconButtons.Length}");
                if(tray!.Visibility==Visibility.Visible){Click(revealButton!);await Task.Delay(260);}
                Click(revealButton!);await Task.Delay(285);
                Check(tray.Width>=167 && tray.Clip==null && tray.IsHitTestVisible && revealButton!.Width==40 &&
                    ToolTipService.GetToolTip(revealButton) as string=="详细设置","single details button reveals five icons");
                var toastCard=cards[toastIdx];
                var toastCapsule=Descendants<Border>(toastCard.Part).Single(b=>b.Height==42 && b.CornerRadius.TopLeft==21);
                var toastCaption=Descendants<TextBlock>(toastCapsule).Single();
                var cycleBtn=Descendants<Button>(toastCard.Part).Single(b=>Equals(b.Content,"切换模拟输出"));
                string initialToast=toastCaption.Text;
                Check(toastCard.Row.Visibility==Visibility.Visible && toastCapsule.ActualWidth>=208 &&
                    toastCapsule.BorderThickness==new Thickness(1) &&
                    toastCapsule.Background is SolidColorBrush tbg && tbg.Color==ProtocolTheme.CapsuleSurface(dark) &&
                    toastCapsule.BorderBrush is SolidColorBrush tbb && tbb.Color==ProtocolTheme.CapsuleBorder(dark) &&
                    initialToast.StartsWith("输出 · ",StringComparison.Ordinal),
                    $"toast capsule preview matches theme {initialToast}");
                Click(cycleBtn);await Task.Delay(40);
                Check(toastCaption.Text!=initialToast && toastCaption.Text.StartsWith("输出 · ",StringComparison.Ordinal),
                    "toast preview cycles output mode: "+toastCaption.Text);
                for(int step=1;step<Dashboard.OverviewModes.Length;step++)Click(cycleBtn);
                await Task.Delay(40);
                Check(toastCaption.Text==initialToast,"toast preview cycles back cleanly");
            }
            if(i==5){
                var surfaceCard=cards[surfaceIdx];
                var cardBorder=Descendants<Border>(surfaceCard.Part).First(b=>b.CornerRadius.TopLeft==14);
                var dockBorder=Descendants<Border>(surfaceCard.Part).First(b=>b.Height==40 && b.CornerRadius.TopLeft==20);
                var quickBtn=Descendants<Button>(surfaceCard.Part).Single(b=>Equals(b.Content,"快捷面板"));
                var fullBtn=Descendants<Button>(surfaceCard.Part).Single(b=>Equals(b.Content,"完整面板"));
                Check(surfaceCard.Row.Visibility==Visibility.Visible && cardBorder.BorderThickness==new Thickness(1) &&
                    ReferenceEquals(cardBorder.BorderBrush,cardStroke) && dockBorder.BorderThickness==new Thickness(1) &&
                    ReferenceEquals(dockBorder.Background,app.compact.CompactDockPill.Background) &&
                    quickBtn.Height==40 && fullBtn.Height==40 && quickBtn.CornerRadius.TopLeft==20 && fullBtn.CornerRadius.TopLeft==20 &&
                    (highContrast || quickBtn.BorderThickness==new Thickness(0) && fullBtn.BorderThickness==new Thickness(0)),
                    "Card/DockPill/QuickAction previews aligned with Main App");
                var darkSample=Color.FromArgb(255,0x1E,0x62,0xD8);
                var lightSample=Color.FromArgb(255,0xF5,0xD5,0x47);
                accentPicker!.Color=darkSample;await Task.Delay(30);
                CheckPalette(darkSample,"picker-dark"+suffix);
                accentPicker.Color=lightSample;await Task.Delay(30);
                CheckPalette(lightSample,"picker-light"+suffix);
                accentPicker.Color=app.Accent;await Task.Delay(30);
                CheckPalette(app.Accent,"picker-restore"+suffix);
            }
            await capture("gallery-"+i+suffix);
        }
        ShowIndex();search.Text="AxisPreview";await Task.Delay(120);
        Check(tiles.Count(c=>c.Visibility==Visibility.Visible)==1,"type search");
        int found=tiles.FindIndex(c=>c.Visibility==Visibility.Visible);
        Click(tiles[found]);await Task.Delay(140);
        Check(detail==found && cards.Count(c=>c.Row.Visibility==Visibility.Visible)==1,"open isolated component");
        await capture("gallery-detail"+suffix);
        sources[found].IsExpanded=true;await Task.Delay(120);
        Check(sources[found].Content is TextBlock code && code.Text.Contains("AxisPreview"),"embedded C# example");
        sources[found].IsExpanded=false;
        BackToList();Check(detail<0 && search.Text=="AxisPreview","return to filtered index");
        search.Text="";ShowGroup(1);await Task.Delay(140);
        Inspect(orbIdx);SelectMode(1);await Task.Delay(350);
        for(int i=0;i<inputModels.Items.Count;i++){
            inputModels.SelectedIndex=i;
            string name=(string)inputModels.SelectedItem;
            Check(highContrast || hero.InputMatches(name),"input color and vector glyph "+name);
            await capture("gallery-input-"+i+suffix);
        }
        inputModels.SelectedIndex=1;SelectMode(0);await Task.Delay(570);
        Check(highContrast || hero.SingleRing && hero.OutputAccent==ProtocolTheme.DS5,"DualSense direct is blue");
        await capture("gallery-input-direct"+suffix);
        inputModels.SelectedIndex=0;SelectMode(1);await Task.Delay(510);await capture("gallery-orb"+suffix);
        BackToList();Check(group.SelectedIndex==2 && !indexVisible,"return to category");
        ShowIndex();
        notes.First().Value.Text="标注";Check(Notes().Contains("标注"),"export text");
        notes.First().Value.Text="";search.Text="";SelectMode(1);WheelCommand(WheelGesture.Select);
        await Task.Delay(150);
    }
}
