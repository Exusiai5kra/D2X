using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace D2X;
internal sealed class GamePicker : CommandDialog
{
    internal sealed record Entry(string Exe,string Title,bool Windowed,bool Bound){
        public string Caption=>ApplicationNames.For(Exe);
        public string Status=>Bound?"已绑定":Windowed?"":"后台";
        public string Details=>Caption+Environment.NewLine+ApplicationNames.Folder(Exe);
    }
    readonly HashSet<string> bound;
    Entry[] entries=[];

    internal readonly TextBox Query=new(){PlaceholderText="搜索应用名、标题或路径",MinWidth=0,MinHeight=ControlMetrics.CommandHeight,HorizontalAlignment=HorizontalAlignment.Stretch};
    internal readonly CheckBox BackgroundApps=new(){Content="显示后台应用",MinWidth=0};
    internal readonly Button RefreshButton=new(){
        HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
        HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center,
        Width=ControlMetrics.Icon,Height=ControlMetrics.Icon,MinWidth=0,Padding=new(0),CornerRadius=new(ControlMetrics.Icon/2)
    };
    readonly FontIcon refreshIcon=new(){Glyph="\uE72C",FontSize=16};
    readonly ProgressRing progress=new(){Width=18,Height=18,IsActive=false,Visibility=Visibility.Collapsed};
    internal FrameworkElement RefreshGlyph=>busy?progress:refreshIcon;
    internal void RefreshState(bool reading){
        busy=reading;
        RefreshButton.IsEnabled=!reading;
        refreshIcon.Visibility=reading?Visibility.Collapsed:Visibility.Visible;
        progress.Visibility=reading?Visibility.Visible:Visibility.Collapsed;
        progress.IsActive=reading;
    }
    internal readonly TextBlock CountLabel=new(){Text="读取中…",VerticalAlignment=VerticalAlignment.Center,FontSize=12,Opacity=.75,TextTrimming=TextTrimming.CharacterEllipsis};
    internal readonly ListView Rows=new(){Height=218,SelectionMode=ListViewSelectionMode.Single};
    internal string? SelectedPath= null;
    bool closed,busy,initialPadFocus;
    string fullscreen;
    bool padMode;
    readonly KeyLine hints=KeyLine.Hint(4,5,"选择",1,"确认",2,"返回");
    internal bool Creating {get;}
    internal GamePicker(Settings config,string fullscreen="",bool pad=false,bool create=false){
        Creating=create;
        hints.Visibility=Visibility.Collapsed;
        initialPadFocus=padMode=pad;
        this.fullscreen=fullscreen;
        bound=new(config.Profiles.SelectMany(p=>p.Apps),StringComparer.OrdinalIgnoreCase);
        var title=new TextBlock{Text=create?"新建方案":"添加应用",FontSize=create?13:20,
            FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center};
        if(create){
            var header=new Grid{ColumnSpacing=7};
            header.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            header.ColumnDefinitions.Add(new());header.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            header.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse{Width=8,Height=8,
                Fill=(Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AccentFillColorDefaultBrush"]});
            header.Children.Add(new StackPanel{Orientation=Orientation.Horizontal,Spacing=10,Children={title,hints}});
            Grid.SetColumn((FrameworkElement)header.Children[1],1);
            var chevron=new FontIcon{Glyph="\uE70E",FontSize=11,Opacity=.7,VerticalAlignment=VerticalAlignment.Center};
            Grid.SetColumn(chevron,2);header.Children.Add(chevron);
            var close=new Button{Content=header,HorizontalAlignment=HorizontalAlignment.Stretch,
                HorizontalContentAlignment=HorizontalAlignment.Stretch,Height=ControlMetrics.CommandHeight,
                BorderThickness=new(0),CornerRadius=new(ControlMetrics.Radius),Padding=new(8,0,8,0),
                Style=(Style)Application.Current.Resources["SubtleButtonStyle"]};
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(close,"收起新建方案");
            close.Click+=(_,_)=>Hide();
            Title=close;
        }else Title=new StackPanel{Orientation=Orientation.Horizontal,Spacing=14,Children={title,hints}};
        PrimaryButtonText=create?"选择游戏":"添加";SecondaryButtonText="浏览文件";CloseButtonText="取消";IsPrimaryButtonEnabled=false;
        DefaultButton=ContentDialogButton.Primary;
        ControlMetrics.RoundIcon(RefreshButton);
        RefreshButton.Style=(Style)Application.Current.Resources["SubtleButtonStyle"];
        RefreshButton.Content=new Grid{Children={refreshIcon,progress}};
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(RefreshButton,"刷新应用列表");
        ToolTipService.SetToolTip(RefreshButton,"刷新应用列表 (F5)");
        // Keep the entire TextBox row free for its focus border and built-in clear button.
        var options=new Grid{ColumnSpacing=8};
        options.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        options.ColumnDefinitions.Add(new());
        options.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        Grid.SetColumn(CountLabel,1);
        Grid.SetColumn(BackgroundApps,2);
        BackgroundApps.VerticalAlignment=VerticalAlignment.Center;
        options.Children.Add(RefreshButton);
        options.Children.Add(CountLabel);
        options.Children.Add(BackgroundApps);
        Content=new StackPanel{Spacing=8,Children={Query,options,Rows}};
        AddHandler(PointerPressedEvent,new Microsoft.UI.Xaml.Input.PointerEventHandler((_,_)=>PadMode(false)),true);
        AddHandler(KeyDownEvent,new Microsoft.UI.Xaml.Input.KeyEventHandler((_,_)=>PadMode(false)),true);
        RefreshButton.Click+=async (_,_)=>await Refresh();
        Query.TextChanged+=(_,_)=>Filter();
        BackgroundApps.Click+=(_,_)=>Filter();
        // Filtering, fullscreen detection and pad navigation also select rows.
        // Only an explicit item click should commit a binding.
        if(!create){
            Rows.IsItemClickEnabled=true;
            Rows.ItemClick+=(_,e)=>{
                // WinUI can report the row or its content as the clicked item.
                if(closed || e.ClickedItem is not FrameworkElement {Tag:Entry entry})return;
                SelectedPath=entry.Exe;
                Accepted=true;
                Hide();
            };
        }
        Rows.SelectionChanged+=(_,_)=>{
            if(closed)return;
            var item=(Rows.SelectedItem as ListViewItem)?.Tag as Entry;
            SelectedPath=item?.Exe;IsPrimaryButtonEnabled=item!=null;
            PrimaryButtonText=create?(item?.Bound==true?"选择方案":"新建方案"):"添加";
        };
        KeyDown+=async (_,e)=>{if(e.Key==VirtualKey.F5){e.Handled=true;await Refresh();}};
        // In a shared window the dialog can open before its search box loads.
        // Wait for both the first focus and the initial list, in either order.
        bool ready=false;
        void FocusWhenReady(){
            if(!ready || !initialPadFocus || closed || !Query.IsLoaded || XamlRoot==null)return;
            if(!ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(XamlRoot),Query))return;
            DispatcherQueue.TryEnqueue(()=>{
                if(initialPadFocus && !closed && Query.IsLoaded && XamlRoot!=null &&
                    ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(XamlRoot),Query))FocusList();
            });
        }
        if(pad){
            Query.GotFocus+=(_,_)=>FocusWhenReady();
            Query.LostFocus+=(_,_)=>initialPadFocus=false;
        }
        Opened+=async (_,_)=>{
            Query.Focus(FocusState.Programmatic);
            if(!App.Testing)await Refresh(opening:true);
            ready=true;
            FocusWhenReady();
        };
        Closing+=(_,_)=>{initialPadFocus=false;closed=true;};
        Closed+=(_,_)=>closed=true;
    }
    void PadMode(bool enabled){
        initialPadFocus=false;
        padMode=enabled;
        hints.Visibility=enabled?Visibility.Visible:Visibility.Collapsed;
    }
    void FocusList(int? index=null){
        PadMode(true);
        if(Rows.Items.Count==0){BackgroundApps.Focus(FocusState.Keyboard);return;}
        Rows.SelectedIndex=Math.Clamp(index??Rows.SelectedIndex,0,Rows.Items.Count-1);
        var row=(ListViewItem)Rows.SelectedItem;
        Rows.ScrollIntoView(row);
        Rows.UpdateLayout();
        row.Focus(FocusState.Keyboard);
    }

