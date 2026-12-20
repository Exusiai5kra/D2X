using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace D2X;

// Shared dock geometry in DIPs. Text can grow beyond the minimum height.
internal static class ControlMetrics
{
    internal const double Icon=32, CommandHeight=40, RowHeight=CommandHeight, Radius=CommandHeight/2;
    internal const double Tight=4, Gap=8, GroupGap=12, SectionGap=16;
    // Keyboard focus stays visible within the button; pointer focus must not
    // inherit WinUI's two-tone outer contour after a gamepad interaction.
    internal static void FocusWithin(UIElement root){
        var contrast=new Windows.UI.ViewManagement.AccessibilitySettings();
        root.GettingFocus+=(_,e)=>{
            if(e.NewFocusedElement is not Microsoft.UI.Xaml.Controls.Primitives.ButtonBase button || contrast.HighContrast)return;
            button.UseSystemFocusVisuals=false;
            if(e.FocusState!=FocusState.Keyboard || button is Dashboard.PlanCallout)return;
            button.FocusVisualMargin=new(-3);
            button.FocusVisualPrimaryThickness=new(2);
            button.FocusVisualSecondaryThickness=new(0);
            button.FocusVisualPrimaryBrush=new Microsoft.UI.Xaml.Media.SolidColorBrush(
                button.ActualTheme==ElementTheme.Dark?ProtocolTheme.Rgb(171,176,246):ProtocolTheme.Rgb(68,73,166));
            button.UseSystemFocusVisuals=true;
        };
    }
    internal static Microsoft.UI.Xaml.Media.SolidColorBrush Pill(bool dark)=>new(dark?
        Windows.UI.Color.FromArgb(22,255,255,255):Windows.UI.Color.FromArgb(14,0,0,0));
    internal static Button Command(object content){
        var button=new Button{Content=content};
        SetCommand(button);
        return button;
    }
    internal static void SetCommand(Button button){
        if(button.Style==null)button.Style=(Style)Application.Current.Resources["CommandButton"];
        button.MinHeight=CommandHeight;
        button.CornerRadius=new(Radius);
        button.Padding=new(14,0,14,0);
        button.VerticalContentAlignment=VerticalAlignment.Center;
    }
    internal static void RoundIcon(Control icon){
        if(icon.Style==null){
            string? key=icon is Microsoft.UI.Xaml.Controls.Primitives.ToggleButton?"SubtleToggleButtonStyle":
                icon is Button?"SubtleButtonStyle":null;
            if(key!=null)icon.Style=(Style)Application.Current.Resources[key];
        }
        icon.UseSystemFocusVisuals=false;
        icon.MinWidth=0;
        icon.MinHeight=0;
        icon.Width=icon.Height=Icon;
        icon.Padding=new(0);
        icon.CornerRadius=new(Icon/2);
        icon.BorderThickness=new(0);
        icon.HorizontalContentAlignment=HorizontalAlignment.Center;
        icon.VerticalContentAlignment=VerticalAlignment.Center;
    }
    internal static void QuickAction(Button button){
        SetCommand(button);
        button.HorizontalAlignment=HorizontalAlignment.Stretch;
        button.Height=RowHeight;
        button.FontSize=14;
        bool contrast=new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast;
        button.BorderThickness=contrast?new(1):new(0);
        if(!contrast)button.Template=(ControlTemplate)Application.Current.Resources["DockToggleTemplate"];
    }
}
