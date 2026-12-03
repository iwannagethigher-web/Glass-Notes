using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Documents;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using System.Xml.Serialization;
using Forms = System.Windows.Forms;

public class Entry {
    public string Text = "";
    public double X, Y, W = 338, H = 284;
    public int Tone, Density = 1;
    public int Frost = 70;
    public bool Pinned, Hidden;
    public string Name;
    public string RichText;
    public string Typeface="Segoe UI", TextColor="White";
    public int TextSize=12;
    public bool Bold, Italic;
    public string Caption() {
        if (!String.IsNullOrWhiteSpace(Name)) return Name;
        string first = (Text ?? "").Split('\r','\n').FirstOrDefault(s => s.Trim().Length > 0);
        if (first == null) return "New note";
        first = first.Trim();
        return first.Length > 36 ? first.Substring(0, 35) + "." : first;
    }
}

class Desk : Application {
    static readonly string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GlassNotes","Data");
    static readonly string file = Path.Combine(folder, "notes.xml");
    static readonly XmlSerializer codec = new XmlSerializer(typeof(List<Entry>));
    public List<Entry> entries = new List<Entry>();
    Dictionary<Entry, Card> cards = new Dictionary<Entry, Card>();
    Forms.NotifyIcon tray;
    DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
    bool dirty, warned;
    [STAThread] static void Main() {
        bool owner;
        using (Mutex gate = new Mutex(true, @"Local\GlassNotesDesktop1", out owner)) {
            while (!owner) {
                try {
                    using (var live = EventWaitHandle.OpenExisting(@"Local\GlassNotesOpen38")) live.Set();
                    return;
                } catch (WaitHandleCannotBeOpenedException) { }
                if (MessageBox.Show("A previous version of Glass Notes is running. Choose Exit in its tray menu, then click OK.", "Glass Notes", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
                try { owner = gate.WaitOne(300); }
                catch (AbandonedMutexException) { owner = true; }
            }
            using (EventWaitHandle again = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\GlassNotesOpen38")) {
            Desk app = new Desk();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try { app.LoadDesk(); } catch (Exception ex) {
                MessageBox.Show("Could not open your notes.\n" + ex.Message, "Glass Notes"); return;
            }
            RegisteredWaitHandle listener = ThreadPool.RegisterWaitForSingleObject(again, delegate(object state, bool timeout) {
                app.Dispatcher.BeginInvoke(new Action(app.Add));
            }, null, -1, false);
            try { app.Run(); } finally { listener.Unregister(null); app.tray.Dispose(); }
            }
        }
    }
    void LoadDesk() {
        Directory.CreateDirectory(folder);
        string source=file;
        if (!File.Exists(source)) {
            string portable=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"notes.xml");
            string legacy=Path.Combine(Path.GetDirectoryName(folder),"notes.xml");
            source=File.Exists(portable) ? portable : legacy;
        }
        if (File.Exists(source)) {
            using (var stream=File.OpenRead(source)) entries=(List<Entry>)codec.Deserialize(stream);
            if (source!=file) {dirty=true; if(!Save()) throw new IOException("Could not import your notes.");}
        }
        tray = new Forms.NotifyIcon { Icon = System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location), Text = "Glass Notes", Visible = true };
        tray.DoubleClick += delegate { Add(); };
        timer.Tick += delegate { timer.Stop(); Save(); };
        SessionEnding += delegate(object sender, SessionEndingCancelEventArgs e) { if (!Save()) e.Cancel = true; };
        if (entries.Count == 0) Add();
        else {
            foreach (var entry in entries.Where(n => !n.Hidden).ToArray()) Open(entry);

        }
        tray.MouseUp += delegate(object sender, Forms.MouseEventArgs e) { if (e.Button == Forms.MouseButtons.Right) TrayMenu(Forms.Cursor.Position); };
    }
    public void Add() { Add(true); }
    void Add(bool activate) {
        Rect work = SystemParameters.WorkArea;
        int shift = cards.Count % 6 * 24;
        Entry template=activeNote ?? entries.FirstOrDefault();
        var n = new Entry {
            X = work.Left + 62 + shift,
            Y = work.Top + 70 + shift,
            W = Card.SmallestWidth, H = 0, Tone = Card.DefaultTone,
            Frost = template==null ? 70 : template.Frost
        };
        entries.Add(n); Open(n,activate); Change();
    }
    void Open(Entry n,bool activate=true) {
        Card card;
        if (!cards.TryGetValue(n,out card)) { card = new Card(this,n); cards.Add(n,card); }
        n.Hidden = false;
        card.ShowActivated=activate;
        card.Show();
        if (activate) { card.Activate(); card.FocusText(); }
        Change();
    }
    public void HideCard(Entry n) { cards[n].Hide(); n.Hidden = true; Change(); }
    public void Delete(Entry n,GlassMenu parent,Action afterDelete=null,bool dismissParent=true) {
        var prompt=new GlassMenu(Card.ToneOf(n),true);
        prompt.ConfirmDelete(n.Caption(),delegate {
            if (!entries.Remove(n)) return;
            Card card;
            if (cards.TryGetValue(n,out card)) {
                cards.Remove(n); card.AllowClose=true; card.Close();
            }
            if (activeNote==n) activeNote=entries.FirstOrDefault();
            Change(); Save();
            if(afterDelete!=null) afterDelete();
            if(dismissParent) parent.Dismiss();
        });
        if(!dismissParent) parent.ShowTrayPanel(prompt);
        else {
            var mouse=Forms.Cursor.Position;
            parent.ShowConfirmation(prompt,new Point(mouse.X,mouse.Y));
        }
    }
    void DeleteAll(GlassMenu parent,Action afterDelete=null,bool dismissParent=true) {
        var prompt=new GlassMenu(Card.ToneOf(activeNote ?? entries.FirstOrDefault()),true);
        prompt.ConfirmDeleteAll(delegate {
            foreach (var card in cards.Values.ToArray()) {
                card.AllowClose=true;
                card.Close();
            }
            cards.Clear();
            entries.Clear();
            activeNote=null;
            Change();
            Save();
            if(afterDelete!=null) afterDelete();
            if(dismissParent) parent.Dismiss();
        });
        parent.ShowTrayPanel(prompt);
    }
    public void Change() { dirty = true; timer.Stop(); timer.Start(); }
    bool Save() {
        if (!dirty) return true;
        try {
            string tmp = file + ".tmp";
            using (var stream = File.Create(tmp)) {codec.Serialize(stream,entries); stream.Flush(true);}
            if (File.Exists(file)) File.Replace(tmp,file,file+".bak"); else File.Move(tmp,file);
            dirty = false; warned = false; return true;
        } catch (Exception ex) {
            if (!warned) { warned = true; MessageBox.Show("Could not save your notes.\n" + ex.Message,"Glass Notes"); }
            timer.Start(); return false;
        }
    }
    Entry activeNote;
    public void Select(Entry note) { activeNote=note; }
    void TrayMenu(System.Drawing.Point mouse) {
        var menu = new GlassMenu(Card.ToneOf(activeNote ?? entries.FirstOrDefault()),true);
        PopulateTrayMenu(menu,mouse);
        menu.At(new Point(mouse.X, mouse.Y));
    }
    ScrollViewer PopulateTrayMenu(GlassMenu menu,System.Drawing.Point mouse) {
        ScrollViewer viewer=null;
        menu.Row("New note", "\uE710", delegate {
            double offset=viewer==null ? 0 : viewer.VerticalOffset;
            bool atEnd=viewer!=null && viewer.ScrollableHeight>0 && offset>=viewer.ScrollableHeight-0.5;
            Add(false);
            menu.Clear();
            var next=PopulateTrayMenu(menu,mouse);
            menu.FocusFirst();
            if(atEnd) next.ScrollToBottom();
            else next.ScrollToVerticalOffset(offset);
        },false);
        var noteRows=new Dictionary<Entry,UIElement>();
        UIElement notesDivider=null,allDivider=null,deleteAllRow=null;
        Action<Entry> removeTrayNote=delegate(Entry note) {
            UIElement row;
            if(noteRows.TryGetValue(note,out row)) { menu.Remove(row); noteRows.Remove(note); }
            if(entries.Count<2) {
                menu.Remove(allDivider); menu.Remove(deleteAllRow);
                allDivider=null; deleteAllRow=null;
            }
            if(entries.Count==0) { menu.Remove(notesDivider); notesDivider=null; }
        };
        if (entries.Count > 0) {
            notesDivider=menu.Divider();
            var list=menu.TrayList(out viewer);
            foreach (var entry in entries) {
                var n = entry;
                noteRows[n]=menu.NoteRow(list,n.Caption(),delegate { Open(n); },delegate(string title) {
                    n.Name=title.Trim();
                    Card card;
                    if (cards.TryGetValue(n,out card)) card.Title=n.Caption();
                    Change(); Save();
                    return n.Caption();
                },delegate { Delete(n,menu,delegate { removeTrayNote(n); },false); });
            }
        }
        if (entries.Count >= 2) {
            allDivider=menu.Divider();
            deleteAllRow=menu.Row("Delete all notes", "\uE74D", delegate {
                DeleteAll(menu,delegate {
                    foreach(var row in noteRows.Values.ToArray()) menu.Remove(row);
                    noteRows.Clear();
                    menu.Remove(notesDivider); notesDivider=null;
                    menu.Remove(allDivider); allDivider=null;
                    menu.Remove(deleteAllRow); deleteAllRow=null;
                },false);
            },false,destructive:true);
        }
        menu.Divider();
        menu.Row("About developer", "\uE946", delegate {
            menu.ShowAbout(delegate {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://t.me/mne_xoJlodno") { UseShellExecute=true });
            });
        },false);
        menu.Row("Exit", "\uE8BB", delegate {
            if (Save()) { foreach (var c in cards.Values) c.AllowClose = true; Shutdown(); }
        });
        return viewer;



    }
}

