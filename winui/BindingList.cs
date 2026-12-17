using System;
using System.Linq;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ControllerHelper;

public sealed partial class Dashboard
{
    internal BindingList? Map;
    internal void OpenBindings(){
        if(editor || Map!=null)return;
        SelectLiveForEdit();
        if(Edited.Mode==OutputMode.Keyboard){app.full.Navigate(0);app.ShowFull();return;}
        DeviceScroll.Visibility=Visibility.Collapsed;
        QuickEditor.Visibility=Visibility.Visible;
        Map=new BindingList(this,QuickPage,QuickScroll,TargetsFor(Edited));
        Map.FocusFirst();
        Rise(QuickEditor);
    }
    internal bool CloseBindings(){
        if(editor || Map==null)return false;
        Map.Cancel();Map=null;
        QuickPage.Children.Clear();MappingTiles=null;MappingLayer=null;
        QuickEditor.Visibility=Visibility.Collapsed;
        DeviceScroll.Visibility=Visibility.Visible;
        FocusItem(QuickMap);
        return true;
    }

    internal sealed class BindingList
    {
        readonly Dashboard owner;
        readonly Profile profile;
        readonly OutputMode mode;
        readonly string[] targets;
        readonly ScrollViewer scroll;
        readonly StackPanel body=new(){Spacing=8};
        readonly Grid toolbar=new(){ColumnSpacing=8};
        readonly PageComboBox layer=new(){ItemsSource=new[]{"普通","组合键","长按"},SelectedIndex=0,MinWidth=0};
        internal readonly PageComboBox Direction=new(){ItemsSource=new[]{"按输出键排列","按输入键排列"},SelectedIndex=0,MinWidth=0};
        internal readonly List<Button> Rows=new();
        internal readonly List<Button> Actions=new();
        internal bool Current=>ReferenceEquals(owner.Edited,profile) && profile.Mode==mode;
        internal bool Listening {get;private set;}
        internal bool Detail=>selected>=0;
        internal readonly StackPanel Guide=new();
        internal readonly List<Button> Options=new();
        internal Button? BackButton;
        internal bool Choosing {get;private set;}
        internal bool Reviewing {get;private set;}
        internal int Selected=>selected;
        int swapSource=-1;
        bool fromGrid;
        TextBlock status=null!;
        long deadline;
        int selected=-1;
        double offset;
        bool Reverse=>Direction.SelectedIndex==0;
        int Layer=>layer.SelectedIndex;
        int[] Values=>Layer==1?profile.Alternate:Layer==2?profile.Hold:profile.Keys;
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
        static readonly int[] outputOrder=[1,2,3,4,11,12,15,16,13,14,5,6,7,8,9,10,17];
        static readonly int[] inputOrder=[1,2,0,3,10,11,14,15,12,13,4,5,6,7,8,9,16,17,23,24,18,19,20,21,22];
        internal BindingList(Dashboard owner,StackPanel page,ScrollViewer scroll,string[] targets){
            this.owner=owner;this.targets=targets;this.scroll=scroll;
            profile=owner.Edited;mode=profile.Mode;
            owner.MappingLayer=layer;
            toolbar.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
            toolbar.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
            if(owner.editor){
                toolbar.HorizontalAlignment=HorizontalAlignment.Left;
                toolbar.ColumnDefinitions[0].Width=new(156);
                toolbar.ColumnDefinitions[1].Width=new(118);
            }
            toolbar.Children.Add(Direction);
            Grid.SetColumn(layer,1);toolbar.Children.Add(layer);
            Direction.HorizontalAlignment=layer.HorizontalAlignment=HorizontalAlignment.Stretch;
            Describe(layer,"映射方式");Describe(Direction,"排列方式");
            Direction.SelectionChanged+=(_,_)=>Build();
            layer.SelectionChanged+=(_,_)=>Build();
            page.Children.Add(toolbar);page.Children.Add(body);
            Build();
        }

