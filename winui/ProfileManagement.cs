using System;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace ControllerHelper;

public sealed partial class Dashboard
{
    internal readonly MenuFlyout LiveMenu=new(){ShouldConstrainToRootBounds=true};
    void StyleProfileMenu(MenuFlyout menu,Button anchor){
        double below=Root.ActualHeight-anchor.TransformToVisual(Root).TransformPoint(default).Y-anchor.ActualHeight-20;
        var style=new Style(typeof(MenuFlyoutPresenter));
        style.Setters.Add(new Setter(FontFamilyProperty,FontFamily));
        style.Setters.Add(new Setter(MaxHeightProperty,Math.Clamp(below,132,480)));
        style.Setters.Add(new Setter(MinWidthProperty,Math.Max(210,anchor.ActualWidth)));
        if(!access.HighContrast){
            var fill=ActualTheme==ElementTheme.Dark?Windows.UI.Color.FromArgb(255,43,43,45):Windows.UI.Color.FromArgb(255,250,250,250);
            style.Setters.Add(new Setter(BackgroundProperty,new SolidColorBrush(fill)));
        }
        menu.MenuFlyoutPresenterStyle=style;
    }
    void ConnectLiveMenu(){
        LiveMenu.Placement=FlyoutPlacementMode.BottomEdgeAlignedLeft;
        LiveChoice.Flyout=LiveMenu;
        LiveMenu.Opening+=(_,_)=>{
            StyleProfileMenu(LiveMenu,LiveChoice);
            LiveMenu.Items.Clear();
            var follow=new MenuFlyoutItem{FontFamily=FontFamily,Text="自动切换游戏方案",Icon=new FontIcon{Glyph=app.AutomaticProfiles?"\uE73E":"\uE895"}};
            follow.Click+=(_,_)=>app.SetAutomaticProfiles(true);
            LiveMenu.Items.Add(follow);
            LiveMenu.Items.Add(new MenuFlyoutSeparator());
            foreach(var profile in app.Config.Profiles){
                bool active=ReferenceEquals(profile,app.active);
                var item=new MenuFlyoutItem{FontFamily=FontFamily,Text=profile.Title,Icon=new FontIcon{Glyph=active?"\uE73E":profile.Global?"\uE80F":"\uE7FC"}};
                ToolTipService.SetToolTip(item,(profile.Global?"全局方案":profile.AppHint)+"\n手动生效，绑定应用全部退出后解除");
                item.Click+=(_,_)=>app.UseProfile(profile);
                LiveMenu.Items.Add(item);
            }
            Turn(LiveChevron,0,180);
        };
        LiveMenu.Opened+=(_,_)=>FocusMenuItem(LiveMenu,app.AutomaticProfiles?0:1+Math.Max(0,app.Config.Profiles.FindIndex(p=>p==app.active)));
        LiveMenu.Closed+=(_,_)=>{Turn(LiveChevron,180,0);if(UsingPad)FocusItem(LiveChoice);};
    }
    static MenuFlyoutItem[] MenuActions(MenuFlyout menu)=>menu.Items.OfType<MenuFlyoutItem>()
        .Where(i=>i.IsEnabled && i.Visibility==Visibility.Visible).ToArray();
    void FocusMenuItem(MenuFlyout menu,int index){
        if(!UsingPad || !menu.IsOpen)return;
        var items=MenuActions(menu);
        if(items.Length==0)return;
        var item=items[Math.Clamp(index,0,items.Length-1)];
        item.Focus(FocusState.Keyboard);
        item.StartBringIntoView(new BringIntoViewOptions{AnimationDesired=false});
    }
    bool HandleMenu(MenuFlyout menu,int key,Control? focus){
        var items=MenuActions(menu);
        int pos=Array.FindIndex(items,i=>i==focus);
        if(key==2)menu.Hide();
        else if(key==1 && pos>=0)((IInvokeProvider)new MenuFlyoutItemAutomationPeer(items[pos])).Invoke();
        else if(key is >=4 and <=7)FocusMenuItem(menu,pos<0?0:pos+(key is 4 or 6?-1:1));
        return true;
    }