sealed class NoteEditor : RichTextBox {
    readonly Dictionary<DependencyProperty,object> pending=new Dictionary<DependencyProperty,object>();
    protected override void OnPreviewKeyDown(KeyEventArgs e) {
        if (Keyboard.Modifiers==ModifierKeys.Control && e.Key==Key.A) {
            SelectAll();
            e.Handled=true;
            return;
        }
        base.OnPreviewKeyDown(e);
    }
    public object Current(TextRange range,DependencyProperty key) {
        object value;
        return range.IsEmpty && pending.TryGetValue(key,out value) ? value : range.GetPropertyValue(key);
    }
    public void Format(TextRange range,DependencyProperty key,object value) {
        if (range.IsEmpty) pending[key]=value;
        else { pending.Clear(); range.ApplyPropertyValue(key,value); }
    }
    protected override void OnPreviewTextInput(TextCompositionEventArgs e) {
        base.OnPreviewTextInput(e);
        if (e.Handled || pending.Count==0 || !Selection.IsEmpty || String.IsNullOrEmpty(e.Text) || Char.IsControl(e.Text[0])) return;
        BeginChange();
        try {
            var attributes=new Dictionary<DependencyProperty,object>();
            foreach(var key in new[]{TextElement.FontSizeProperty,TextElement.ForegroundProperty,TextElement.FontWeightProperty,TextElement.FontStyleProperty,TextElement.FontFamilyProperty}) {
                object value;
                if (!pending.TryGetValue(key,out value)) value=Selection.GetPropertyValue(key);
                if (value!=DependencyProperty.UnsetValue && value!=null) attributes[key]=value;
            }
            var run=new Run(e.Text,CaretPosition.GetInsertionPosition(LogicalDirection.Forward));
            foreach(var pair in attributes) run.SetValue(pair.Key,pair.Value);
            CaretPosition=run.ContentEnd;
            pending.Clear();
            e.Handled=true;
        } finally {EndChange();}
    }

}
class Card : Window {
    readonly Desk desk;
    readonly Entry n;
    readonly Border frame = new Border();
    readonly NoteEditor edit = new NoteEditor();

