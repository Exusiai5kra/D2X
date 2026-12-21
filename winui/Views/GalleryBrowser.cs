using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace D2X;

internal sealed partial class ComponentGallery
{
    readonly Grid catalog=new(){ColumnSpacing=12,RowSpacing=12};
    readonly List<Button> tiles=new(),inspectButtons=new();
    readonly List<Expander> sources=new();
    readonly List<string> titles=new();
    readonly TextBlock heading=Label("",26);
    readonly TextBlock subtitle=Label("",13);
    readonly StackPanel intro=new(){Spacing=4};
    readonly DualCircleOrb coverOrb=new(OrbSize.Core);
    readonly SolidColorBrush cover=new();
    readonly Border banner=new(){CornerRadius=new(14),Padding=new(20,16,20,16)};
    readonly Button back=new(){Content=new FontIcon{Glyph="\uE72B",FontSize=15},Style=(Style)Application.Current.Resources["SubtleButtonStyle"]};
    readonly string[] navIcons=["\uE80F","\uECA5","\uE7FC","\uE765","\uE9D9","\uE8BD","\uE71D","\uE8F2"];
    readonly List<FontIcon> navGlyphs=new();
    readonly List<TextBlock> navLabels=new();
    readonly string[] sampleLines=ReadSource();
    int priorMode=1,detail=-1,columns;
    double returnOffset;
    bool indexVisible=>group.SelectedIndex==0;

    static string[] ReadSource(){
        using var input=typeof(ComponentGallery).Assembly.GetManifestResourceStream("GallerySamples.cs");
        if(input==null)return [];
        using var reader=new StreamReader(input);
        return reader.ReadToEnd().Replace("\r","").Split('\n');
    }
    Expander SourcePanel(int line){
        // The embedded sample is compiled from this same file. Show the complete
        // enclosing builder so delegates and local helper functions are in scope.
        if(line<=0 || line>sampleLines.Length)return new Expander{Visibility=Visibility.Collapsed};
        int first=line-1,last=first;
        while(first>0 && !sampleLines[first].StartsWith("    void ",StringComparison.Ordinal))first--;
        if(sampleLines[line-1].Contains("Add(MetricsTitle,")){
            first=Array.FindIndex(sampleLines,s=>s.StartsWith("    FrameworkElement MetricSample(",StringComparison.Ordinal));
            last=first;
        }
        while(last<sampleLines.Length-1 && sampleLines[last]!="    }")last++;
        var view=new Expander{Header=$"C# 示例    ·    ComponentGallery.cs : {line}",
            HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch};
        view.Expanding+=(_,_)=>{
            if(view.Content!=null)return;
            var code=Label(string.Join("\n",sampleLines[first..(last+1)]),13);
            code.FontFamily=new FontFamily("Cascadia Mono, Consolas");
            code.IsTextSelectionEnabled=true;
            code.VerticalAlignment=VerticalAlignment.Top;
            view.Content=code;
        };
        return view;
    }

