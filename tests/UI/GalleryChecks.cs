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
    internal async Task Verify(TextWriter log,bool dark,Func<string,Task> capture){
        void Check(bool ok,string label){
            if(!ok)throw new Exception(label);
            log.WriteLine("PASS "+label);
        }
        static void Click(Button button){
            var peer=new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(button);
            ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer).Invoke();
        }
        string suffix=dark?"-dark":"";
        ShowIndex();Root.UpdateLayout();await Task.Delay(160);
        Check(tiles.Count==cards.Count && tiles.All(b=>b.ActualWidth>0),"complete component index");
        Check(tiles.All(b=>b.CornerRadius.TopLeft==14) && Math.Abs(search.ActualHeight-theme.ActualHeight)<1,
            "catalog cards and toolbar sizing");
        await capture("gallery-index"+suffix);
        Inspect(titles.IndexOf(MetricsTitle));Root.UpdateLayout();await Task.Delay(180);
        Check(compareButtons.Select((button,i)=>VisualTreeHelper.GetChild(button,0) is FrameworkElement face &&
            VisualStateManager.GetVisualStateGroups(face).Any(g=>g.CurrentState?.Name==commandStates[i])).All(ok=>ok),
            "native command states visible");
        Check(compareButtons.Count==4 && compareButtons.All(b=>Math.Abs(b.ActualHeight-40)<1 && b.CornerRadius.TopLeft==20),
            "command geometry in four states");
        await capture("gallery-metrics"+suffix);
        sources[detail].IsExpanded=true;await Task.Delay(100);
        Check(sources[detail].Content is TextBlock src && src.Text.Contains("ControlMetrics.QuickAction"),"geometry sample source");
        sources[detail].IsExpanded=false;BackToList();
        ShowGroup(0);Root.UpdateLayout();await Task.Delay(230);
        Check(cards.Count>=25 && cards.All(c=>c.Part.ActualWidth>0 && c.Part.ActualHeight>0),"all component groups laid out "+cards.Count);
        Check(app.full.RouteLinks.Children.Count==4 && app.full.ActiveLink.ActualWidth>0,"native scheme lines");
        foreach(var card in cards){
            var rect=card.Row.TransformToVisual(scroll).TransformBounds(new(0,0,card.Row.ActualWidth,card.Row.ActualHeight));
            if(rect.X< -1 || rect.Right>scroll.ActualWidth+1)throw new Exception($"{card.Title} outside {rect} viewport {scroll.ActualWidth}");
        }
        Check(scroll.ScrollableWidth<1,"no horizontal overflow "+scroll.ActualWidth);
        Check(journal.HasVisibleRows && axis.Live,"input and axes");
        await capture("gallery"+suffix);
        for(int i=0;i<6;i++){
            SelectMode(i);WheelCommand(WheelGesture.Select+i);
            Check(hero.MorphMode==Dashboard.OverviewModes[i] && wheel.LitIndex==i,"mode "+i);
        }
        wheel.HandleMouseWheel(-120);Check(rumble==60,"wheel adjustment");wheel.HandleMouseWheel(120);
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
                var map=app.full.Map!;
                Click(map.Rows[0]);await Task.Delay(120);
                Check(map.Choosing && map.Options.Count==25 && map.InlineVisible && map.Rows.All(b=>b.IsLoaded),"open inline mapping row");
                Click(map.Options[1]);await Task.Delay(120);
                Check(map.Reviewing && !map.Listening,"simulated input review");
                map.Back();map.Back();Check(!map.Detail,"return from review");
                scroll.ChangeView(null,0,null,true);await Task.Delay(100);
            }
            if(i==6){
                foreach(int n in new[]{0,1,3,4}){
                    Click(dialogs[n]);
                    for(int j=0;j<25 && openDialog?.IsLoaded!=true;j++)await Task.Delay(40);
                    Check(openDialog?.IsLoaded==true,"dialog "+n+" "+summary.Text);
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
                Check(flow.FlowEnabled==ProtocolVisual.Motion && palette[0].Items.Count==6 && palette[1].Items.Count==3,"interactive flow preview");
                if(tray!.Visibility==Visibility.Visible){Click(revealButton!);await Task.Delay(260);}
                Click(revealButton!);await Task.Delay(285);
                Check(tray.Width>=167 && tray.Clip==null && tray.IsHitTestVisible && revealButton!.Width==40 &&
                    ToolTipService.GetToolTip(revealButton) as string=="详细设置","single details button reveals five icons");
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
        Inspect(1);await Task.Delay(130);await capture("gallery-orb"+suffix);
        BackToList();Check(group.SelectedIndex==2 && !indexVisible,"return to category");
        ShowIndex();
        notes.First().Value.Text="标注";Check(Notes().Contains("标注"),"export text");
        notes.First().Value.Text="";search.Text="";SelectMode(1);WheelCommand(WheelGesture.Select);
        await Task.Delay(150);
    }
}
