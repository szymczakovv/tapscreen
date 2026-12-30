using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
namespace Panel;

public sealed class Scene(Link link)
{
    public sealed class Slot
    {
        public int Z, X, Y;
        public BitmapSource Img = null!;
        public byte[] Data = [];
        public uint Sum;
    }

    public readonly SortedDictionary<string, Slot> Slots = new(StringComparer.Ordinal);
    public readonly List<BitmapSource> Pages = [];
    readonly List<byte[]> _px = [];
    public int Page { get; private set; }
    public (int mood, int x, int y) Mascot = (-1, 0, 0);
    public (long pos, long dur, bool play, DateTime at) Prog;
    public event Action? Drawn;
    readonly Dictionary<string, uint> _there = [];
    bool _live, _locked;

    public static readonly Rect Grid = new(1061, 25, 514, 414);
    public static Rect KeyRect(int i) => new(1080 + 123 * (i % 4), 44 + 130 * (i / 4), 108, 112);

    public void Put(string id, int z, Int32Rect r, Action<DrawingContext> d, bool bare = false)
    {
        var img = Draw.Piece(r, d, bare);
        var data = Draw.Qoi(Draw.Pixels(img));
        var sum = Draw.Hash(data);
        if (Slots.TryGetValue(id, out var s) && s.Sum == sum && s.X == r.X && s.Y == r.Y && s.Z == z)
            return;
        Slots[id] = s = new Slot { Z = z, X = r.X, Y = r.Y, Img = img, Data = data, Sum = sum };
        if (_live)
            SendSlot(id, s);
        Drawn?.Invoke();
    }

    public void Drop(string id)
    {
        if (Slots.Remove(id))
        {
            if (_live)
                link.Send("s:" + id, "del " + id);
            Drawn?.Invoke();
        }
    }

    void SendSlot(string id, Slot s) => link.Send("s:" + id, $"img {id} {s.Z} {s.X} {s.Y} {s.Img.PixelWidth} {s.Img.PixelHeight}", s.Data);

    public static BitmapSource DrawPage(Settings s, Page p, bool plus = false) => Draw.Piece(new Int32Rect(1061, 25, 514, 414),
                                                                                             c =>
                                                                                             {
                                                                                                 for (int i = 0; i < 12; i++)
                                                                                                     if (p.Keys[i] is {} k)
                                                                                                         DrawKey(c, s, k, KeyRect(i).X,
                                                                                                                 KeyRect(i).Y);
                                                                                             });

    public static void DrawKey(DrawingContext c, Settings s, Key? k, double x, double y)
    {
        c.DrawImage(Draw.KeyPlate, new Rect(x - 16, y - 16, 140, 148));
        if (k == null)
            return;
        if (k.Shortcut != null)
        {
            if (Shortcuts.Find(s, k.Shortcut) is {} q)
                Draw.Icon(c, q.Glyph, x + 26, y + 28, 56, Draw.Ico);
        }
        else if (Shadowed(k.App!) is {} i)
            c.DrawImage(i, new Rect(x + 9, y + 11, 90, 90));
        else
            Draw.Text(c, k.Name.Length > 0 ? k.Name[..1].ToUpper() : "?", x + 54, y + 28, 56, 44, 400, Draw.Ico, 0, 1);
    }

    static readonly Dictionary<string, BitmapSource?> Shadow = [];

    static BitmapSource? Shadowed(string id)
    {
        if (Shadow.TryGetValue(id, out var r))
            return r;
        if (Apps.Icon(id) is not {} i)
            return Shadow[id] = null;
        double k = 70.0 / Math.Max(i.PixelWidth, i.PixelHeight), w = i.PixelWidth * k, h = i.PixelHeight * k;
        var v = new DrawingVisual { Effect = new DropShadowEffect { BlurRadius = 8, ShadowDepth = 2, Direction = 270, Opacity = .35,
                                                                    Color = Color.FromRgb(6, 10, 22) } };
        RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
        using (var c = v.RenderOpen()) c.DrawImage(Halved(i, w), new Rect(10 + (70 - w) / 2, 10 + (70 - h) / 2, w, h));
        var b = new RenderTargetBitmap(90, 90, 96, 96, PixelFormats.Pbgra32);
        b.Render(v);
        b.Freeze();
        return Shadow[id] = b;
    }

