using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Shell;
using Path = System.Windows.Shapes.Path;
namespace Panel;

public sealed class MainWindow : Window
{
    const string
        Sun =
            "M12 7.500a4.500 4.500 0 1 0 0 9 4.500 4.500 0 0 0 0-9zM11 2h2v3h-2zM11 19h2v3h-2zM2 11h3v2H2zM19 11h3v2h-3zM4.200 5.600l1.400-1.400 2.100 2.100-1.400 1.400zM16.300 17.700l1.400-1.400 2.100 2.100-1.400 1.400zM4.200 18.400l2.100-2.100 1.400 1.400-2.100 2.100zM16.300 6.300l2.100-2.100 1.400 1.400-2.100 2.100z",
        UndoI = "M8.500 3.500L3 9l5.500 5.500 1.450-1.450L6.900 10H14a4 4 0 0 1 0 8H8v2h6a6 6 0 0 0 0-12H6.900l3.050-3.050z",
        Plus = "M11 5h2v6h6v2h-6v6h-2v-6H5v-2h6z",
        Find = "M10 3a7 7 0 1 0 4.200 12.600l4.600 4.600 1.400-1.400-4.600-4.600A7 7 0 0 0 10 3zm0 2a5 5 0 1 1 0 10 5 5 0 0 1 0-10z";
    readonly Core _c;
    Settings S => _c.S;
    readonly Canvas _root = new() { Width = 1440, Height = 960 };
    readonly Canvas _hot = new() { Width = 1280, Height = 480 };
    readonly Dictionary<string, Button> _zones = [];
    readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal };
    readonly Border _left = Pane(470, 294), _right = Pane(822, 294);
    readonly Button _screen, _undo;
    readonly TextBlock _state;
    readonly Ellipse _dot = new() { Width = 8, Height = 8, Margin = new(0, 0, 10, 0) };
    string _sel = "k0", _sig = "", _lib = "app", _q = "";
    bool _connect;
    readonly List<List<Page>> _hist = [];
    Point _down;
    WrapPanel? _tiles;
    ScrollViewer? _scroll;
    TextBlock? _none;
    List<string>? _order;
    string _msg = "";
    CancellationTokenSource? _login;
    static Style St(string k) => (Style)Application.Current.Resources[k];
    static T At<T>(T e, double x, double y)
        where T : UIElement
    {
        Canvas.SetLeft(e, x);
        Canvas.SetTop(e, y);
        return e;
    }
    static T Name<T>(T e, string n)
        where T : DependencyObject
    {
        AutomationProperties.SetName(e, n);
        return e;
    }
    static Border Pane(double w, double h) => new() { Width = w,
                                                      Height = h,
                                                      CornerRadius = new(14),
                                                      BorderThickness = new(1),
                                                      BorderBrush = Draw.B("#0FE2E8F4"),
                                                      Background = new LinearGradientBrush(Color.FromRgb(0x14, 0x15, 0x18),
                                                                                           Color.FromRgb(0x11, 0x12, 0x14), 90) };
    static TextBlock Txt(string t, double size, Brush? b = null, int w = 400,
                         bool wrap = false) => new() { Text = t,
                                                       FontSize = size,
                                                       Foreground = b ?? Draw.T1,
                                                       FontWeight = FontWeight.FromOpenTypeWeight(w),
                                                       VerticalAlignment = VerticalAlignment.Center,
                                                       TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
                                                       TextTrimming = TextTrimming.CharacterEllipsis };
    static Path Svg(string d, double s,
                    Brush? b = null) => new() { Data = Draw.G(d), Fill = b ?? Draw.T1, LayoutTransform = new ScaleTransform(s / 24, s / 24),
                                                Width = 24,       Height = 24,         VerticalAlignment = VerticalAlignment.Center };

    static Button Btn(object c, Action go, string? style = null, string? name = null)
    {
        var b = new Button { Content = c, Style = St(style ?? "Btn") };
        b.Click += (_, _) => go();
        if (name != null)
            Name(b, name);
        return b;
    }

    static StackPanel Row(params UIElement[] e)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var x in e)
            p.Children.Add(x);
        return p;
    }

    public MainWindow(Core c)
    {
        _c = c;
        Title = "Tap Screen";
        FontFamily = Draw.Font;
        Foreground = Draw.T1;
        Background = new LinearGradientBrush(Color.FromRgb(0x0f, 0x10, 0x12), Color.FromRgb(0x0b, 0x0c, 0x0e), 90);
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/panel.ico"));
        WindowStyle = WindowStyle.None;
        var wa = SystemParameters.WorkArea;
        double k = Math.Min(1, Math.Min(wa.Width * .96 / 1440, wa.Height * .94 / 960));
        Width = 1440 * k;
        Height = 960 * k;
        MinWidth = 960;
        MinHeight = 640;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowChrome.SetWindowChrome(this,
                                     new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new(6), GlassFrameThickness = new(1),
                                                        CornerRadius = new(8), UseAeroCaptionButtons = false });
        var bar = new Grid { Height = 44, VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Transparent };
        var cap = Txt("Tap Screen", 14, Draw.T2);
        cap.Margin = new(20, 0, 0, 0);
        bar.Children.Add(cap);
        var wb = Row(Wb("M0,5.5 H11", "Minimalizuj", () => WindowState = WindowState.Minimized),
                     Wb("M.5,.5 H10.5 V10.5 H.5 Z", "Maksymalizuj", Max),
                     Wb("M.5,.5 L10.5,10.5 M10.5,.5 L.5,10.5", "Zamknij", Close, "#b3392e"));
        wb.HorizontalAlignment = HorizontalAlignment.Right;
        bar.Children.Add(wb);
        bar.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2)
                Max();
            else if (WindowState == WindowState.Normal)
                DragMove();
        };
        var g = new Grid();
        g.Children.Add(new Viewbox { Child = _root, Stretch = Stretch.Uniform });
        g.Children.Add(bar);
        Content = g;
        StateChanged += (_, _) => g.Margin = WindowState == WindowState.Maximized ? new(7) : new(0);

        _state = Txt("", 15, null, 500);
        _screen = Btn(Row(_dot, _state), () => Select("scr"));
        _root.Children.Add(At(_screen, 66, 56));
        var sl = new Slider { Minimum = 5,
                              Maximum = 100,
                              Value = S.Bright,
                              Width = 180,
                              Margin = new(12, 0, 12, 0),
                              VerticalAlignment = VerticalAlignment.Center };
        Name(sl, "Jasność ekranu");
        var pc = Txt(S.Bright + "%", 15, null, 500);
        pc.Width = 44;
        pc.TextAlignment = TextAlignment.Right;
        sl.ValueChanged += (_, _) =>
        {
            S.Bright = (int)Math.Round(sl.Value);
            pc.Text = S.Bright + "%";
            _c.Light();
            _pre!.InvalidateVisual();
        };
        sl.LostMouseCapture += (_, _) => S.Save();
        sl.LostKeyboardFocus += (_, _) => S.Save();
        var top = Row(new Border { Height = 38, Padding = new(14, 0, 14, 0), CornerRadius = new(9), Background = Draw.B("#16171a"),
                                   Child = Row(Svg(Sun, 20, Draw.Ico), sl, pc) });
        _undo = Btn(Row(Svg(UndoI, 20), new Border { Width = 8 }, Txt("Cofnij", 15, null, 500)), Undo);
        _undo.Background = Brushes.Transparent;
        _undo.Padding = new(12, 0, 12, 0);
        _undo.Margin = new(10, 0, 0, 0);
        top.Children.Add(_undo);
        _top = top;
        _root.Children.Add(At(top, 240, 56));
        _screen.SizeChanged += (_, _) => Canvas.SetLeft(_top, 66 + _screen.ActualWidth + 10);
        var th = new Grid { Width = 700, Height = 38 };
        _tabs.HorizontalAlignment = HorizontalAlignment.Right;
        th.Children.Add(_tabs);
        Canvas.SetRight(th, 66);
        Canvas.SetTop(th, 56);
        _root.Children.Add(th);
        _root.Children.Add(
            At(new Border { Width = 1308, Height = 508, CornerRadius = new(24), Background = Brushes.Black, BorderThickness = new(1),
                            BorderBrush = Draw.B("#2b2d32"),
                            Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 18, Direction = 270, Opacity = .45 } },
               66, 110));
        _pre = new Preview(c) { LayoutTransform = new ScaleTransform(.8, .8) };
        _root.Children.Add(At(_pre, 80, 124));
        _root.Children.Add(At(_hot, 80, 124));
        _root.Children.Add(At(_left, 66, 642));
        _root.Children.Add(At(_right, 552, 642));
        void Z(string id, string n, double x, double y, double w, double h)
        {
            var b = Btn("", () => Select(id), "Hot", n);
            b.Width = w * .8;
            b.Height = h * .8;
            _zones[id] = b;
            _hot.Children.Add(At(b, x * .8, y * .8));
        }
        Z("clock", "Godzina i data", 24, 24, 456, 259);
        Z("bh", "Bateria słuchawek", 24, 299, 141, 141);
        Z("bm", "Bateria myszki", 181, 299, 142, 141);
        Z("bk", "Bateria klawiatury", 339, 299, 141, 141);
        Z("music", "Muzyka", 496, 24, 548, 416);
        Z("claude", "Claude", 24, 456, 1280, 120);
        Z("mic", "Mikrofon", 1320, 456, 120, 120);
        Z("head", "Słuchawki", 1456, 456, 120, 120);
        for (int i = 0; i < 12; i++)
        {
            var r = Scene.KeyRect(i);
            Z("k" + i, "", r.X, r.Y, 108, 112);
            DropKey(_zones["k" + i], i);
        }
        _c.Changed += Later;
        _c.Up.Changed += Later;
        Closed += (_, _) =>
        {
            _c.Changed -= Later;
            _c.Up.Changed -= Later;
            _c.MoodPreview = null;
            _c.Refresh();
            _login?.Cancel();
        };
        Loaded += (_, _) => Update(true);
        PreviewKeyDown += OnKey;
    }

    readonly Preview _pre;
    readonly StackPanel _top;

    static Button Wb(string d, string n, Action go, string hover = "#1d1f22")
    {
        var b = Btn(Geometry.Parse(d), go, "Win", n);
        b.Tag = hover;
        return b;
    }

    void Max() => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void Later() => Dispatcher.BeginInvoke(() => Update(false));

    int Ki => _sel[0] == 'k' ? int.Parse(_sel[1..]) : -1;
    Page? Pg => _c.Scene.Page < S.Pages.Count ? S.Pages[_c.Scene.Page] : null;
    Key? Cur => Ki >= 0 ? Pg?.Keys[Ki] : null;

    public void Select(string id)
    {
        _sel = id;
        _connect = false;
        _msg = "";
        if (_c.MoodPreview != null && id != "claude")
        {
            _c.MoodPreview = null;
            _c.Refresh();
        }
        Update(true);
    }

    static List<Page> Copy(List<Page> p) => [..p.Select(x => new Page { Name = x.Name, Keys = [..x.Keys.Select(k => k?.Copy())] })];

    void Edit(Action a)
    {
        _hist.Add(Copy(S.Pages));
        if (_hist.Count > 30)
            _hist.RemoveAt(0);
        a();
        _c.Save();
        Update(true);
    }

    void Undo()
    {
        if (_hist.Count == 0)
            return;
        S.Pages = _hist[^1];
        _hist.RemoveAt(_hist.Count - 1);
        _c.Save();
        if (_c.Scene.Page >= S.Pages.Count)
            _c.Scene.Go(0, true);
        Update(true);
    }

    void Place(int j, Key n) => Edit(() =>
                                     {
                                         var k = Pg!.Keys;
                                         int at = Array.FindIndex(k, x => x != null && x.App == n.App && x.Shortcut == n.Shortcut);
                                         if (at >= 0)
                                             (k[at], k[j]) = (k[j], k[at]);
                                         else
                                             k[j] = n;
                                         _sel = "k" + j;
                                     });

    void OnKey(object o, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox || _rec)
            return;
        if (e.Key == System.Windows.Input.Key.Z && Keyboard.Modifiers == ModifierKeys.Control)
        {
            Undo();
            e.Handled = true;
        }
        if (e.Key == System.Windows.Input.Key.Delete && Cur != null)
        {
            int i = Ki;
            Edit(() => Pg!.Keys[i] = null);
            e.Handled = true;
        }
    }

    void DropKey(Button b, int i)
    {
        b.AllowDrop = true;
        Drag(b, () => Pg?.Keys[i] == null ? null : "i" + i);
        b.DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent("panel") ? DragDropEffects.Move : DragDropEffects.None;
            if (e.Effects != 0)
                b.BorderBrush = Draw.B("#d97757");
            e.Handled = true;
        };
        b.DragLeave += (_, _) => Rings();
        b.Drop += (_, e) =>
        {
            if (e.Data.GetData("panel") is not string g)
                return;
            if (g[0] == 'i')
            {
                int f = int.Parse(g[1..]);
                if (f != i)
                    Edit(() =>
                         {
                             var k = Pg!.Keys;
                             (k[f], k[i]) = (k[i], k[f]);
                             _sel = "k" + i;
                         });
                else
                    Rings();
            }
            else if (New(g) is {} n)
                Place(i, n);
        };
    }

    void Drag(UIElement e, Func<string?> what)
    {
        e.PreviewMouseLeftButtonDown += (_, m) => _down = m.GetPosition(null);
        e.PreviewMouseMove += (_, m) =>
        {
            if (m.LeftButton != MouseButtonState.Pressed)
                return;
            var d = m.GetPosition(null) - _down;
            if (Math.Abs(d.X) < 5 && Math.Abs(d.Y) < 5 || what() is not {} w)
                return;
            if (e is Button b)
                b.ReleaseMouseCapture();
            try
            {
                DragDrop.DoDragDrop(e, new DataObject("panel", w), DragDropEffects.Move);
            }
            finally
            {
                Rings();
            }
        };
    }

    Key? New(string g) => g[0] == 'a' && Apps.Find(g[1..]) is
    {
    }

    a? new Key { App = a.Id, Name = a.Name } : g[0] == 's' && Shortcuts.Find(S, g[1..]) is {} s? new Key { Shortcut = s.Id, Name = s.Name }
        : null;

    void Rings()
    {
        for (int i = 0; i < 3; i++)
        {
            var z = _zones[new[] { "bh", "bm", "bk" }[i]];
            var r = _c.BatAt[i];
            if (i == 0 && _c.BatAt.All(q => q.Width == 0))
                r = new Rect(24, 299, 456, 141);
            z.Visibility = r.Width > 0 ? Visibility.Visible : Visibility.Collapsed;
            At(z, r.X * .8, r.Y * .8);
            z.Width = r.Width * .8;
        }
        foreach (var (id, b) in _zones)
        {
            b.BorderBrush = id == _sel ? Draw.T1 : Brushes.Transparent;
            if (id[0] != 'k')
                continue;
            var k = Pg?.Keys[int.Parse(id[1..])];
            b.Content = k == null ? Svg(Plus, 28, Draw.B("#8d9098")) : "";
            Name(b, k?.Name ?? "Puste miejsce");
        }
        _screen.BorderBrush = Draw.T1;
        _screen.BorderThickness = new(_sel == "scr" ? 1 : 0);
    }

    void Update(bool force)
    {
        if (!IsLoaded)
            return;
        var u = _c.Up;
        var sig =
            $"{_sel}|{_c.Scene.Page}|{S.Pages.Count}|{_c.Link.Up}|{_c.Link.Problem}|{_c.MicMuted}|{_c.HeadMuted}|{_c.Mics.Count}|{_c.Heads.Count}|{_c.Spotify.Linked}|{u.Text}|{u.Busy}|{Apps.All.Count}|{_connect}|{_msg}|{_c.MoodPreview}|{string.Join(";", _c.BatAt)}";
        if (!force && sig == _sig)
            return;
        _sig = sig;
        _dot.Fill = Draw.B(_c.Link.Up ? "#5fbf83" : "#8d9098");
        _state.Text = _c.Link.Up ? "Ekran połączony" : _c.Link.Problem;
        _undo.IsEnabled = _hist.Count > 0;
        var f = Keyboard.FocusedElement as DependencyObject;
        var fn = f is ButtonBase or ComboBox ? AutomationProperties.GetName(f) : "";
        if (f is TextBox && !force)
            return;
        Tabs();
        Rings();
        Left();
        Right();
        if (fn != "" && f is Visual v && PresentationSource.FromVisual(v) == null)
            Dispatcher.BeginInvoke(() =>
                                       (Kids(_root).OfType<Control>().FirstOrDefault(x => AutomationProperties.GetName(x) == fn))?.Focus(),
                                   System.Windows.Threading.DispatcherPriority.Loaded);
    }

    static IEnumerable<DependencyObject> Kids(DependencyObject o)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var c = VisualTreeHelper.GetChild(o, i);
            yield return c;
            foreach (var x in Kids(c))
                yield return x;
        }
    }

    void Tabs()
    {
        _tabs.Children.Clear();
        for (int i = 0; i < S.Pages.Count; i++)
        {
            int n = i;
            bool on = i == _c.Scene.Page;
            var b = Btn(S.Pages[i].Name,
                        () =>
                        {
                            if (n == _c.Scene.Page)
                            {
                                Select("page");
                                return;
                            }
                            _c.Scene.Go(n, true);
                            Select(_sel[0] == 'k' ? _sel : "k0");
                        },
                        null, "Strona " + S.Pages[i].Name);
            b.Padding = new(14, 0, 14, 0);
            b.Margin = new(4, 0, 0, 0);
            b.MaxWidth = 190;
            b.Foreground = on ? Draw.T1 : Draw.T2;
            b.Background = on ? Draw.B("#26282d") : Brushes.Transparent;
            if (on)
                b.ToolTip = "Kliknij, aby zmienić nazwę lub usunąć";
            _tabs.Children.Add(b);
        }
        var p = Btn(Svg(Plus, 20, Draw.T2),
                    () =>
                    {
                        Edit(() => S.Pages.Add(new Page { Name = "Strona " + (S.Pages.Count + 1) }));
                        _c.Scene.Go(S.Pages.Count - 1, true);
                        Select("k0");
                    },
                    null, "Dodaj stronę");
        p.Background = Brushes.Transparent;
        p.Padding = new(9, 0, 9, 0);
        p.Margin = new(4, 0, 0, 0);
        p.IsEnabled = S.Pages.Count < 4;
        _tabs.Children.Add(p);
    }

    sealed record Opt(string Name, string? Sub, UIElement Ctl);

    void Set(string k, string v)
    {
        S.Pick[k] = v;
        _c.Save();
    }

    ComboBox Sel(string n, IEnumerable<string> o, string v, Action<string> set, double w = double.NaN)
    {
        var c = new ComboBox { ItemsSource = o.Distinct().ToList(), Width = w };
        Name(c, n);
        c.SelectedItem = v;
        if (c.SelectedIndex < 0)
            c.SelectedIndex = 0;
        c.SelectionChanged += (_, _) =>
        {
            if (c.SelectedItem is string s)
                set(s);
        };
        return c;
    }

    Opt Sw(string n, string k, string? sub = null, Action<bool>? also = null) => Live(n, S.Is(k),
                                                                                      v =>
                                                                                      {
                                                                                          S.On[k] = v;
                                                                                          _c.Save();
                                                                                          also?.Invoke(v);
                                                                                      },
                                                                                      sub);

    static Opt Live(string n, bool on, Action<bool> set, string? sub = null)
    {
        var t = new ToggleButton { Style = St("Switch"), IsChecked = on };
        Name(t, n);
        t.Click += (_, _) => set(t.IsChecked == true);
        return new(n, sub, t);
    }

    Opt Pick(string n, string k, params string[] o) => new(n, null, Sel(n, o, S.Get(k), v => Set(k, v), 190));

    Opt Seg(string n, string k, string? sub, params string[] o)
    {
        var p = Row();
        void Fill()
        {
            p.Children.Clear();
            foreach (var x in o)
            {
                bool on = S.Get(k) == x;
                var b = Btn(x,
                            () =>
                            {
                                Set(k, x);
                                Fill();
                            },
                            null, n + " " + x);
                b.Height = 30;
                b.Padding = new(11, 0, 11, 0);
                b.FontSize = 14;
                b.Background = on ? Draw.B("#33353b") : Brushes.Transparent;
                b.Foreground = on ? Draw.T1 : Draw.T2;
                p.Children.Add(b);
            }
        }
        Fill();
        return new(n, sub, new Border { CornerRadius = new(9), Background = Draw.B("#1a1b1e"), Padding = new(3), Child = p });
    }

    string _town = "";

    void Town(StackPanel body)
    {
        var t = new TextBox { Text = S.City, MaxLength = 40 };
        Name(t, "Miasto do pogody");
        body.Children.Add(Field("Miasto", t));
        var m = Txt(_town != "" ? _town : "Pogoda z Open-Meteo", 13.5, Draw.T2);
        m.Margin = new(128, 6, 0, 0);
        m.TextTrimming = TextTrimming.CharacterEllipsis;
        body.Children.Add(m);
        bool busy = false;
        async void Go()
        {
            var n = t.Text.Trim();
            if (busy || n == S.City)
                return;
            if (n == "")
            {
                t.Text = S.City;
                return;
            }
            busy = true;
            m.Text = "Szukam…";
            try
            {
                if (await Places.Find(n) is {} p)
                {
                    S.City = p.Name;
                    S.Lat = p.Lat;
                    S.Lon = p.Lon;
                    _c.Save();
                    _c.Scene.Clock(S);
                    _town = p.Where;
                }
                else
                    _town = "Nie ma takiego miasta";
            }
            catch (Exception e)
            {
                Log.Write("town: " + e.Message);
                _town = "Brak internetu, spróbuj później";
            }
            busy = false;
            m.Text = _town;
            t.Text = S.City;
        }
        t.LostKeyboardFocus += (_, _) => Go();
        t.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                e.Handled = true;
                Go();
            }
        };
    }

    static Grid Field(string n, UIElement c)
    {
        var g = new Grid { Margin = new(0, 12, 0, 0) };
        g.ColumnDefinitions.Add(new() { Width = new(128) });
        g.ColumnDefinitions.Add(new());
        g.Children.Add(Txt(n, 15, Draw.T2));
        Grid.SetColumn(c, 1);
        g.Children.Add(c);
        return g;
    }

    static readonly string Playing = "Te, na których leci dźwięk";

    void Left()
    {
        var p = new DockPanel { Margin = new(24, 22, 24, 22), LastChildFill = true };
        var body = new StackPanel();
        void Act(string s, string n, Action go, bool light = false, bool on = true)
        {
            var b = Btn(n, go, light ? "Light" : null, n);
            b.IsEnabled = on;
            var d = new DockPanel();
            DockPanel.SetDock(b, Dock.Right);
            d.Children.Add(b);
            var t = Txt(s, 15, Draw.T2, 400, true);
            t.Margin = new(0, 0, 12, 0);
            d.Children.Add(t);
            DockPanel.SetDock(d, Dock.Bottom);
            p.Children.Add(d);
        }
        void Head(string t, string d)
        {
            body.Children.Add(Txt(t, 22, null, 500));
            var x = Txt(d, 15, Draw.T2, 400, true);
            x.LineHeight = 21;
            x.Margin = new(0, 6, 0, 0);
            body.Children.Add(x);
        }
        void Which()
        {
            var w = Row();
            foreach (var (id, n) in new[] { ("bh", "Słuchawki"), ("bm", "Myszka"), ("bk", "Klawiatura") })
            {
                bool on = _sel == id;
                var b = Btn(n, () => Select(id), null, n + ", bateria");
                b.Height = 30;
                b.Padding = new(12, 0, 12, 0);
                b.FontSize = 14;
                b.Background = on ? Draw.B("#33353b") : Brushes.Transparent;
                b.Foreground = on ? Draw.T1 : Draw.T2;
                w.Children.Add(b);
            }
            var bd = new Border { CornerRadius = new(9), Background = Draw.B("#1a1b1e"), Padding = new(3), Child = w,
                                  HorizontalAlignment = HorizontalAlignment.Left };
            DockPanel.SetDock(bd, Dock.Bottom);
            p.Children.Add(bd);
        }
        void F(string n, string k, params string[] o) => body.Children.Add(Field(n, Sel(n, o, S.Get(k), v => Set(k, v))));
        if (_rec)
            Recorder(body, Act);
        else if (Ki >= 0)
        {
            var k = Cur;
            int i = Ki;
            var img = new Image { Width = 109, Height = 115, Source = Plate(k), Opacity = k == null ? .45 : 1 };
            var holder = new Canvas { Width = 84, Height = 87, Margin = new(0, 0, 18, 0) };
            holder.Children.Add(At(img, -12.4, -12.4));
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Width = 318 };
            t.Children.Add(Txt(k?.Name ?? "Puste miejsce", 22, null, 500));
            t.Children.Add(Txt(k == null ? "Wybierz program obok albo przeciągnij go na ekran." : $"{Pg!.Name}, miejsce {i + 1}", 14,
                               Draw.T2, 400, true));
            body.Children.Add(Row(holder, t));
            if (k != null)
            {
                Act("", "Zdejmij z ekranu", () => Edit(() => Pg!.Keys[i] = null));
                if (k.Shortcut != null)
                {
                    var kc = Shortcuts.Find(S, k.Shortcut)?.Combo ?? "Skrót usunięty";
                    body.Children.Add(Field("Naciska", Txt(kc, 15, null, 500)));
                    ((FrameworkElement)((Grid)body.Children[^1]).Children[1]).Height = 38;
                    ((TextBlock)((Grid)body.Children[^1]).Children[1]).Padding = new(0, 9, 0, 0);
                    body.Children.Add(Field("Przytrzymanie", Sel("Przytrzymanie", ["Nic nie rób", "Powtórz skrót"], k.Hold,
                                                                 v =>
                                                                 {
                                                                     k.Hold = v;
                                                                     _c.S.Save();
                                                                 })));
                }
                else
                {
                    body.Children.Add(Field(
                        "Dotknięcie", Sel("Dotknięcie", ["Uruchom lub pokaż okno", "Zawsze nowe okno", "Uruchom jako administrator"], k.Tap,
                                          v =>
                                          {
                                              k.Tap = v;
                                              S.Save();
                                          })));
                    body.Children.Add(
                        Field("Przytrzymanie", Sel("Przytrzymanie", ["Nic nie rób", "Zamknij program", "Wycisz jego dźwięk"], k.Hold,
                                                   v =>
                                                   {
                                                       k.Hold = v;
                                                       S.Save();
                                                   })));
                }
            }
        }
        else
            switch (_sel)
            {
            case "page":
                Head("Strona z programami", "Na ekranie zmieniasz strony, przesuwając palcem po przyciskach.");
                var pg = Pg!;
                var nb = new TextBox { Text = pg.Name, MaxLength = 24 };
                Name(nb, "Nazwa strony");
                nb.LostKeyboardFocus += (_, _) =>
                {
                    var n = nb.Text.Trim();
                    if (n != "" && n != pg.Name)
                        Edit(() => pg.Name = n);
                };
                nb.KeyDown += (_, e) =>
                {
                    if (e.Key == System.Windows.Input.Key.Enter)
                    {
                        Keyboard.ClearFocus();
                        Focus();
                    }
                };
                body.Children.Add(Field("Nazwa", nb));
                Act("", "Usuń stronę",
                    () =>
                    {
                        int at = _c.Scene.Page;
                        Edit(() => S.Pages.RemoveAt(at));
                        _c.Scene.Go(Math.Max(0, at - 1), true);
                        Select("k0");
                    },
                    false, S.Pages.Count > 1);
                break;
            case "clock":
                Head("Godzina i data", "Godzina przychodzi z komputera, nie trzeba jej ustawiać.");
                F("Po stuknięciu", "tClock", "Nic nie rób", "Otwórz kalendarz");
                break;
            case "bh":
                Head("Bateria słuchawek", "AirPods podają stan co 10%, a Arctis 7+ co 25%.");
                F("Urządzenie", "dH", Playing, "AirPods Pro", "Arctis 7+");
                Which();
                break;
            case "bm":
                Head("Bateria myszki", "Stan jest odczytywany co minutę, z dokładnością do 1%.");
                F("Urządzenie", "dM", "ENDORFY Gem Plus");
                Which();
                break;
            case "bk":
                Head("Bateria klawiatury",
                     "Odbiornik USB tej klawiatury nie podaje stanu baterii. Kafelek pokaże procent dopiero, gdy uda się go odczytać.");
                F("Urządzenie", "dK", "ENDORFY Thock");
                Which();
                break;
            case "music":
                Head("Muzyka ze Spotify", "Tytuł, okładka i przyciski działają od razu. Konto jest potrzebne do playlist i kolejki.");
                F("Okładka otwiera", "tMus", "Listę playlist", "Okno Spotify");
                if (_c.Spotify.Linked)
                    Act("Konto połączone", "Rozłącz",
                        () =>
                        {
                            _c.Spotify.Logout();
                            _c.Refresh();
                            Update(true);
                        });
                else if (_connect)
                    Act("", "Anuluj",
                        () =>
                        {
                            _login?.Cancel();
                            _connect = false;
                            Update(true);
                        });
                else
                    Act("Konto niepołączone", "Połącz konto",
                        () =>
                        {
                            _connect = true;
                            Update(true);
                        },
                        true);
                break;
            case "claude":
                Head("Claude", "Stan pracy i limity przychodzą z Twojego paska zużycia w Claude Code.");
                F("Po stuknięciu", "tCl", "Pokaż okno Claude", "Nic nie rób");
                break;
            case "mic":
                Head("Mikrofon", "Wycisza mikrofon w całym Windowsie, więc działa w każdym programie.");
                F("Urządzenie", "dMic", [.._c.Mics.Where(d => !d.Name.Contains("Hands-Free"))
                                             .OrderBy(d => d.Name.Contains("Virtual") ? 2 : 0)
                                             .Select(d => Audio.Short(d.Name))
                                             .Append("Domyślny w Windows")]);
                break;
            case "head":
                Head("Słuchawki", "Wycisza cały dźwięk w wybranych słuchawkach.");
                F("Urządzenie", "dHd", [Playing, .._c.Heads.Select(d => Audio.Short(d.Name))]);
                break;
            case "scr":
                Head("Ekran", _c.Link.Up ? "Połączony przez Wi-Fi. Zmiany z tego okna pojawiają się na nim od razu."
                                         : "Sprawdź, czy ekran ma zasilanie i czy jest w tej samej sieci. Program połączy się sam.");
                F("Po 10 minutach", "idleS", "Nic nie rób", "Przyciemnij", "Zgaś");
                Town(body);
                var u = _c.Up;
                Act(u.Text, u.Newer ? "Zaktualizuj ekran" : "Sprawdź aktualizacje",
                    async () =>
                    {
                        if (u.Newer)
                            await u.Install();
                        else
                            await u.Check(false);
                    },
                    u.Newer, !u.Busy);
                break;
            }
        p.Children.Add(body);
        _left.Child = p;
    }

    BitmapSource Plate(Key? k) => Draw.Piece(new(0, 0, 140, 148), c =>
                                                                  {
                                                                      c.DrawRectangle(Draw.B("#131417"), null, new Rect(0, 0, 200, 200));
                                                                      Scene.DrawKey(c, S, k, 16, 16);
                                                                  });

    void Right()
    {
        if (_rec)
        {
            return;
        }
        if (Ki >= 0 || _sel == "page")
        {
            Library();
            return;
        }
        _tiles = null;
        if (_sel == "music" && _connect)
        {
            Account();
            return;
        }
        Opt[] Bat(string x) => [Seg("Ostrzegaj poniżej", "low", "Procent robi się czerwony", "10%", "15%", "20%"),
                                Sw("Ukryj, gdy wyłączone", "hide" + x), Sw("Znak ładowania", "ch" + x)];
        Opt[] r =
            _sel switch { "clock" => [Sw("Zegar 24-godzinny", "h24"), Sw("Data pod godziną", "date")],
                          "bh" => Bat("H"),
                          "bm" => Bat("M"),
                          "bk" => Bat("K"),
                          "music" => [Sw("Dwa następne utwory", "queue"), Pick("Gdy nic nie gra", "idle", "Ostatni utwór", "Pusto")],
                          "claude" => [Sw("Limit 7 dni", "l7"),
                                       new("Podejrzyj strój", null,
                                           Sel("Podejrzyj strój", ["Na żywo", ..ClaudeWatch.Moods],
                                               _c.MoodPreview is {} m ? ClaudeWatch.Moods[m] : "Na żywo",
                                               v =>
                                               {
                                                   int i = Array.IndexOf(ClaudeWatch.Moods, v);
                                                   _c.MoodPreview = i < 0 ? null : i;
                                                   _c.Refresh();
                                               },
                                               190)),
                                       Sw("Dźwięk, gdy czeka na zgodę", "wait"),
                                       Seg("Ostrzegaj od", "warn", "Linia robi się czerwona", "80%", "90%", "95%")],
                          "mic" => [Live("Wyciszony teraz", _c.MicMuted, _c.MuteMic),
                                    Pick("Działanie", "mMic", "Przełącza", "Trzymaj, by mówić"), Sw("Dźwięk przy przełączeniu", "beepM")],
                          "head" => [Live("Wyciszone teraz", _c.HeadMuted, _c.MuteHead), Sw("Dźwięk przy przełączeniu", "beepH")],
                          _ => [Sw("Przyciemniaj na noc", "night", "Od 22:00 do 7:00"),
                                Sw("Gaś razem z komputerem", "off", "Inaczej: zegar, kalendarz, pogoda"),
                                Sw("Uruchamiaj program z Windows", "boot", null,
                                   _ => Program.Autostart(S)),
                                Sw("Aktualizuj ekran sam", "auto", "Gdy program dostanie nową wersję"),
                                new("Poprzednia wersja ekranu", "Gdy nowa działa gorzej",
                                    Btn("Przywróć", async () => await _c.Up.Back(), null, "Przywróć poprzednią wersję ekranu"))] };
        var g = new Grid { Margin = new(24, 14, 24, 14), VerticalAlignment = VerticalAlignment.Top };
        g.ColumnDefinitions.Add(new());
        g.ColumnDefinitions.Add(new() { Width = new(36) });
        g.ColumnDefinitions.Add(new());
        for (int i = 0; i < r.Length; i++)
        {
            if (i % 2 == 0)
                g.RowDefinitions.Add(new() { Height = new(66) });
            var o = r[i];
            var d = new DockPanel();
            DockPanel.SetDock(o.Ctl, Dock.Right);
            ((FrameworkElement)o.Ctl).VerticalAlignment = VerticalAlignment.Center;
            d.Children.Add(o.Ctl);
            var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 12, 0) };
            t.Children.Add(Txt(o.Name, 15, null, 500));
            if (o.Sub != null)
                t.Children.Add(Txt(o.Sub, 13.5, Draw.T2));
            d.Children.Add(t);
            var b = new Border { BorderBrush = Draw.B("#1f2125"), BorderThickness = new(0, 0, 0, 1), Child = d };
            Grid.SetRow(b, i / 2);
            Grid.SetColumn(b, i % 2 * 2);
            g.Children.Add(b);
        }
        _right.Child = g;
    }

    void Library()
    {
        if (_tiles == null)
        {
            var d = new DockPanel { Margin = new(20, 16, 8, 1) };
            var h = new DockPanel { Margin = new(0, 0, 12, 10) };
            DockPanel.SetDock(h, Dock.Top);
            d.Children.Add(h);
            var l = Row();
            foreach (var (id, n) in new[] { ("app", "Programy"), ("sc", "Skróty klawiszowe") })
            {
                bool on = _lib == id;
                var b = Btn(n,
                            () =>
                            {
                                _lib = id;
                                _tiles = null;
                                Library();
                            },
                            null, n);
                b.Height = 36;
                b.Padding = new(14, 0, 14, 0);
                b.Margin = new(0, 0, 6, 0);
                b.Background = on ? Draw.B("#26282d") : Brushes.Transparent;
                b.Foreground = on ? Draw.T1 : Draw.T2;
                l.Children.Add(b);
            }
            DockPanel.SetDock(l, Dock.Left);
            h.Children.Add(l);
            var s = new Grid { Width = 220, HorizontalAlignment = HorizontalAlignment.Right };
            var q = new TextBox { Text = _q, Tag = "Szukaj", Height = 36, Padding = new(38, 0, 10, 0) };
            Name(q, "Szukaj");
            q.TextChanged += (_, _) =>
            {
                _q = q.Text;
                Fill();
            };
            s.Children.Add(q);
            var fi = Svg(Find, 18, Draw.T2);
            fi.HorizontalAlignment = HorizontalAlignment.Left;
            fi.Margin = new(16, 0, 0, 0);
            fi.IsHitTestVisible = false;
            s.Children.Add(fi);
            h.Children.Add(s);
            _tiles = new WrapPanel { Width = 776 };
            _none = Txt("Nic takiego nie ma. Spróbuj krótszej nazwy.", 15, Draw.T2);
            _none.Margin = new(0, 24, 0, 0);
            var st = new StackPanel();
            st.Children.Add(_none);
            st.Children.Add(_tiles);
            _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = st, Focusable = false };
            d.Children.Add(_scroll);
            _right.Child = d;
        }
        else if (_right.Child is DockPanel == false)
        {
            _tiles = null;
            Library();
            return;
        }
        Fill();
    }

    void Fill()
    {
        if (_tiles == null)
            return;
        _tiles.Children.Clear();
        var q = _q.Trim();
        bool Hit(string n) => n.Contains(q, StringComparison.CurrentCultureIgnoreCase);
        var k = Cur;
        double at = _scroll!.VerticalOffset;
        void Add(string what, string name, UIElement icon, bool on, double w, Action go)
        {
            var t = Txt(name, 13, on ? Draw.T1 : Draw.T2);
            t.MaxWidth = w - 6;
            t.Margin = new(0, 7, 0, 0);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            var s = new StackPanel();
            s.Children.Add(icon);
            s.Children.Add(t);
            var b = Btn(s, go, "Tile", name);
            b.Width = w - 4;
            b.Margin = new(0, 0, 4, 4);
            b.ToolTip = name;
            if (on)
                b.Background = Draw.B("#26282d");
            if (what != "")
                Drag(b, () => what);
            if (what.StartsWith("sw"))
            {
                b.ContextMenu = new ContextMenu();
                var mi = new MenuItem { Header = "Usuń skrót" };
                mi.Click += (_, _) =>
                {
                    var id = what[1..];
                    Edit(() =>
                         {
                             S.Shortcuts.RemoveAll(x => x.Id == id);
                             foreach (var p in S.Pages)
                                 for (int i = 0; i < 12; i++)
                                     if (p.Keys[i]?.Shortcut == id)
                                         p.Keys[i] = null;
                         });
                };
                b.ContextMenu.Items.Add(mi);
            }
            _tiles!.Children.Add(b);
        }
        void Put(string g)
        {
            int j = Ki >= 0 ? Ki : Array.FindIndex(Pg!.Keys, x => x == null);
            if (j >= 0 && New(g) is {} n)
                Place(j, n);
        }
        if (_lib == "app")
        {
            _order ??= [..S.Pages.SelectMany(p => p.Keys).Where(x => x?.App != null).Select(x => x!.App!).Distinct()];
            var used = _order!.Select(Apps.Find).OfType<Apps.App>().ToList();
            int n = 0;
            if (S.Pages.Count == 0)
                _order = null;
            foreach (var a in used.Concat(Apps.All.Where(a => !used.Contains(a))).Where(a => Hit(a.Name)).Take(q == "" ? 400 : 60))
            {
                var im = new Image { Width = 44, Height = 44 };
                RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality);
                if (a.Icon != null)
                    im.Source = a.Icon;
                else
                    Task.Run(() =>
                             {
                                 a.Icon = Apps.Icon(a.Id);
                                 im.Dispatcher.BeginInvoke(() => im.Source = a.Icon,
                                                           System.Windows.Threading.DispatcherPriority.Background);
                             });
                Add("a" + a.Id, a.Name, im, k?.App == a.Id, 776 / 9.0, () => Put("a" + a.Id));
                n++;
            }
        }
        else
        {
            foreach (var s in Shortcuts.All(S).Where(x => Hit(x.Name)))
                Add("s" + s.Id, s.Name, Mid(Svg(s.Glyph, 36, Draw.Ico)), k?.Shortcut == s.Id, 776 / 5.0, () => Put("s" + s.Id));
            if (q == "" && Ki >= 0)
                Add("", "Własny skrót…", Mid(Svg(Plus, 36, Draw.Ico)), false, 776 / 5.0,
                    () =>
                    {
                        _rec = true;
                        _combo = "";
                        _rname = "";
                        Left();
                    });
        }
        _none!.Visibility = _tiles.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _scroll.ScrollToVerticalOffset(at);
    }

    static Border Mid(UIElement e)
    {
        ((FrameworkElement)e).HorizontalAlignment = HorizontalAlignment.Center;
        return new Border { Height = 44, Child = e };
    }

    bool _rec;
    string _combo = "", _rname = "";

    void Recorder(StackPanel body, Action<string, string, Action, bool, bool> act)
    {
        body.Children.Add(Txt("Własny skrót", 22, null, 500));
        var nb = new TextBox { Text = _rname, Tag = "Na przykład: Wycisz Discord", MaxLength = 40 };
        Name(nb, "Nazwa skrótu");
        nb.TextChanged += (_, _) => _rname = nb.Text;
        body.Children.Add(Field("Nazwa", nb));
        var kb = new TextBox { Text = _combo, Tag = "Kliknij tu i naciśnij klawisze", IsReadOnly = true, IsReadOnlyCaretVisible = false };
        Name(kb, "Klawisze");
        body.Children.Add(Field("Klawisze", kb));
        Button? add = null;
        kb.PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
            if (key == System.Windows.Input.Key.Tab && Keyboard.Modifiers == 0)
                return;
            e.Handled = true;
            var l = new List<string>();
            var m = Keyboard.Modifiers;
            bool win = Keyboard.IsKeyDown(System.Windows.Input.Key.LWin) || Keyboard.IsKeyDown(System.Windows.Input.Key.RWin);
            if (win)
                l.Add("Win");
            if (m.HasFlag(ModifierKeys.Control))
                l.Add("Ctrl");
            if (m.HasFlag(ModifierKeys.Shift))
                l.Add("Shift");
            if (m.HasFlag(ModifierKeys.Alt))
                l.Add("Alt");
            if (key is not(>= System.Windows.Input.Key.LeftShift and <=
                           System.Windows.Input.Key.RightAlt or System.Windows.Input.Key.LWin or System.Windows.Input.Key.RWin))
            {
                l.Add(Shortcuts.NameOf(KeyInterop.VirtualKeyFromKey(key)));
                _combo = string.Join(" + ", l);
                add!.IsEnabled = true;
            }
            kb.Text = l.Count == 0 ? _combo : string.Join(" + ", l);
        };
        var no = Btn("Anuluj", () =>
                               {
                                   _rec = false;
                                   Update(true);
                               });
        no.HorizontalAlignment = HorizontalAlignment.Left;
        add = Btn("Dodaj",
                  () =>
                  {
                      if (_combo == "")
                          return;
                      var c = new CustomShortcut { Id = "w" + DateTime.Now.Ticks, Name = _rname.Trim() == "" ? _combo : _rname.Trim(),
                                                   Combo = _combo };
                      _rec = false;
                      int j = Ki;
                      S.Shortcuts.Add(c);
                      Place(j, new Key { Shortcut = c.Id, Name = c.Name });
                  },
                  "Light");
        add.IsEnabled = _combo != "";
        add.HorizontalAlignment = HorizontalAlignment.Right;
        var g = new Grid { Margin = new(0, 24, 0, 0) };
        g.Children.Add(no);
        g.Children.Add(add);
        body.Children.Add(g);
    }

    void Account()
    {
        var p = new StackPanel { Margin = new(24, 16, 24, 14) };
        p.Children.Add(Txt("Połącz konto Spotify", 18, null, 500));
        void Step(string n, string t, UIElement? c)
        {
            var d = new DockPanel { Margin = new(0, 10, 0, 0), MinHeight = 38 };
            var no = Txt(n, 15, Draw.T2, 500);
            no.Width = 24;
            d.Children.Add(no);
            if (c != null)
            {
                DockPanel.SetDock(c, Dock.Right);
                d.Children.Add(c);
            }
            var x = Txt(t, 15, null, 400, true);
            x.Margin = new(0, 0, 14, 0);
            d.Children.Add(x);
            p.Children.Add(d);
        }
        Step("1", "Zaloguj się na stronie Spotify dla programistów i kliknij Create app. Zaznacz Web API. Potrzebne jest Spotify Premium.",
             Btn("Otwórz stronę",
                 () => Process.Start(new ProcessStartInfo("https://developer.spotify.com/dashboard") { UseShellExecute = true })));
        Button cp = null!;
        cp = Btn("Kopiuj adres", () =>
                                 {
                                     try
                                     {
                                         Clipboard.SetText(Spotify.Redirect);
                                         cp.Content = "Skopiowano";
                                     }
                                     catch
                                     {
                                     }
                                 });
        Step("2", "W polu Redirect URI wklej  " + Spotify.Redirect, cp);
        var id = new TextBox { Text = S.SpotifyClient, Tag = "Client ID", Width = 330 };
        Name(id, "Client ID");
        Step("3", "Skopiuj tu Client ID z ustawień aplikacji.", id);
        var go = Btn("Połącz",
                     async () =>
                     {
                         _login?.Cancel();
                         _login = new();
                         _msg = "Dokończ logowanie w przeglądarce…";
                         S.SpotifyClient = id.Text.Trim();
                         Update(true);
                         bool ok = await _c.Spotify.Login(S.SpotifyClient, _login.Token);
                         _msg = ok ? "" : _c.Spotify.Error;
                         if (ok)
                         {
                             _connect = false;
                             _c.Refresh();
                         }
                         Update(true);
                     },
                     "Light");
        var f = new DockPanel { Margin = new(24, 12, 0, 0) };
        DockPanel.SetDock(go, Dock.Right);
        f.Children.Add(go);
        f.Children.Add(Txt(_msg, 15, Draw.T2, 400, true));
        p.Children.Add(f);
        _right.Child = p;
    }
}
