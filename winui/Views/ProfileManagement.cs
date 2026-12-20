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

namespace D2X;

public sealed partial class Dashboard
{
    MenuFlyout? activePlanMenu;
    void CopyPlan(Profile plan){
        if(!app.Config.Profiles.Any(p=>ReferenceEquals(p,plan)))return;
        string name;
        int number=1;
        do{
            string suffix=number==1?" · 副本":" · 副本 "+number;
            int length=Math.Min(plan.Title.Length,Profile.MaxNameLength-suffix.Length);
            if(length>0 && char.IsHighSurrogate(plan.Title[length-1]))length--;
            name=plan.Title[..length]+suffix;
            number++;
        }while(app.Config.Profiles.Exists(p=>p.Title==name));
        var copy=plan.Copy() with{LayoutId=Guid.NewGuid(),Name=name,Exe="",AdditionalApps=[],AppTiming=new(StringComparer.OrdinalIgnoreCase),Detached=true};
        app.Config.Profiles.Add(copy);
        app.Reload(app.index);
        app.Change();
        if(app.Config.Profiles.Count>6){app.Select(app.Config.Profiles.Count-1);Navigate(OutputPage);}
    }
    void StyleProfileMenu(MenuFlyout menu,Button anchor){
        double below=Root.ActualHeight-anchor.TransformToVisual(Root).TransformPoint(default).Y-anchor.ActualHeight-20;
        double above=anchor.TransformToVisual(Root).TransformPoint(default).Y-20;
        bool up=below<145 && above>below;
        menu.Placement=up?Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.TopEdgeAlignedLeft:
            Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft;
        var style=new Style(typeof(MenuFlyoutPresenter));
        style.Setters.Add(new Setter(CornerRadiusProperty,new CornerRadius(14)));
        style.Setters.Add(new Setter(FontFamilyProperty,FontFamily));
        style.Setters.Add(new Setter(MaxHeightProperty,Math.Clamp(up?above:below,68,480)));
        style.Setters.Add(new Setter(MinWidthProperty,Math.Max(210,anchor.ActualWidth)));
        if(!access.HighContrast){
            var fill=ActualTheme==ElementTheme.Dark?Windows.UI.Color.FromArgb(255,43,43,45):Windows.UI.Color.FromArgb(255,250,250,250);
            style.Setters.Add(new Setter(BackgroundProperty,new SolidColorBrush(fill)));
        }
        menu.MenuFlyoutPresenterStyle=style;
    }