    void BuildShell(){
        Root.ColumnDefinitions.Add(new(){Width=new(192)});
        Root.ColumnDefinitions.Add(new());
        Root.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Root.RowDefinitions.Add(new());
        Root.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var brand=Label("Gallery",20);brand.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        var mark=new DualCircleOrb(OrbSize.Mini);
        paints.Add(d=>mark.Update("DualSense Edge",OutputMode.XInput,false,false,false,85,dark:d));
        var logo=Row(mark,brand);logo.Margin=new(12,0,0,0);
        Root.Children.Add(logo);
        var toolbar=new Grid{ColumnSpacing=8};
        toolbar.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        toolbar.ColumnDefinitions.Add(new());
        toolbar.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        toolbar.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        ControlMetrics.RoundIcon(back);
        back.Click+=(_,_)=>BackToList();
        ToolTipService.SetToolTip(back,"返回组件列表");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(back,"返回组件列表");
        search.Width=double.NaN;search.MaxWidth=410;search.MinHeight=ControlMetrics.CommandHeight;
        ControlMetrics.SetCommand(theme);
        search.PlaceholderText="搜索组件、控件名或功能";
        theme.Click+=(_,_)=>Theme(!night);
        var export=ActionButton("导出清单",Export);
        export.Style=(Style)Application.Current.Resources["AccentButtonStyle"];
        foreach(var control in new Control[]{back,search,theme,export}){
            Grid.SetColumn(control,toolbar.Children.Count);
            toolbar.Children.Add(control);
        }
        Grid.SetColumn(toolbar,1);Root.Children.Add(toolbar);
        for(int i=0;i<navIcons.Length;i++){
            var icon=new FontIcon{Glyph=navIcons[i],FontSize=16};
            var label=Label(i==0?"首页":groups[i-1]);
            var row=Row(icon,label);row.Spacing=12;row.Height=40;row.Margin=new(4,0,0,0);
            ToolTipService.SetToolTip(row,label.Text);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(row,label.Text);
            navGlyphs.Add(icon);navLabels.Add(label);group.Items.Add(row);
        }
        Grid.SetRow(group,1);Root.Children.Add(group);
        heading.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        subtitle.Opacity=.72;
        intro.Children.Add(heading);intro.Children.Add(subtitle);
        intro.Margin=new(2,3,0,5);
        banner.Background=cover;
        var lead=new Grid{ColumnSpacing=16};
        lead.ColumnDefinitions.Add(new());lead.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        var feature=Label("双圆与协议切换",19);feature.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        var tryIt=ActionButton("试用双圆",()=>Inspect(1));
        var metrics=ActionButton("圆角与间距",()=>Inspect(titles.IndexOf(MetricsTitle)));
        lead.Children.Add(new StackPanel{Spacing=8,VerticalAlignment=VerticalAlignment.Center,
            Children={feature,Label("点按切换直连，滚动切换输出。",13),Row(tryIt,metrics)}});
        var art=new Viewbox{Width=122,Height=104,Child=coverOrb,Margin=new(0,0,14,0)};
        Grid.SetColumn(art,1);lead.Children.Add(art);banner.Child=lead;
        entries.Children.Add(intro);entries.Children.Add(banner);entries.Children.Add(catalog);
        scroll.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        scroll.HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;
        scroll.SizeChanged+=(_,e)=>{
            entries.Width=Math.Max(1,e.NewSize.Width-4);
            int n=e.NewSize.Width>=815?3:e.NewSize.Width>=526?2:1;
            if(columns!=n){columns=n;ArrangeTiles();}
        };
        Root.SizeChanged+=(_,e)=>{
            bool narrow=e.NewSize.Width<925;
            Root.ColumnDefinitions[0].Width=new(narrow?58:192);
            brand.Visibility=narrow?Visibility.Collapsed:Visibility.Visible;
            foreach(var label in navLabels)label.Visibility=brand.Visibility;
        };
        scroll.Content=entries;Grid.SetRow(scroll,1);Grid.SetColumn(scroll,1);Root.Children.Add(scroll);
        Grid.SetRow(summary,2);Grid.SetColumn(summary,1);summary.Opacity=.72;Root.Children.Add(summary);
    }

