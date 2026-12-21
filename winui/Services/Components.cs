using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace D2X;

internal static class Components
{
    internal static string State(uint state)=>ComponentsInfo.State(state);
    internal static readonly (string Name,string Feature)[] Names=ComponentsInfo.Names;
    internal static string[] Read(bool forceSony=false)=>ComponentsInfo.Read(forceSony);
}

public sealed partial class Dashboard
{
    TextBlock[]? componentRows;
    string[]? lastComponents;
    bool querying,componentPending;
    internal string ComponentStatus=>string.Join(" | ",componentRows?.Select((r,i)=>Components.Names[i].Name+" "+r.Text)??[]);
    void PaintComponents(bool dark){
        if(componentRows!=null && lastComponents!=null)ApplyComponents(componentRows,lastComponents,dark);
    }
    void ApplyComponents(TextBlock[] rows,string[] result,bool? darkOverride=null){
        bool dark=darkOverride??app.Dark;
        for(int i=0;i<result.Length && i<rows.Length;i++){
            var row=rows[i];
            row.Text=result[i];
            if(access.HighContrast || (result[i]!="运行中" && !result[i].Contains("未") && !result[i].Contains("无法") && result[i]!="缺失")){
                row.ClearValue(TextBlock.ForegroundProperty);
            }else{
                var tone=result[i]=="运行中"?OutputMode.XInput:OutputMode.Keyboard;
                row.Foreground=new SolidColorBrush(ProtocolTheme.Label(tone,dark));
            }
        }
    }
    void ComponentPanel(){
        var title=new Grid();
        Header(title,"驱动与组件");
        var refresh=ControlMetrics.Command("刷新");refresh.HorizontalAlignment=HorizontalAlignment.Right;
        refresh.Click+=(_,_)=>{RefreshComponents(true);app.RefreshOverclock();};
        title.Children.Add(refresh);Page.Children.Add(title);
        var panel=new Grid{RowSpacing=8,ColumnSpacing=8};
        panel.ColumnDefinitions.Add(new(){Width=new(150)});
        panel.ColumnDefinitions.Add(new());
        panel.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        componentRows=new TextBlock[Components.Names.Length];
        for(int i=0;i<componentRows.Length;i++){
            panel.RowDefinitions.Add(new(){Height=GridLength.Auto});
            var item=Components.Names[i];
            void Cell(TextBlock t,int col){Grid.SetRow(t,i);Grid.SetColumn(t,col);panel.Children.Add(t);}
            Cell(new(){Text=item.Name},0);
            Cell(new(){Text=item.Feature,Opacity=.72,TextTrimming=TextTrimming.CharacterEllipsis},1);
            Cell(componentRows[i]=new(){Text="检测中…",HorizontalAlignment=HorizontalAlignment.Right},2);
        }
        Page.Children.Add(panel);
        Hint(Page,(app.Elevated?"当前为管理员权限":"当前为标准权限")+" · DSE / DS5 模拟需要 HIDMaestro；USB 超频需要管理员权限和 hidusbf。普通直连无需驱动。");
        if(lastComponents!=null)ApplyComponents(componentRows,lastComponents);
        RefreshComponents();
    }
    internal async void RefreshComponents(bool force=false){
        if(componentRows==null)return;
        if(querying){componentPending=true;return;}
        querying=true;
        try{
            do{
                componentPending=false;
                bool refreshSony=force;
                force=false;
                var result=app.DaemonConnected
                    ?await app.ReadComponentsAsync(refreshSony)
                    :await Task.Run(()=>Components.Read(refreshSony));
                lastComponents=result;
                var rows=componentRows;
                if(rows!=null)ApplyComponents(rows,result);
            }while(componentPending && componentRows!=null);
        }catch(Exception e){if(!App.Testing)Log.Write(e.Message);}
        finally{querying=false;}
    }
}
