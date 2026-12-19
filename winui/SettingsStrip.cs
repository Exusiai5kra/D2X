using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace D2X;

// Ordinary commands keep the same keyboard, pointer and pad focus geometry.
public sealed class SettingsStrip : Grid
{
    internal List<Button> Items {get;}=new();
    internal event EventHandler? SelectionChanged;
    Button selected=null!;
    internal Button SelectedItem {
        get=>selected;
        set{
            if(value==selected || !Items.Contains(value))return;
            selected=value;
            Paint();
            SelectionChanged?.Invoke(this,EventArgs.Empty);
        }
    }
    public SettingsStrip(){
        CornerRadius=new(ControlMetrics.Radius+4);
        Padding=new(4);
        ColumnSpacing=4;
        HorizontalAlignment=HorizontalAlignment.Left;
        foreach(string title in new[]{"通用","外观","手柄测试","设备诊断","关于"}){
            var item=ControlMetrics.Command(title);
            item.Style=(Style)Application.Current.Resources["SubtleButtonStyle"];
            item.MinWidth=84;
            item.BorderThickness=new(0);
            item.HorizontalAlignment=HorizontalAlignment.Stretch;
            item.Click+=(_,_)=>SelectedItem=item;
            Grid.SetColumn(item,Items.Count);
            ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            Items.Add(item);
            Children.Add(item);
        }
        selected=Items[0];
        ActualThemeChanged+=(_,_)=>Paint();
        Loaded+=(_,_)=>Paint();
    }
    void Paint(){
        bool dark=ActualTheme==ElementTheme.Dark;
        bool contrast=new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast;
        Background=contrast?null:new SolidColorBrush(dark?Color.FromArgb(14,255,255,255):Color.FromArgb(12,0,0,0));
        foreach(var item in Items){
            if(item==selected){
                item.Background=contrast?(Brush)Application.Current.Resources["SystemControlHighlightAccentBrush"]:
                    new SolidColorBrush(dark?Color.FromArgb(36,255,255,255):Microsoft.UI.Colors.White);
            }else item.ClearValue(Control.BackgroundProperty);
            item.FontWeight=item==selected?Microsoft.UI.Text.FontWeights.SemiBold:Microsoft.UI.Text.FontWeights.Normal;
            AutomationProperties.SetItemStatus(item,item==selected?"已选中":"");
        }
    }
}