    void Register(int index,string title,string code,Button inspect,Expander source){
        titles.Add(title);inspectButtons.Add(inspect);sources.Add(source);
        string key=code.Split("  ",StringSplitOptions.None)[0];
        var label=Label(title,14);label.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        var sub=Label(key,12);sub.Opacity=.67;sub.TextTrimming=TextTrimming.CharacterEllipsis;sub.MaxLines=1;
        var glyph=new FontIcon{Glyph=key switch{
            "PlanCallout"=>"\uE81E","DualCircleOrb"=>"\uEA3A","IdentityPair"=>"\uE8D2","ProtocolSwatch"=>"\uE790",
            "ControlMetrics"=>"\uE9E9","OutputWheel"=>"\uE7C1","QuickSchemeToggle"=>"\uE8FD","PageSlider"=>"\uE9E9","KeyLine"=>"\uE8EF",
            "BindingList"=>"\uE8AB","InputPreview"=>"\uE9D9","AdminIsland"=>"\uEA18","ThemeSurface"=>"\uE771",
            "ColorPicker"=>"\uE790","TextBlock"=>"\uE8D2",_=>navIcons[category+1]},FontSize=19};
        var layout=new Grid{ColumnSpacing=12};
        layout.ColumnDefinitions.Add(new(){Width=GridLength.Auto});layout.ColumnDefinitions.Add(new());
        var badge=new Border{Width=36,Height=36,CornerRadius=new(10),Child=glyph};
        var ink=new SolidColorBrush();var wash=new SolidColorBrush();
        glyph.Foreground=ink;badge.Background=wash;
        int c=category;
        paints.Add(d=>{
            var tone=ProtocolTheme.Label(Dashboard.OverviewModes[c%6],d);
            ink.Color=tone;wash.Color=ProtocolVisual.Tint(tone,d?(byte)34:(byte)23);
        });
        layout.Children.Add(badge);
        var info=new StackPanel{Spacing=3,VerticalAlignment=VerticalAlignment.Center,Children={label,sub}};
        Grid.SetColumn(info,1);layout.Children.Add(info);
        var button=new Button{Content=layout,HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch,
            Background=tile,BorderBrush=cardStroke,BorderThickness=new(1),Padding=new(16,12,16,12),CornerRadius=new(14),MinHeight=80,VerticalAlignment=VerticalAlignment.Stretch};
        button.Click+=(_,_)=>Inspect(index);
        ToolTipService.SetToolTip(button,code);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button,title);
        tiles.Add(button);catalog.Children.Add(button);
    }
    void TintGallery(bool dark){
        cover.Color=dark?ProtocolTheme.Rgb(44,41,65):ProtocolTheme.Rgb(229,227,249);
        coverOrb.Update("DualSense Edge",OutputMode.XInput,false,false,false,88,dark:dark);
    }
    void BindNavigation(){
        group.SelectionChanged+=(_,_)=>{detail=-1;search.Text="";Filter();};
        group.ItemClick+=(_,e)=>{if(group.SelectedItem==e.ClickedItem){detail=-1;search.Text="";Filter();}};
        search.TextChanged+=(_,_)=>{detail=-1;Filter();};
        search.KeyDown+=(_,e)=>{
            if(e.Key==Windows.System.VirtualKey.Enter && search.Text.Trim().Length>0){
                int first=cards.FindIndex(c=>Matches(c.Group,c.Title));
                if(first>=0)Inspect(first);
                e.Handled=true;
            }
        };
        Root.KeyDown+=(_,e)=>{
            if(e.Key==Windows.System.VirtualKey.Escape && detail>=0){BackToList();e.Handled=true;}
        };
        ShowIndex();
    }
    void ShowIndex(){group.SelectedIndex=0;}
    void ShowGroup(int number){group.SelectedIndex=number+1;}
    void Inspect(int index){
        returnOffset=scroll.VerticalOffset;
        detail=index;Filter();
        back.Focus(FocusState.Programmatic);
    }
    void BackToList(){
        if(detail<0)return;
        int prior=detail;
        detail=-1;Filter();Root.UpdateLayout();
        (indexVisible?tiles[prior]:inspectButtons[prior]).Focus(FocusState.Programmatic);
        scroll.ChangeView(null,returnOffset,null,true);
    }
    bool Matches(string categoryName,string title)=>
        (group.SelectedIndex<=1 || categoryName==groups[group.SelectedIndex-1]) &&
        (categoryName+" "+title).Contains(search.Text.Trim(),StringComparison.OrdinalIgnoreCase);
    void ArrangeTiles(){
        int width=Math.Max(1,columns);
        catalog.ColumnDefinitions.Clear();catalog.RowDefinitions.Clear();
        for(int i=0;i<width;i++)catalog.ColumnDefinitions.Add(new());
        int k=0;
        foreach(var button in tiles){
            if(button.Visibility!=Visibility.Visible)continue;
            if(k%width==0)catalog.RowDefinitions.Add(new(){Height=GridLength.Auto});
            Grid.SetRow(button,k/width);Grid.SetColumn(button,k%width);k++;
        }
    }
    void Filter(){
        if(group.SelectedIndex<0)return;
        bool home=indexVisible && detail<0;
        catalog.Visibility=home?Visibility.Visible:Visibility.Collapsed;
        banner.Visibility=home && search.Text.Trim()==""?Visibility.Visible:Visibility.Collapsed;
        back.Visibility=detail>=0?Visibility.Visible:Visibility.Collapsed;
        int n=0;
        for(int i=0;i<cards.Count;i++){
            var entry=cards[i];
            bool match=Matches(entry.Group,entry.Title);
            bool show=detail>=0?i==detail:match;
            tiles[i].Visibility=match?Visibility.Visible:Visibility.Collapsed;
            inspectButtons[i].Visibility=detail>=0?Visibility.Collapsed:Visibility.Visible;
            entry.Row.Visibility=show && !home?Visibility.Visible:Visibility.Collapsed;
            if(show)n++;
        }
        if(home)ArrangeTiles();
        else if(compareButtons.Count>0)Root.DispatcherQueue.TryEnqueue(PaintExamples);
        heading.Text=detail>=0?cards[detail].Group+"   /   "+titles[detail]:
            home?(search.Text.Trim()==""?"组件目录":"搜索结果"):groups[group.SelectedIndex-1];
        subtitle.Text=detail>=0?(sampleLines.Length==0?"实时预览":"实时预览  ·  展开下方 C# 示例可查看与复制代码"):
            home?$"{groups.Length-1} 个分类，{cards.Count} 组组件，点击卡片单独试用。":"直接操作下方控件，或单独查看某一组。";
        empty.Visibility=n==0?Visibility.Visible:Visibility.Collapsed;
        summary.Text=$"{n} / {cards.Count} 组   ·   模拟数据，不连接设备或改动配置";
        scroll.ChangeView(null,0,null,true);
        Motion();
    }
    Dashboard.AudioRumbleSection audioSample=null!;
    FrameworkElement LevelSample(){
        var panel=new StackPanel{Spacing=12};
        var sliders=new List<PageSlider>();
        var state=new PageComboBox{ItemsSource=new[]{"常规","聚焦震动","聚焦麦克风","麦克风未连接"},SelectedIndex=0,Width=180};
        foreach(var name in new[]{"震动强度","手柄麦克风","扬声器音量"}){
            var row=new Grid{ColumnSpacing=14};
            row.ColumnDefinitions.Add(new(){Width=new(92)});row.ColumnDefinitions.Add(new());row.ColumnDefinitions.Add(new(){Width=new(64)});
            var bar=new PageSlider{Maximum=100,StepFrequency=1,Value=sliders.Count==0?80:65};
            var value=Label(bar.Value+"%");value.HorizontalAlignment=HorizontalAlignment.Right;
            bar.ValueChanged+=(_,_)=>value.Text=bar.Value+"%";
            bar.IsEnabledChanged+=(_,_)=>value.Text=bar.IsEnabled?bar.Value+"%":name=="扬声器音量"?"已关闭":"未连接";
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(bar,name);
            sliders.Add(bar);Grid.SetColumn(bar,1);Grid.SetColumn(value,2);
            row.Children.Add(Label(name));row.Children.Add(bar);row.Children.Add(value);panel.Children.Add(row);
        }
        state.SelectionChanged+=(_,_)=>{
            sliders[1].IsEnabled=state.SelectedIndex!=3;
            for(int i=0;i<sliders.Count;i++)sliders[i].SetPadGlow(i<2 && i+1==state.SelectedIndex);
        };
        var output=new ToggleSwitch{Header="手柄扬声器",IsOn=true,OnContent="开启",OffContent="关闭"};
        output.Toggled+=(_,_)=>sliders[2].IsEnabled=output.IsOn;
        panel.Children.Add(output);
        var native=new ToggleSwitch{Header=Dashboard.NativePsLabel,IsOn=true,OnContent="HD 触觉已就绪（模拟）",OffContent="已关闭"};
        panel.Children.Add(native);
        panel.Children.Add(new TextBlock{Text=Dashboard.NativePsHelp,TextWrapping=TextWrapping.Wrap,Opacity=.72});
        panel.Children.Add(state);
        audioSample=new(app.full!);
        panel.Children.Add(audioSample.Root);
        return panel;
    }
}
