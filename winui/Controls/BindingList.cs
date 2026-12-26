using System;
using System.Linq;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace D2X;

public sealed partial class Dashboard
{
    internal BindingList? Map;
    internal void OpenBindings(){
        if(editor || Map!=null)return;
        SelectLiveForEdit();
        if(Edited.Mode==OutputMode.Keyboard){_=app.ExpandQuick(0,UsingPad);return;}
        EnsureQuickEditor();
        UpdateRadar(false);UpdateMicMonitor(false);
        DeviceScroll.Visibility=Visibility.Collapsed;
        QuickEditor.Visibility=Visibility.Visible;
        Map=new BindingList(this,QuickPage,QuickScroll,TargetsFor(Edited));
        Map.FocusFirst();
        QuickEditor.UpdateLayout();SlideSection(QuickEditor,1,30);
    }
    internal bool CloseBindings(){
        if(editor || Map==null)return false;
        Map.CloseInline();Map=null;
        QuickPage.Children.Clear();MappingTiles=null;MappingLayer=null;
        QuickEditor.Visibility=Visibility.Collapsed;
        DeviceScroll.Visibility=Visibility.Visible;
        UpdateRadar(true);UpdateMicMonitor(Presenting);
        SlideSection(DeviceScroll,-1,30);FocusItem(QuickMap);
        return true;
    }

