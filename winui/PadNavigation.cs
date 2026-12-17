using System;
using System.Linq;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace ControllerHelper;

public partial class App
{
    Dashboard? padPanel;
    BindingListKey routing;
    readonly record struct BindingListKey(Dashboard? Panel,Dashboard.BindingList? Listen,bool Fn,ContentDialog? Dialog,bool Preview,bool PreviewOnly,WheelShortcut Shortcut,bool Wheel,int QuickMask);
    internal void UpdatePadRouting(){
        if(engine==null || quitting)return;
        if(Paused){routing.Panel?.CancelFreeCursor();engine.Pad.Route=null;return;}
        var listener=padPanel?.Map is {Listening:true} map?map:null;
        var panel=General.PadNavigation || listener!=null || padPanel?.TestingAxes==true?padPanel:null;
        bool preview=quickWindow.AppWindow.IsVisible || full!=null && fullWindow.AppWindow.IsVisible &&
            (full.Tab==Dashboard.OverviewPage || full.Tab==1 && full.AxisView!=null);
        bool exclusive=preview && panel==full && full!.TestingAxes && panel?.PadDialog==null;
        var key=new BindingListKey(panel,listener,General.FnPanel,panel?.PadDialog,preview,exclusive,General.Wheel,WheelOpen,General.QuickMask);
        if(key==routing && engine.Pad.Route!=null)return;
        routing.Panel?.CancelFreeCursor();
        routing=key;
        var dispatcher=quickWindow.DispatcherQueue;
        PadRoute? route=null;
        route=new(panel!=null || key.Wheel,listener!=null,General.FnPanel,button=>{
            dispatcher.TryEnqueue(()=>{
                if(quitting || engine==null || !ReferenceEquals(engine.Pad.Route,route))return;
                if(button is PadInput.SquareDown or PadInput.SquareUp or PadInput.SquareCancel){
                    if(button==PadInput.SquareCancel || Busy || engine.GameBarFocused)panel?.CancelFreeCursor();
                    else if(panel!=null && panel==padPanel)panel.SquareCursor(button==PadInput.SquareDown,Environment.TickCount64);
                    return;
                }
                if(engine.GameBarFocused)return;
                if(key.Wheel){WheelCommand(button);return;}
                if((button&PadInput.ScrollSample)!=0){
                    if(!Busy && panel!=null && panel==padPanel)
                        panel.PadScroll((button&255)-128,Environment.TickCount64);
                    return;
                }
                if((button&PadInput.StickSample)!=0){
                    if(!Busy && panel!=null && panel==padPanel)
                        panel.PadStick((button&255)-128,((button>>8)&255)-128,Environment.TickCount64);
                    return;
                }
                if(button==WheelGesture.Open){if(!Busy)OpenWheel();return;}
                if(Busy){
                    if(panel!=null && panel==padPanel && key.Dialog!=null && key.Dialog==panel.PadDialog)panel.PadPress(button);
                    return;
                }
                if(listener!=null){
                    if(listener.Listening && listener.Current && panel?.Map==listener){panel.UsePad();listener.Receive(button);}
                    return;
                }
                if(button==PadInput.Quick){ToggleFnPanel();return;}
                if(button==PadInput.ReturnToGame){ReturnToGame();return;}
                if(panel!=null && panel==padPanel)panel.PadPress(button);
            });
        },preview,exclusive,exclusive,key.Shortcut,key.Wheel,
            Cursor:panel!=null && key.Dialog==null && listener==null && !exclusive && !key.Wheel,
            FullPanel:panel==full && panel!=null,QuickMask:key.Dialog==null?key.QuickMask:0);
        engine.Pad.Route=route;
    }
    Shell.FocusTarget fnOrigin,gameOrigin;
    void RememberForeground(){
        if(Testing)return;
        var target=Shell.FocusTarget.Capture();
        if(target.Window==0 || target.Pid==Environment.ProcessId)return;
        string path=Native.ImagePath(target.Pid);
        if(path.Length==0 || Settings.IsOverlay(path) ||
           System.IO.Path.GetFileName(path).ToLowerInvariant() is "explorer.exe" or "shellexperiencehost.exe" or "startmenuexperiencehost.exe")return;
        gameOrigin=target;
    }
    void ReturnToGame(){
        if(padPanel!=full || Busy || WheelOpen || full.TestingAxes || full.Map?.Listening==true ||
           full.PadDialog!=null || !fullWindow.AppWindow.IsVisible)return;
        var target=gameOrigin;
        gameOrigin=default;
        full.ExitPad();
        if(!Testing)target.Restore(Handle(fullWindow));
        if(quickWindow.AppWindow.IsVisible)HideQuick();
        if(shell is {HasTray:false} && !Testing)
            ((Microsoft.UI.Windowing.OverlappedPresenter)fullWindow.AppWindow.Presenter).Minimize();
        else fullWindow.AppWindow.Hide();
        padPanel=null;
        UpdatePadRouting();
    }
    // A game may keep foreground activation even though the user explicitly
    // summoned a panel. Limit the fallback to that window and this session.
    Dashboard? requestedPanel;
    Shell.FocusTarget requestedOrigin;
    bool raisedForPad;
    internal static bool CanHoldPanel(Shell.FocusTarget origin,Shell.FocusTarget foreground,
        bool visible,bool minimized,bool enabled)=>enabled && visible && !minimized &&
        origin.Window!=0 && origin.Pid!=Environment.ProcessId && origin==foreground;
    internal void UsePointer(Dashboard panel){
        if(requestedPanel==panel && !Testing && Native.GetForegroundWindow()==Handle(panel==compact?quickWindow:fullWindow))
            DropPanelRequest();
        panel.ExitPad();
    }
    void DropPanelRequest(){
        var panel=requestedPanel;
        requestedPanel=null;requestedOrigin=default;
        if(raisedForPad && panel!=null){
            var window=panel==compact?quickWindow:fullWindow;
            if(window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
                presenter.IsAlwaysOnTop=panel==compact && compact.Pin.IsChecked==true;
        }
        raisedForPad=false;
    }
    void BeginPanelRequest(Dashboard panel){
        if(Busy || Testing || Paused || !General.PadNavigation)return;
        var origin=requestedPanel==null?Shell.FocusTarget.Capture():requestedOrigin;
        DropPanelRequest();
        if(origin.Pid==Environment.ProcessId)origin=gameOrigin;
        if(origin.Window==0 || origin.Pid==Environment.ProcessId)return;
        requestedPanel=panel;
        requestedOrigin=origin;
    }
    void CheckPanelRequest(){
        if(requestedPanel is not {} panel || Testing || quitting)return;
        var host=panel==compact?quickWindow:fullWindow;
        var foreground=Shell.FocusTarget.Capture();
        var presenter=host.AppWindow.Presenter as Microsoft.UI.Windowing.OverlappedPresenter;
        bool minimized=presenter?.State==Microsoft.UI.Windowing.OverlappedPresenterState.Minimized;
        bool enabled=General.PadNavigation && !Paused && engine?.GameBarFocused!=true;
        bool activeWindow=foreground.Window==Handle(host);
        if(activeWindow && enabled && !minimized && host.AppWindow.IsVisible){
            if(raisedForPad && presenter!=null){
                presenter.IsAlwaysOnTop=panel==compact && compact.Pin.IsChecked==true;
                raisedForPad=false;
            }
            return;
        }
        if(!Busy && !WheelOpen && CanHoldPanel(requestedOrigin,foreground,host.AppWindow.IsVisible,minimized,enabled)){
            if(presenter!=null && !presenter.IsAlwaysOnTop){
                presenter.IsAlwaysOnTop=true;raisedForPad=true;
            }
            if(padPanel!=panel){
                padPanel=panel;UpdatePadRouting();
                panel.UsePad();panel.FocusHome();
            }
            return;
        }
        DropPanelRequest();
        if(activeWindow)return;
        if(padPanel==panel){
            padPanel=null;panel.ExitPad();
            if(panel.TestingAxes)panel.SetAxisTest(false,false);
            if(panel.Map?.Listening==true)panel.Map.ShowDetails();
            UpdatePadRouting();
        }
        if(panel==compact && !Busy && !WheelOpen && !returningFocus && compact.Pin.IsChecked!=true &&
            quickWindow.AppWindow.IsVisible && !compact.Profiles.IsDropDownOpen)HideQuick();
    }
    internal void ShowWithPad(Dashboard panel){
        BeginPanelRequest(panel);
        if(panel==compact)ShowQuick();else ShowFull();
        CheckPanelRequest();
        if(Paused || !General.PadNavigation)return;
        panel.UsePad();panel.FocusHome();
    }
    bool returningFocus;
    void ToggleFnPanel(){
        if(quickWindow.AppWindow.IsVisible && (padPanel==compact || fnOrigin.Window!=0)){
            var origin=fnOrigin;
            fnOrigin=default;
            // Hand the foreground back while our window still has activation rights.
            returningFocus=true;
            try{
                if(!Testing)origin.Restore(Handle(quickWindow));
                HideQuick();
            }finally{returningFocus=false;}
            return;
        }
        if(!Testing)fnOrigin=Shell.FocusTarget.Capture();
        if(padPanel==null && active!=null){
            int i=Config.Profiles.FindIndex(p=>ReferenceEquals(p,active));
            if(i>=0 && i!=index)Select(i);
        }
        ShowWithPad(compact);
    }
    void TrackPanel(Window host,Dashboard panel){
        host.Activated+=(_,e)=>{
            if(Testing || quitting)return;
            if(e.WindowActivationState==WindowActivationState.Deactivated){
                if(requestedPanel==panel && !Busy && !returningFocus){
                    // WM_ACTIVATE can precede the final foreground change.
                    host.DispatcherQueue.TryEnqueue(CheckPanelRequest);
                    return;
                }
                if(padPanel==panel){
                    padPanel=null;
                    if(panel.TestingAxes)panel.SetAxisTest(false,false);
                    panel.ExitPad();
                    if(panel.Map?.Listening==true)panel.Map.ShowDetails();
                }
            }else{
                if(requestedPanel!=null && requestedPanel!=panel)DropPanelRequest();
                padPanel=panel;
            }
            UpdatePadRouting();
        };
        host.AppWindow.Changed+=(_,e)=>{
            if(e.DidVisibilityChange && !host.AppWindow.IsVisible && requestedPanel==panel)DropPanelRequest();
            if(e.DidVisibilityChange && panel==full){
                if(!host.AppWindow.IsVisible && panel.TestingAxes)panel.SetAxisTest(false,false);
                UpdatePadRouting();
            }
            if(e.DidVisibilityChange && panel==compact && full!=null){
                full.MarkQuick(host.AppWindow.IsVisible);
                UpdatePadRouting();
            }
            if(e.DidVisibilityChange && !host.AppWindow.IsVisible && panel==compact)fnOrigin=default;
            if(e.DidVisibilityChange && !host.AppWindow.IsVisible && padPanel==panel){
                padPanel=null;
                panel.ExitPad();
                if(panel.Map?.Listening==true)panel.Map.ShowDetails();
                UpdatePadRouting();
            }
        };
    }
}

public sealed partial class Dashboard
{
    internal void FocusHome(){
        if(Map!=null)Map.FocusFirst();
        else if(!editor)FocusItem(QuickMap);
        else if(preferences)FocusItem(SettingsTabs.SelectedItem??(Control)Preferences);
        else if(Tab==OverviewPage)FocusItem(FirstCardControl());
        else if(Tab==OutputPage)FocusItem(Xbox);
        else if(Tab==1 && AxisTest is {IsEnabled:true})FocusItem(AxisTest);
        else FocusItem(PadControls(Page).FirstOrDefault()??SectionLink(SchemePage));
    }

