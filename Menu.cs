using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

sealed class GlassMenu : Window {
    static GlassMenu active;
    readonly StackPanel rows = new StackPanel();
    static SolidColorBrush Brush(byte a, byte r, byte g, byte b) {
        return new SolidColorBrush(Color.FromArgb(a,r,g,b));
    }
    static readonly Brush ink = Brush(255,245,246,252), muted = Brush(255,195,201,214);
    static readonly Brush highlight = Brush(48,200,211,230);
    static readonly Brush actionHighlight = Brush(105,119,162,196);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr handle);
    [DllImport("user32.dll")] static extern bool EnableWindow(IntPtr hwnd,bool enable);
    [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr handle);
    [DllImport("user32.dll")] static extern IntPtr SetActiveWindow(IntPtr handle);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr handle,IntPtr process);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint attach,uint attachTo,bool value);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    readonly bool compact;
    readonly Border surface;
    UIElement initialFocus;
    bool closing;
    bool preserveWhenInactive;
    public GlassMenu(Color tone, bool compact) {
        this.compact=compact;
        WindowStyle = WindowStyle.None; AllowsTransparency = true;
        Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false; Topmost = compact;
        if (compact) { Width=136; SizeToContent=SizeToContent.Height; }
        else { Width=240; SizeToContent=SizeToContent.Height; }
        FontFamily = new FontFamily("Segoe UI"); FontSize = 14; Foreground = ink;
        surface = new Border { CornerRadius=new CornerRadius(14), BorderThickness=new Thickness(1),
            BorderBrush=Brush(75,140,147,167), Padding=new Thickness(compact ? 4 : 7),
            Background=new LinearGradientBrush(Color.FromArgb(249,65,66,78),Color.FromArgb(250,46,48,58),68) };
        surface.Child = new ScrollViewer {Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                                          HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        Content=surface; ThinEdge(surface); Theme(tone);
        Deactivated += delegate {
            if (closing || preserveWhenInactive || !IsVisible) return;
            Window owner=Owner;
            bool clickedOwner=CursorInsideOwner();
            Dismiss();
            if(clickedOwner && owner!=null) Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(delegate {
                if(!owner.IsVisible) return;
                IntPtr ownerHandle=new WindowInteropHelper(owner).Handle;
                if(owner.IsActive || GetForegroundWindow()==ownerHandle) return;
                SetWindowPos(ownerHandle,IntPtr.Zero,0,0,0,0,0x13);
            }));
        };
        if (compact) {
            var watch=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(16) };
            bool pressed=false;
            watch.Tick+=delegate {
                bool down=(GetAsyncKeyState(1)&0x8000)!=0;
                bool outsideClick=down && !pressed && !CursorInside();
                pressed=down;
                if(outsideClick && !closing && !preserveWhenInactive) Dismiss();
            };
            Loaded+=delegate { pressed=(GetAsyncKeyState(1)&0x8000)!=0; watch.Start(); };
            Closed+=delegate { watch.Stop(); };
        }
        Closed += delegate { if (active==this) active=null; };
        PreviewKeyDown += delegate(object sender,KeyEventArgs e) {
            if (aboutOpen || Keyboard.FocusedElement is TextBox) return;
            if (e.Key==Key.Escape) { e.Handled=true; Dismiss(); }
            if (e.Key==Key.Down || e.Key==Key.Up) {
                var current=Keyboard.FocusedElement as UIElement;
                if (current!=null) current.MoveFocus(new TraversalRequest(e.Key==Key.Down ? FocusNavigationDirection.Next : FocusNavigationDirection.Previous));
                e.Handled=true;
            }
        };
        KeyboardNavigation.SetTabNavigation(rows, KeyboardNavigationMode.Cycle);
    }
    public static Brush Rim(Color tone) {
        return new SolidColorBrush(Color.FromArgb(185,(byte)(tone.R*.87),(byte)(tone.G*.87),(byte)(tone.B*.87)));
    }
    public static void ThinEdge(Border border) {
        border.SnapsToDevicePixels=true;
        Action resize=delegate {
            var source=PresentationSource.FromVisual(border);
            if(source==null || source.CompositionTarget==null) return;
            var m=source.CompositionTarget.TransformToDevice;
            var thickness=new Thickness(1/m.M11,1/m.M22,1/m.M11,1/m.M22);
            if(border.BorderThickness!=thickness) border.BorderThickness=thickness;
        };
        border.Loaded+=delegate {resize();};
        border.LayoutUpdated+=delegate {resize();};
    }
    Color themeTone;
    public void Theme(Color tone) {
        themeTone=tone;
        var light=Color.FromArgb(216,(byte)(tone.R+26),(byte)(tone.G+25),(byte)(tone.B+28));
        surface.Background=new LinearGradientBrush(light,Color.FromArgb(231,tone.R,tone.G,tone.B),64);
        surface.BorderBrush=Rim(tone);
    }
    Border MenuShade() {
        return new Border {CornerRadius=surface.CornerRadius,Background=Brush(64,0,0,0)};
    }
    ContextMenu optionsPopup;
    public ContextMenu CreateOptionsPopup(Button anchor) {
        Content=null;
        var popup=new ContextMenu {
            PlacementTarget=anchor, Placement=PlacementMode.Bottom, VerticalOffset=4,
            Width=Width, MaxHeight=500, Background=Brushes.Transparent,
            BorderThickness=new Thickness(0), Padding=new Thickness(0),
            FontFamily=FontFamily, FontSize=FontSize, Foreground=Foreground
        };
        var presenter=new FrameworkElementFactory(typeof(ContentPresenter));
        popup.Tag=surface;
        presenter.SetValue(ContentPresenter.ContentProperty,new TemplateBindingExtension(FrameworkElement.TagProperty));
        popup.Template=new ControlTemplate(typeof(ContextMenu)){VisualTree=presenter};
        optionsPopup=popup;
        return popup;
    }
    internal Window embeddedOwner;
    internal Action removePanel;
    internal bool Confirming { get { return preserveWhenInactive; } }
    internal Border TakePanel() { Content=null; return surface; }
    public void Dismiss() {
        if(removePanel!=null) { var remove=removePanel; removePanel=null; remove(); return; }
        if (optionsPopup!=null) { optionsPopup.IsOpen=false; return; }
        if (!closing) { closing=true; Close(); }
    }
    bool aboutOpen;
    public void ShowAbout(Action openContact) {
        if(aboutOpen) return;
        var panel=new GlassMenu(themeTone,true);
        var contact=panel.Row("TG @mne_xoJlodno","\uE128",openContact,false);
        var contactText=Label("TG @mne_xoJlodno",ink,12);
        CenterGlyphs(contactText);
        contact.Content=contactText;
        panel.Divider();
        panel.Row("Back","\uE72B",panel.Dismiss,false);
        ShowTrayPanel(panel);
    }
    public void ShowTrayPanel(GlassMenu panel) {
        var previous=Keyboard.FocusedElement as UIElement;
        var host=new Grid();
        panel.removePanel=delegate {
            host.Children.Remove(surface);
            Content=surface;
            surface.IsEnabled=true;
            aboutOpen=false;
            preserveWhenInactive=false;
            if(previous!=null && previous.IsVisible) previous.Focus();
        };
        var overlay=panel.TakePanel();
        overlay.BorderBrush=null;
        overlay.VerticalAlignment=VerticalAlignment.Center;
        overlay.Margin=new Thickness(3,0,3,0);
        var layer=new Grid();
        layer.Children.Add(MenuShade());
        layer.Children.Add(overlay);
        aboutOpen=true;
        preserveWhenInactive=true;
        surface.IsEnabled=false;
        Content=null;
        host.Children.Add(surface);
        host.Children.Add(layer);
        Content=host;
        if(panel.initialFocus!=null) {
            layer.PreviewKeyDown+=delegate(object sender,KeyEventArgs e) {
                if(e.Key==Key.Escape) { e.Handled=true; panel.Dismiss(); }
            };
            panel.FocusFirst();
        } else ((Button)panel.rows.Children[panel.rows.Children.Count-1]).Focus();
    }
    public void ShowConfirmation(GlassMenu dialog,Point px) {
        preserveWhenInactive=true;
        if(embeddedOwner!=null) {
            var host=(Grid)surface.Parent;
            var panel=dialog.TakePanel();
            var previous=Keyboard.FocusedElement as UIElement;
            var layer=new Grid { Background=Brushes.Transparent };
            panel.MaxWidth=144;
            panel.Margin=new Thickness(8,0,8,0);
            panel.HorizontalAlignment=HorizontalAlignment.Stretch;
            panel.VerticalAlignment=VerticalAlignment.Center;
            var menuBounds=new Grid {
                Margin=surface.Margin,
                HorizontalAlignment=surface.HorizontalAlignment,
                VerticalAlignment=surface.VerticalAlignment
            };
            menuBounds.SetBinding(WidthProperty,new System.Windows.Data.Binding("ActualWidth"){Source=surface});
            menuBounds.SetBinding(HeightProperty,new System.Windows.Data.Binding("ActualHeight"){Source=surface});
            var frame=(Border)embeddedOwner.Content;
            var pad=frame.Padding;
            var edge=frame.BorderThickness;
            var shadeAll=new Border {Background=Brush(64,0,0,0),CornerRadius=frame.CornerRadius,
                Margin=new Thickness(-pad.Left-edge.Left,-pad.Top-edge.Top,-pad.Right-edge.Right,-pad.Bottom-edge.Bottom)};
            layer.Children.Add(shadeAll);
            menuBounds.Children.Add(panel);
            layer.Children.Add(menuBounds);
            Grid.SetRowSpan(layer,Math.Max(1,host.RowDefinitions.Count));
            Panel.SetZIndex(layer,20);
            surface.IsEnabled=false;
            KeyboardNavigation.SetTabNavigation(layer,KeyboardNavigationMode.Cycle);
            layer.PreviewKeyDown+=delegate(object sender,KeyEventArgs e) {
                if(e.Key==Key.Escape) { e.Handled=true; dialog.Dismiss(); }
            };
            dialog.removePanel=delegate {
                host.Children.Remove(layer);
                surface.IsEnabled=true;
                preserveWhenInactive=false;
                if(previous!=null && previous.IsVisible) previous.Focus();
            };
            host.Children.Add(layer);
            dialog.FocusFirst();
            return;
        }
        var shade=MenuShade();
        var shadedMenu=new Grid();
        Content=null;
        shadedMenu.Children.Add(surface);
        shadedMenu.Children.Add(shade);
        Content=shadedMenu;
        Action restore=delegate {
            shadedMenu.Children.Remove(surface);
            Content=surface;
        };
        dialog.Closed+=delegate {restore();};
        if(IsVisible && !closing) dialog.Owner=this;
        dialog.Topmost=true;
        dialog.Closed+=delegate {
            Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(delegate {
                preserveWhenInactive=false; if(embeddedOwner!=null && removePanel!=null && embeddedOwner.IsActive) FocusFirst();
                if(IsVisible && !closing) {
                    active=this;
                    FocusFirst();
                    ActivateAndFocus();
                }
            }));
        };
        var ownerHandle=new WindowInteropHelper(this).Handle;
        dialog.Closed+=delegate { EnableWindow(ownerHandle,true); };
        try {
            dialog.ShowAt(px,this);
            if(dialog.IsVisible) EnableWindow(ownerHandle,false);
        } catch {
            if(Content==shadedMenu) restore();
            EnableWindow(ownerHandle,true);
            preserveWhenInactive=false;
            throw;
        }
    }
    [StructLayout(LayoutKind.Sequential)] struct Bounds { public int Left,Top,Right,Bottom; }
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr hwnd,out Bounds bounds);
    [DllImport("user32")] static extern bool GetCursorPos(out System.Drawing.Point point);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    bool CursorInside() {
        Bounds bounds; System.Drawing.Point point;
        var hwnd=new WindowInteropHelper(this).Handle;
        return GetWindowRect(hwnd,out bounds) && GetCursorPos(out point) &&
            point.X>=bounds.Left && point.X<bounds.Right && point.Y>=bounds.Top && point.Y<bounds.Bottom;
    }
    bool CursorInsideOwner() {
        if(Owner==null || !Owner.IsVisible) return false;
        Bounds bounds; System.Drawing.Point point;
        IntPtr ownerHandle=new WindowInteropHelper(Owner).Handle;
        return GetWindowRect(ownerHandle,out bounds) && GetCursorPos(out point) &&
            point.X>=bounds.Left && point.X<bounds.Right && point.Y>=bounds.Top && point.Y<bounds.Bottom;
    }
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);
    public void At(Point px) {
        At(px,null);
    }
    public void ShowAt(Point px,GlassMenu preserve) { At(px,preserve); }
    void At(Point px,GlassMenu preserve) {
        if (active!=null && active!=this && active!=preserve) active.Dismiss();
        active=this;
        var handle=new WindowInteropHelper(this).EnsureHandle();
        var screen=Forms.Screen.FromPoint(new System.Drawing.Point((int)px.X,(int)px.Y));
        var area=screen.Bounds;
        var work=screen.WorkingArea;
        // Establish monitor DPI before measuring the menu, then place using actual HWND pixels.
        IntPtr order=Topmost ? new IntPtr(-1) : IntPtr.Zero;
        uint positioningFlags=Topmost ? 0x11u : 0x15u;
        SetWindowPos(handle,order,(int)px.X,(int)px.Y,0,0,positioningFlags);
        var transform=HwndSource.FromHwnd(handle).CompositionTarget.TransformFromDevice;
        MaxHeight=Math.Min(compact ? double.PositiveInfinity : 500,area.Height*transform.M22);
        Action position=delegate {
            Bounds r;
            if (closing || !GetWindowRect(handle,out r)) return;
            int width=r.Right-r.Left,height=r.Bottom-r.Top;
            int x=(int)px.X+2,y=(int)px.Y+2;
            if (x+width>area.Right) x=(int)px.X-width-2;
            if (compact) {
                if (work.Bottom<area.Bottom) y=(int)px.Y-height-2;
                else if (work.Top>area.Top) y=(int)px.Y+2;
                else if (work.Right<area.Right) x=(int)px.X-width-2;
                else if (work.Left>area.Left) x=(int)px.X+2;
            } else {
                if (y+height>work.Bottom) {
                    int top=(int)px.Y;
                    y=top-height-2;
                }
                if(y<work.Top) y=work.Top;
            }
            Bounds parentBounds;
            if (preserve!=null && GetWindowRect(new WindowInteropHelper(preserve).Handle,out parentBounds)) {
                x=parentBounds.Left+(parentBounds.Right-parentBounds.Left-width)/2;
                y=parentBounds.Top+(parentBounds.Bottom-parentBounds.Top-height)/2;
                x=Math.Max(work.Left,Math.Min(x,work.Right-width));
                y=Math.Max(work.Top,Math.Min(y,work.Bottom-height));
            }
            x=Math.Max(area.Left,Math.Min(x,area.Right-width));
            y=Math.Max(area.Top,Math.Min(y,area.Bottom-height));
            SetWindowPos(handle,order,x,y,0,0,positioningFlags);
        };
        SizeChanged+=delegate { if (IsVisible) Dispatcher.BeginInvoke(position); };
        Opacity=0; Show(); UpdateLayout(); position(); Opacity=1;
        ActivateAndFocus();
        if(!compact) Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(delegate { if(IsVisible && IsActive) ActivateAndFocus(); }));
    }
    void ActivateAndFocus() {
        IntPtr handle=new WindowInteropHelper(this).Handle;
        IntPtr foreground=GetForegroundWindow();
        uint currentThread=GetCurrentThreadId();
        uint foregroundThread=foreground==IntPtr.Zero ? 0 : GetWindowThreadProcessId(foreground,IntPtr.Zero);
        bool attached=foregroundThread!=0 && foregroundThread!=currentThread && AttachThreadInput(currentThread,foregroundThread,true);
        try {
            BringWindowToTop(handle);
            SetForegroundWindow(handle);
            Activate();
            SetActiveWindow(handle);
            FocusFirst();
        } finally {
            if(attached) AttachThreadInput(currentThread,foregroundThread,false);
        }
    }
    public void FocusFirst() {
        if(initialFocus!=null && initialFocus.Focus()) { Keyboard.Focus(initialFocus); return; }
        rows.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }
    public StackPanel TrayList(out ScrollViewer viewer) {
        var outer=(ScrollViewer)surface.Child;
        outer.VerticalScrollBarVisibility=ScrollBarVisibility.Disabled;
        var list=new StackPanel();
        viewer=new ScrollViewer {Content=list,MaxHeight=5*NoteRowHeight,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        viewer.Resources.Add(typeof(ScrollBar),Card.ScrollStyle());
        rows.Children.Add(viewer);
        return list;
    }
    const double NoteRowHeight=35;
    public void Clear() { rows.Children.Clear(); }
    public UIElement Divider() {
        var divider=new Border {Height=1, Margin=new Thickness(8,compact ? 2 : 2,8,compact ? 2 : 2),Background=Brush(43,215,220,234)};
        rows.Children.Add(divider);
        return divider;
    }
    public void Remove(UIElement item) { var parent=item==null ? null : VisualTreeHelper.GetParent(item) as Panel; if(parent!=null) parent.Children.Remove(item); }
    static TextBlock Label(string text, Brush color, double size) {
        return new TextBlock {Text=text,Foreground=color,FontSize=size,VerticalAlignment=VerticalAlignment.Center,
                              TextTrimming=TextTrimming.CharacterEllipsis};
    }
    static readonly Brush deleteFill=Brush(58,190,88,96), deleteInk=Brush(255,255,214,212);
    public Button Row(string title,string symbol,Action action,bool dismiss=true,Color? swatch=null,string suffix=null,bool destructive=false) {
        var button=MakeButton(title,true,destructive ? Brush(90,190,88,96) : null);
        var rowInk=destructive ? deleteInk : ink;
        if(destructive) button.Background=deleteFill;
        var line=new DockPanel {Margin=new Thickness(compact ? 4 : 11,0,compact ? 4 : 10,0)};
        double iconSize=compact ? (symbol=="\uE710" ? Card.AddIconSize : Card.ToolIconSize) : 14;
        var icon=Label(symbol,rowInk,iconSize); icon.FontFamily=new FontFamily("Segoe MDL2 Assets"); icon.Width=compact ? 18 : 26;
        if(compact) { icon.TextAlignment=TextAlignment.Center; icon.RenderTransform=new TranslateTransform(0,1.5); }
        if(compact && symbol=="\uE8BB") {
            line.Children.Add(new Grid {Width=18, Children={ActionIcon(true,ink)}});
        } else line.Children.Add(icon);
        if (swatch.HasValue) {
            var dot=new Border {Width=14,Height=14,CornerRadius=new CornerRadius(7),BorderThickness=new Thickness(1),
                BorderBrush=muted,Background=new SolidColorBrush(swatch.Value),VerticalAlignment=VerticalAlignment.Center};
            DockPanel.SetDock(dot,Dock.Right);line.Children.Add(dot);
        }
        if (suffix!=null) {var arrow=Label(suffix,muted,19);DockPanel.SetDock(arrow,Dock.Right);line.Children.Add(arrow);}
        line.Children.Add(Label(title,rowInk,compact ? 12.5 : 14));button.Content=line;
        button.Click+=delegate { if (dismiss) Dismiss(); action(); };
        rows.Children.Add(button);
        return button;
    }
    Button MakeButton(string title,bool hover=true,Brush hoverBrush=null) {
        var button=new Button {Foreground=ink,FontFamily=FontFamily,Height=compact ? 27 : 35,Cursor=Cursors.Hand,
            Background=Brushes.Transparent,BorderThickness=new Thickness(0),HorizontalContentAlignment=HorizontalAlignment.Stretch};
        System.Windows.Automation.AutomationProperties.SetName(button,title);
        var round=new FrameworkElementFactory(typeof(Border)); round.Name="surface";
        round.SetValue(Border.CornerRadiusProperty,new CornerRadius(8)); round.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
        var presenter=new FrameworkElementFactory(typeof(ContentPresenter));
        if(compact) presenter.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
        round.AppendChild(presenter);
        var template=new ControlTemplate(typeof(Button)) {VisualTree=round};
        if(hover) {
            var trigger=new Trigger {Property=IsMouseOverProperty,Value=true};
            trigger.Setters.Add(new Setter(Border.BackgroundProperty,hoverBrush ?? highlight,"surface"));
            template.Triggers.Add(trigger);
        }
        button.Template=template; button.FocusVisualStyle=null;
        return button;
    }
    public void ConfirmDelete(string caption,Action confirm) {
        ConfirmDelete("Delete note","Delete note?",caption,"Delete",confirm);
    }
    public void ConfirmDeleteAll(Action confirm) {
        ConfirmDelete("Delete all notes","Delete all notes?",null,"Delete all",confirm);
    }
    void ConfirmDelete(string title,string prompt,string details,string deleteLabel,Action confirm) {
        surface.BorderBrush=null;
        Title=title;
        var heading=Label(prompt,ink,compact ? 12 : 16);
        if(compact) { heading.TextWrapping=TextWrapping.Wrap; heading.TextAlignment=TextAlignment.Center; }
        heading.FontWeight=FontWeights.SemiBold;
        heading.Margin=compact ? new Thickness(1,2,1,3) : new Thickness(9,6,9,4);
        rows.Children.Add(heading);
        if(details!=null) {
        var name=Label(details,muted,13);
        name.ToolTip=details;
        name.TextWrapping=compact ? TextWrapping.NoWrap : TextWrapping.Wrap;
        if(compact) { name.FontSize=11; name.TextAlignment=TextAlignment.Center; }
        name.MaxHeight=54;
        name.Margin=new Thickness(9,0,9,5);
        rows.Children.Add(name);
        Divider();
        }
        initialFocus=ActionPair("Cancel",Dismiss,deleteLabel,delegate { Dismiss(); confirm(); });
    }
    public Button ActionPair(string leftLabel,Action leftAction,string rightLabel,Action rightAction) {
        var actions=new Grid {Margin=new Thickness(2,2,2,1)};
        actions.ColumnDefinitions.Add(new ColumnDefinition());
        actions.ColumnDefinitions.Add(new ColumnDefinition());
        rows.Children.Add(actions);
        var cancel=MakeButton(leftLabel);
        var delete=MakeButton(rightLabel);
        foreach (var button in new[]{cancel,delete}) {
            bool destructive=button==delete;
            var text=Label(destructive ? rightLabel : leftLabel,destructive ? deleteInk : ink,13);
            text.HorizontalAlignment=HorizontalAlignment.Center;
            button.Height=21; text.FontSize=11;
            button.Content=text;
            var cell=new Border {CornerRadius=new CornerRadius(8),Margin=new Thickness(2,0,2,0),
                Background=destructive ? deleteFill : Brush(26,216,224,236),Child=button};
            Grid.SetColumn(cell,destructive ? 1 : 0);
            actions.Children.Add(cell);
        }
        cancel.Click+=delegate { leftAction(); };
        delete.Click+=delegate { rightAction(); };
        return cancel;
    }
    static Viewbox ActionIcon(bool cross,Brush color) {
        var icon=new System.Windows.Shapes.Path {
                Data=Geometry.Parse(cross ? "M3,3 L11,11 M11,3 L3,11" : "M1.5,12.5 L2.5,8.4 L8.2,2.7 L11.3,5.8 L5.6,11.5 Z M9.1,1.8 L9.8,1.1 Q10.4,0.5 11,1.1 L12.9,3 Q13.5,3.6 12.9,4.2 L12.2,4.9 Z"),
                Width=14,Height=14,Stretch=Stretch.None,Fill=!cross ? color : null,Stroke=cross ? color : null,StrokeThickness=1.3,
                StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round,
                HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center
            };
        return new Viewbox {Width=Card.ToolIconSize,Height=Card.ToolIconSize,RenderTransform=new TranslateTransform(0,1),Child=icon};
    }
    public UIElement NoteRow(StackPanel list,string title,Action open,Func<string,string> rename,Action remove) {
        var row=new Grid {Height=NoteRowHeight};
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(24)});
        row.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(24)});
        var rowSurface=new Border {CornerRadius=new CornerRadius(8),Background=Brushes.Transparent,Child=row};
        rowSurface.MouseEnter+=delegate {rowSurface.Background=highlight;};
        rowSurface.MouseLeave+=delegate {rowSurface.Background=Brushes.Transparent;};
        var caption=Label(title,ink,12);
        var launch=MakeButton(title,false); launch.ToolTip=title;
        var close=MakeButton("Delete note",false);
        var pencil=MakeButton("Rename note",false);
        foreach (var action in new[]{pencil,close}) {
            var icon=ActionIcon(action==close, action==pencil ? ink : muted);
            action.Content=new Grid { Width=24,Height=24,Children={icon}, VerticalAlignment=VerticalAlignment.Center };
            action.Width=24; action.Height=24;
            action.ToolTip=System.Windows.Automation.AutomationProperties.GetName(action);
            action.MouseEnter+=delegate {if(action==pencil) ((System.Windows.Shapes.Path)icon.Child).Fill=Brush(255,158,215,246); else ((System.Windows.Shapes.Path)icon.Child).Stroke=Brush(255,255,167,167);};
            action.MouseLeave+=delegate {if(action==pencil) ((System.Windows.Shapes.Path)icon.Child).Fill=ink; else ((System.Windows.Shapes.Path)icon.Child).Stroke=muted;};
        }
        launch.Padding=new Thickness(0);
        var noteLabel=new DockPanel { Margin=new Thickness(4,0,2,0) };
        var sheet=Label("\uE7C3",muted,8);
        sheet.FontFamily=new FontFamily("Segoe MDL2 Assets");
        sheet.RenderTransform=new TranslateTransform(0,1.5);
        sheet.Width=18; sheet.TextAlignment=TextAlignment.Center;
        noteLabel.Children.Add(sheet);
        noteLabel.Children.Add(caption);
        launch.Content=noteLabel;
        Grid.SetColumn(launch,0);Grid.SetColumn(pencil,1);Grid.SetColumn(close,2);
        row.Children.Add(launch);row.Children.Add(pencil);row.Children.Add(close);
        list.Children.Add(rowSurface);
        launch.Click+=delegate {Dismiss();open();};
        close.Click+=delegate {remove();};
        pencil.Click+=delegate {
            var editor=new TextBox {Text=caption.Text,MinWidth=0,MaxLength=160,VerticalContentAlignment=VerticalAlignment.Center,
                Background=Brushes.Transparent,Foreground=ink,CaretBrush=ink,BorderThickness=new Thickness(0),Padding=new Thickness(3)};
            System.Windows.Automation.AutomationProperties.SetName(editor,"Note name");
            var save=MakeButton("Save name"); save.Width=23;save.Content=Label("�",ink,14); save.ToolTip="Save name";
            var host=new FrameworkElementFactory(typeof(ScrollViewer)); host.Name="PART_ContentHost";
            editor.Template=new ControlTemplate(typeof(TextBox)){VisualTree=host};
            var panel=new DockPanel {Margin=new Thickness(3,0,2,0)};
            var check=(TextBlock)save.Content; check.Text="\uE73E"; check.FontSize=Card.ToolIconSize; check.FontFamily=new FontFamily("Segoe MDL2 Assets");
            check.HorizontalAlignment=HorizontalAlignment.Center;
            DockPanel.SetDock(save,Dock.Right); panel.Children.Add(save);panel.Children.Add(editor);
            var editing=new Border {Height=NoteRowHeight,CornerRadius=new CornerRadius(7),Background=highlight,Child=panel};

            int index=list.Children.IndexOf(rowSurface);list.Children.RemoveAt(index);list.Children.Insert(index,editing);
            Action<bool> finish=delegate(bool commit) {
                if(commit) {caption.Text=rename(editor.Text);launch.ToolTip=caption.Text;
                    System.Windows.Automation.AutomationProperties.SetName(launch,caption.Text);}
                list.Children.Remove(editing);list.Children.Insert(index,rowSurface);launch.Focus();
            };
            save.Click+=delegate {finish(true);};
            editor.PreviewKeyDown+=delegate(object sender,KeyEventArgs e) {
                if(e.Key==Key.Enter || e.Key==Key.Escape) {e.Handled=true;finish(e.Key==Key.Enter);}
            };
            editor.Focus();editor.SelectAll();
        };
        return rowSurface;
    }
    static Border Swatch(Brush paint) {
        var swatch=new Border {Width=16,Height=16,CornerRadius=new CornerRadius(8),UseLayoutRounding=true,
            BorderThickness=new Thickness(1),BorderBrush=new LinearGradientBrush(Colors.White,Color.FromRgb(73,83,101),90),Background=Brush(255,36,42,52),
            Padding=new Thickness(1),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        var sheen=new LinearGradientBrush {StartPoint=new Point(.3,0),EndPoint=new Point(.65,1)};
        sheen.GradientStops.Add(new GradientStop(Color.FromArgb(140,255,255,255),0));
        sheen.GradientStops.Add(new GradientStop(Color.FromArgb(0,255,255,255),.50));
        sheen.GradientStops.Add(new GradientStop(Color.FromArgb(95,0,0,0),1));
        var face=new Grid();
        face.Children.Add(new System.Windows.Shapes.Ellipse {Fill=paint});
        face.Children.Add(new System.Windows.Shapes.Ellipse {Fill=sheen});
        swatch.Child=new Grid {Children={face}};
        return swatch;
    }
    public void ColorPalette(Color[] colors,int selected,Action<int> choose) {
        var line=new Grid {Margin=new Thickness(7,1,7,1)};
        line.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(43)});
        line.ColumnDefinitions.Add(new ColumnDefinition());
        var title=Label("Color",ink,12);title.Width=40;Grid.SetColumn(title,0);line.Children.Add(title);
        var chips=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
        Grid.SetColumn(chips,1);line.Children.Add(chips);
        for(int i=0;i<colors.Length;i++) {
            int index=(i+colors.Length-1)%colors.Length;
            var color=new SolidColorBrush(colors[index]);
            var button=MakeButton("Note color");button.Width=19;button.Height=19;button.Margin=new Thickness(1,0,1,0);
            var dot=Swatch(color);
            button.Content=dot;
            ((Grid)dot.Child).Children.Add(new TextBlock {Text="�",FontSize=9,Foreground=ink,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Visibility=index==selected ? Visibility.Visible : Visibility.Hidden});
            button.Click+=delegate {
                foreach(Button chip in chips.Children) ((Grid)((Border)chip.Content).Child).Children[1].Visibility=chip==button ? Visibility.Visible : Visibility.Hidden;
                choose(index);
            };chips.Children.Add(button);
        }
        rows.Children.Add(line);
    }
    static void CenterGlyphs(TextBlock label) {
        label.HorizontalAlignment=HorizontalAlignment.Center;
        label.VerticalAlignment=VerticalAlignment.Center;
        label.FontFamily=new FontFamily("Segoe UI");
        var text=new FormattedText(label.Text,System.Globalization.CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,new Typeface(label.FontFamily,label.FontStyle,label.FontWeight,label.FontStretch),
            label.FontSize,label.Foreground);
        var bounds=text.BuildGeometry(new Point()).Bounds;
        label.RenderTransform=new TranslateTransform((text.Width-bounds.Width)/2-bounds.X,
            (text.Height-bounds.Height)/2-bounds.Y);
    }
    public void FormatBar(NoteEditor editor,System.Windows.Documents.TextRange range) {
        var bar=new Grid {Margin=new Thickness(7,1,7,1)};
        bar.ColumnDefinitions.Add(new ColumnDefinition());
        bar.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(1)});
        bar.ColumnDefinitions.Add(new ColumnDefinition());
        var sizes=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
        var styles=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
        var divider=new Border {Background=highlight,Margin=new Thickness(0,2,0,2)};
        Grid.SetColumn(divider,1); Grid.SetColumn(styles,2);
        bar.Children.Add(sizes); bar.Children.Add(divider); bar.Children.Add(styles);
        var group=sizes;
        rows.Children.Add(bar);
        var palette=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,Visibility=Visibility.Collapsed};
        rows.Children.Add(palette);
        Func<string,string,Button> button=delegate(string mark,string name) {
            var b=MakeButton(name); b.Width=22; b.Height=22; b.ToolTip=name;
            var t=Label(mark,ink,12); t.HorizontalAlignment=HorizontalAlignment.Center;
            b.Content=t; group.Children.Add(b); return b;
        };
        var minus=button("-","Decrease font size");
        var size=new TextBox {Text="",Width=30,Height=20,FontSize=12,Foreground=ink,CaretBrush=ink,
            Background=Brush(45,10,15,22),BorderBrush=Brush(115,151,183,208),BorderThickness=new Thickness(1),
            Padding=new Thickness(1,0,1,0),VerticalContentAlignment=VerticalAlignment.Center,
            HorizontalContentAlignment=HorizontalAlignment.Center,MaxLength=2,ToolTip="Font size (8-72)"};
        var sizeBorder=new FrameworkElementFactory(typeof(Border));
        sizeBorder.SetValue(Border.CornerRadiusProperty,new CornerRadius(6));
        sizeBorder.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
        sizeBorder.SetValue(Border.BorderBrushProperty,new TemplateBindingExtension(Control.BorderBrushProperty));
        sizeBorder.SetValue(Border.BorderThicknessProperty,new TemplateBindingExtension(Control.BorderThicknessProperty));
        var host=new FrameworkElementFactory(typeof(ScrollViewer));host.Name="PART_ContentHost";
        sizeBorder.AppendChild(host);
        size.Template=new ControlTemplate(typeof(TextBox)){VisualTree=sizeBorder};
        sizes.Children.Add(size);
        var plus=button("+","Increase font size");
        CenterGlyphs((TextBlock)minus.Content);
        CenterGlyphs((TextBlock)plus.Content);
        group=styles;
        var bold=button("B","Bold"); ((TextBlock)bold.Content).FontWeight=FontWeights.Bold;
        var italic=button("I","Italic"); ((TextBlock)italic.Content).FontStyle=FontStyles.Italic;
        var color=button("A","Text color");
        var letter=(TextBlock)color.Content;color.Content=null;
        var stack=new StackPanel {VerticalAlignment=VerticalAlignment.Center};stack.Children.Add(letter);
        var stripe=new Border {Height=3,Width=18,CornerRadius=new CornerRadius(1)};stack.Children.Add(stripe);color.Content=stack;
        var sz=System.Windows.Documents.TextElement.FontSizeProperty;
        var wt=System.Windows.Documents.TextElement.FontWeightProperty;
        var st=System.Windows.Documents.TextElement.FontStyleProperty;
        var fg=System.Windows.Documents.TextElement.ForegroundProperty;
        Func<bool> isBold=()=>Equals(editor.Current(range,wt),FontWeights.Bold);
        Func<bool> isItalic=()=>Equals(editor.Current(range,st),FontStyles.Italic);
        Action refresh=delegate {
            var v=editor.Current(range,sz);if(!size.IsKeyboardFocusWithin) size.Text=v is double ? Math.Round((double)v).ToString() : "12";
            bold.Background=isBold()?Brush(100,164,192,217):Brushes.Transparent;
            italic.Background=isItalic()?Brush(100,164,192,217):Brushes.Transparent;
            stripe.Background=editor.Current(range,fg) as Brush ?? muted;
        };
        Action<int> step=delegate(int d){double v; if(!Double.TryParse(size.Text,out v)) v=12; v=Math.Max(8,Math.Min(72,v+d)); editor.Format(range,sz,v); size.Text=v.ToString();refresh();};
        Action commit=delegate {double v;if(Double.TryParse(size.Text,out v)){v=Math.Max(8,Math.Min(72,v));editor.Format(range,sz,v);size.Text=v.ToString();refresh();}else refresh();};
        size.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){if(e.Key==Key.Enter){e.Handled=true;commit();}};
        size.LostKeyboardFocus+=delegate {commit();};
        minus.Click+=delegate {step(-1);};plus.Click+=delegate {step(1);};
        bold.Click+=delegate {editor.Format(range,wt,isBold()?FontWeights.Normal:FontWeights.Bold);refresh();};
        italic.Click+=delegate {editor.Format(range,st,isItalic()?FontStyles.Normal:FontStyles.Italic);refresh();};
        color.Click+=delegate {palette.Visibility=palette.Visibility==Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;};
        foreach(var name in new[]{"White","Black","SkyBlue","PaleGreen","Gold","Pink","Orange","Violet","LightGray"}) {
            var paint=new SolidColorBrush((Color)ColorConverter.ConvertFromString(name));
            var chip=MakeButton(name);chip.Width=21;chip.Height=21;chip.Margin=new Thickness(1);chip.ToolTip=name;
            chip.Content=Swatch(paint);
            chip.Click+=delegate {editor.Format(range,fg,paint);refresh();};palette.Children.Add(chip);
        }
        refresh();
    }
    public void Transparency(int value,Action<int> update) {
        var box=new StackPanel {Margin=new Thickness(7,3,7,1)};
        var line=new DockPanel(); var number=Label(value+"%",muted,11);
        DockPanel.SetDock(number,Dock.Right);line.Children.Add(number);line.Children.Add(Label("Transparency",ink,12));
        var slider=new Slider { Minimum=0,Maximum=100,Value=value,SmallChange=1,LargeChange=10,
            IsSnapToTickEnabled=true,TickFrequency=1,IsMoveToPointEnabled=true,Margin=new Thickness(0,2,0,0)};
        StyleSlider(slider);
        System.Windows.Automation.AutomationProperties.SetName(slider,"Transparency");
        slider.ValueChanged+=delegate {int v=(int)Math.Round(slider.Value);number.Text=v+"%"; update(v);};
        box.Children.Add(line);box.Children.Add(slider);rows.Children.Add(box);
    }
    static ControlTemplate Shape(Type type, Brush fill,double height,double radius) {
        var border=new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty,fill);border.SetValue(Border.HeightProperty,height);
        border.SetValue(Border.CornerRadiusProperty,new CornerRadius(radius));
        return new ControlTemplate(type){VisualTree=border};
    }
    static void StyleSlider(Slider slider) {
        var track=new FrameworkElementFactory(typeof(Track));track.Name="PART_Track";
        track.SetValue(FrameworkElement.HeightProperty,20.0);
        var thumb=new Thumb {Width=14,Height=14,Template=Shape(typeof(Thumb),ink,14,7)};
        var down=new RepeatButton {Focusable=false,Command=Slider.DecreaseLarge,Template=Shape(typeof(RepeatButton),Brush(255,172,197,222),4,2)};
        var up=new RepeatButton {Focusable=false,Command=Slider.IncreaseLarge,Template=Shape(typeof(RepeatButton),Brush(255,98,103,119),4,2)};
        slider.Template=new ControlTemplate(typeof(Slider)){VisualTree=track};
        slider.ApplyTemplate();
        var parts=(Track)slider.Template.FindName("PART_Track",slider);
        parts.DecreaseRepeatButton=down; parts.IncreaseRepeatButton=up; parts.Thumb=thumb;
    }
}



