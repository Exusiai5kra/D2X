using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace D2X;

public partial class App
{
#if D2X_CHECKS
    internal Action<bool,bool>? SmokeAdminRequest;
#endif
    internal OutputMode? dismissedAdmin;
    internal string hideSetupError="";
    internal string? dismissedHide;
    internal OutputMode? AdminNotice(Status status){
        var requested=(active??Config.Profiles[0]).Mode;
        if(Paused || !status.NeedsAdmin || status.AdminMode!=requested){
            dismissedAdmin=null;
            return null;
        }
        return dismissedAdmin==requested?null:requested;
    }
}

public sealed partial class Dashboard
{
    OutputMode? adminMode;
    string? hideNotice,hideFailure;
    bool HasIsland=>!QuickSchemeOpen && (adminMode!=null || hideNotice!=null);
    internal static Windows.UI.Color HideWarningColor(bool dark)=>dark?ProtocolTheme.Rgb(255,211,68):ProtocolTheme.Rgb(201,142,0);
    static string HideHelp(string error){
        if(error.Contains("反向"))return "HidHide 使用反向名单 · 请关闭反向模式";
        if(error.Contains("未加载"))return "HidHide 未加载 · 安装驱动后重连手柄";
        if(error.Contains("正忙") || error.Contains("使用中") || error.Contains("另一进程"))
            return "HidHide 正忙 · 关闭配置器后重试";
        if(error.Contains("恢复进程"))return "保护进程未启动 · 请重启软件";
        if(error.Contains("恢复"))return "恢复失败 · 关闭 HidHide 配置器后重连";
        if(error.Contains("已有") || error.Contains("停用"))return "HidHide 规则冲突 · 请检查设备名单";
        if(error.Contains("权限") || error.Contains("拒绝"))return "HidHide 拒绝访问 · 请检查驱动权限";
        if(error.Contains("规则"))return "HidHide 规则失效 · 请重连手柄";
        return "隐藏失败 · 请在设备诊断检查 HidHide";
    }
    void RefreshNotice(Status s){
        bool virtualInput=s.Virtual && s.Raw!=null && !s.Released && !app.Paused;
        string? error=app.hideSetupError!=""?app.hideSetupError:
            app.Manage && virtualInput && s.HideFailure!=""?s.HideFailure:null;
        if(error!=hideFailure){
            hideFailure=error;
            if(error!=null)StopTakeoverWave();
        }
        if(app.dismissedHide!=error)app.dismissedHide=null;
        PaintShield(s.Managed && virtualInput,app.Dark);
        string? show=error==app.dismissedHide?null:error;
        var mode=app.AdminNotice(s);
        ShowAdminIsland(show==null?mode:null,show);
    }
    Storyboard? islandMotion;
    internal bool IslandMoving=>islandMotion!=null;
    internal bool WarningOpen=>editor?WorkspaceNotice.IsOpen:QuickWarnIcon.Visibility==Visibility.Visible;
    internal Windows.UI.Color? IslandInk=>(AdminShield.Foreground as SolidColorBrush)?.Color;

