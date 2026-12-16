using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ControllerHelper;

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
    internal static void Dialog(ContentDialog dialog){
        var font=dialog.FontFamily;
        Apply(dialog.Content as DependencyObject,font);
        dialog.Opened+=(_,_)=>{
            void Buttons(DependencyObject node){
                if(node is Button button){button.FontFamily=font;return;}
                for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)Buttons(VisualTreeHelper.GetChild(node,i));
            }
            Buttons(dialog);
        };
    }
}
