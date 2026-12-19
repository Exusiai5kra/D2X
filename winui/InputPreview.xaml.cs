using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace D2X;

public sealed partial class InputPreview : UserControl
{
    internal readonly InputEvents Events;
    internal List<InputEntry> Entries=>Events.Entries;
    readonly bool embedded;
    long revision=-1;
    internal ScrollViewer Viewport=>History;
    internal StackPanel Commands=>Actions;
    internal int Displayed=>Rows.Children.Count;
    internal void ResetView(){
        Freeze.IsChecked=false;
        UpdateFreeze();
        tail=null;revision=-1;
        Rows.Children.Clear();Empty.Visibility=Visibility.Visible;
        Summary.Text="最多显示 500 条，关闭面板后清空。";
    }
    InputEntry? tail;
    internal bool HasVisibleRows=>Rows.Children.Count>0 && Rows.Children[0] is Grid g &&
        g.Children[1] is KeyLine {ActualWidth:>0,ActualHeight:>0} &&
        g.Children[2] is TextBlock {Text:"→",ActualWidth:>0} && g.Children[3] is KeyLine {ActualWidth:>0,ActualHeight:>0};
    internal string LastVisible=>((KeyLine)((Grid)Rows.Children.Last()).Children[1]).Label;
    internal string LastOutput=>((KeyLine)((Grid)Rows.Children.Last()).Children[3]).Label;
    internal string LastKind=>((TextBlock)((Grid)Rows.Children.Last()).Children[4]).Text;
    internal int CreatedRows {get;private set;}
    internal void Connect(Window host)=>Surface.Photo.Connect(host);
    Grid Line(){
        CreatedRows++;
        var row=new Grid{MinHeight=32};
        row.ColumnDefinitions.Add(new());
        row.ColumnDefinitions.Add(new(){Width=Gap.Width});
        row.ColumnDefinitions.Add(new());
        row.ColumnDefinitions.Add(new(){Width=Kind.Width});
        row.ColumnDefinitions.Add(new(){Width=Clock.Width});
        var time=new TextBlock{FontSize=embedded?12:14,Opacity=.72,VerticalAlignment=VerticalAlignment.Center};
        Grid.SetColumn(time,4);row.Children.Add(time);
        void Cell(int column,string value){
            FrameworkElement block=column==2?new TextBlock{Text=value,VerticalAlignment=VerticalAlignment.Center}:
                new KeyLine{Wrap=true,TextSize=embedded?13:14,IconSize=embedded?19:22};
            block.Margin=new(0,3,embedded?4:12,3);
            Grid.SetColumn(block,column-1);row.Children.Add(block);
        }
        Cell(1,"");Cell(2,"→");Cell(3,"");
        var kind=new TextBlock{FontSize=embedded?12:14,Opacity=.72,VerticalAlignment=VerticalAlignment.Center};
        Grid.SetColumn(kind,3);row.Children.Add(kind);
        return row;
    }
    static void Fill(Grid row,InputEntry item){
        ((TextBlock)row.Children[0]).Text=item.Time;
        ((TextBlock)row.Children[4]).Text=item.Source;
        void Set(int column,string value){
            var cell=(KeyLine)row.Children[column];
            cell.Events(value,column==3?item.Mode:null);
            cell.Opacity=value=="—"?.5:1;
        }
        Set(1,item.Raw);Set(3,item.Mapped);
    }
    void UpdateFreeze(){
        bool paused=Freeze.IsChecked==true;
        string label=paused?"继续显示":"暂停显示";
        if(!embedded){Freeze.Content=label;return;}
        Freeze.Content=new FontIcon{Glyph=paused?"\uE768":"\uE769",FontSize=14};
        ToolTipService.SetToolTip(Freeze,label);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Freeze,label);
    }
    internal InputPreview(InputEvents events,bool embedded=false){
        Events=events;
        this.embedded=embedded;
        InitializeComponent();
        if(embedded){
            Backdrop.Background=null;Surface.Visibility=Summary.Visibility=Visibility.Collapsed;
            Body.Margin=new(0);Body.RowSpacing=6;
            Title.FontSize=16;Title.Margin=new(0);
            Actions.Spacing=2;
            Card.Padding=Card.BorderThickness=new(0);
            Columns.Padding=new(4,4,10,4);
            Columns.BorderThickness=new(0,0,0,1);Columns.BorderBrush=Card.BorderBrush;
            foreach(TextBlock cell in Columns.Children)cell.FontSize=12;
            Rows.Padding=new(4,0,10,0);
            Gap.Width=new(20);Kind.Width=new(84);Clock.Width=new(60);

            Clear.Content=new FontIcon{Glyph="\uE74D",FontSize=15};
            ToolTipService.SetToolTip(Clear,"清空日志");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Clear,"清空日志");
            UpdateFreeze();
            foreach(Control button in Actions.Children){
                button.MinHeight=0;
                ControlMetrics.RoundIcon(button);
                if(button!=Freeze)button.Style=(Style)Application.Current.Resources["SubtleButtonStyle"];
                else{button.Background=null;button.BorderThickness=new(0);}
            }
        }
        Rows.SizeChanged+=(_,_)=>{if(Freeze.IsChecked!=true)History.ChangeView(null,History.ScrollableHeight,null,true);};
        Freeze.Checked+=(_,_)=>{UpdateFreeze();Drain();};
        Freeze.Unchecked+=(_,_)=>{UpdateFreeze();Drain();};
        Clear.Click+=(_,_)=>ClearLog();
    }
    internal void ClearLog(){
        Events.Clear();tail=null;Rows.Children.Clear();Empty.Visibility=Visibility.Visible;
        Summary.Text="最多显示 500 条，关闭面板后清空。";
    }
    internal void ApplyLook(Appearance a,bool dark,ImageSource? image,FontFamily family,Brush brush){
        Surface.Apply(a,dark,image);FontFamily=family;Card.Background=brush;
        InterfaceFont.Apply(Actions,family);
    }
    internal void Drain(){
        Events.Drain();
        if(revision==Events.Revision || Freeze.IsChecked==true && Entries.Count!=0)return;
        revision=Events.Revision;
        int start=tail==null?0:Entries.FindLastIndex(e=>ReferenceEquals(e,tail))+1;
        // Recycle expired rows, including whole batches after resuming a paused view.
        int expired=Rows.Children.Count-start;
        // A fully replaced history has no retained prefix to rotate. Keep
        // those controls attached to avoid reloading hundreds of prompt images.
        int reuse=start==0?Math.Min(expired,Entries.Count):0;
        for(int i=0;i<reuse;i++)Fill((Grid)Rows.Children[i],Entries[i]);
        expired-=reuse;
        for(int i=start+reuse;i<Entries.Count;i++){
            Grid row;
            if(expired>0){
                row=(Grid)Rows.Children[0];
                Rows.Children.RemoveAt(0);expired--;
            }else row=Line();
            Fill(row,Entries[i]);
            Rows.Children.Add(row);
        }
        while(expired-- > 0)Rows.Children.RemoveAt(reuse);
        tail=Entries.Count==0?null:Entries[^1];
        Empty.Visibility=tail==null?Visibility.Visible:Visibility.Collapsed;
        Summary.Text=$"{Entries.Count} / 500 条 · 预览按键不会提交到游戏。";
        DispatcherQueue.TryEnqueue(()=>{if(Freeze.IsChecked!=true)History.ChangeView(null,History.ScrollableHeight,null,true);});
    }
}