    static BitmapSource Halved(BitmapSource s, double w)
    {
        while (s.PixelWidth > w * 2)
        {
            s = new TransformedBitmap(s, new ScaleTransform(.5, .5));
        }
        s.Freeze();
        return s;
    }

    public static void ForgetIcons() => Shadow.Clear();

    public void SetPages(Settings s)
    {
        bool n = Pages.Count != s.Pages.Count;
        for (int i = 0; i < s.Pages.Count; i++)
        {
            var img = DrawPage(s, s.Pages[i]);
            var px = Draw.Pixels(img);
            if (i >= Pages.Count)
            {
                Pages.Add(img);
                _px.Add(px);
                if (_live)
                    SendPage(i);
                continue;
            }
            var old = _px[i];
            Pages[i] = img;
            _px[i] = px;
            if (!_live)
                continue;
            if (!old.AsSpan().SequenceEqual(px))
                SendPage(i);
        }
        while (Pages.Count > s.Pages.Count)
        {
            Pages.RemoveAt(Pages.Count - 1);
            _px.RemoveAt(_px.Count - 1);
        }
        if (Page >= Pages.Count)
            Page = Math.Max(0, Pages.Count - 1);
        if (_live)
        {
            Areas(s);
            if (n)
                link.Send("pages", $"pages A {Pages.Count} {Page}");
        }
        Drawn?.Invoke();
    }

    void SendPage(int i)
    {
        var d = Draw.Qoi(_px[i]);
        link.Send("p:" + i, $"page A {i} 514 414", d);
    }

    void Areas(Settings s)
    {
        for (int i = 0; i < 4; i++)
        {
            link.Send("na" + i, "noarea " + (10 + i));
            if (i >= s.Pages.Count)
                continue;
            for (int k = 0; k < 12; k++)
                if (s.Pages[i].Keys[k] != null)
                {
                    var r = KeyRect(k);
                    link.Send($"ar{i}:{k}", $"area k{i}.{k} {10 + i} {r.X} {r.Y} 108 112 2");
                }
        }
    }

    public void Go(int page, bool tell)
    {
        Page = Math.Clamp(page, 0, Math.Max(0, Pages.Count - 1));
        if (tell && _live)
            link.Send("pages", $"pages A {Pages.Count} {Page}");
        Drawn?.Invoke();
    }

    public void Has(string id, uint sum) => _there[id] = sum;

    public void Hello()
    {
        _live = false;
        _there.Clear();
    }

    public void Live(Settings s)
    {
        _live = true;
        Clock(s);
        foreach (var (k, v) in _there)
            if (!k.StartsWith("page") && !Slots.ContainsKey(k))
                link.Send("s:" + k, "del " + k);
        foreach (var (k, v) in Slots)
            if (!_there.TryGetValue(k, out var h) || h != v.Sum)
                SendSlot(k, v);
        link.Send("show", "show B 0");
        link.Send("noarea", "noarea -1");
        foreach (var (id, x, y, w, h, st) in Fixed)
            link.Send("a:" + id, $"area {id} 0 {x} {y} {w} {h} {st}");
        for (int i = 0; i < Pages.Count; i++)
        {
            var d = Draw.Hash(Draw.Qoi(_px[i]));
            if (!_there.TryGetValue("page" + i, out var h) || h != d)
                SendPage(i);
        }
        link.Send("pages", $"pages A {Pages.Count} {Page}");
        Areas(s);
        SendMascot();
        SendProg();
        SendView();
    }

    // while Windows is locked the screen shows its standby view, but still gets the pictures, so the panel is back at once
    void SendView() => link.Send("view", _locked ? "bye" : "ready");

