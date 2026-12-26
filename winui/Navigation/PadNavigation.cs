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

namespace D2X;

public partial class App
{
    Dashboard? padPanel;
    BindingListKey routing;
    readonly record struct BindingListKey(Dashboard? Panel,Dashboard.BindingList? Listen,bool Fn,CommandDialog? Dialog,bool Preview,bool PreviewOnly,WheelShortcut Shortcut,bool Wheel,int QuickMask,bool KeyTest,bool SteamGuard,int[] Bindings,bool Capturing);
    internal void UpdatePadRouting(){
        if(quitting)return;
        if(DaemonConnected){
            var capture=padPanel?.ShortcutEditor is Dashboard.ChordDialog {Recording:true,ReceivePad:not null};
            if(Paused && !capture){
                routing.Panel?.PadDrag(PadInput.DragCancel);
                routing.Panel?.CancelFreeCursor();
                routing=default;
                daemon!.SendPresentation(BuildPresentationState(null));
                return;
            }
            var listener=padPanel?.Map is {Listening:true} map?map:null;
            var panel=capture || General.PadNavigation || listener!=null || padPanel?.TestingAxes==true || padPanel?.TestingKeys==true?padPanel:null;
            bool preview=QuickVisible || full!=null && FullVisible &&
                (full.Tab is Dashboard.OverviewPage or Dashboard.JournalPage || full.Tab==1 && full.AxisView!=null);
            bool exclusive=preview && panel!=null && panel==full && (panel.TestingAxes || panel.TestingKeys) && panel.PadDialog==null;
            var key=new BindingListKey(panel,listener,General.FnPanel,panel?.PadDialog,preview,exclusive,WheelShortcut.Off,WheelOpen,0,exclusive && panel!.TestingKeys,General.SteamInputGuard,General.Buttons,capture);
            if(!Equals(key,routing)){
                routing.Panel?.PadDrag(PadInput.DragCancel);
                routing.Panel?.CancelFreeCursor();
                routing=key;
            }
            bool anyPad=panel!=null || key.Wheel;
            var spec=new PadRouteSpec(anyPad,listener!=null,key.Dialog==null && General.FnPanel,
                preview,exclusive,exclusive,key.Shortcut,key.Wheel,
                panel!=null && key.Dialog==null && listener==null && !exclusive && !key.Wheel,
                panel==full && panel!=null,key.Dialog==null?key.QuickMask:0,key.KeyTest,key.SteamGuard,
                key.Dialog==null?key.Bindings:null,capture);
            daemon!.SendPresentation(BuildPresentationState(spec));
            return;
        }
        if(engine==null)return;
        var localCapture=padPanel?.ShortcutEditor is Dashboard.ChordDialog {Recording:true,ReceivePad:not null};
        if(Paused && !localCapture){
            routing.Panel?.PadDrag(PadInput.DragCancel);
            routing.Panel?.CancelFreeCursor();
            routing=default;
            if(General.Buttons[Shortcut.Pause]==0){engine.Pad.Route=null;return;}
            if(pausedRoute==null){
                var keys=new int[Shortcut.Count];
                keys[Shortcut.Pause]=General.Buttons[Shortcut.Pause];
                var queue=Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
                PadRoute? resume=null;
                resume=new(false,false,false,_=>queue.TryEnqueue(()=>{
                    if(Paused && !Busy && !quitting && engine?.Pad.Route==resume)TogglePause();
                }),Bindings:keys);
                pausedRoute=resume;
            }
            engine.Pad.Route=pausedRoute;return;
        }
        var localListener=padPanel?.Map is {Listening:true} lmap?lmap:null;
        var localPanel=localCapture || General.PadNavigation || localListener!=null || padPanel?.TestingAxes==true || padPanel?.TestingKeys==true?padPanel:null;
        bool localPreview=QuickVisible || full!=null && FullVisible &&
            (full.Tab is Dashboard.OverviewPage or Dashboard.JournalPage || full.Tab==1 && full.AxisView!=null);
        bool localExclusive=localPreview && localPanel!=null && localPanel==full && (localPanel.TestingAxes || localPanel.TestingKeys) && localPanel.PadDialog==null;
        var localKey=new BindingListKey(localPanel,localListener,General.FnPanel,localPanel?.PadDialog,localPreview,localExclusive,WheelShortcut.Off,WheelOpen,0,localExclusive && localPanel!.TestingKeys,General.SteamInputGuard,General.Buttons,localCapture);
        if(localKey==routing && engine.Pad.Route!=null)return;
        routing.Panel?.PadDrag(PadInput.DragCancel);
        routing.Panel?.CancelFreeCursor();
        routing=localKey;
        var dispatcher=Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        PadRoute? route=null;
        void Record(int bits)=>dispatcher.TryEnqueue(()=>{
            if(!quitting && engine?.Pad.Route==route && localPanel==padPanel && localKey.Dialog==localPanel?.PadDialog &&
               localKey.Dialog is Dashboard.ChordDialog {Recording:true} chord)chord.ReceivePad?.Invoke(bits);
        });
        route=new(localPanel!=null || localKey.Wheel,localListener!=null,localKey.Dialog==null && General.FnPanel,button=>{
            // Measure taps at the input edge; a busy dispatcher may drain both at once.
            long sampledAt=Environment.TickCount64;
            dispatcher.TryEnqueue(()=>{
                if(quitting || engine==null || !ReferenceEquals(engine.Pad.Route,route))return;
                DispatchPadButton(localPanel,localListener,localKey,button,sampledAt);
            });
        },localPreview,localExclusive,localExclusive,localKey.Shortcut,localKey.Wheel,
            Cursor:localPanel!=null && localKey.Dialog==null && localListener==null && !localExclusive && !localKey.Wheel,
            FullPanel:localPanel==full && localPanel!=null,QuickMask:localKey.Dialog==null?localKey.QuickMask:0,KeyTest:localKey.KeyTest,SteamGuard:localKey.SteamGuard,Bindings:localKey.Dialog==null?localKey.Bindings:null,CaptureChord:localCapture?Record:null);
        engine.Pad.Route=route;
    }
    void OnDaemonPadCommand(int button,long sampledAt){
        if(quitting)return;
        DispatchPadButton(routing.Panel,routing.Listen,routing,button,sampledAt);
    }
    void OnDaemonChordCaptured(int bits){
        if(quitting)return;
        if(padPanel?.ShortcutEditor is Dashboard.ChordDialog {Recording:true} chord)
            chord.ReceivePad?.Invoke(bits);
    }
    void DispatchPadButton(Dashboard? panel,Dashboard.BindingList? listener,BindingListKey key,int button,long sampledAt){
        if(button is PadInput.DragStart or PadInput.DragEnd or PadInput.DragCancel){
            panel?.PadDrag(Busy || GameBarFocused || panel!=padPanel?PadInput.DragCancel:button);
            return;
        }
        if(button is PadInput.SquareDown or PadInput.SquareUp or PadInput.SquareCancel){
            if(button==PadInput.SquareCancel || Busy || GameBarFocused)panel?.CancelFreeCursor();
            else if(panel!=null && panel==padPanel)panel.SquareCursor(button==PadInput.SquareDown,sampledAt);
            return;
        }
        if(GameBarFocused)return;
        if(key.Wheel){WheelCommand(button);return;}
        if((button&PadInput.ScrollSample)!=0){
            if(!Busy && panel!=null && panel==padPanel)
                panel.PadScroll((button&255)-128,Environment.TickCount64);
            return;
        }
        if((button&PadInput.StickSample)!=0){
            if(!Busy && panel!=null && panel==padPanel)
                panel.PadStick((button&255)-128,((button>>8)&255)-128,sampledAt);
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
        if(button>=PadShortcuts.Command && button<PadShortcuts.Command+Shortcut.Count){RunShortcut(button-PadShortcuts.Command,true);return;}
        if(button==PadInput.Quick){ToggleFnPanel();return;}
        if(button==PadInput.ReturnToGame){ReturnToGame();return;}
        if(panel!=null && panel==padPanel)panel.PadPress(button);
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
        if(full==null || padPanel!=full || Busy || WheelOpen || full.TestingAxes || full.Map?.Listening==true ||
           full.PadDialog!=null || !FullVisible || panelWindow is not {} window)return;
        var target=gameOrigin;
        gameOrigin=default;
        full.ResetWorkspace();
        if(!Testing)target.Restore(Handle(window));
        if(QuickVisible)HideQuick();
        if(!HasTray && !Testing)
            ((Microsoft.UI.Windowing.OverlappedPresenter)window.AppWindow.Presenter).Minimize();
        else window.AppWindow.Hide();
        padPanel=null;
        SyncPresentation();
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
        if(requestedPanel==panel && panelWindow!=null && !Testing && Native.GetForegroundWindow()==Handle(panelWindow))
            DropPanelRequest();
        panel.ExitPad();
    }
    void DropPanelRequest(){
        var panel=requestedPanel;
        requestedPanel=null;requestedOrigin=default;
        if(raisedForPad && panel!=null && panelWindow is {} window){
            if(window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
                presenter.IsAlwaysOnTop=panel==compact && compact?.Pin.IsChecked==true;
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
        if(requestedPanel is not {} panel || panelWindow is not {} host || Testing || quitting)return;
        var foreground=Shell.FocusTarget.Capture();
        var presenter=host.AppWindow.Presenter as Microsoft.UI.Windowing.OverlappedPresenter;
        bool minimized=presenter?.State==Microsoft.UI.Windowing.OverlappedPresenterState.Minimized;
        bool enabled=General.PadNavigation && !Paused && !GameBarFocused;
        bool activeWindow=foreground.Window==Handle(host);
        if(activeWindow && enabled && !minimized && host.AppWindow.IsVisible){
            if(raisedForPad && presenter!=null){
                presenter.IsAlwaysOnTop=panel==compact && compact?.Pin.IsChecked==true;
                raisedForPad=false;
            }
            return;
        }
        if(WheelOpen)return;
        if((!Busy || panel.PadDialog!=null || fullscreenScan!=null) && CanHoldPanel(requestedOrigin,foreground,host.AppWindow.IsVisible,minimized,enabled)){
            if(presenter!=null && !presenter.IsAlwaysOnTop){
                presenter.IsAlwaysOnTop=true;raisedForPad=true;
            }
            if(padPanel!=panel){
                padPanel=panel;UpdatePadRouting();
                panel.UsePad();if(panel.PadDialog==null)panel.FocusHome();
            }
            return;
        }
        DropPanelRequest();
        if(activeWindow)return;
        if(padPanel==panel){
            padPanel=null;panel.SetKeyPreview(false);panel.ExitPad();
            if(panel.TestingAxes)panel.SetAxisTest(false,false);
            panel.Map?.StopListening();
            UpdatePadRouting();
        }
        if(panel==compact && !Busy && !WheelOpen && !returningFocus && compact?.Pin.IsChecked!=true &&
            QuickVisible && compact?.Profiles.IsDropDownOpen!=true)HideQuick();
    }
    internal void ShowWithPad(Dashboard panel){
        BeginPanelRequest(panel);
        if(panel==compact)ShowQuick();
        else if(QuickVisible){_=ExpandQuick(Dashboard.OverviewPage,true);return;}
        else ShowFull();
        CheckPanelRequest();
        if(Paused || !General.PadNavigation)return;
        panel.UsePad();panel.FocusHome();
    }
    bool returningFocus;
    void ToggleFnPanel(){
        if(QuickVisible && (padPanel==compact || fnOrigin.Window!=0)){
            var origin=fnOrigin;
            fnOrigin=default;
            // Hand the foreground back while our window still has activation rights.
            returningFocus=true;
            try{
                if(!Testing && panelWindow!=null)origin.Restore(Handle(panelWindow));
                HideQuick();
            }finally{returningFocus=false;}
            return;
        }
        if(!Testing)fnOrigin=Shell.FocusTarget.Capture();
        if(padPanel==null && active!=null){
            int i=Config.Profiles.FindIndex(p=>ReferenceEquals(p,active));
            if(i>=0 && i!=index)Select(i);
        }
        ShowWithPad(EnsureCompact());
    }
    void TrackPanel(Window host){
        host.Activated+=(_,e)=>{
            var panel=ActivePanel;
            if(Testing || quitting || panel==null)return;
            if(e.WindowActivationState==WindowActivationState.Deactivated){
                if(requestedPanel==panel && (!Busy || panel.PadDialog!=null || fullscreenScan!=null || WheelOpen) && !returningFocus){
                    // WM_ACTIVATE can precede the final foreground change.
                    host.DispatcherQueue.TryEnqueue(CheckPanelRequest);
                    return;
                }
                if(padPanel==panel){
                    padPanel=null;
                    panel.SetKeyPreview(false);
                    if(panel.TestingAxes)panel.SetAxisTest(false,false);
                    panel.ExitPad();
                    panel.Map?.StopListening();
                }
            }else{
                if(requestedPanel!=null && requestedPanel!=panel)DropPanelRequest();
                padPanel=panel;
            }
            UpdatePadRouting();
        };
        host.AppWindow.Changed+=(_,e)=>{
            if(quitting)return;
            if(e.DidVisibilityChange || e.DidPresenterChange || e.DidSizeChange && PanelActive!=(ActivePanel?.Presenting==true))
                SyncPresentation();
            var panel=ActivePanel;
            if(panel==null)return;
            if(e.DidVisibilityChange && !host.AppWindow.IsVisible && requestedPanel==panel)DropPanelRequest();
            if(e.DidVisibilityChange && !host.AppWindow.IsVisible)panel.heroOrb?.Dismiss();
            if(e.DidVisibilityChange && panel==full){
                if(!host.AppWindow.IsVisible)panel.SetKeyPreview(false);
                if(!host.AppWindow.IsVisible && panel.TestingAxes)panel.SetAxisTest(false,false);
                UpdatePadRouting();
            }
            if(e.DidVisibilityChange && panel==compact && full!=null){

                UpdatePadRouting();
            }
            if(e.DidVisibilityChange && !host.AppWindow.IsVisible && panel==compact)fnOrigin=default;
            if(e.DidVisibilityChange && !host.AppWindow.IsVisible && padPanel==panel){
                padPanel=null;
                panel.ExitPad();
                panel.Map?.StopListening();
                UpdatePadRouting();
            }
        };
    }
}

public sealed partial class Dashboard
{
    internal void FocusHome(){
        if(QuickSchemeOpen)FocusItem(QuickSchemeCollapse);
        else if(Map!=null)Map.FocusFirst();
        else if(!editor)FocusItem(Bind);
        else if(preferences)FocusItem(SettingsTabs.SelectedItem??(Control)Preferences);
        else if(Tab==OverviewPage)FocusItem(FirstCardControl());
        else if(Tab==JournalPage && Journal!=null)FocusItem(PreviewKeys.IsEnabled?PreviewKeys:(Control)Journal.Commands.Children[0]);
        else if(Tab==OutputPage)FocusItem(ProfileRows.Children.ElementAtOrDefault(app.index) as Control??Bind);
        else if(Tab==1 && AxisTest is {IsEnabled:true})FocusItem(AxisTest);
        else FocusItem(PadControls(Page).FirstOrDefault()??SectionLink(SchemePage));
    }

    // Walk the actual page, never a control template or a hidden panel.
    internal static IEnumerable<Control> PadControls(DependencyObject root){
        if(root is FrameworkElement {Visibility:Visibility.Collapsed} or ScrollViewer {IsEnabled:false} or Border {IsHitTestVisible:false})yield break;
        if(root is ButtonBase or ToggleSwitch or ComboBox or Slider){
            if(root is Control {IsEnabled:true,IsTabStop:true} control)yield return control;
            yield break;
        }
        if(root is InputPreview journal){
            foreach(var child in PadControls(journal.Commands))yield return child;
            yield break;
        }
        if(root is Viewbox {Child:{} view}){
            foreach(var child in PadControls(view))yield return child;
            yield break;
        }
        if(root is ScrollViewer {Content:DependencyObject content}){
            foreach(var child in PadControls(content))yield return child;
            yield break;
        }
        if(root is ContentControl {IsEnabled:true,Content:DependencyObject nested}){
            foreach(var child in PadControls(nested))yield return child;
        }else if(root is Panel panel){
            foreach(var item in panel.Children)
                foreach(var child in PadControls(item))yield return child;
        }else if(root is Border {Child:{} element}){
            foreach(var child in PadControls(element))yield return child;
        }
    }
    internal sealed class Confirmation : CommandDialog
    {
        internal Button? CancelButton=>Command("CloseButton");
        internal Button? AcceptButton=>Command("PrimaryButton");
        internal Confirmation(){
            DefaultButton=ContentDialogButton.Close;
            PrimaryButtonText="确认";CloseButtonText="取消";
            Opened+=(_,_)=>CancelButton?.Focus(FocusState.Programmatic);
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
    internal CommandDialog? PadDialog=>(CommandDialog?)ActivePicker??ShortcutEditor??ActiveConfirmation;
    internal void PadPress(int key){
        if(XamlRoot==null)return;
        if(ShortcutEditor is {} edit){ShortcutPress(edit,key);return;}
        if(ActivePicker is {} picker){picker.PadPress(key);return;}
        if(ActiveConfirmation is {} dialog){UsePad();dialog.Press(key);return;}
        if(app.Busy || app.StagingPanel || app.Expanding || Map?.Listening==true)return;
        UsePad();
        if(editingLine!=null){
            if(key is 1 or 2)FinishName(key==1,true);
            return;
        }
        if(TestingKeys){if(key==2)SetKeyPreview(false);return;}
        ClearPlanHover();
        if(TestingAxes){if(key==2)SetAxisTest(false);return;}
        if(adjusting!=null && Adjust(key))return;
        var focus=FocusManager.GetFocusedElement(XamlRoot) as Control;
        var popup=VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).LastOrDefault(x=>x.IsOpen && x.IsLightDismissEnabled);
        // WinUI moves focus into the popup, so the focused control may be a ComboBoxItem.
        var open=PadControls(PadScope).OfType<ComboBox>().FirstOrDefault(box=>box.IsDropDownOpen);
        if(open!=null){BrowseOptions(open,key);return;}
        if(ActionsMenu.IsOpen && HandleMenu(ActionsMenu,key,focus))return;
        if(PlanToolsMenu.IsOpen && HandleMenu(PlanToolsMenu,key,focus))return;
        if(activePlanMenu is {IsOpen:true} && HandleMenu(activePlanMenu,key,focus))return;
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
        if(commandLine is {} ownerLine && (focus==RenameLine || focus==DeleteLine)){
            if(key==1)Activate((Button)focus);
            else if(key is 6 or 7){
                bool inward=key==(commandsOnLeft?6:7);
                if(inward && focus==RenameLine && DeleteLine.IsEnabled)FocusItem(DeleteLine);
                else if(!inward && focus==DeleteLine)FocusItem(RenameLine);
                else{HideLineCommands();FocusItem(ownerLine);}
            }
            else if(key is 2 or 3 or 4 or 5){HideLineCommands();FocusItem(ownerLine);}
            return;
        }
        if(DraggingWithPad){
            if(key==2)PadDrag(PadInput.DragCancel);
            if(key==14){PadDrag(PadInput.DragEnd);TidyBranches();}
            return;
        }
        if(key==14){
            if(editor && Tab==OverviewPage && grabbed==null){
                EndCursor();TidyBranches();
            }
            return;
        }
        if(key is 10 or 11){
            if(Map?.Detail==true || !editor && (QuickSchemeOpen || Map!=null))return;
            if(!editor || Tab==OverviewPage){
                if(grabbed==null)ScrollRoute(key==10?120:-120,Environment.TickCount64,orb:false);
            }
            else StepSection(key==10?-1:1);
            return;
        }
        if(freeCursor && key is 0 or 1 or 4 or 5 or 6 or 7){
            if(key==1)ActivateAtCursor();
            return;
        }
        if(cursorActive){
            if(key is 0 or 1 or 3){
                if(cursorTarget==null || cursorTarget!=focus || !cursorTarget.IsEnabled ||
                    !CursorBounds(cursorTarget,out var bounds) || Gap(cursorPoint,bounds)>ReleaseDistance(cursorTarget))return;
            }
            if(key!=1 || focus is Slider or ComboBox)EndCursor();
        }
        if(key==2){
            if(focus==AdminRestart || focus==AdminDismiss){DismissAdminIsland();return;}
            if(!editor && QuickSchemeOpen){SetQuickSchemeOpen(false);return;}
            if(Map?.Back()==true || CloseBindings())return;
            if(editor && Tab!=OverviewPage){ReturnFromSettings(true);return;}
            if(!editor)app.HideQuick();
            else StandbyTools();
            return;
        }

        if(key==9){
            if(editor)_=app.CollapseFull(true);
            else _=app.ExpandQuick(OverviewPage,true);
            return;
        }
        if(QuickSchemeOpen && (focus==null || !PadControls(QuickSchemeShade).Contains(focus))){
            FocusHome();return;
        }
        if(key==3){
            if(focus is not Button target || !PadControls(PadScope).Contains(target))return;
            if(editor && Tab==OutputPage && ProfileRows.Children.IndexOf(target) is int index && index>=0)
                ShowManagerMenu(target,index);
            else if(target is PlanCallout line && line.Tag is Profile)ShowLineCommands(line,true);
            else if(target.ContextFlyout is {} menu)menu.ShowAt(target);
            else if(target.Flyout is {} actions)actions.ShowAt(target);
            return;
        }
        if(focus==null || !PadControls(PadScope).Contains(focus)){FocusHome();return;}
        // Only a manual stick scroll can leave a previously focused row behind.
        // Directional focus already requested its own scroll; let fast confirms through.
        if(key is 0 or 1 or 7 && lastStickPane is {} owner && ContainerOf(focus)==owner && !InView(focus,owner)){
            FocusItem(focus);return;
        }
        if(key is 0 or 7 && Tab==OutputPage && focus is Button scheme && ProfileRows.Children.IndexOf(scheme) is int pos && pos>=0){
            if(key==7)ShowManagerMenu(scheme,pos);
            else ApplyManagerProfile(pos);
            return;
        }
        if(key==0 && Map is {Detail:false} list && list.Direction.SelectedIndex==0 && focus is Button b && list.Rows.Contains(b)){
            list.StartListening((int)b.Tag);return;
        }
        if(key is >=4 and <=7){MovePad(focus,key);return;}
        if(key==1 && focus==ToolStandby){OpenTools();return;}
        if(key==1)Activate(focus);
    }

    static void HighlightOption(ComboBox box,int index){
        if(box.ContainerFromIndex(index) is not ComboBoxItem row)return;
        row.Focus(FocusState.Keyboard);
        // Popup padding and focus scrolling can change after the focus event.
        // Correct against the painted viewport, never an older container's origin.
        void Reveal(){
            if(!box.IsDropDownOpen || !row.IsLoaded || row.FocusState==FocusState.Unfocused)return;
            if(ContainerOf(row) is not ScrollViewer pane || pane.ViewportHeight<=0){
                row.StartBringIntoView(new BringIntoViewOptions{AnimationDesired=false});return;
            }
            // Target the row in unscrolled content coordinates. The viewport's
            // visual transform can still reflect the previous focus animation.
            if(pane.Content is not FrameworkElement content)return;
            var r=row.TransformToVisual(content).TransformBounds(new(0,0,row.ActualWidth,row.ActualHeight));
            double height=Math.Min(pane.ViewportHeight,pane.ActualHeight);
            double top=r.Top+content.Margin.Top;
            double goal=Math.Clamp(pane.VerticalOffset,Math.Min(top-4,top+r.Height+4-height),top-4);
            pane.ChangeView(null,Math.Clamp(goal,0,pane.ScrollableHeight),null,true);
        }
        Reveal();
        row.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,()=>Reveal());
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
            case HyperlinkButton link:((IInvokeProvider)new HyperlinkButtonAutomationPeer(link)).Invoke();break;
            case ToggleButton button:
                ((IToggleProvider)(button is CheckBox check?new CheckBoxAutomationPeer(check):new ToggleButtonAutomationPeer(button))).Toggle();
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
        }
    }
}