    internal void PadPress(int key){
        initialPadFocus=false;
        if(closed || XamlRoot==null)return;
        if(key==2){Hide();return;}
        if(busy)return;
        if(!padMode){FocusList();return;}
        var focus=Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(XamlRoot) as Control;
        var actions=new[]{Command("PrimaryButton"),Command("SecondaryButton"),Command("CloseButton")}
            .OfType<Button>().Where(b=>b.IsEnabled && b.Visibility==Visibility.Visible).ToArray();
        int slot=Array.FindIndex(actions,b=>b==focus);
        if(slot>=0){
            if(key==4)FocusList();
            if(key is 6 or 7)actions[Math.Clamp(slot+(key==6?-1:1),0,actions.Length-1)].Focus(FocusState.Keyboard);
            if(key==1)((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)
                new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(actions[slot])).Invoke();
            return;
        }
        if(Title is Button collapse){
            if(focus==collapse){
                if(key==1)Hide();
                if(key==5)Query.Focus(FocusState.Keyboard);
                return;
            }
            if(focus==Query && key==4){collapse.Focus(FocusState.Keyboard);return;}
        }
        if(focus==RefreshButton || focus==BackgroundApps || focus==Query){
            if(key==4)Query.Focus(FocusState.Keyboard);
            if(key==6 || key==5 && focus==Query)RefreshButton.Focus(FocusState.Keyboard);
            if(key==7)BackgroundApps.Focus(FocusState.Keyboard);
            if(key==5 && focus!=Query){
                if(Rows.Items.Count>0)FocusList(0);
                else actions.FirstOrDefault()?.Focus(FocusState.Keyboard);
            }
            if(key==1 && focus==RefreshButton)_=Refresh();
            if(key==1 && focus==BackgroundApps){BackgroundApps.IsChecked=BackgroundApps.IsChecked!=true;Filter();}
            if(key==1 && focus==Query)FocusList();
            return;
        }
        if(focus is not ListViewItem){FocusList();return;}
        if(key==1 && SelectedPath!=null){Accepted=true;Hide();return;}
        if(key==4 && Rows.SelectedIndex==0){RefreshButton.Focus(FocusState.Keyboard);return;}
        if(key==5 && Rows.SelectedIndex==Rows.Items.Count-1){actions.FirstOrDefault()?.Focus(FocusState.Keyboard);return;}
        if(key is 4 or 5)FocusList(Rows.SelectedIndex+(key==4?-1:1));
    }
    // The saved path must agree with the foreground matcher, including for duplicate names.
    static bool Candidate(string path)=>!string.IsNullOrEmpty(path) && Path.IsPathFullyQualified(path) &&
        path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) &&
        !Path.GetFileName(path).Equals("D2X.exe",StringComparison.OrdinalIgnoreCase) &&
        !Path.GetFileName(path).Equals("D2X.UI.exe",StringComparison.OrdinalIgnoreCase);
    internal static string[] ScanWindows(){
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(int pid in FullscreenApp.WindowOwners()){
            string path=Native.ImagePath(pid);
            if(Candidate(path) && seen.Add(path))_=ApplicationNames.For(path);
        }
        return seen.ToArray();
    }
    internal Entry[] Scan(){
        var results=new List<Entry>();
        var windows=FullscreenApp.WindowOwners();
        using var current=Process.GetCurrentProcess();
        int session=current.SessionId;
        foreach(var process in Process.GetProcesses()){
            using(process){
                try{
                    if(process.Id==Environment.ProcessId || process.SessionId!=session)continue;
                    string path=Native.ImagePath(process.Id);
                    if(!Candidate(path))continue;
                    bool window=windows.Contains(process.Id);
                    string title=window?process.MainWindowTitle.Trim():"";
                    _=ApplicationNames.For(path);
                    results.Add(new(path,title,window,bound.Contains(path)));
                }catch(Exception ex) when(ex is Win32Exception or InvalidOperationException or NotSupportedException or ArgumentException){
                    // The process exited or Windows denied access to the image path.
                }
            }
        }
        return results.ToArray();
    }

    async Task Refresh(bool opening=false){
        if(App.GalleryMode){Filter(true);return;}
        if(busy || closed)return;
        RefreshState(true);CountLabel.Text="读取中…";
        try{
            var (result,detected)=await Task.Run(()=>(Scan(),FullscreenApp.Find()));
            if(!closed){
                fullscreen=detected;
                entries=result;
                Filter(true);
                if(padMode && !opening)FocusList();
            }
        }catch(Exception){CountLabel.Text="请从文件选择";}
        finally{RefreshState(false);}
    }
    internal void Populate(Entry[] data){entries=data;Filter(true);}
    internal void Filter(bool refreshed=false){
        var term=Query.Text.Trim();
        string? previous=refreshed?fullscreen:SelectedPath;
        bool IsFullscreen(Entry item)=>item.Exe.Equals(fullscreen,StringComparison.OrdinalIgnoreCase);
        var items=entries.Where(i=>(i.Windowed || IsFullscreen(i) || BackgroundApps.IsChecked==true) &&
            (i.Caption.Contains(term,StringComparison.OrdinalIgnoreCase) || i.Exe.Contains(term,StringComparison.OrdinalIgnoreCase) || i.Title.Contains(term,StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(i=>i.Windowed).ThenByDescending(i=>i.Title.Length>0)
            .DistinctBy(i=>i.Exe,StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(IsFullscreen).ThenByDescending(i=>i.Windowed).ThenBy(i=>i.Caption,StringComparer.CurrentCultureIgnoreCase).ToArray();
        Rows.Items.Clear();
        CountLabel.Text=items.Length>0?$"{items.Length} 个程序":"无匹配程序";
        var contrast=new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast;
        var fill=contrast?null:ControlMetrics.Pill(RequestedTheme==ElementTheme.Dark);
        foreach(var entry in items){
            var text=new StackPanel{Tag=entry,Spacing=2,Margin=new(0,6,0,6)};
            string label=IsFullscreen(entry)?(entry.Bound?"当前全屏 · 已绑定":"当前全屏"):entry.Status;
            text.Children.Add(new TextBlock{Text=(label==""?"":"["+label+"] ")+entry.Caption,
                FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis});
            text.Children.Add(new TextBlock{Text=ApplicationNames.Folder(entry.Exe),FontSize=12,Opacity=.75,TextTrimming=TextTrimming.CharacterEllipsis});
            var row=new ListViewItem{FontFamily=FontFamily,Tag=entry,Content=text,MinHeight=ControlMetrics.RowHeight,Margin=new(0,2,0,2),HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new(12,2,12,2),CornerRadius=new(ControlMetrics.Radius)};
            if(fill!=null){
                row.Background=fill;
                row.SizeChanged+=(_,e)=>row.CornerRadius=new(e.NewSize.Height/2);
            }
            ToolTipService.SetToolTip(row,entry.Details);
            if(Creating)row.DoubleTapped+=(_,_)=>{SelectedPath=entry.Exe;Accepted=true;Hide();};
            Rows.Items.Add(row);
            if(entry.Exe.Equals(previous,StringComparison.OrdinalIgnoreCase) || (items.Length==1 && term!=""))Rows.SelectedItem=row;
        }
        // Keep the search field stationary while typing; refit only for fresh data.
        if(Creating && refreshed)HostCard?.Refresh();
        if(Rows.SelectedItem!=null)Rows.ScrollIntoView(Rows.SelectedItem);
    }
    internal bool Accepted;
}