        StackPanel Card(Grid host){
            var panel=new StackPanel();
            var border=new Border{Child=panel,Padding=new(3)};
            border.Style=(Style)owner.Resources["Card"];
            Grid.SetRow(border,host.RowDefinitions.Count);
            host.RowDefinitions.Add(new(){Height=GridLength.Auto});
            host.Children.Add(border);
            return panel;
        }
        static TextBlock Label(string text)=>new(){Text=text,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
        FrameworkElement Icon(int i,bool source){
            if(i<0 || !source && i==0)return new FontIcon{Glyph=i<0?"\uE72C":"\uE711",FontSize=14,Width=22,Opacity=.65};
            return owner.Key(source?Profile.Sources[i]:targets[i]).Icon(!source && (profile.Xbox || !profile.Virtual));
        }
        void Build(){
            Cancel();selected=-1;Actions.Clear();Rows.Clear();Options.Clear();
            Choosing=Reviewing=fromGrid=false;
            Guide.Children.Clear();
            if(!owner.editor)Describe(owner.MapBack,"返回快捷面板");
            toolbar.Visibility=Visibility.Visible;body.Children.Clear();
            if(Layer==1)owner.Choice(body,"修饰键",new[]{"关闭组合层"}.Concat(Profile.Sources).ToArray(),profile.Shift,v=>profile.Shift=v);
            if(Layer==2){
                int[] times=[200,300,400,600,800,1000];
                owner.Choice(body,"长按阈值",times.Select(t=>t+" ms").ToArray(),Array.IndexOf(times,profile.HoldMs),v=>profile.HoldMs=times[v]);
            }
            if(owner.editor){
                var names=new Grid{Margin=new(14,2,36,0),ColumnSpacing=10};
                names.ColumnDefinitions.Add(new());names.ColumnDefinitions.Add(new());
                var output=Label(profile.Xbox?"Xbox 360":profile.Virtual?profile.ModeName:"输出键");
                var source=Label("手柄按键");
                foreach(var column in new[]{source,output}){
                    column.Style=(Style)owner.Resources["Minor"];
                    Grid.SetColumn(column,(column==output)==Reverse?0:1);
                    names.Children.Add(column);
                }
                body.Children.Add(names);
            }
            var grid=owner.MappingTiles=new Grid{RowSpacing=8};
            body.Children.Add(grid);
            StackPanel group=null!;
            foreach(int id in Reverse?outputOrder:inputOrder){
                bool start=Rows.Count is 0 or 4 or 10 or 14 or 17 or 21;
                if(start)group=Card(grid);
                else{
                    var divider=new Border{Height=1,Opacity=owner.access.HighContrast?1:.10,Margin=new(10,0,10,0)};
                    divider.SetBinding(Border.BackgroundProperty,new Microsoft.UI.Xaml.Data.Binding{
                        Source=owner,Path=new PropertyPath("Foreground")});
                    group.Children.Add(divider);
                }
                var line=new Grid{ColumnSpacing=10};
                foreach(var width in new[]{GridLength.Auto,new GridLength(1,GridUnitType.Star),GridLength.Auto,GridLength.Auto,GridLength.Auto})
                    line.ColumnDefinitions.Add(new(){Width=width});
                if(owner.editor){
                    line.ColumnDefinitions[0].Width=new(24);
                    line.ColumnDefinitions[2].Width=new(24);
                    line.ColumnDefinitions[3].Width=new(1,GridUnitType.Star);
                }
                void Add(FrameworkElement item,int col){Grid.SetColumn(item,col);line.Children.Add(item);}
                Add(Icon(id,!Reverse),0);
                string name=Reverse?TargetName(id):SourceName(id);
                Add(Label(name),1);
                string detail;
                if(Reverse){
                    var sources=Sources(id);
                    if(sources.Length>0)Add(Icon(sources[0],true),2);
                    detail=sources.Length==0?"未绑定":SourceName(sources[0])+(sources.Length>1?" +"+(sources.Length-1):"");
                }else{
                    int t=Values[id];detail=OutputName(id,t);
                    Add(TouchSpecial(id,t)?Icon(17,true):Icon(t,false),2);
                }
                var value=Label(detail);value.Opacity=.94;Add(value,3);
                var arrow=new FontIcon{Glyph="\uE76C",FontSize=11,Opacity=.8,VerticalAlignment=VerticalAlignment.Center};
                Add(arrow,4);
                var row=new Button{Content=line,Tag=id,Height=42,Padding=new(10,0,10,0),CornerRadius=new(4),
                    HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch,
                    Style=(Style)Application.Current.Resources["SubtleButtonStyle"]};
                Describe(row,Reverse?name+"  来源  "+string.Join("、",Sources(id).Select(SourceName)):name+"  输出  "+detail);
                AnimateRow(row,arrow);
                row.Click+=(_,_)=>Open(id);
                group.Children.Add(row);Rows.Add(row);
            }
            if(Layer==1)Hint(body,"组合层只在按住修饰键时生效。未指定的输入沿用普通映射。");
            if(Layer==2)Hint(body,"配置长按后，短按在松开时触发。");
            if(profile.Xbox){
                owner.GuideChoice(Guide,profile);
                body.Children.Add(Guide);
            }
            if(!Reverse)Hint(body,"Fn 和背键需由 Edge 单独上报。触控板分区和整板映射不能同时使用。");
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
            owner.app.UpdatePadRouting();
        }
        internal bool Back(){
            if(!Detail)return false;
            if(Reviewing && fromGrid){Choose();return true;}
            if(Reviewing || Choosing || Listening){ShowDetails();return true;}
            ReturnToList();
            return true;
        }
        void ReturnToList(){
            int id=selected;
            Build();scroll.UpdateLayout();
            scroll.ChangeView(null,offset,null,true);
            var row=Rows.FirstOrDefault(b=>(int)b.Tag==id);
            if(row!=null)owner.FocusItem(row);
        }
        Button ActionButton(Panel panel,string title,Action click,bool primary=false){
            var button=new Button{Content=title,HorizontalAlignment=HorizontalAlignment.Stretch,MinWidth=0,Height=36,
                HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center};
            if(primary)button.Style=(Style)Application.Current.Resources["AccentButtonStyle"];
            button.Click+=(_,_)=>{if(Current && Detail && owner.Map==this && Actions.Contains(button))click();};
            panel.Children.Add(button);Actions.Add(button);return button;
        }
        StackPanel Details(string subtitle){
            Cancel();
            toolbar.Visibility=Visibility.Collapsed;
            body.Children.Clear();Actions.Clear();Options.Clear();Choosing=Reviewing=false;
            var inner=new StackPanel{Spacing=8};
            if(owner.editor){
                inner.MaxWidth=540;
                inner.HorizontalAlignment=HorizontalAlignment.Stretch;
                inner.Margin=new(4,6,4,8);
                body.Children.Add(inner);
            }else body.Children.Add(new Border{Style=(Style)owner.Resources["Card"],Padding=new(12,10,12,10),Child=inner});
            var heading=new Grid();
            var title=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,HorizontalAlignment=HorizontalAlignment.Center};
            title.Children.Add(Icon(selected,!Reverse));
            var name=Label((Reverse?TargetName(selected):SourceName(selected))+"  ·  "+subtitle);
            name.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
            title.Children.Add(name);heading.Children.Add(title);
            if(owner.editor){
                BackButton=new Button{Content=new FontIcon{Glyph="\uE72B",FontSize=15},Width=32,Height=32,Padding=new(0),
                    HorizontalAlignment=HorizontalAlignment.Left,Style=(Style)Application.Current.Resources["SubtleButtonStyle"]};
                Describe(BackButton,"返回上一级");
                BackButton.Click+=(_,_)=>Back();heading.Children.Add(BackButton);
            }else BackButton=owner.MapBack;
            inner.Children.Add(heading);
            scroll.ChangeView(null,0,null,true);
            return inner;
        }
        void Ready(Button focus){
            if(!owner.editor)Describe(owner.MapBack,"返回上一级");
            if(owner.app.Look.Font!="")InterfaceFont.Apply(body,owner.FontFamily);
            scroll.UpdateLayout();
            owner.FocusItem(focus);
            Rise(body);
        }
        void Note(Panel panel,string text){
            panel.Children.Add(new TextBlock{Text=text,Opacity=.82,TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap});
        }
        internal void Open(int id){
            if(!Current || Detail || owner.Map!=this)return;
            offset=scroll.VerticalOffset;selected=id;
            ShowDetails();
        }
        internal void ShowDetails(string? message=null){
            fromGrid=false;
            var inner=Details(layer.SelectedItem.ToString()!);
            if(Reverse){
                var sources=Sources(selected);
                Note(inner,sources.Length==0? "未绑定":"来源　"+string.Join("、",sources.Select(SourceName)));
                if(message!=null)Note(inner,message);
                ActionButton(inner,"开始监听",Listen,true);
                ActionButton(inner,"手动选键",Choose);
                if(sources.Length>0)ActionButton(inner,"移除来源",()=>GridFor(sources,true,"移除来源",i=>ReviewOutput(i,Layer==0?0:-1)));
            }else{
                Note(inner, "输出　"+OutputName(selected,Values[selected]));
                Note(inner,"普通  "+OutputName(selected,profile.Keys[selected])+"    组合  "+(profile.Alternate[selected]<0?"沿用普通":TargetName(profile.Alternate[selected]))+
                    "    长按  "+(profile.Hold[selected]<0?"未设置":TargetName(profile.Hold[selected])));
                ActionButton(inner,"选择输出键",Choose,true);
                ActionButton(inner,Layer==0?"不输出":TargetName(-1),()=>ReviewOutput(selected,Layer==0?0:-1));
            }
            Ready(Actions[0]);
        }
        internal void Choose(){
            fromGrid=true;
            if(Reverse)GridFor(inputOrder,true,"选择来源",Receive);
            else GridFor((Layer==0?new[]{0}:new[]{-1,0}).Concat(outputOrder).ToArray(),false,"选择输出",t=>ReviewOutput(selected,t));
        }
        void GridFor(int[] ids,bool source,string title,Action<int> choose){
            var inner=Details(title);
            Choosing=true;
            var grid=new Grid{ColumnSpacing=6,RowSpacing=6};
            int cols=owner.editor && scroll.ActualWidth>520?5:3;
            for(int i=0;i<cols;i++)grid.ColumnDefinitions.Add(new());
            inner.Children.Add(grid);
            foreach(int id in ids){
                int n=Options.Count;
                if(n%cols==0)grid.RowDefinitions.Add(new(){Height=GridLength.Auto});
                var label=source?SourceName(id):OutputName(selected,id);
                var content=new StackPanel{Spacing=3,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
                var icon=!source && TouchSpecial(selected,id)?Icon(17,true):Icon(id,source);
                icon.HorizontalAlignment=HorizontalAlignment.Center;
                content.Children.Add(icon);
                var caption=Label(label);caption.FontSize=13;caption.TextAlignment=TextAlignment.Center;
                content.Children.Add(caption);
                var tile=new Button{Content=content,Tag=id,MinWidth=0,Height=62,Padding=new(2),CornerRadius=new(4),
                    HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Center,
                    VerticalContentAlignment=VerticalAlignment.Center};
                Describe(tile,label);
                tile.Click+=(_,_)=>{if(Current && Choosing && Options.Contains(tile) && owner.Map==this)choose(id);};
                Grid.SetColumn(tile,n%cols);Grid.SetRow(tile,n/cols);grid.Children.Add(tile);Options.Add(tile);
            }
            Ready(Options[0]);
        }
        internal void Listen(){
            if(!Reverse || !Detail || !Current || owner.Map!=this)return;
            fromGrid=false;
            var inner=Details("正在监听");
            status=new TextBlock{TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center,Opacity=.85,Text="松开后按要绑定的键，方向键和圆圈键也会录入。"};
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetLiveSetting(status,Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
            inner.Children.Add(status);
            var stop=ActionButton(inner,"停止监听",()=>ShowDetails());
            Listening=true;deadline=Environment.TickCount64+10000;
            owner.app.UpdatePadRouting();
            Ready(stop);
            Poll(owner.app.engine?.Current??new Status());
        }
        internal void Poll(Status state){
            if(!Listening)return;
            if(!Current){Cancel();return;}
            // With background Fn disabled the direct reader starts on demand.
            long remaining=deadline-Environment.TickCount64;
            bool waiting=state.Raw==null && !state.PanelInput && !App.Testing;
            if(owner.app.Paused || waiting && (!state.Released || remaining<8500) || remaining<=0)
                ShowDetails(waiting || owner.app.Paused?"未读取到手柄，请检查连接或暂停状态。":"监听已结束，未更改绑定。");
        }
        void ReviewOutput(int id,int output){
            var inner=Details("确认修改");Reviewing=true;
            Note(inner,SourceName(id)+"    "+OutputName(id,Values[id])+"  →  "+OutputName(id,output));
            ActionButton(inner,"应用",()=>Commit(id,output,-1),true);
            ActionButton(inner,"取消",()=>ShowDetails());
            Ready(Actions[0]);
        }
        internal void Receive(int source){
            if(!Detail || !Current || !Reverse || (!Listening && !Choosing))return;
            if(source==PadInput.Ambiguous){status.Text="请松开所有按键，然后只按一个键。";return;}
            var inner=Details("确认来源");Reviewing=true;
            var sources=Sources(selected);
            int before=Values[source];
            if(sources.Contains(source)){
                Note(inner,SourceName(source)+" 已绑定到 "+TargetName(selected));
                Ready(ActionButton(inner,"完成",ReturnToList,true));
                return;
            }
            Note(inner,SourceName(source)+"    "+OutputName(source,before)+"  →  "+TargetName(selected));
            if(sources.Length>0){
                swapSource=sources[0];
                if(sources.Length>1){
                    ActionButton(inner,"选择要交换的来源",()=>GridFor(sources,true,"交换来源",i=>Commit(source,selected,i)));
                }else ActionButton(inner,"交换 · "+SourceName(swapSource)+" → "+OutputName(swapSource,before),()=>Commit(source,selected,swapSource),true);
                ActionButton(inner,"共用，保留原绑定",()=>Commit(source,selected,-1));
            }else ActionButton(inner,"确认绑定",()=>Commit(source,selected,-1),true);
            ActionButton(inner,"取消",()=>ShowDetails());
            Ready(Actions[0]);
        }
        void Commit(int key,int value,int swap){
            if(!Current || owner.Map!=this)return;
            if(swap>=0)Values[swap]=Values[key];
            Values[key]=value;
            owner.app.Change();ReturnToList();
            var other=owner.editor?owner.app.compact:owner.app.full;
            if(other.Map is {} list && list.Current)list.Build();
        }
    }
}