    Button pin;

    public bool AllowClose;
    static readonly string[] names = { "Ice", "Sage", "Lavender", "Amber", "Teal", "Rose", "Slate" };
    static readonly Color[] tones = {
        Color.FromRgb(42,65,83), Color.FromRgb(41,72,61), Color.FromRgb(68,52,83), Color.FromRgb(81,62,47),
        Color.FromRgb(38,70,78), Color.FromRgb(78,49,61), Color.FromRgb(56,63,77)
    };
    internal const int DefaultTone=6;
    const double Radius = 19;
    internal const double SmallestWidth = 260;
    const double OptionsWidth = 230, OptionsGap = 15;
    GlassMenu options;
    public static Color ToneOf(Entry n) { return tones[n==null ? DefaultTone : Math.Max(0,Math.Min(tones.Length-1,n.Tone))]; }
    static Brush Ink(byte alpha) { return new SolidColorBrush(Color.FromArgb(alpha,255,255,255)); }
    static void Place(Grid grid, UIElement elem,int row) { Grid.SetRow(elem,row); grid.Children.Add(elem); }
    public Card(Desk desk, Entry n) {
        this.desk = desk; this.n = n;
        Activated += delegate {desk.Select(n);};
        n.Tone = Math.Max(0, Math.Min(tones.Length-1,n.Tone)); n.Density = Math.Max(0, Math.Min(2,n.Density));
        if (n.Frost < 0) n.Frost = 70;
        n.Frost = Math.Min(100,n.Frost);
        ShowInTaskbar = false;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; ResizeMode = ResizeMode.CanResize; Background = Brushes.Transparent;
        WindowChrome.SetWindowChrome(this,new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(Radius), UseAeroCaptionButtons = false });
        MinWidth = SmallestWidth; Width = Math.Max(MinWidth,n.W);
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = Math.Max(SystemParameters.VirtualScreenLeft, Math.Min(n.X,SystemParameters.VirtualScreenLeft+SystemParameters.VirtualScreenWidth-80));
        Top = Math.Max(SystemParameters.VirtualScreenTop, Math.Min(n.Y,SystemParameters.VirtualScreenTop+SystemParameters.VirtualScreenHeight-45));
        Topmost = n.Pinned; FontFamily = new FontFamily("Segoe UI"); Title = n.Caption();
        frame.BorderThickness = new Thickness(1); frame.Padding = new Thickness(14,4,10,8); frame.CornerRadius = new CornerRadius(Radius);
        frame.SizeChanged += delegate {
            frame.Clip = new RectangleGeometry(new Rect(frame.RenderSize),Radius,Radius);
        };
        Content = frame; GlassMenu.ThinEdge(frame);
        var grid = new Grid(); frame.Child = grid;
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); grid.RowDefinitions.Add(new RowDefinition());
        var head = new DockPanel { Background = Brushes.Transparent, LastChildFill = true };
        Place(grid,head,0);
        var actions = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(actions,Dock.Right); head.Children.Add(actions);
        Button add=Tool("\uE710","New note (Ctrl+N)",delegate {desk.Add();});
        add.FontSize=AddIconSize;
        var plusInk=new SolidColorBrush(Color.FromArgb(215,255,255,255));
        add.Foreground=plusInk;
        add.MouseEnter+=delegate { plusInk.Color=Colors.LightSkyBlue; };
        add.MouseLeave+=delegate { plusInk.Color=Color.FromArgb(215,255,255,255); };
        add.PreviewMouseLeftButtonDown+=delegate { plusInk.Color=Colors.DeepSkyBlue; };
        add.Click+=delegate {
            var flash=new System.Windows.Media.Animation.ColorAnimation {
                From=Colors.DeepSkyBlue,Duration=TimeSpan.FromMilliseconds(500),
                FillBehavior=System.Windows.Media.Animation.FillBehavior.Stop
            };
            plusInk.Color=add.IsMouseOver ? Colors.LightSkyBlue : Color.FromArgb(215,255,255,255);
            plusInk.BeginAnimation(SolidColorBrush.ColorProperty,flash);
        };
        actions.Children.Add(add);
        pin = Tool("\uE718","Always on top",delegate { TogglePin(); }); actions.Children.Add(pin);
        Button more = null; more = Tool("\uE712","Note options",delegate { Options(more); }); actions.Children.Add(more);
        var dragArea=new Border { Background=new SolidColorBrush(Color.FromArgb(1,0,0,0)), MinHeight=18 };
        head.Children.Add(dragArea);
        dragArea.MouseLeftButtonDown += delegate(object sender,MouseButtonEventArgs e) {
            if (e.LeftButton==MouseButtonState.Pressed) DragMove();
        };
        edit.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        edit.Background = new SolidColorBrush(Color.FromArgb(1,0,0,0)); edit.Foreground = Ink(255); edit.CaretBrush = Brushes.White; edit.SelectionBrush = Brushes.SteelBlue;
        edit.BorderThickness = new Thickness(0); edit.FocusVisualStyle = null; edit.FontSize = 12; edit.Padding = new Thickness(0);
        edit.Margin = new Thickness(0,4,2,6); edit.UndoLimit = 150;
        var editorHost = new FrameworkElementFactory(typeof(ScrollViewer));
        editorHost.Name = "PART_ContentHost";
        editorHost.SetValue(Control.BackgroundProperty,edit.Background);
        editorHost.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty,ScrollBarVisibility.Disabled);
        editorHost.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty,ScrollBarVisibility.Auto);
        edit.Template = new ControlTemplate(typeof(RichTextBox)) { VisualTree=editorHost };
        ApplyText();
        edit.Document.PagePadding=new Thickness(0);
        edit.Document.Blocks.Clear();
        edit.Document.Blocks.Add(new Paragraph(new Run(n.Text ?? "")){Margin=new Thickness(0)});
        if (!String.IsNullOrEmpty(n.RichText)) {
            using(var input=new MemoryStream(Convert.FromBase64String(n.RichText)))
                AllText().Load(input,DataFormats.Rtf);
        }
        edit.Resources.Add(typeof(ScrollBar), ScrollStyle());
        edit.IsInactiveSelectionHighlightEnabled=true;
        Place(grid,edit,1);
        var hint = new TextBlock { Text = "Write a note.", FontSize = 12, Margin = edit.Margin, IsHitTestVisible = false, Foreground = Ink(150) };
        Place(grid,hint,1);
        Action refresh = delegate {
            hint.Visibility = (n.Text ?? "").Length == 0 && !edit.IsKeyboardFocusWithin ? Visibility.Visible : Visibility.Collapsed;
            pin.Foreground = n.Pinned ? Brushes.LightSkyBlue : Ink(215);
        };
        edit.GotKeyboardFocus += delegate { refresh(); };
        edit.LostKeyboardFocus += delegate { refresh(); };
        refresh();
        edit.TextChanged += delegate { var range=AllText(); string plain=range.Text;
            n.Text=plain.EndsWith("\r\n") ? plain.Substring(0,plain.Length-2) : plain;
            using(var output=new MemoryStream()){range.Save(output,DataFormats.Rtf);n.RichText=Convert.ToBase64String(output.ToArray());} Title = n.Caption(); refresh(); desk.Change(); };
        Paint();
        var sizingMenu=BuildOptions();
        var sizingPanel=sizingMenu.TakePanel();
        MinHeight=MeasureOptions(sizingPanel)+2*OptionsGap;
        Height=Math.Max(MinHeight,n.H);
        n.W=Width; n.H=Height;
        sizingMenu.Close();
        LocationChanged += delegate { if (IsLoaded && WindowState == WindowState.Normal) {n.X=Left;n.Y=Top;desk.Change();} };
        SizeChanged += delegate { if (IsLoaded && WindowState == WindowState.Normal) {n.W=ActualWidth;n.H=ActualHeight;desk.Change();} };
        Closing += delegate(object s,System.ComponentModel.CancelEventArgs e) { if (!AllowClose) {e.Cancel=true;desk.HideCard(n);} };
        PreviewKeyDown += delegate(object s,KeyEventArgs e) {
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.N) {desk.Add(); e.Handled=true;}
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.W) {desk.HideCard(n);e.Handled=true;}
        };
    }
    public void FocusText() { edit.Focus(); }
    void TogglePin() {
        n.Pinned = Topmost = !Topmost; pin.Foreground = n.Pinned ? Brushes.LightSkyBlue : Ink(215);
        desk.Change();
    }
    internal const double AddIconSize=10.5, ToolIconSize=11;
    Button Tool(string glyph,string label,Action action) {
        var b = new Button {FocusVisualStyle=null, Content = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize=ToolIconSize,
            Foreground=Ink(215),Background=Brushes.Transparent,BorderThickness=new Thickness(0),Width=22,Height=20,ToolTip=label,Cursor=Cursors.Hand};
        System.Windows.Automation.AutomationProperties.SetName(b,label);
        var box = new FrameworkElementFactory(typeof(Border)); box.Name="surface"; box.SetValue(Border.CornerRadiusProperty,new CornerRadius(6));
        box.SetValue(Border.BackgroundProperty,Brushes.Transparent);
        var content = new FrameworkElementFactory(typeof(ContentPresenter)); content.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Center);
        content.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center); box.AppendChild(content);
        var template = new ControlTemplate(typeof(Button)) { VisualTree=box };
        var hover = new Trigger {Property=UIElement.IsMouseOverProperty,Value=true}; hover.Setters.Add(new Setter(Border.BackgroundProperty,Ink(40),"surface"));
        var focus = new Trigger { Property=UIElement.IsKeyboardFocusedProperty,Value=true }; focus.Setters.Add(new Setter(Border.BackgroundProperty,Ink(30),"surface"));
        template.Triggers.Add(focus); template.Triggers.Add(hover);
        var pressed=new Trigger {Property=Button.IsPressedProperty,Value=true};
        pressed.Setters.Add(new Setter(Border.BackgroundProperty,Ink(85),"surface"));
        template.Triggers.Add(pressed); b.Template=template; b.Click+=delegate { action(); }; return b;
    }
    void Paint() {
        Color c = tones[n.Tone];
        double amount = n.Frost / 100.0;
        byte tint = (byte)Math.Max(1,Math.Round(255*amount));
        var fill = new LinearGradientBrush { StartPoint=new Point(0,0),EndPoint=new Point(0.86,1) };
        fill.GradientStops.Add(new GradientStop(Color.FromArgb(tint,(byte)(c.R+46),(byte)(c.G+42),(byte)(c.B+43)),0));
        fill.GradientStops.Add(new GradientStop(Color.FromArgb(tint,c.R,c.G,c.B),0.52));
        fill.GradientStops.Add(new GradientStop(Color.FromArgb(tint,c.R,(byte)(c.G+7),(byte)(c.B+20)),1));
        frame.Background = fill;
        frame.BorderBrush = GlassMenu.Rim(c);

    }
    void ApplyText() {
        edit.FontFamily=new FontFamily(n.Typeface);
        edit.FontSize=Math.Max(8,Math.Min(72,n.TextSize));
        edit.FontWeight=n.Bold ? FontWeights.Bold : FontWeights.Normal;
        edit.FontStyle=n.Italic ? FontStyles.Italic : FontStyles.Normal;
        var color=(Color)ColorConverter.ConvertFromString(n.TextColor);
        edit.Foreground=new SolidColorBrush(color); edit.CaretBrush=edit.Foreground;
    }
    TextRange AllText() { return new TextRange(edit.Document.ContentStart,edit.Document.ContentEnd); }
    internal static Style ScrollStyle() {
        const string xml=@"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
          xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'>
          <Setter Property='Width' Value='9'/><Setter Property='Template'><Setter.Value>
          <ControlTemplate TargetType='ScrollBar'><Border Background='Transparent' Padding='2,1'>
          <Track x:Name='PART_Track' Orientation='Vertical' IsDirectionReversed='True'>
          <Track.Resources><Style TargetType='RepeatButton'><Setter Property='Focusable' Value='False'/>
          <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></Setter.Value></Setter></Style></Track.Resources>
          <Track.DecreaseRepeatButton><RepeatButton Command='ScrollBar.PageUpCommand'/></Track.DecreaseRepeatButton>
          <Track.Thumb><Thumb MinHeight='14'><Thumb.Template><ControlTemplate TargetType='Thumb'><Border CornerRadius='3' Background='#889FACBD'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
          <Track.IncreaseRepeatButton><RepeatButton Command='ScrollBar.PageDownCommand'/></Track.IncreaseRepeatButton>
          </Track></Border></ControlTemplate></Setter.Value></Setter></Style>";
        return (Style)System.Windows.Markup.XamlReader.Parse(xml);
    }
    GlassMenu BuildOptions() {
        var selection=new TextRange(edit.Selection.Start,edit.Selection.End);
        var menu = new GlassMenu(ToneOf(n), false);
        Action root = null;
        root = delegate {
            menu.Clear();
            menu.Transparency(100 - n.Frost, delegate(int value) {
                n.Frost = 100 - value;
                Paint(); desk.Change();
            });
            menu.Divider();
            menu.ColorPalette(tones,n.Tone,delegate(int k) {
                n.Tone=k; desk.Select(n); Paint(); menu.Theme(ToneOf(n)); desk.Change();
            });
            menu.Divider();
            menu.FormatBar(edit,selection);
            menu.Divider();
            menu.ActionPair("Hide note",delegate { menu.Dismiss(); desk.HideCard(n); },
                            "Delete note",delegate { desk.Delete(n,menu); });
        };
        root();
        return menu;
    }
    static double MeasureOptions(Border panel) {
        panel.Width=OptionsWidth;
        var scroll=(ScrollViewer)panel.Child;
        var content=(StackPanel)scroll.Content;
        var palette=(FrameworkElement)content.Children[5];
        palette.Visibility=Visibility.Visible;
        panel.Measure(new Size(OptionsWidth,double.PositiveInfinity));
        double height=Math.Ceiling(panel.DesiredSize.Height);
        palette.Visibility=Visibility.Collapsed;
        return height;
    }
    void Options(Button anchor) {
        if (options != null) { options.Dismiss(); return; }
        var menu=BuildOptions();
        var host=(Grid)frame.Child;
        var panel=menu.TakePanel();
        panel.Width=OptionsWidth;
        panel.HorizontalAlignment=HorizontalAlignment.Center;
        panel.VerticalAlignment=VerticalAlignment.Center;
        double left=frame.BorderThickness.Left+frame.Padding.Left;
        double right=frame.BorderThickness.Right+frame.Padding.Right;
        panel.Margin=new Thickness(0,OptionsGap-frame.BorderThickness.Top-frame.Padding.Top,
            Math.Max(0,left-right),OptionsGap-frame.BorderThickness.Bottom-frame.Padding.Bottom);
        Grid.SetRowSpan(panel,Math.Max(1,host.RowDefinitions.Count));
        Panel.SetZIndex(panel,10);
        menu.embeddedOwner=this;
        options=menu;
        anchor.Foreground=Brushes.LightSkyBlue;
        MouseButtonEventHandler outside=delegate {
            if(!panel.IsMouseOver && !anchor.IsMouseOver && !menu.Confirming) menu.Dismiss();
        };
        EventHandler inactive=delegate { if(!menu.Confirming) menu.Dismiss(); };
        menu.removePanel=delegate {
            PreviewMouseDown-=outside;
            Deactivated-=inactive;
            host.Children.Remove(panel);
            options=null;
            anchor.Foreground=Ink(215);
        };
        host.Children.Add(panel);
        PreviewMouseDown+=outside;
        Deactivated+=inactive;
    }
}