    internal sealed class BindingList
    {
        readonly Dashboard owner;
        readonly Profile profile;
        readonly OutputMode mode;
        readonly string[] targets;
        readonly ScrollViewer scroll;
        readonly StackPanel body=new(){Spacing=ControlMetrics.Gap};
        readonly Grid toolbar=new(){ColumnSpacing=ControlMetrics.GroupGap};
        readonly PageComboBox layer=new(){ItemsSource=new[]{"普通","组合键","长按"},SelectedIndex=0,MinWidth=0};
        internal readonly PageComboBox Direction=new(){ItemsSource=new[]{"按输出键排列","按输入键排列"},SelectedIndex=0,MinWidth=0};
        readonly Button[] dirChips=new Button[2];
        readonly Button[] layerChips=new Button[3];
        internal IEnumerable<Button> Filters=>dirChips.Concat(layerChips);
        readonly StackPanel inline=new(){Spacing=8,Margin=new(8)};
        internal FloatingCard? Card {get;private set;}
        readonly List<Action> refreshRows=new();
        internal bool InlineVisible=>Card is {IsLoaded:true} && toolbar.IsLoaded && toolbar.Visibility==Visibility.Visible;
        readonly TextBlock toolbarMeta=new(){FontSize=12,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
        internal readonly List<Button> Rows=new(),ListenButtons=new();
        internal readonly List<Button> Actions=new();
        internal bool Current=>ReferenceEquals(owner.Edited,profile) && profile.Mode==mode;
        internal bool Listening {get;private set;}
        internal bool Detail=>selected>=0;
        internal readonly StackPanel Guide=new();
        internal readonly List<Button> Options=new();
        readonly List<(Border box,bool modified,bool elevated)> surfaces=new();
        internal Button? BackButton;
        internal bool Choosing {get;private set;}
        internal bool Reviewing {get;private set;}
        internal int Selected=>selected;
        int swapSource=-1;
        bool syncingToolbar;
        Button? recordingButton;
        bool fromListen;
        long deadline;
        int selected=-1;
        double offset;
        bool Reverse=>Direction.SelectedIndex==0;
        int Layer=>layer.SelectedIndex;
        int[] Values=>Layer==1?profile.Alternate:Layer==2?profile.Hold:profile.Keys;
        bool Dark=>owner.app.Dark;
        bool Contrast=>owner.access.HighContrast;
        static readonly int[] defaultKeys=[3,1,2,4, 5,6,7,8, 9,10,11,12, 13,14,15,16, 17,9,0,0,0,0,0,0,0];
        static readonly int[] outputOrder=[1,2,3,4,11,12,15,16,13,14,5,6,7,8,9,10,17,18,19,20,21,22];
        static readonly int[] inputOrder=[1,2,0,3,10,11,14,15,12,13,4,5,6,7,8,9,16,17,23,24,18,19,20,21,22];

        string SourceName(int i)=>i switch{
            1=>"交叉键",0=>"方块键",2=>"圆圈键",3=>"三角键",4=>"方向上",5=>"方向下",6=>"方向左",7=>"方向右",_=>Profile.Sources[i]};
        string TargetName(int i)=>i switch{
            -1=>Layer==1?"沿用普通":"无长按",
            5=>"方向上",6=>"方向下",7=>"方向左",8=>"方向右",
            >=1 and <=4 when !profile.Virtual || profile.Xbox=>targets[i]+" 键",
            _=>targets[i]};
        bool TouchSpecial(int i,int t)=>Layer==0 && i==17 && profile.Virtual && !profile.Xbox && t==9;
        string OutputName(int i,int t)=>TouchSpecial(i,t)?"触板按下":TargetName(t);
        int[] Sources(int t)=>Enumerable.Range(0,Values.Length).Where(i=>Values[i]==t && !TouchSpecial(i,t)).ToArray();
        bool IsModified(int id){
            if(Layer!=0)return Reverse?Sources(id).Length>0:Values[id]>=0;
            if(!Reverse)return Values[id]!=defaultKeys[id];
            var def=Enumerable.Range(0,defaultKeys.Length).Where(i=>defaultKeys[i]==id && !TouchSpecial(i,id));
            return !Sources(id).SequenceEqual(def);
        }

        // Use a quiet tint for modified mappings; the selected row stays distinct.
        Brush SurfaceBrush(bool modified=false,bool elevated=false){
            if(Contrast)return new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            if(modified)return new SolidColorBrush(ProtocolVisual.Tint(owner.app.Accent,Dark?(byte)44:(byte)28));
            if(elevated)return new SolidColorBrush(Dark?Color.FromArgb(24,255,255,255):Color.FromArgb(16,0,0,0));
            return new SolidColorBrush(Dark?Color.FromArgb(15,255,255,255):Color.FromArgb(10,0,0,0));
        }
        Brush SegmentBrush(bool active){
            if(Contrast)return new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            return active
                ?new SolidColorBrush(ProtocolVisual.Tint(owner.app.Accent,Dark?(byte)78:(byte)42))
                :new SolidColorBrush(Dark?Color.FromArgb(16,255,255,255):Color.FromArgb(12,0,0,0));
        }


        internal BindingList(Dashboard owner,StackPanel page,ScrollViewer scroll,string[] targets){
            this.owner=owner;this.targets=targets;this.scroll=scroll;
            profile=owner.Edited;mode=profile.Mode;
            owner.MappingLayer=layer;
            if(owner.editor){
                toolbar.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
                toolbar.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
                toolbar.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
                toolbar.Margin=new(0,0,0,4);
                var dirGroup=BuildSegmentGroup(dirChips,["按输出键","按手柄键"],i=>{
                    if(Direction.SelectedIndex!=i)Direction.SelectedIndex=i;
                });
                var layerGroup=BuildSegmentGroup(layerChips,["普通","组合键","长按"],i=>{
                    if(layer.SelectedIndex!=i)layer.SelectedIndex=i;
                });
                toolbarMeta.HorizontalAlignment=HorizontalAlignment.Right;
                toolbarMeta.Style=(Style)owner.Resources["Minor"];
                toolbar.Children.Add(dirGroup);
                Grid.SetColumn(layerGroup,1);toolbar.Children.Add(layerGroup);
                Grid.SetColumn(toolbarMeta,2);toolbar.Children.Add(toolbarMeta);
            }else{
                toolbar.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
                toolbar.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
                toolbar.Children.Add(Direction);
                Grid.SetColumn(layer,1);toolbar.Children.Add(layer);
                Direction.HorizontalAlignment=layer.HorizontalAlignment=HorizontalAlignment.Stretch;
                Direction.CornerRadius=layer.CornerRadius=new(ControlMetrics.Radius);
                Describe(layer,"映射方式");Describe(Direction,"排列方式");
            }
            Direction.SelectionChanged+=(_,_)=>{if(!syncingToolbar)Build();};
            layer.SelectionChanged+=(_,_)=>{if(!syncingToolbar)Build();};
            page.Children.Add(toolbar);page.Children.Add(body);
            Build();
        }
        internal void RepaintTheme(){
            if(owner.editor){
                PaintSegments(dirChips,Direction.SelectedIndex);
                PaintSegments(layerChips,layer.SelectedIndex);
            }
            var accentStyle=(Style)Application.Current.Resources["AccentButtonStyle"];
            foreach(var row in Rows){
                row.Background=(int)row.Tag==selected?SegmentBrush(true):SurfaceBrush(IsModified((int)row.Tag));
                row.BorderThickness=Contrast?new(1):new(0);
            }
            foreach(var tile in Options){
                tile.Background=SurfaceBrush();
                tile.BorderThickness=Contrast?new(1):new(0);
            }
            foreach(var btn in Actions){
                if(ReferenceEquals(btn.Style,accentStyle))PaintPrimary(btn);
                else btn.Background=SurfaceBrush(elevated:true);
                btn.BorderThickness=Contrast?new(1):new(0);
            }
            foreach(var (box,modified,elevated) in surfaces)box.Background=SurfaceBrush(modified,elevated);
        }

        StackPanel BuildSegmentGroup(Button[] target,string[] labels,Action<int> pick){
            var group=new StackPanel{Orientation=Orientation.Horizontal,Spacing=4};
            for(int i=0;i<labels.Length;i++){
                int slot=i;
                var chip=target[i]=new Button{
                    Content=new TextBlock{Text=labels[i],FontSize=13,VerticalAlignment=VerticalAlignment.Center},
                    Height=ControlMetrics.CommandHeight,MinWidth=0,Padding=new(12,0,12,0),BorderThickness=new(0),CornerRadius=new(ControlMetrics.Radius),
                    HorizontalContentAlignment=HorizontalAlignment.Center,
                    Style=(Style)Application.Current.Resources["SubtleButtonStyle"]
                };
                Describe(chip,labels[i]);
                chip.Click+=(_,_)=>pick(slot);
                group.Children.Add(chip);
            }
            return group;
        }
        void PaintSegments(Button[] chips,int activeIndex){
            for(int i=0;i<chips.Length;i++){
                var chip=chips[i];
                bool active=i==activeIndex;
                chip.Background=SegmentBrush(active);
                chip.BorderThickness=Contrast?new(2):new(0);
                if(Contrast)chip.BorderBrush=active?chip.Foreground:new SolidColorBrush(Microsoft.UI.Colors.Transparent);
                else chip.ClearValue(Control.BorderBrushProperty);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(chip,active?"已选中":"");
            }
        }
        void SyncToolbar(int modifiedCount){
            if(!owner.editor)return;
            syncingToolbar=true;
            PaintSegments(dirChips,Direction.SelectedIndex);
            PaintSegments(layerChips,layer.SelectedIndex);
            syncingToolbar=false;
            string outName=profile.Xbox?"Xbox 360":profile.Virtual?profile.ModeName:"输出键";
            string route=Reverse?outName+" ← 手柄按键":"手柄按键 → "+outName;
            toolbarMeta.Text=modifiedCount>0?$"{route} · 已改 {modifiedCount} 项":route;
        }

        static TextBlock Label(string text)=>new(){Text=text,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
        FrameworkElement Icon(int i,bool source){
            if(i<0 || !source && i==0)return new FontIcon{Glyph=i<0?"\uE72C":"\uE711",FontSize=14,Width=22,Opacity=.65};
            return owner.Key(source?Profile.Sources[i]:targets[i]).Icon(!source && (profile.Xbox || !profile.Virtual));
        }
        void Build(){
            CloseInline();
            Rows.Clear();ListenButtons.Clear();refreshRows.Clear();
            Guide.Children.Clear();body.Children.Clear();
            if(Layer==1)owner.Choice(body,"修饰键",new[]{"关闭组合层"}.Concat(Profile.Sources).ToArray(),profile.Shift,v=>profile.Shift=v);
            if(Layer==2){
                int[] times=[200,300,400,600,800,1000];
                owner.Choice(body,"长按阈值",times.Select(t=>t+" ms").ToArray(),Array.IndexOf(times,profile.HoldMs),v=>profile.HoldMs=times[v]);
            }
            int columns=owner.editor?2:1;
            var grid=owner.MappingTiles=new Grid{ColumnSpacing=12};
            body.Children.Add(grid);
            for(int col=0;col<columns;col++)grid.ColumnDefinitions.Add(new());
            int[] starts=owner.editor?[0,4,10,14,18,22]:[0,4,10,14,17,21];
            var ids=Reverse?outputOrder:inputOrder;
            foreach(int id in ids){
                int col=Rows.Count%columns, index=Rows.Count-col;
                int first=starts.Last(i=>i<=index);
                if(col==0){
                    grid.RowDefinitions.Add(new(){Height=GridLength.Auto});
                    grid.RowDefinitions.Add(new(){Height=GridLength.Auto});
                }
                var line=new Grid{ColumnSpacing=ControlMetrics.Gap};
                line.ColumnDefinitions.Add(new(){Width=new(26)});
                line.ColumnDefinitions.Add(new());
                void Add(FrameworkElement item,int c){Grid.SetColumn(item,c);line.Children.Add(item);}

                Add(Icon(id,!Reverse),0);
                string name=Reverse?TargetName(id):SourceName(id);
                var primary=Label(name);
                primary.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
                Add(primary,1);
                var listen=ControlMetrics.Command("监听按键");
                listen.MinWidth=0;listen.Width=78;listen.Padding=new(3,0,3,0);listen.FontSize=13;listen.Tag=id;
                Describe(listen,"监听按键 · "+name);
                var row=new Button{
                    Tag=id,Height=ControlMetrics.CommandHeight,Width=46,MinWidth=0,
                    CornerRadius=new(ControlMetrics.Radius),
                    Margin=new(0,index==0?0:index==first?ControlMetrics.GroupGap:ControlMetrics.Tight,0,0),
                    Padding=new(0),
                    BorderThickness=Contrast?new(1):new(0),
                    HorizontalAlignment=HorizontalAlignment.Stretch,
                    HorizontalContentAlignment=HorizontalAlignment.Center,
                    VerticalContentAlignment=VerticalAlignment.Center,
                    Style=(Style)Application.Current.Resources["SubtleButtonStyle"]
                };
                void Refresh(){
                    bool modified=IsModified(id);
                    row.Background=SurfaceBrush(modified);
                    string detail;
                    bool emptyValue;
                    if(Reverse){
                        var sources=Sources(id);
                        row.Content=sources.Length>0?Icon(sources[0],true):Icon(0,false);
                        emptyValue=sources.Length==0;
                        detail=emptyValue?"未绑定":SourceName(sources[0])+(sources.Length>1?" +"+(sources.Length-1):"");
                    }else{
                        int t=Values[id];detail=OutputName(id,t);
                        emptyValue=t<=0;
                        row.Content=TouchSpecial(id,t)?Icon(17,true):Icon(t,false);
                    }
                    var icon=(FrameworkElement)row.Content;
                    icon.Opacity=emptyValue?.52:1;
                    ToolTipService.SetToolTip(row,detail);
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(row,
                        Reverse?name+" · 来源："+string.Join("、",Sources(id).Select(SourceName)):name+" · 输出："+detail);
                }
                Refresh();refreshRows.Add(Refresh);
                row.Click+=(_,_)=>Open(id);
                listen.Click+=(_,_)=>{
                    if(!Current || owner.Map!=this || !Rows.Contains(row))return;
                    StartListening(id);
                    if(App.GalleryMode && Listening)Receive(id==1?2:1);
                };
                var cell=new Grid{ColumnSpacing=6,Margin=row.Margin};
                row.Margin=new(0);
                cell.ColumnDefinitions.Add(new());
                cell.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
                cell.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
                Grid.SetColumn(row,1);Grid.SetColumn(listen,2);
                line.Margin=new(6,0,0,0);
                cell.Children.Add(line);cell.Children.Add(row);cell.Children.Add(listen);
                Grid.SetColumn(cell,col);Grid.SetRow(cell,grid.RowDefinitions.Count-2);
                grid.Children.Add(cell);Rows.Add(row);ListenButtons.Add(listen);
            }
            SyncToolbar(ids.Count(IsModified));
            if(Layer==1)Hint(body,"组合层只在按住修饰键时生效；未单独设置的按键沿用普通层。");
            if(Layer==2)Hint(body,"为按键配置长按后，短按会在松手时触发。");
            if(profile.Xbox){
                owner.GuideChoice(Guide,profile);
                body.Children.Add(Guide);
            }
            if(!Reverse)Hint(body,"Fn 和背键仅 DualSense Edge 支持；触控板分区映射优先于整板按压。");
            if(owner.app.Look.Font!=""){InterfaceFont.Apply(toolbar,owner.FontFamily);InterfaceFont.Apply(body,owner.FontFamily);}
            scroll.ChangeView(null,0,null,true);
            Rise(body);
        }
        internal void FocusFirst(){
            var first=Detail?(Choosing?Options.FirstOrDefault():Actions.FirstOrDefault()):Rows.FirstOrDefault();
            if(first!=null)owner.FocusItem(first);
        }
        internal void Cancel(){
            if(!Listening)return;
            Listening=false;
            if(recordingButton!=null){
                recordingButton.Content="监听按键";
                ToolTipService.SetToolTip(recordingButton,null);
                recordingButton=null;
            }
            owner.app.UpdatePadRouting();
        }
        internal bool Back(){
            if(!Detail)return false;
            if(Reviewing && !fromListen){Choose();return true;}
            ReturnToList();
            return true;
        }
        Button? SelectedRow=>Rows.FirstOrDefault(b=>(int)b.Tag==selected);
        void Mark(Button row,bool on){
            row.Background=on?SegmentBrush(true):SurfaceBrush(IsModified((int)row.Tag));

            Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(row,on?"正在编辑":"");
        }
        // Removing a focused action makes WinUI focus the next list item and
        // queue a second scroll after layout. Park it on the edited row first.
        void AnchorFocus(){
            if(scroll.XamlRoot==null || SelectedRow is not {IsLoaded:true} row)return;
            var focused=Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(scroll.XamlRoot);
            if(focused is Button b && (Actions.Contains(b) || Options.Contains(b) || b==BackButton))
                row.Focus(FocusState.Programmatic);
        }
        internal void CloseInline(){
            AnchorFocus();
            Cancel();
            Card?.Close();Card=null;
            if(SelectedRow is {} row)Mark(row,false);
            inline.Children.Clear();Actions.Clear();Options.Clear();surfaces.Clear();
            BackButton=null;selected=-1;Choosing=Reviewing=false;
            if(!owner.editor)Describe(owner.MapBack,"返回快捷面板");
        }
        void ReturnToList(){
            var row=SelectedRow;
            CloseInline();scroll.UpdateLayout();
            scroll.ChangeView(null,offset,null,true);
            if(row!=null)owner.FocusItem(row);
        }
        void RefreshValues(){
            foreach(var refresh in refreshRows)refresh();
            SyncToolbar(Rows.Count(row=>IsModified((int)row.Tag)));
        }
        void PaintPrimary(Button button){
            button.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
            if(Contrast){
                button.ClearValue(Control.BackgroundProperty);
                button.ClearValue(Control.ForegroundProperty);
                return;
            }
            var c=owner.app.Accent;
            static double Lin(byte ch){double v=ch/255d;return v<=.04045?v/12.92:Math.Pow((v+.055)/1.055,2.4);}
            double l=.2126*Lin(c.R)+.7152*Lin(c.G)+.0722*Lin(c.B);
            if(!Dark && AccentInk(c)==Microsoft.UI.Colors.Black && l<.42){
                var deep=Color.FromArgb(255,(byte)(c.R*.74),(byte)(c.G*.74),(byte)(c.B*.74));
                button.Background=new SolidColorBrush(deep);
                button.Foreground=new SolidColorBrush(Microsoft.UI.Colors.White);
            }else{
                button.ClearValue(Control.BackgroundProperty);
                button.ClearValue(Control.ForegroundProperty);
            }
        }
        Button ActionButton(Panel panel,string title,Action click,bool primary=false){
            var button=new Button{Content=title,HorizontalAlignment=HorizontalAlignment.Stretch,MinWidth=0,Height=ControlMetrics.CommandHeight,
                CornerRadius=new(ControlMetrics.Radius),BorderThickness=Contrast?new(1):new(0),
                HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center};
            if(primary){button.Style=(Style)Application.Current.Resources["AccentButtonStyle"];PaintPrimary(button);}
            else{
                button.Style=(Style)Application.Current.Resources["CommandButton"];
                button.Background=SurfaceBrush(elevated:true);
                button.BorderThickness=Contrast?new(1):new(0);
            }
            button.Click+=(_,_)=>{if(Current && Detail && owner.Map==this && Actions.Contains(button))click();};
            panel.Children.Add(button);Actions.Add(button);return button;
        }
        Border ChangeBanner(int source,int before,int after,string change){
            var stack=new StackPanel{Spacing=2,HorizontalAlignment=HorizontalAlignment.Center};
            stack.Children.Add(new TextBlock{Text="变更预览",FontSize=12,Opacity=.65,TextAlignment=TextAlignment.Center});
            var diagram=new StackPanel{Name="ChangeDiagram",Orientation=Orientation.Horizontal,Spacing=10,
                HorizontalAlignment=HorizontalAlignment.Center,Margin=new(0,4,0,6)};
            diagram.Children.Add(Icon(source,true));
            diagram.Children.Add(new FontIcon{Glyph="\uE72A",FontSize=12,Opacity=.6});
            diagram.Children.Add(Icon(before,false));
            diagram.Children.Add(new FontIcon{Glyph="\uE72A",FontSize=14});
            diagram.Children.Add(SurfaceBox(new(8),new(6,3,6,3),Icon(after,false),true));
            stack.Children.Add(diagram);
            stack.Children.Add(new TextBlock{Text=change,FontSize=14,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,
                TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap});
            return SurfaceBox(new(14),new(14,10,14,10),stack);
        }
        Border SurfaceBox(CornerRadius radius,Thickness padding,UIElement child,bool modified=false,bool elevated=false){
            var box=new Border{CornerRadius=radius,Padding=padding,Background=SurfaceBrush(modified,elevated),Child=child};
            surfaces.Add((box,modified,elevated));
            return box;
        }
        Border PillChip(string text,bool highlight=false)=>SurfaceBox(new(14),new(11,5,11,5),
            new TextBlock{Text=text,FontSize=12,FontWeight=highlight?Microsoft.UI.Text.FontWeights.SemiBold:Microsoft.UI.Text.FontWeights.Normal},
            modified:highlight,elevated:!highlight);
        StackPanel Details(string subtitle){
            AnchorFocus();
            Cancel();
            inline.Children.Clear();Actions.Clear();Options.Clear();surfaces.Clear();Choosing=Reviewing=false;
            var inner=new StackPanel{Spacing=8,MaxWidth=560,HorizontalAlignment=HorizontalAlignment.Stretch,Margin=new(4,0,4,0)};
            inline.Children.Add(inner);
            var heading=new Grid{ColumnSpacing=8};
            var title=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            title.Children.Add(Icon(selected,!Reverse));
            var name=Label(Reverse?TargetName(selected):SourceName(selected));
            name.FontSize=17;name.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
            title.Children.Add(name);
            title.Children.Add(PillChip(subtitle,highlight:true));
            heading.Children.Add(title);
            {
                BackButton=new Button{Content=new FontIcon{Glyph="\uE711",FontSize=12},
                    HorizontalAlignment=HorizontalAlignment.Right,Style=(Style)Application.Current.Resources["SubtleButtonStyle"]};
                ControlMetrics.RoundIcon(BackButton);
                Describe(BackButton,"取消改键");
                BackButton.Click+=(_,_)=>ReturnToList();heading.Children.Add(BackButton);
            }
            inner.Children.Add(heading);
            return inner;
        }
        void Ready(Button focus){
            if(!owner.editor)Describe(owner.MapBack,"返回上一级");
            if(owner.app.Look.Font!="")InterfaceFont.Apply(inline,owner.FontFamily);
            if(SelectedRow is not {} row)return;
            Card??=new FloatingCard(row,inline,ReturnToList,owner.editor?414:352);
            Card.Refresh();
            owner.FocusItem(focus);
        }
        void Note(Panel panel,string text){
            panel.Children.Add(new TextBlock{Text=text,Opacity=.82,FontSize=13,LineHeight=20,TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap});
        }
        bool Select(int id){
            if(!Current || owner.Map!=this || owner.MappingTiles==null)return false;
            if(id==selected){ReturnToList();return false;}
            if(Detail){CloseInline();scroll.UpdateLayout();}
            offset=scroll.VerticalOffset;selected=id;
            if(SelectedRow is not {} row){selected=-1;return false;}
            Mark(row,true);
            return true;
        }
        internal void Open(int id){
            if(selected==id && Listening){Choose();return;}
            if(Select(id))Choose();
        }
        internal void StartListening(int id){
            if(selected==id && Listening){ReturnToList();return;}
            if(selected==id || Select(id))Listen();
        }
        internal void StopListening(){
            if(Listening)CloseInline();
        }
        internal void Choose(){
            fromListen=false;
            if(Reverse)GridFor(inputOrder,true,"选择来源",Receive);
            else GridFor((Layer==0?new[]{0}:new[]{-1,0}).Concat(outputOrder).ToArray(),false,"选择输出",t=>ReviewOutput(selected,t));
        }
        void GridFor(int[] ids,bool source,string title,Action<int> choose){
            var inner=Details(title);
            Choosing=true;
            var grid=new Grid{ColumnSpacing=6,RowSpacing=6};
            int cols=owner.editor?5:4;
            for(int i=0;i<cols;i++)grid.ColumnDefinitions.Add(new());
            inner.Children.Add(grid);
            foreach(int id in ids){
                int n=Options.Count;
                if(n%cols==0)grid.RowDefinitions.Add(new(){Height=GridLength.Auto});
                var label=source?SourceName(id):OutputName(selected,id);
                var content=new StackPanel{Spacing=1,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
                var icon=!source && id>=Profile.MouseStart?KeyVisual.MouseIcon(18):
                    !source && TouchSpecial(selected,id)?Icon(17,true):Icon(id,source);
                icon.HorizontalAlignment=HorizontalAlignment.Center;
                content.Children.Add(icon);
                var caption=Label(KeyVisual.MouseCaption(label));caption.FontSize=12;caption.TextAlignment=TextAlignment.Center;
                content.Children.Add(caption);
                var tile=new Button{Content=content,Tag=id,MinWidth=0,Height=ControlMetrics.RowHeight,Padding=new(2),CornerRadius=new(ControlMetrics.Radius),
                    Background=SurfaceBrush(),BorderThickness=Contrast?new(1):new(0),
                    HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Center,
                    VerticalContentAlignment=VerticalAlignment.Center,
                    Style=(Style)Application.Current.Resources["SubtleButtonStyle"]};
                Describe(tile,label);
                tile.Click+=(_,_)=>{if(Current && Choosing && Options.Contains(tile) && owner.Map==this)choose(id);};
                Grid.SetColumn(tile,n%cols);Grid.SetRow(tile,n/cols);grid.Children.Add(tile);Options.Add(tile);
            }
            if(Reverse && ids==inputOrder && Sources(selected) is {Length:>0} sources){
                ActionButton(inner,"移除来源",()=>GridFor(sources,true,"移除来源",i=>ReviewOutput(i,Layer==0?0:-1)));
            }
            Ready(Options[0]);
        }
        internal void Listen(){
            if(!Detail || !Current || owner.Map!=this)return;
            Card?.Close();Card=null;
            inline.Children.Clear();Actions.Clear();Options.Clear();surfaces.Clear();
            Choosing=Reviewing=false;BackButton=null;
            recordingButton=ListenButtons[Rows.IndexOf(SelectedRow!)];
            recordingButton.Content="监听中...";
            ToolTipService.SetToolTip(recordingButton,"松开所有按键，再按一个手柄键。再次点击取消。");
            fromListen=Listening=true;deadline=Environment.TickCount64+10000;
            owner.app.UpdatePadRouting();
            owner.RefreshRing();
            Poll(owner.app.CurrentStatus);
        }
        internal void Poll(Status state){
            if(!Listening)return;
            if(!Current){Cancel();return;}
            // With background Fn disabled the direct reader starts on demand.
            long remaining=deadline-Environment.TickCount64;
            bool waiting=state.Raw==null && !state.PanelInput && !App.Testing;
            if(owner.app.Paused || waiting && (!state.Released || remaining<8500) || remaining<=0)
            {
                CloseInline();owner.RefreshRing();
                owner.Feedback(waiting || owner.app.Paused?"未读取到手柄，请检查连接或暂停状态。":"监听已超时，未更改绑定。");
            }
        }
        void ReviewOutput(int id,int output){
            var inner=Details("确认修改");Reviewing=true;
            inner.Children.Add(ChangeBanner(id,Values[id],output,$"{SourceName(id)}：{OutputName(id,Values[id])} → {OutputName(id,output)}"));
            ActionButton(inner,"应用",()=>Commit(id,output,-1),true);
            ActionButton(inner,"取消",ReturnToList);
            Ready(Actions[0]);
        }
        internal void Receive(int source){
            if(!Detail || !Current || (!Listening && !Choosing))return;
            if(source==PadInput.Ambiguous){owner.Feedback("请松开后只按一个键。");return;}
            if((uint)source>=Values.Length)return;
            if(!Reverse){
                if(source>16){owner.Feedback("这个按键没有对应输出，请换一个按键。");return;}
                ReviewOutput(selected,defaultKeys[source]);
                return;
            }
            var inner=Details("确认来源");Reviewing=true;
            var sources=Sources(selected);
            int before=Values[source];
            if(sources.Contains(source)){
                Note(inner,SourceName(source)+" 已绑定到 "+TargetName(selected));
                Ready(ActionButton(inner,"完成",ReturnToList,true));
                return;
            }
            inner.Children.Add(ChangeBanner(source,before,selected,$"{SourceName(source)}：{OutputName(source,before)} → {TargetName(selected)}"));
            if(sources.Length>0){
                swapSource=sources[0];
                if(sources.Length>1){
                    ActionButton(inner,"选择要交换的来源",()=>GridFor(sources,true,"交换来源",i=>Commit(source,selected,i)));
                }else ActionButton(inner,"交换 · "+SourceName(swapSource)+" → "+OutputName(swapSource,before),()=>Commit(source,selected,swapSource),true);
                ActionButton(inner,"共用，保留原绑定",()=>Commit(source,selected,-1));
            }else ActionButton(inner,"确认绑定",()=>Commit(source,selected,-1),true);
            ActionButton(inner,"取消",ReturnToList);
            Ready(Actions[0]);
        }
        void Commit(int key,int value,int swap){
            if(!Current || owner.Map!=this)return;
            if(swap>=0)Values[swap]=Values[key];
            Values[key]=value;
            owner.app.Change();RefreshValues();ReturnToList();
            var other=owner.editor?owner.app.compact:owner.app.full;
            if(other?.Map is {} list && list.Current){list.CloseInline();list.RefreshValues();}
        }
    }
}