    void ConnectAdminIsland(){
        if(!editor){
            AdminIsland.Margin=new(12,64,12,0);
            AdminRestart.Height=28;
            AdminRestart.CornerRadius=new(14);
            AdminDismiss.Width=AdminDismiss.Height=28;
            AdminDismiss.CornerRadius=new(14);
            IslandFace.Padding=new(11,5,5,5);
            AdminText.FontSize=12;
        }
        AdminDismiss.Click+=(_,_)=>DismissAdminIsland();
        AdminRestart.Click+=(_,_)=>{
            if(adminMode==null || app.Busy || app.Paused || LiveScheme.Mode!=adminMode || app.Expanding ||
               !Presenting || (!app.Testing && app.AdminNotice(app.CurrentStatus)!=adminMode))return;
            app.Busy=true;
            try{app.RequestAdmin(tray:false,settings:false);}
            finally{app.Busy=false;}
        };
        Unloaded+=(_,_)=>SettleAdminIsland();
    }
    void DismissAdminIsland(){
        if(hideNotice!=null)app.dismissedHide=hideNotice;
        else if(adminMode!=null)app.dismissedAdmin=adminMode;
        else return;
        ShowAdminIsland(null);
    }
    void PaintAdminIsland(bool dark){
        IslandShadow.Visibility=access.HighContrast?Visibility.Collapsed:Visibility.Visible;
        if(access.HighContrast){
            AdminShield.ClearValue(FontIcon.ForegroundProperty);
            var ui=new Windows.UI.ViewManagement.UISettings();
            IslandFace.Background=new SolidColorBrush(ui.GetColorValue(Windows.UI.ViewManagement.UIColorType.Background));
            IslandFace.BorderBrush=new SolidColorBrush(ui.GetColorValue(Windows.UI.ViewManagement.UIColorType.Foreground));
        }else{
            IslandFace.Background=new SolidColorBrush(ProtocolTheme.CapsuleSurface(dark));
            IslandFace.BorderBrush=new SolidColorBrush(ProtocolTheme.CapsuleBorder(dark));
            if(hideNotice!=null)AdminShield.Foreground=new SolidColorBrush(HideWarningColor(dark));
            else if(adminMode is {} mode)AdminShield.Foreground=new SolidColorBrush(ProtocolTheme.Label(mode,dark));
        }
    }
    void SettleAdminIsland(){
        islandMotion?.Stop();
        islandMotion=null;
        AdminIsland.Visibility=HasIsland?Visibility.Visible:Visibility.Collapsed;
        IslandTransform.TranslateY=0;
        IslandTransform.ScaleX=IslandTransform.ScaleY=AdminIsland.Opacity=1;
    }
    void ShowAdminIsland(OutputMode? mode,string? failure=null){
        if(mode==adminMode && failure==hideNotice)return;
        bool opening=mode!=null || failure!=null;
        bool shown=AdminIsland.Visibility==Visibility.Visible;
        adminMode=mode;
        hideNotice=failure;
        if(opening){
            if(failure!=null && XamlRoot!=null && ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot),AdminRestart))FocusHome();
            AdminRestart.Visibility=mode!=null?Visibility.Visible:Visibility.Collapsed;
            AdminText.Text=failure!=null?(failure==app.hideSetupError?failure:HideHelp(failure)):
                mode+(editor?" 未就绪 · 需要管理员权限":" 需要管理员权限");
            Describe(AdminDismiss,failure!=null?"关闭隐藏手柄提示":"关闭权限提示");
            ToolTipService.SetToolTip(AdminDismiss,"关闭提示");
            PaintAdminIsland(app.Dark);
        }else if(XamlRoot!=null && FocusManager.GetFocusedElement(XamlRoot) is Control focus &&
                 (focus==AdminRestart || focus==AdminDismiss))FocusHome();
        AdminRestart.IsTabStop=mode!=null;
        AdminDismiss.IsTabStop=AdminIsland.IsHitTestVisible=opening;
        if(QuickSchemeOpen || !Presenting || app.Expanding || !ProtocolVisual.Motion || opening && shown && islandMotion==null){
            SettleAdminIsland();return;
        }
        double y=shown?IslandTransform.TranslateY:-24,scale=shown?IslandTransform.ScaleX:.82;
        double opacity=shown?AdminIsland.Opacity:0;
        islandMotion?.Stop();
        AdminIsland.Visibility=Visibility.Visible;
        var motion=islandMotion=IslandAnimation(AdminIsland,IslandTransform,opening,y,scale,opacity,-24);
        motion.Completed+=(_,_)=>{if(islandMotion==motion)SettleAdminIsland();};
        motion.Begin();
    }
    internal static Storyboard IslandAnimation(FrameworkElement view,CompositeTransform transform,bool opening,
        double y,double scale,double opacity,double travel){
        var motion=new Storyboard();
        void Track(DependencyObject target,string path,double from,double to,bool spring){
            var anim=new DoubleAnimation{From=from,To=to,Duration=TimeSpan.FromMilliseconds(opening?240:185)};
            anim.EasingFunction=opening && spring?new BackEase{Amplitude=.38,EasingMode=EasingMode.EaseOut}:
                new QuadraticEase{EasingMode=opening?EasingMode.EaseOut:EasingMode.EaseIn};
            Storyboard.SetTarget(anim,target);
            Storyboard.SetTargetProperty(anim,path);
            motion.Children.Add(anim);
        }
        Track(transform,"TranslateY",y,opening?0:travel,true);
        Track(transform,"ScaleX",scale,opening?1:.82,true);
        Track(transform,"ScaleY",scale,opening?1:.82,true);
        Track(view,"Opacity",opacity,opening?1:0,false);
        return motion;
    }
}