    // Walk the actual page, never a control template or a hidden panel.
    static IEnumerable<Control> PadControls(DependencyObject root){
        if(root is FrameworkElement {Visibility:Visibility.Collapsed})yield break;
        if(root is ButtonBase or ToggleSwitch or ComboBox or Slider or SelectorBarItem){
            if(root is Control {IsEnabled:true,IsTabStop:true} control)yield return control;
            yield break;
        }
        if(root is SelectorBar tabs){
            foreach(var tab in tabs.Items)yield return tab;
            yield break;
        }
        if(root is InputPreview journal){
            foreach(var child in PadControls(journal.Commands))yield return child;
            yield break;
        }
        if(root is ScrollViewer {Content:DependencyObject content}){
            foreach(var child in PadControls(content))yield return child;
            yield break;
        }
        if(root is Panel panel){
            foreach(var item in panel.Children)
                foreach(var child in PadControls(item))yield return child;
        }else if(root is Border {Child:{} element}){
            foreach(var child in PadControls(element))yield return child;
        }
    }
    internal sealed class Confirmation : ContentDialog
    {
        internal Button? CancelButton=>GetTemplateChild("CloseButton") as Button;
        internal Button? AcceptButton=>GetTemplateChild("PrimaryButton") as Button;
        internal Confirmation(){
            DefaultButton=ContentDialogButton.Close;
            PrimaryButtonText="确认";CloseButtonText="取消";
            Opened+=(_,_)=>CancelButton?.Focus(FocusState.Keyboard);
        }
        internal void Press(int key){
            if(key==2){Hide();return;}
            if(XamlRoot==null || CancelButton is not {} cancel || AcceptButton is not {} accept)return;
            if(key is 4 or 6)accept.Focus(FocusState.Keyboard);
            if(key is 5 or 7)cancel.Focus(FocusState.Keyboard);
            if(key!=1)return;
            if(FocusManager.GetFocusedElement(XamlRoot) is Button focused && (focused==accept || focused==cancel))
                ((IInvokeProvider)new ButtonAutomationPeer(focused)).Invoke();
            else cancel.Focus(FocusState.Keyboard);
        }
    }
    internal Confirmation? ActiveConfirmation {get;private set;}
    internal ContentDialog? PadDialog=>(ContentDialog?)ActivePicker??ActiveConfirmation;
    internal void PadPress(int key){
        if(XamlRoot==null)return;
        if(ActivePicker is {} picker){picker.PadPress(key);return;}
        if(ActiveConfirmation is {} dialog){UsePad();dialog.Press(key);return;}
        if(app.Busy || Map?.Listening==true)return;
        UsePad();
        if(TestingAxes){if(key==2)SetAxisTest(false);return;}
        if(adjusting!=null && Adjust(key))return;
        var focus=FocusManager.GetFocusedElement(XamlRoot) as Control;
        var popup=VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).LastOrDefault(x=>x.IsOpen && x.IsLightDismissEnabled);
        // WinUI moves focus into the popup, so the focused control may be a ComboBoxItem.
        var open=PadControls(Root).OfType<ComboBox>().FirstOrDefault(box=>box.IsDropDownOpen);
        if(open!=null){BrowseOptions(open,key);return;}
        if(SchemeList.IsOpen && HandleMenu(SchemeList,key,focus))return;
        if(popup!=null && popup.Child!=null){
            if(key==2){popup.IsOpen=false;return;}
            if(key==1){
                if(focus is MenuFlyoutItem option)((IInvokeProvider)new MenuFlyoutItemAutomationPeer(option)).Invoke();
                else if(focus is Button button)Activate(button);
            }else if(key is >=4 and <=7){
                var direction=key switch{4=>FocusNavigationDirection.Up,5=>FocusNavigationDirection.Down,6=>FocusNavigationDirection.Left,_=>FocusNavigationDirection.Right};
                FocusManager.TryMoveFocus(direction,new FindNextElementOptions{SearchRoot=popup.Child});
            }
            return;
        }
        if(freeCursor && key is 0 or 1 or 4 or 5 or 6 or 7 or 10 or 11){
            if(key==1)ActivateAtCursor();
            return;
        }
        if(cursorActive){
            if(key is 0 or 1 or 10 or 11){
                if(cursorTarget==null || cursorTarget!=focus || !cursorTarget.IsEnabled ||
                    !CursorBounds(cursorTarget,out var bounds) || Gap(cursorPoint,bounds)>ReleaseGap)return;
            }
            if(key!=1 || focus is Slider or ComboBox)EndCursor();
        }
        if(key==2){
            if(Map?.Back()==true || CloseBindings())return;
            if(preferences){ReturnFromSettings(true);return;}
            if(!editor)app.HideQuick();
            else FocusItem(SectionLink(SchemePage));
            return;
        }
        if(key==8){
            if(editor)SetFolded(!Folded);
            return;
        }
        if(key==9){
            if(editor)OpenQuickWithPad();
            else{app.full.Navigate(OverviewPage);app.ShowWithPad(app.full);}
            return;
        }
        if(key==3){
            FocusItem(Preferences);
            return;
        }
        if(key is 10 or 11){
            if(!editor || focus==null || Region(focus)!=Rail)return;
            if(!preferences){SwitchSection(key==10?-1:1);return;}
            var bar=SettingsTabs;
            int index=bar.Items.IndexOf(bar.SelectedItem);
            bar.SelectedItem=bar.Items[(index+(key==10?-1:1)+bar.Items.Count)%bar.Items.Count];
            FocusItem(focus);
            return;
        }
        if(focus==null || !PadControls(Root).Contains(focus)){FocusHome();return;}
        if(key==0 && Map is {Detail:false} list && list.Direction.SelectedIndex==0 && focus is Button b && list.Rows.Contains(b)){
            list.Open((int)b.Tag);list.Listen();return;
        }
        if(key is >=4 and <=7){MovePad(focus,key);return;}
        if(key==1)Activate(focus);
    }
    void OpenQuickWithPad(){
        app.ShowWithPad(app.compact);
    }
    static void HighlightOption(ComboBox box,int index){
        if(box.ContainerFromIndex(index) is not ComboBoxItem row)return;
        row.Focus(FocusState.Keyboard);
        row.StartBringIntoView(new BringIntoViewOptions{AnimationDesired=false});
    }
    void BrowseOptions(ComboBox box,int key){
        int index=FocusManager.GetFocusedElement(XamlRoot) is ComboBoxItem row?box.IndexFromContainer(row):-1;
        if(index<0)index=Math.Max(0,box.SelectedIndex);
        if(key is 1 or 2){
            box.IsDropDownOpen=false;
            if(key==1 && index<box.Items.Count)box.SelectedIndex=index;
            if(box.IsLoaded)FocusItem(box);
        }else if(key is >=4 and <=7 && box.Items.Count>0){
            HighlightOption(box,Math.Clamp(index+(key is 4 or 6?-1:1),0,box.Items.Count-1));
        }
    }
    void Activate(Control control){
        switch(control){
            case Button b:((IInvokeProvider)new ButtonAutomationPeer(b)).Invoke();break;
            case ToggleSwitch toggle:toggle.IsOn=!toggle.IsOn;break;
            case ToggleButton button:
                button.IsChecked=button.IsChecked!=true;
                if(button==Pin)((Microsoft.UI.Windowing.OverlappedPresenter)window.AppWindow.Presenter).IsAlwaysOnTop=button.IsChecked==true;
                break;
            case ComboBox box:
                if(box.Items.Count==0)break;
                box.IsDropDownOpen=true;
                box.DispatcherQueue.TryEnqueue(()=>{
                    if(box.IsLoaded && box.IsDropDownOpen && UsingPad && FocusManager.GetFocusedElement(XamlRoot) is not ComboBoxItem)
                        HighlightOption(box,Math.Max(0,box.SelectedIndex));
                });
                break;
            case Slider slider:BeginAdjust(slider);break;
            case SelectorBarItem tab:
                var bar=SettingsTabs;
                if(bar.Items.Contains(tab))bar.SelectedItem=tab;
                break;
        }
    }
}
