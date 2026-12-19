using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace D2X;

internal static class InterfaceFont
{
    // WinUI button and input styles set their own font, masking inherited values.
    // Visit author-owned content, not the glyphs and symbols in control templates.
    internal static void Apply(DependencyObject? node,FontFamily font){
        if(node==null || node is IconElement)return;
        if(node is Control control){
            if(font.Source==FontFamily.XamlAutoFontFamily.Source)control.ClearValue(Control.FontFamilyProperty);
            else control.FontFamily=font;
        }
        switch(node){
            case Panel panel:
                foreach(var child in panel.Children)Apply(child,font);
                break;
            case Border border: Apply(border.Child,font);break;
            case UserControl view: Apply(view.Content,font);break;
            case ContentControl content: Apply(content.Content as DependencyObject,font);break;
            case SelectorBar bar:
                foreach(var item in bar.Items)Apply(item,font);
                break;
            case ItemsControl items:
                foreach(var item in items.Items)if(item is UIElement element)Apply(element,font);
                break;
            case Viewbox box: Apply(box.Child,font);break;
        }
    }
    internal static void Dialog(CommandDialog dialog){
        var font=dialog.FontFamily;
        Apply(dialog.Content as DependencyObject,font);
    }
}

// Anchored editors share one input and lifetime model with the dashboard.
internal partial class CommandDialog : Grid
{
    internal sealed class ClickArgs : EventArgs { internal bool Cancel; }
    internal event EventHandler<ClickArgs>? PrimaryButtonClick,SecondaryButtonClick;
    internal event EventHandler? Opened,Closing,Closed;
    internal FontFamily FontFamily {get;set;}=FontFamily.XamlAutoFontFamily;
    internal object? Title {get;set;}
    internal object Content {get;set;}="";
    internal ContentDialogButton DefaultButton {get;set;}
    readonly Button primary=ControlMetrics.Command(""),secondary=ControlMetrics.Command(""),cancel=ControlMetrics.Command("取消");
    internal string PrimaryButtonText {get=>(string)primary.Content;set=>primary.Content=value;}
    internal string SecondaryButtonText {get=>(string)secondary.Content;set=>secondary.Content=value;}
    internal string CloseButtonText {get=>(string)cancel.Content;set=>cancel.Content=value;}
    internal bool IsPrimaryButtonEnabled {get=>primary.IsEnabled;set=>primary.IsEnabled=value;}
    internal bool IsSecondaryButtonEnabled {get=>secondary.IsEnabled;set=>secondary.IsEnabled=value;}
    internal Button Command(string name)=>name switch{"PrimaryButton"=>primary,"SecondaryButton"=>secondary,_=>cancel};
    readonly TaskCompletionSource<ContentDialogResult> done=new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal FloatingCard? HostCard;
    internal void Hide()=>Finish(ContentDialogResult.None);
    void Finish(ContentDialogResult result){
        if(done.Task.IsCompleted)return;
        var args=new ClickArgs();
        if(result==ContentDialogResult.Primary)PrimaryButtonClick?.Invoke(this,args);
        if(result==ContentDialogResult.Secondary)SecondaryButtonClick?.Invoke(this,args);
        if(args.Cancel)return;
        Closing?.Invoke(this,EventArgs.Empty);
        done.TrySetResult(result);
    }
    internal async Task<ContentDialogResult> Expand(StackPanel host,UIElement? anchor=null){
        var source=anchor as FrameworkElement??host;
        bool scheme=this is GamePicker {Creating:true};
        var body=new StackPanel{Spacing=scheme?8:12,MaxWidth=680};
        TextBlock Label(string t,double size)=>new(){Text=t,FontSize=size,FontFamily=FontFamily,TextWrapping=TextWrapping.Wrap};
        body.Children.Add(Title as UIElement??Label(Title as string??"",17));
        body.Children.Add(Content as UIElement??Label(Content.ToString()??"",14));
        var buttons=new Grid{ColumnSpacing=8};
        foreach(var b in new[]{primary,secondary,cancel}){
            if(b.Content is not string {Length:>0})continue;
            if(!new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast)
                b.Template=(ControlTemplate)Application.Current.Resources["CardCommandTemplate"];
            b.FontFamily=FontFamily;b.MinWidth=0;b.Padding=new(2,0,2,0);
            b.HorizontalAlignment=HorizontalAlignment.Stretch;
            Grid.SetColumn(b,buttons.ColumnDefinitions.Count);
            buttons.ColumnDefinitions.Add(new());buttons.Children.Add(b);
        }
        primary.Style=(Style)Application.Current.Resources["AccentButtonStyle"];
        primary.Click+=(_,_)=>Finish(ContentDialogResult.Primary);
        secondary.Click+=(_,_)=>Finish(ContentDialogResult.Secondary);
        cancel.Click+=(_,_)=>Hide();
        body.Children.Add(buttons);
        Padding=new(scheme?8:12);CornerRadius=new(scheme?20:14);
        if(!scheme && !new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast)
            Background=new SolidColorBrush((RequestedTheme==ElementTheme.Default?host.ActualTheme:RequestedTheme)==ElementTheme.Dark?
                Windows.UI.Color.FromArgb(255,50,50,53):Windows.UI.Color.FromArgb(255,251,251,252));
        Children.Add(body);
        TabFocusNavigation=Microsoft.UI.Xaml.Input.KeyboardNavigationMode.Cycle;
        PreviewKeyDown+=(_,e)=>{
            if(e.Key==Windows.System.VirtualKey.Escape){Hide();e.Handled=true;}
            if(e.Key==Windows.System.VirtualKey.Enter && e.OriginalSource is TextBox && DefaultButton==ContentDialogButton.Primary && primary.IsEnabled){
                Finish(ContentDialogResult.Primary);e.Handled=true;
            }
        };
        Unloaded+=(_,_)=>Hide();
        var card=new FloatingCard(source,this,Hide,scheme?432:this is GamePicker?612:Content is Grid?656:484);
        HostCard=card;
        try{
            host.UpdateLayout();
            if(!IsLoaded && !done.Task.IsCompleted)await Task.Yield();
            if(!done.Task.IsCompleted){
                var initial=Dashboard.PadControls(body).FirstOrDefault()??cancel;
                initial.Focus(FocusState.Programmatic);
                Opened?.Invoke(this,EventArgs.Empty);
                card.Refresh();
            }
            var result=await done.Task;
            if(scheme)await card.Retract();
            return result;
        }finally{
            Closed?.Invoke(this,EventArgs.Empty);
            card.Close();HostCard=null;
            body.Children.Clear();
        }
    }
}

public sealed partial class Dashboard
{
    internal async Task<ContentDialogResult> ExpandCommand(CommandDialog command,FrameworkElement? trigger=null){
        var source=trigger??FocusManager.GetFocusedElement(XamlRoot) as FrameworkElement;
        if(source==null || !source.IsLoaded || source.XamlRoot!=XamlRoot || !UnderPanel(source))
            source=!editor?Bind:Tab==OverviewPage?Sky:Tab==OutputPage?ProfileStack:Page;
        return await command.Expand(Page,source);
    }
    bool UnderPanel(DependencyObject element){
        for(DependencyObject? p=element;p!=null;p=VisualTreeHelper.GetParent(p))
            if(p==PanelLayers)return true;
        return false;
    }
}