    async System.Threading.Tasks.Task DeleteCurrent(){
        if(app.index==0 || !await Confirm("删除方案",$"删除「{Edited.Title}」及其全部应用绑定和按键设置？此操作无法撤销。"))return;
        app.Config.Profiles.RemoveAt(app.index);
        app.Reload(0);app.Change();
        if(UsingPad)FocusItem(Bind);
    }
    async System.Threading.Tasks.Task UnbindApp(string? path){
        if(path==null || !await Confirm("解除绑定",$"从「{Edited.Title}」移除 {Path.GetFileName(path)}？方案设置会保留。\n{path}"))return;
        Edited.Detach(path);
        if(Edited.Detached && ReferenceEquals(app.active,Edited))app.ClearManual();
        app.Reload(app.index);app.Change();
        if(UsingPad)FocusItem(Bind);
    }
    string? displayedApps;
    void SyncBindings(){
        string key=Edited.AppHint;
        if(displayedApps==key)return;
        displayedApps=key;
        var first=Edited.Apps.FirstOrDefault();
        BoundApp.Visibility=Visibility.Visible;
        BoundApp.Text=first!=null?Path.GetFileName(first):Edited.Global?"所有未单独绑定的应用":"未绑定应用";
        ToolTipService.SetToolTip(BoundApp,first);
        Remove.Visibility=first==null?Visibility.Collapsed:Visibility.Visible;
        ExtraBindings.Children.Clear();
        foreach(var path in Edited.Apps.Skip(1)){
            var row=new Grid{ColumnSpacing=10};
            row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});row.ColumnDefinitions.Add(new());row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            row.Children.Add(new FontIcon{Glyph="\uE737",FontSize=16});
            var file=new TextBlock{Text=Path.GetFileName(path),VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
            ToolTipService.SetToolTip(file,path);
            Grid.SetColumn(file,1);row.Children.Add(file);
            var remove=new Button{FontFamily=FontFamily,Content="解除绑定",Width=Remove.Width,Height=Remove.Height};
            AutomationProperties.SetName(remove,"解除绑定 "+file.Text);
            remove.Click+=async (_,_)=>await Guard(()=>UnbindApp(path));
            Grid.SetColumn(remove,2);row.Children.Add(remove);ExtraBindings.Children.Add(row);
        }
        ExtraBindings.Visibility=ExtraBindings.Children.Count>0?Visibility.Visible:Visibility.Collapsed;
    }
    Profile? managerActive;
    void SyncManager(){
        var profiles=app.Config.Profiles;
        managerActive=app.active;
        DeleteSelection.IsEnabled=app.index!=0;
        ManagerHeading.Text=$"所有方案  ·  {profiles.Count}";
        OutputHeading.Text="方案输出  ·  "+Edited.Title;
        OutputHeading.TextTrimming=TextTrimming.CharacterEllipsis;
        ApplySelection.Content=app.Manual && managerActive==Edited?"恢复自动":"立即生效";
        while(ProfileRows.Children.Count>profiles.Count)ProfileRows.Children.RemoveAt(ProfileRows.Children.Count-1);
        for(int i=0;i<profiles.Count;i++){
            var profile=profiles[i];
            if(ProfileRows.Children.Count==i)ProfileRows.Children.Add(CreateProfileRow(i));
            var row=(Button)ProfileRows.Children[i];
            var grid=(Grid)row.Content;
            bool selected=i==app.index;
            string file=i==0?"全局":Path.GetFileName(profile.Exe);
            string status=profile==managerActive?(app.Manual?"手动生效":"当前生效"):"";
            if(selected)row.Background=RailSelectionBrush;else row.ClearValue(BackgroundProperty);
            ((FontIcon)grid.Children[0]).Glyph=selected?"\uE73E":i==0?"\uE80F":"\uE7FC";
            ((TextBlock)grid.Children[1]).Text=profile.Title;
            ((TextBlock)grid.Children[2]).Text=profile.Detached?"未绑定应用":
                profile.AdditionalApps.Length>0?$"{profile.Apps.Count()} 个应用"+(i==0?"及未绑定的应用":""):
                i==0?"所有未绑定的应用":profile.Title==file?Path.GetDirectoryName(profile.Exe):file;
            ((TextBlock)grid.Children[3]).Text=OutputName(profile.Mode);
            ((TextBlock)grid.Children[4]).Text=status;
            AutomationProperties.SetName(row,$"{profile.Title}，{file}，{OutputName(profile.Mode)}，{status}");
            AutomationProperties.SetItemStatus(row,selected?"正在编辑":"");
            ToolTipService.SetToolTip(row,i==0 && profile.AppHint==""?"编辑全局方案":profile.AppHint);
        }
    }
    Button CreateProfileRow(int index){
        var grid=new Grid{ColumnSpacing=12};
        foreach(var width in new[]{new GridLength(18),new GridLength(1,GridUnitType.Star),new GridLength(1,GridUnitType.Star),new GridLength(114),new GridLength(66)})
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=width});
        grid.Children.Add(new FontIcon{FontSize=15});
        for(int i=1;i<=4;i++){
            var label=new TextBlock{VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
            if(i==2 || i==4)label.Style=(Style)Resources["Minor"];
            Grid.SetColumn(label,i);
            grid.Children.Add(label);
        }
        var row=new Button{FontFamily=FontFamily,Content=grid,HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch,
            Height=40,Padding=new(10,0,10,0),Style=(Style)Application.Current.Resources["SubtleButtonStyle"]};
        row.Click+=(_,_)=>{
            if(index>=app.Config.Profiles.Count)return;
            if(app.index!=index)app.Select(index);
            UpdateLayout();
            if(UsingPad)FocusItem(Xbox);
            else OutputCard.StartBringIntoView(new BringIntoViewOptions{AnimationDesired=false});
        };
        return row;
    }
}