    public void Lock(bool on)
    {
        _locked = on;
        if (_live)
            SendView();
    }

    public void Off() => _live = false;
    static readonly(string id, int x, int y, int w, int h, int st)[] Fixed = [
        ("clock", 24, 24, 456, 259, 0), ("cover", 521, 49, 498, 112, 0), ("coverb", 521, 161, 200, 88, 0), ("seek", 745, 153, 274, 32, 0),
        ("prev", 725, 187, 88, 64, 1), ("play", 838, 187, 88, 64, 1), ("next", 951, 187, 88, 64, 1), ("q0", 521, 266, 498, 75, 1),
        ("q1", 521, 342, 498, 75, 1), ("claude", 24, 456, 1280, 120, 0), ("mic", 1320, 456, 120, 120, 3), ("head", 1456, 456, 120, 120, 3)
    ];

    public void Clock(Settings s)
    {
        if (!_live)
            return;
        var n = DateTimeOffset.Now;
        link.Send("time", $"time {n.ToUnixTimeMilliseconds()} {(int)n.Offset.TotalMinutes}");
        link.Send("h24", "cfg h24 " + (s.Is("h24") ? 1 : 0));
        link.Send("date", "cfg date " + (s.Is("date") ? 1 : 0));
        link.Send("off", "cfg offdark " + (s.Is("off") ? 1 : 0));
        link.Send("night", "cfg night " + (s.Is("night") ? 1 : 0));
        link.Send("base", "cfg base " + (int)(8 + s.Bright * 2.47));
        link.Send("place", FormattableString.Invariant($"place {s.Lat:0.##} {s.Lon:0.##} {s.City}"));
    }

    public void Bright(int v)
    {
        if (_live)
            link.Send("bright", "cfg bright " + v);
    }

    public void SetMascot(int m, int x, int y)
    {
        if (Mascot == (m, x, y))
            return;
        Mascot = (m, x, y);
        SendMascot();
        Drawn?.Invoke();
    }

    void SendMascot()
    {
        if (_live)
            link.Send("mascot", $"mascot {Mascot.mood} {Mascot.x} {Mascot.y} {(Mascot.mood < 0 ? 1000 : ClaudeWatch.Loop[Mascot.mood])}");
    }

    public void SetProg(long pos, long dur, bool play)
    {
        Prog = (pos, dur, play, DateTime.UtcNow);
        SendProg();
    }

    void SendProg()
    {
        if (_live)
            link.Send(
                "prog",
                $"prog 745 167 274 4 {Prog.pos + (Prog.play ? (long)(DateTime.UtcNow - Prog.at).TotalMilliseconds : 0)} {Math.Max(0, Prog.dur)} {(Prog.play ? 1 : 0)}");
    }

    public bool ListOpen { get; private set; }

    public void OpenList(int pages)
    {
        ListOpen = true;
        if (!_live)
            return;
        link.Send("lshow", "show B 1");
        link.Send("lpages", $"pages B {pages} 0");
    }

    public void ListPage(int i, BitmapSource b, IEnumerable<string> areas)
    {
        if (!_live)
            return;
        link.Send("lp" + i, $"page B {i} 1080 416", Draw.Qoi(Draw.Pixels(b)));
        link.Send("ln" + i, "noarea " + (100 + i));
        int n = 0;
        foreach (var a in areas)
            link.Send($"la{i}:{n++}", a);
    }

    public void CloseList()
    {
        if (!ListOpen)
            return;
        ListOpen = false;
        if (_live)
        {
            link.Send("lshow", "show B 0");
            for (int i = 0; i < 24; i++)
                link.Send("ln" + i, "noarea " + (100 + i));
            link.Send("lh", "del listhead");
            link.Send("lha", "noarea 200");
        }
    }

    public void Raw(string key, string line, byte[]? d = null)
    {
        if (_live)
            link.Send(key, line, d);
    }
}