    static MenuFlyoutItem[] MenuActions(MenuFlyout menu)=>menu.Items.OfType<MenuFlyoutItem>()
        .Where(i=>i.IsEnabled && i.Visibility==Visibility.Visible).ToArray();
    void FocusMenuItem(MenuFlyout menu,int index){
        if(!UsingPad || !menu.IsOpen)return;
        var items=MenuActions(menu);
        if(items.Length==0)return;
        var item=items[Math.Clamp(index,0,items.Length-1)];
        if(!access.HighContrast){
            item.CornerRadius=new(ControlMetrics.Radius);
            item.FocusVisualMargin=new(-3);
            item.FocusVisualPrimaryThickness=new(1.5);
            item.FocusVisualSecondaryThickness=new(0);
            item.FocusVisualPrimaryBrush=new SolidColorBrush(app.Accent);
        }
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

    System.Threading.Tasks.Task DeleteCurrent()=>DeletePlan(Edited);
    async System.Threading.Tasks.Task DeletePlan(Profile target,Button? owner=null){
        if(target.Global || !await Confirm("删除方案",$"删除「{target.Title}」及其全部应用绑定和按键设置？此操作无法撤销。",owner))return;
        RemovePlan(target,false);
    }
    (Settings config,Profile plan,int position)? removedPlan;
    void RemovePlan(Profile target,bool undoable){
        if(target.Global || App.GalleryMode)return;
        int pos=app.Config.Profiles.FindIndex(p=>ReferenceEquals(p,target));
        if(pos<=0)return;
        int next=app.index==pos?0:app.index>pos?app.index-1:app.index;
        if(undoable)removedPlan=(app.Config,target,pos);
        app.Config.Profiles.RemoveAt(pos);
        app.Reload(next);app.Change();
        if(UsingPad)FocusItem(Tab==OverviewPage?ActiveLink:Bind);
    }
    void UndoRemovedPlan(){
        if(app.Busy || removedPlan is not {} item || !ReferenceEquals(item.config,app.Config))return;
        var profiles=app.Config.Profiles;
        if(item.plan.Apps.Any(path=>app.Config.Owner(path)>=0) || profiles.Any(p=>p.LayoutId==item.plan.LayoutId))return;
        int index=Math.Min(item.position,profiles.Count);
        profiles.Insert(index,item.plan);
        removedPlan=null;app.Reload(index);app.Change();
        if(UsingPad)FocusHome();
    }
    async System.Threading.Tasks.Task UnbindApp(string? path){
        if(path==null || !await Confirm("解除绑定",$"从「{Edited.Title}」移除 {ApplicationNames.For(path)}？方案设置会保留。\n{ApplicationNames.Folder(path)}"))return;
        Edited.Detach(path);
        if(Edited.Detached && ReferenceEquals(app.active,Edited))app.ClearManual();
        app.Reload(app.index);app.Change();
        if(UsingPad)FocusItem(Bind);
    }
    string? displayedApps;
    void ConfigureTiming(PageComboBox picker){
        picker.ItemsSource=new[]{"仅在前台时生效","启动即生效，直到退出"};
        picker.SelectionChanged+=(_,_)=>{
            if(syncing || picker.SelectedIndex<0 || picker.Tag is not string path || !Edited.Includes(path))return;
            bool keep=picker.SelectedIndex==1;
            if(Edited.RunsInBackground(path,app.Config.KeepRunning)==keep)return;
            Edited.AppTiming[path]=keep;
            app.Change();
        };
    }
    void SyncTiming(PageComboBox picker,string path){
        picker.Tag=path;
        Describe(picker,ApplicationNames.For(path)+" · 生效时机");
        picker.SelectedIndex=Edited.RunsInBackground(path,app.Config.KeepRunning)?1:0;
    }
    void SyncBindings(){
        string key=Edited.AppHint;
        var first=Edited.Apps.FirstOrDefault();
        BoundApp.Visibility=Visibility.Visible;
        BoundApp.Text=first!=null?ApplicationNames.For(first):Edited.Global?"所有未单独绑定的应用":"未绑定应用";
        ToolTipService.SetToolTip(BoundApp,first==null?null:ApplicationNames.Folder(first));
        Remove.Visibility=Lifetime.Visibility=first==null?Visibility.Collapsed:Visibility.Visible;
        if(first!=null){
            SyncTiming(Lifetime,first);
            AutomationProperties.SetName(Remove,"解除绑定 "+BoundApp.Text);
        }else Lifetime.Tag=null;
        if(displayedApps!=key){
            displayedApps=key;
            ExtraBindings.Children.Clear();
            foreach(var path in Edited.Apps.Skip(1)){
                var row=new Grid{ColumnSpacing=8};
                row.ColumnDefinitions.Add(new());row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
                var info=new Grid{ColumnSpacing=10};
                info.ColumnDefinitions.Add(new(){Width=GridLength.Auto});info.ColumnDefinitions.Add(new());
                info.Children.Add(new FontIcon{Glyph="\uE737",FontSize=16});
                var file=new TextBlock{Text=ApplicationNames.For(path),VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
                ToolTipService.SetToolTip(file,ApplicationNames.Folder(path));
                Grid.SetColumn(file,1);info.Children.Add(file);row.Children.Add(info);
                var timing=new PageComboBox{FontFamily=FontFamily,Width=Lifetime.Width,Tag=path};
                ConfigureTiming(timing);
                Grid.SetColumn(timing,1);row.Children.Add(timing);
                var remove=ControlMetrics.Command("解除绑定");
                remove.FontFamily=FontFamily;remove.MinWidth=Remove.MinWidth;
                AutomationProperties.SetName(remove,"解除绑定 "+file.Text);
                remove.Click+=async (_,_)=>await Guard(()=>UnbindApp(path));
                Grid.SetColumn(remove,2);row.Children.Add(remove);ExtraBindings.Children.Add(row);
            }
            ExtraBindings.Visibility=ExtraBindings.Children.Count>0?Visibility.Visible:Visibility.Collapsed;
        }
        foreach(Grid row in ExtraBindings.Children){
            var picker=(PageComboBox)row.Children[1];
            SyncTiming(picker,(string)picker.Tag);
        }
    }
    Profile? managerActive;
    void SyncManager(){
        var profiles=app.Config.Profiles;
        managerActive=app.active;
        bool canUndo=removedPlan is {} undo && ReferenceEquals(undo.config,app.Config);
        UndoDrop.Visibility=canUndo?Visibility.Visible:Visibility.Collapsed;
        if(canUndo && removedPlan is {} last){
            UndoDrop.IsEnabled=!last.plan.Apps.Any(path=>app.Config.Owner(path)>=0)
                && !profiles.Any(p=>p.LayoutId==last.plan.LayoutId);
            ToolTipService.SetToolTip(UndoDrop,UndoDrop.IsEnabled?"恢复「"+last.plan.Title+"」":"请先解除重复的应用绑定");
        }
        DeleteSelection.IsEnabled=app.index!=0;
        ManagerHeading.Text=$"所有方案 · {profiles.Count}";
        while(ProfileRows.Children.Count>profiles.Count)ProfileRows.Children.RemoveAt(ProfileRows.Children.Count-1);
        for(int i=0;i<profiles.Count;i++){
            var profile=profiles[i];
            if(ProfileRows.Children.Count==i)ProfileRows.Children.Add(CreateProfileRow(i));
            var row=(Button)ProfileRows.Children[i];
            var grid=(Grid)row.Content;
            bool selected=i==app.index;
            string file=i==0?"全局":ApplicationNames.For(profile.Exe);
            string status=profile==managerActive?(app.Manual?"手动生效":"当前生效"):"";
            if(selected)row.Background=ToolSelectionBrush;else if(access.HighContrast)row.ClearValue(BackgroundProperty);
            else row.Background=ControlMetrics.Pill(app.Dark);
            ((FontIcon)grid.Children[0]).Glyph=selected?"\uE73E":i==0?"\uE80F":"\uE7FC";
            ((TextBlock)grid.Children[1]).Text=profile.Title;
            ((TextBlock)grid.Children[2]).Text=profile.Detached?"未绑定应用":
                profile.AdditionalApps.Length>0?$"{profile.Apps.Count()} 个应用"+(i==0?"及未绑定的应用":""):
                i==0?"所有未绑定的应用":profile.Title==file?Path.GetDirectoryName(profile.Exe):file;
            ((TextBlock)grid.Children[3]).Text=OutputName(profile.Mode);
            ((TextBlock)grid.Children[4]).Text=status;
            AutomationProperties.SetName(row,$"{profile.Title}，{file}，{OutputName(profile.Mode)}，{status}");
            AutomationProperties.SetItemStatus(row,selected?"正在编辑":"");
            string help="双击生效 · 右键或手柄 → 管理"+(app.General.Buttons[Shortcut.Listen]==1?" · 手柄短按 □ 生效":"");
            AutomationProperties.SetHelpText(row,help);
            ToolTipService.SetToolTip(row,profile.AppHint==""?help:string.Join("\n",profile.Apps.Select(ApplicationNames.For))+"\n"+help);
        }
    }
    internal void ApplyManagerProfile(int index){
        if(app.Busy || Tab!=OutputPage || index<0 || index>=app.Config.Profiles.Count)return;
        ActivateScheme(app.Config.Profiles[index]);
        SyncManager();
    }
    Button? managerMenuOwner;
    void ShowManagerMenu(Button row,int index,Windows.Foundation.Point? point=null){
        if(app.Busy || index<0 || index>=app.Config.Profiles.Count)return;
        if(app.index!=index)app.Select(index);
        managerMenuOwner=row;
        if(point is {} at)PlanToolsMenu.ShowAt(row,at);
        else PlanToolsMenu.ShowAt(row);
    }
    Button CreateProfileRow(int index){
        var grid=new Grid{ColumnSpacing=12};
        foreach(var width in new[]{new GridLength(18),new GridLength(1,GridUnitType.Star),new GridLength(1,GridUnitType.Star),new GridLength(132),new GridLength(76)})
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=width});
        grid.Children.Add(new FontIcon{FontSize=15});
        for(int i=1;i<=4;i++){
            var label=new TextBlock{VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
            if(i==2 || i==4)label.Style=(Style)Resources["Minor"];
            Grid.SetColumn(label,i);
            grid.Children.Add(label);
        }
        var row=new Button{FontFamily=FontFamily,Content=grid,HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch,
            Height=ControlMetrics.RowHeight,CornerRadius=new(ControlMetrics.Radius),BorderThickness=access.HighContrast?new(1):new(0),Padding=new(12,0,12,0),Style=(Style)Application.Current.Resources["SubtleButtonStyle"]};
        row.IsDoubleTapEnabled=true;
        row.AddHandler(DoubleTappedEvent,new Microsoft.UI.Xaml.Input.DoubleTappedEventHandler((_,e)=>{
            e.Handled=true;
            ApplyManagerProfile(index);
        }),true);
        row.ContextRequested+=(_,e)=>{
            if(app.Busy || index>=app.Config.Profiles.Count)return;
            e.Handled=true;
            ShowManagerMenu(row,index,e.TryGetPosition(row,out var point)?point:null);
        };
        row.KeyDown+=(_,e)=>{
            if(e.Key!=Windows.System.VirtualKey.Enter)return;
            e.Handled=true;
            ApplyManagerProfile(index);
        };
        row.Click+=(_,_)=>{
            if(index>=app.Config.Profiles.Count)return;
            if(app.index!=index)app.Select(index);
            UpdateLayout();
            if(UsingPad)FocusItem(Bind);
        };
        return row;
    }
}
