using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
namespace Panel;

public sealed class Core
{
    public readonly Settings S = Settings.Load();
    public readonly Link Link = new();
    public readonly Scene Scene;
    public readonly Media Media = new();
    public readonly ClaudeWatch Claude = new();
    public readonly Batteries Bat = new();
    public readonly Spotify Spotify;
    public readonly Updater Up;
    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly DispatcherTimer _fast = new() { Interval = TimeSpan.FromMilliseconds(300) },
                             _slow = new() { Interval = TimeSpan.FromSeconds(20) };
    public bool MicMuted, HeadMuted;
    public int? MoodPreview;
    public event Action? Changed;
    public bool Quitting;
    string? _mic, _head;
    int _tick;
    List<Audio.Dev> _outs = [], _ins = [];
    int _devs;
    List<Spotify.Item>? _queue;
    readonly Dictionary<string, BitmapSource?> _pics = [];
    string _playing = "";
    DateTime _touched = DateTime.UtcNow;
    bool _slept;
    int _lastBright = -1;
    bool _warned;
    static readonly Int32Rect[] BatR = [new(24, 299, 141, 141), new(181, 299, 142, 141), new(339, 299, 141, 141)];

    public Core()
    {
        Scene = new Scene(Link);
        Up = new Updater(this);
        Spotify = new Spotify(S);
        Link.Address = () => S.Address;
        Link.Found = a => _ui.BeginInvoke(() =>
                                          {
                                              S.Address = a;
                                              S.Save();
                                          });
        Link.Line += l => _ui.BeginInvoke(() => Heard(l));
        Link.Changed += up => _ui.BeginInvoke(() =>
                                              {
                                                  if (up)
                                                  {
                                                      Scene.Live(S);
                                                      _lastBright = -1;
                                                      Light();
                                                      _ = Up.Check(true);
                                                  }
                                                  else
                                                  {
                                                      Scene.Off();
                                                      _list = null;
                                                      Scene.CloseList();
                                                  }
                                                  Changed?.Invoke();
                                              });
        Media.Changed += () => _ui.BeginInvoke(Music);
        Claude.Changed += () => _ui.BeginInvoke(ClaudeStrip);
        Bat.Changed += () => _ui.BeginInvoke(Batt);
        Bat.Headphones = () => S.Get("dH");
        _fast.Tick += (_, _) => Fast();
        _slow.Tick += (_, _) =>
        {
            ClaudeStrip();
            Light();
            if (++_tick % 30 == 0)
                Scene.Clock(S);
        };
    }

    public void Start()
    {
        Batt();
        Music();
        ClaudeStrip();
        Mutes();
        Scene.SetPages(S);
        _ = Task.Run(Apps.Load).ContinueWith(
            _ => _ui.BeginInvoke(() =>
                                 {
                                     if (S.Pages.Count == 0)
                                     {
                                         First();
                                         S.Save();
                                     }
                                     _ = Task.Run(() =>
                                                  {
                                                      foreach (var k in S.Pages.SelectMany(p => p.Keys))
                                                          if (k?.App != null)
                                                              Apps.Icon(k.App);
                                                  })
                                             .ContinueWith(
                                                 _ => _ui.BeginInvoke(() =>
                                                                      {
                                                                          Scene.ForgetIcons();
                                                                          Scene.SetPages(S);
                                                                          Changed?.Invoke();
                                                                          Link.Start();
                                                                      }));
                                 }));
        _ = Media.Start();
        Claude.Start();
        Bat.Start();
        _fast.Start();
        _slow.Start();
        Microsoft.Win32.SystemEvents.PowerModeChanged += (_, e) =>
        {
            Log.Write("power: " + e.Mode);
            if (e.Mode == Microsoft.Win32.PowerModes.Suspend)
                Link.Bye();
            else if (e.Mode == Microsoft.Win32.PowerModes.Resume)
            {
                Link.Drop();
                _ui.BeginInvoke(() => Bat.Again());
            }
        };
        Microsoft.Win32.SystemEvents.SessionSwitch += (_, e) =>
        {
            if (e.Reason is not(Microsoft.Win32.SessionSwitchReason.SessionLock or Microsoft.Win32.SessionSwitchReason.SessionUnlock))
                return;
            bool on = e.Reason == Microsoft.Win32.SessionSwitchReason.SessionLock;
            Log.Write(on ? "windows locked" : "windows unlocked");
            _ui.BeginInvoke(() =>
                            {
                                Scene.Lock(on);
                                Light();
                            });
        };
        Microsoft.Win32.SystemEvents.TimeChanged += (_, _) => _ui.BeginInvoke(() => Scene.Clock(S));
    }

    void First()
    {
        Key ? K(string n)
        {
            if (n.StartsWith('*'))
                return new Key { Shortcut = n[1..], Name = Shortcuts.Built.First(x => x.Id == n[1..]).Name };
            var a = n.Split('|')
                        .Select(x => Apps.All.FirstOrDefault(y => y.Name.Equals(x, StringComparison.OrdinalIgnoreCase)) ??
                                     Apps.All.FirstOrDefault(y => y.Name.StartsWith(x, StringComparison.OrdinalIgnoreCase)))
                        .FirstOrDefault(x => x != null);
            return a == null ? null : new Key { App = a.Id, Name = a.Name };
        }
        Page P(string n, params string[] k)
        {
            var l = k.Select(K).ToArray();
            Array.Resize(ref l, 12);
            return new Page { Name = n, Keys = l };
        }
        S.Pages = [
            P("Główna", "Claude", "Discord", "Steam", "Google Chrome", "Visual Studio Code", "Cursor", "Rider|JetBrains Rider", "Figma",
              "Terminal|Windows Terminal", "Eksplorator plików|File Explorer", "OBS Studio", "FiveM"),
            P("Gry i rozmowy", "Steam", "Epic Games Launcher", "Riot Client", "Minecraft Launcher", "FiveM", "Discord", "WhatsApp",
              "Telegram", "ChatGPT", "Elgato Wave Link", "OBS Studio"),
            P("Narzędzia", "Zed", "GitHub Desktop", "Docker Desktop", "Postman", "HeidiSQL", "DBeaver", "Termius", "WinSCP", "*lock",
              "*snip", "*desk", "*clip")
        ];
    }

    public void Save()
    {
        S.Save();
        Refresh();
    }

    public void Refresh()
    {
        Scene.SetPages(S);
        Batt();
        Music();
        ClaudeStrip();
        Mutes();
        Scene.Clock(S);
        Light();
        Changed?.Invoke();
    }

    public readonly Rect[] BatAt = new Rect[3];

    void Batt()
    {
        string[] ic = [Draw.Head, Draw.Mouse, Draw.Keys], h = ["H", "M", "K"];
        var on = Enumerable.Range(0, 3).Where(i => Bat.Now[i] != null || !S.Is("hide" + h[i])).ToList();
        Array.Clear(BatAt);
        for (int k = 0; k < on.Count; k++)
            BatAt[on[k]] = on.Count == 3   ? new Rect(BatR[k].X, 299, BatR[k].Width, 141)
                           : on.Count == 2 ? new Rect(24 + 236 * k, 299, 220, 141)
                                           : new Rect(24, 299, 456, 141);
        Scene.Put("bat", 0, new(24, 299, 456, 141),
                  c =>
                  {
                      foreach (var i in on)
                      {
                          var r = BatAt[i];
                          void Cut(double sx, double sw, double x, double w)
                          {
                              c.PushClip(new RectangleGeometry(new Rect(x, 299, w, 141)));
                              double z = w / sw;
                              c.DrawImage(Draw.Bg, new Rect(x - sx * z, 0, 1600 * z, 600));
                              c.Pop();
                          }
                          if (on.Count == 3)
                              Cut(r.X, r.Width, r.X, r.Width);
                          else
                          {
                              c.PushGuidelineSet(new GuidelineSet([r.X, r.X + 24, r.Right - 24, r.Right], null));
                              Cut(205, 24, r.X + 23, r.Width - 46);
                              Cut(181, 24, r.X, 24);
                              Cut(299, 24, r.Right - 24, 24);
                              c.Pop();
                          }
                          var b = Bat.Now[i];
                          double m = r.X + r.Width / 2;
                          bool one = on.Count == 1;
                          var t = b == null ? "–" : b.Percent + "%";
                          bool low = b is { Charging : false } && b.Percent <= S.Percent("low"),
                               ch = b is { Charging : true } && S.Is("ch" + h[i]);
                          var ib = b == null ? Draw.Tick : Draw.Ico;
                          var tb = low ? Draw.Red : b == null ? Draw.T2 : Draw.T1;
                          if (one)
                          {
                              double w = Draw.F(t, 46, 300, tb).WidthIncludingTrailingWhitespace, x = m - (62 + 18 + w + (ch ? 34 : 0)) / 2;
                              Draw.Icon(c, ic[i], x, 338.5, 62, ib);
                              if (ch)
                                  Draw.Icon(c, Draw.Bolt, x + 76, 355, 30, Draw.Ico);
                              Draw.Text(c, t, x + 80 + (ch ? 34 : 0), 343, 54, 46, 300, tb);
                              continue;
                          }
                          Draw.Icon(c, ic[i], m - 31, 317.5, 62, ib);
                          double q = Draw.Text(c, t, m + (ch ? 9 : 0), 385.5, 36, 32, 400, tb, 0, 1);
                          if (ch)
                              Draw.Icon(c, Draw.Bolt, m + 9 - q / 2 - 25, 392.5, 24, Draw.Ico);
                      }
                  },
                  true);
        Changed?.Invoke();
    }

    void Music()
    {
        var m = Media.Current;
        bool idle = m is not { Playing : true } && S.Get("idle") == "Pusto";
        if (idle)
            m = null;
        var key = m == null ? "" : m.Title + "\n" + m.Artist;
        Scene.Put("cover", 1, new(521, 49, 200, 200), c => Draw.Cover(c, Cover(m, key), 521, 49, 200, 8));
        Scene.Put("title", 1, new(745, 40, 282, 118),
                  c =>
                  {
                      var f = Draw.F(m?.Title ?? "Nic nie gra", 31, 500, m == null ? Draw.T2 : Draw.T1, 276, 2, 34);
                      Draw.Put(c, f, new(745, 49 - 1.5), 500, m == null ? Draw.T2 : Draw.T1);
                      Draw.Text(c, m?.Artist ?? "", 745, 49 + Math.Max(34, f.Height) + 2, 30, 25, 400, Draw.T2, 276);
                  });
        bool play = m is { Playing : true };
        Scene.Put("ctl", 1, new(725, 185, 314, 64),
                  c =>
                  {
                      Draw.Icon(c, Draw.Prev, 748, 196, 42, Draw.T1);
                      if (play)
                          Draw.Icon(c, Draw.Pause, 858, 193, 48, Draw.T1);
                      else
                          Draw.Icon(c, Draw.Play, 860, 195, 44, Draw.T1);
                      Draw.Icon(c, Draw.Next, 974, 196, 42, Draw.T1);
                  });
        if (m == null)
            Scene.SetProg(0, 1, false);
        else if (_playing != key + m.Playing + m.At.Ticks)
        {
            Scene.SetProg(m.Now, m.Dur, m.Playing);
            _playing = key + m.Playing + m.At.Ticks;
        }
        if (key != _qkey)
        {
            _qkey = key;
            _ = LoadQueue();
        }
        Rows();
    }

    string _qkey = "?", _ckey = "";
    BitmapSource? _cimg;

    BitmapSource? Cover(Media.State? m, string key)
    {
        if (m == null)
            return null;
        if (_ckey != key || _cimg == null)
        {
            _ckey = key;
            _cimg = Draw.Decode(m.Cover, 200);
        }
        return _cimg;
    }

    async Task LoadQueue()
    {
        if (!Spotify.Linked || !S.Is("queue"))
        {
            _queue = null;
            return;
        }
        await Task.Delay(700);
        var k = _qkey;
        var q = await Spotify.Queue();
        if (k != _qkey)
            return;
        if (q != null)
            foreach (var i in q)
                await Pic(i.Cover);
        _queue = q;
        Rows();
    }

    async Task<BitmapSource?> Pic(string? u)
    {
        if (u == null)
            return null;
        if (_pics.TryGetValue(u, out var b))
            return b;
        if (_pics.Count > 300)
            _pics.Clear();
        return _pics[u] = Draw.Decode(await Spotify.Picture(u), 112);
    }

    void Rows()
    {
        for (int i = 0; i < 2; i++)
        {
            int y = 265 + 76 * i, n = i;
            if (!S.Is("queue"))
            {
                Scene.Drop("q" + i);
                continue;
            }
            var t = _queue?.ElementAtOrDefault(i);
            Scene.Put("q" + i, 1, new(521, y, 500, 76),
                      c =>
                      {
                          if (t != null || n == 0)
                              c.DrawRectangle(Draw.Sep, null, new Rect(521, y, 498, 1));
                          if (t == null)
                          {
                              if (n == 0 && !Spotify.Linked)
                                  Draw.Text(c, "Kolejka po połączeniu konta w programie", 521, y + 20, 36, 22, 400, Draw.T2, 498);
                              return;
                          }
                          Draw.Cover(c, t.Cover != null && _pics.TryGetValue(t.Cover, out var p) ? p : null, 521, y + 11, 56, 6);
                          double w = Draw.Text(c, $"{t.Ms / 60000}:{t.Ms / 1000 % 60:00}", 1019, y + 21, 36, 24, 400, Draw.T2, 0, 2);
                          Draw.Text(c, t.Title, 595, y + 11, 30, 26, 500, Draw.T1, 1019 - 595 - w - 18);
                          Draw.Text(c, t.Sub, 595, y + 41, 26, 22, 400, Draw.T2, 1019 - 595 - w - 18);
                      });
        }
    }

    void ClaudeStrip()
    {
        var a = Claude.Current;
        int mood = MoodPreview ?? a.Mood, lim = mood == 7 ? 100 : Math.Clamp(a.Five, 0, 100);
        double W = 1040, x = W * lim / 100, mx = Math.Clamp(x - 54, 0, W - 108);
        bool red = lim >= S.Percent("warn");
        Scene.Put("claude", 1, new(40, 458, 1250, 116),
                  c =>
                  {
                      Draw.Text(c, ClaudeWatch.Texts[mood], lim < 32 ? 52 + W : 52, 475, 34, 28, 500, Draw.T1, 0, lim < 32 ? 2 : 0);
                      c.DrawRectangle(Draw.Line, null, new Rect(52, 535, W, 2));
                      c.DrawRectangle(red ? Draw.Red : Draw.Fill, null, new Rect(52, 534, x, 4));
                      for (int i = 0; i < 6; i++)
                          c.DrawRectangle(Draw.Tick, null, new Rect(51 + 208 * i, 529, 2, 14));
                      if (lim > 88)
                          Draw.Text(c, lim + "%", 52 + mx - 14, 483, 40, 34, 500, red ? Draw.Red : Draw.T1, 0, 2);
                      else
                          Draw.Text(c, lim + "%", 52 + mx + 122, 483, 40, 34, 500, red ? Draw.Red : Draw.T1);
                      Draw.Text(c, "limit 5 godzin", 52, 545, 26, 22, 400, Draw.T2);
                      var l = a.Reset is
                      {
                      }
                      r ? r - DateTime.UtcNow : TimeSpan.Zero;
                      if (l > TimeSpan.Zero)
                      {
                          int m = (int)Math.Ceiling(l.TotalMinutes);
                          Draw.Text(c, "reset za " + (m >= 60 ? m / 60 + " h " : "") + (m % 60 == 0 && m > 0 ? "" : m % 60 + " min"),
                                    52 + W, 545, 26, 22, 400, Draw.T2, 0, 2);
                      }
                      if (S.Is("l7") && a.HasLimits)
                      {
                          Draw.Text(c, a.Seven + "%", 1149, 480, 46, 42, 300, a.Seven >= S.Percent("warn") ? Draw.Red : Draw.T1);
                          Draw.Text(c, "limit 7 dni", 1149, 526, 28, 22, 400, Draw.T2);
                      }
                  });
        Scene.SetMascot(mood, (int)Math.Round(52 + mx), 444);
        if (a.Mood == 4 && !_warned && S.Is("wait"))
            Audio.Beep(true);
        _warned = a.Mood == 4;
    }

    void Mutes()
    {
        One("mic", 1320, Draw.Mic, MicMuted);
        One("head", 1456, Draw.Head, HeadMuted);
    }

    void One(string id, int x, string g,
             bool off) => Scene.Put(id, 0, new(x, 456, 120, 120),
                                    c =>
                                    {
                                        if (off)
                                            Draw.Tile(c, x, 456, 120, 120, Draw.RedTile);
                                        Draw.Icon(c, g, x + 35, 491, 50, Draw.T1);
                                        if (!off)
                                            return;
                                        c.PushTransform(new MatrixTransform(50 / 24.0, 0, 0, 50 / 24.0, x + 35, 491));
                                        c.DrawLine(new Pen(Draw.B("#8b352c"), 5), new(4, 3.5), new(20.5, 20));
                                        c.DrawLine(new Pen(Draw.B("#f0e6e4"), 2.2) { StartLineCap = PenLineCap.Round,
                                                                                     EndLineCap = PenLineCap.Round },
                                                   new(4, 3.5), new(20.5, 20));
                                        c.Pop();
                                    });

    public List<Audio.Dev> Mics => _ins;
    public List<Audio.Dev> Heads => [.._outs.Where(Audio.IsHeadphones)];
    int _f;

    void Fast()
    {
        if (_f++ % 20 == 0)
        {
            _ins = Audio.List(true);
            _outs = Audio.List(false);
        }
        var w = S.Get("dMic");
        var hx = _ins.FirstOrDefault(d => !d.Name.Contains("Virtual") && !d.Name.Contains("Hands-Free"));
        _mic = w == "Domyślny w Windows" ? Audio.Default(true)
                                         : (_ins.FirstOrDefault(d => Audio.Short(d.Name) == w) ?? hx)?.Id ?? Audio.Default(true);
        var hs = Heads;
        var hw = S.Get("dHd");
        var ex = hs.FirstOrDefault(d => Audio.Short(d.Name) == hw);
        if (ex != null)
            _head = ex.Id;
        else if (_f % 4 == 0 || _head == null || _outs.All(d => d.Id != _head))
        {
            var p = hs.Select(d => (d, v: Audio.Peak(d.Id)))
                        .Where(t => t.v > .0005f)
                        .OrderByDescending(t => t.v)
                        .Select(t => t.d)
                        .FirstOrDefault();
            if (p != null)
            {
                _head = p.Id;
                if (Bat.PlayingOn != p.Name)
                {
                    Bat.PlayingOn = p.Name;
                    Bat.Again();
                }
            }
            else if (_head == null || _outs.All(d => d.Id != _head))
                _head = hs.FirstOrDefault()?.Id ?? Audio.Default(false);
        }
        bool m = Audio.Muted(_mic) ?? false, h = Audio.Muted(_head) ?? false;
        if (m != MicMuted || h != HeadMuted)
        {
            MicMuted = m;
            HeadMuted = h;
            Mutes();
            Changed?.Invoke();
        }
        if (_f % 10 == 0)
            Light();
        int n = _ins.Count * 100 + _outs.Count;
        if (n != _devs)
        {
            _devs = n;
            Changed?.Invoke();
        }
    }

    public void MuteMic(bool on)
    {
        if (Audio.Mute(_mic, on))
        {
            MicMuted = on;
            if (S.Is("beepM"))
                Audio.Beep(!on);
            Mutes();
            Changed?.Invoke();
        }
    }

    public void MuteHead(bool on)
    {
        if (Audio.Mute(_head, on))
        {
            HeadMuted = on;
            if (S.Is("beepH") && !on)
                Audio.Beep(true);
            Mutes();
            Changed?.Invoke();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct LII
    {
        public int Size;
        public uint Time;
    }

    [DllImport("user32.dll")]
    static extern bool GetLastInputInfo(ref LII i);

    public void Light()
    {
        var i = new LII { Size = 8 };
        GetLastInputInfo(ref i);
        double idle = Math.Min((uint)Environment.TickCount - i.Time, (DateTime.UtcNow - _touched).TotalMilliseconds) / 60000;
        int h = DateTime.Now.Hour;
        double b = S.Bright / 100.0;
        if (S.Is("night") && h is >= 22 or < 7)
            b *= .45;
        var w = S.Get("idleS");
        if (idle >= 10 && w == "Przyciemnij")
            b *= .35;
        int v = (int)Math.Round(8 + b * 247);
        _slept = idle >= 10 && w == "Zgaś";
        if (_slept)
            v = 0;
        if (v != _lastBright)
        {
            _lastBright = v;
            Scene.Bright(v);
            Scene.Clock(S);
        }
    }

    void Heard(string l)
    {
        var p = l.Split(' ');
        switch (p[0])
        {
        case "hello":
            Scene.Hello();
            break;
        case "sum" when p.Length == 3 && uint.TryParse(p[2], out var u):
            Scene.Has(p[1], u);
            break;
        case "touch":
        case "wake":
            _touched = DateTime.UtcNow;
            if (_slept)
                Light();
            break;
        case "page" when p.Length == 3 && int.TryParse(p[2], out int n):
            if (p[1] == "A")
            {
                Scene.Go(n, false);
                if (Dry)
                    Log.Write("page " + n);
                Changed?.Invoke();
            }
            else
                ListMoved(n);
            break;
        case "dn" when p.Length > 1 && p[1] == "mic" && S.Get("mMic") == "Trzymaj, by mówić":
            MuteMic(false);
            break;
        case "up" when p.Length > 1 && p[1] == "mic" && S.Get("mMic") == "Trzymaj, by mówić":
            MuteMic(true);
            break;
        case "tap" when p.Length > 1:
            Tap(p[1], p.Length > 2 && int.TryParse(p[2], out int f) ? f / 1000.0 : .5);
            break;
        case "hold" when p.Length > 1:
            Hold(p[1]);
            break;
        }
    }

    Key? KeyOf(string id)
    {
        var q = id[1..].Split('.');
        return q.Length == 2 && int.TryParse(q[0], out int a) && int.TryParse(q[1], out int b) && a >= 0 && a < S.Pages.Count &&
                       b is >= 0 and < 12
                   ? S.Pages[a].Keys[b]
                   : null;
    }

    public static readonly bool Dry = Environment.GetEnvironmentVariable("PANEL_TEST") != null;

    async void Tap(string id, double f)
    {
        if (Dry && !(id is "cover" or "lback" || id[0] == 'i'))
        {
            Log.Write($"tap {id} {f} {(id[0] == 'k' ? KeyOf(id)?.Name : "")}");
            return;
        }
        if (Dry)
            Log.Write($"tap {id} (list) {_list?.ElementAtOrDefault(int.TryParse(id[1..], out int q) ? q : -1)?.Title}");
        try
        {
            switch (id)
            {
            case "prev":
                await Media.Prev();
                break;
            case "next":
            case "q0":
                await Media.Next();
                break;
            case "q1":
                await Media.Next();
                await Task.Delay(350);
                await Media.Next();
                break;
            case "play":
                if (Media.Has)
                    await Media.Toggle();
                else
                    OpenSpotify();
                break;
            case "seek":
                await Media.Seek(f);
                break;
            case "cover":
            case "coverb":
                if (Spotify.Linked && S.Get("tMus") != "Okno Spotify")
                    await OpenList();
                else
                    OpenSpotify();
                break;
            case "mic":
                if (S.Get("mMic") != "Trzymaj, by mówić")
                    MuteMic(!MicMuted);
                break;
            case "head":
                MuteHead(!HeadMuted);
                break;
            case "claude":
                if (S.Get("tCl") != "Nic nie rób" && Apps.All.FirstOrDefault(a => a.Name == "Claude") is {} c && !Apps.Show(c))
                    Apps.Run(c, false);
                break;
            case "clock":
                if (S.Get("tClock") == "Otwórz kalendarz")
                    Process.Start(new ProcessStartInfo("outlookcal:") { UseShellExecute = true });
                break;
            case "lback":
                await Back();
                break;
            case "lplay":
                if (_from != null)
                {
                    await Spotify.Play(_from.Uri, null);
                    Shut();
                }
                break;
            default:
                if (id[0] == 'k' && KeyOf(id) is {} k)
                    Do(k, false);
                else if (id[0] == 'i' && int.TryParse(id[1..], out int n))
                    await Choose(n);
                break;
            }
        }
        catch (Exception e)
        {
            Log.Write("tap " + id + ": " + e.Message);
        }
    }

    void Hold(string id)
    {
        if (Dry)
        {
            Log.Write("hold " + id);
            return;
        }
        if (id[0] == 'k' && id.Contains('.') && KeyOf(id) is {} k)
            Do(k, true);
        else if (id is "cover" or "coverb")
            OpenSpotify();
    }

    static void OpenSpotify()
    {
        if (Apps.All.FirstOrDefault(a => a.Name == "Spotify") is {} s && !Apps.Show(s))
            Apps.Run(s, false);
    }

    public void Do(Key k, bool hold)
    {
        if (k.Shortcut != null)
        {
            if ((!hold || k.Hold == "Powtórz skrót") && Shortcuts.Find(S, k.Shortcut) is {} q)
                Shortcuts.Press(q);
            return;
        }
        if (Apps.Find(k.App) is not {} a)
            return;
        if (!hold)
        {
            if (k.Tap == "Uruchom jako administrator")
                Apps.Run(a, true);
            else if (k.Tap == "Zawsze nowe okno" || !Apps.Show(a))
                Apps.Run(a, false);
        }
        else if (k.Hold == "Zamknij program")
            Apps.Close(a);
        else if (k.Hold == "Wycisz jego dźwięk")
            Audio.ToggleApp(p => Apps.Owns(a, p));
    }

    List<Spotify.Item>? _list, _lists;
    Spotify.Item? _from;
    int _lp;
    const int Per = 8;

    async Task OpenList()
    {
        _from = null;
        Head("Playlisty", false);
        Scene.OpenList(1);
        _list = [];
        await DrawList(0, "Wczytuję…");
        var l = await Spotify.Playlists();
        if (_list == null)
            return;
        _lists = _list = l ?? [];
        Scene.OpenList(Math.Max(1, (_list.Count + Per - 1) / Per));
        await DrawList(0, l == null ? "Nie udało się pobrać playlist." : "Nie masz jeszcze playlist.");
        await DrawList(1, "");
    }

    async Task Choose(int n)
    {
        if (_list == null || n >= _list.Count)
            return;
        if (_from != null)
        {
            var t = _list[n];
            if (!await Spotify.Play(_from.Uri, t.Uri))
            {
                Log.Write("play failed");
            }
            Shut();
            return;
        }
        _from = _list[n];
        Head(_from.Title, true);
        Scene.OpenList(1);
        _list = [];
        await DrawList(0, "Wczytuję…");
        var l = await Spotify.Tracks(_from.Id);
        if (_list == null)
            return;
        _list = l ?? [];
        Scene.OpenList(Math.Max(1, (_list.Count + Per - 1) / Per));
        await DrawList(0, l == null ? "Spotify pokazuje tylko utwory z Twoich playlist." : "Ta playlista jest pusta.");
        await DrawList(1, "");
    }

    async Task Back()
    {
        if (_from == null || _lists == null)
        {
            Shut();
            return;
        }
        _from = null;
        _list = _lists;
        Head("Playlisty", false);
        Scene.OpenList(Math.Max(1, (_list.Count + Per - 1) / Per));
        await DrawList(0, "");
        await DrawList(1, "");
    }

    void Shut()
    {
        _list = null;
        _from = null;
        Scene.CloseList();
    }

    async void ListMoved(int n)
    {
        _lp = n;
        try
        {
            await DrawList(n, "");
            await DrawList(n + 1, "");
            await DrawList(n - 1, "");
        }
        catch (Exception e)
        {
            Log.Write("list: " + e.Message);
        }
    }

    static readonly Brush Panel1 = Grad(), Edge = Draw.B("#17E2E8F4");

    static Brush Grad()
    {
        var g = new LinearGradientBrush((Color)ColorConverter.ConvertFromString("#131417"),
                                        (Color)ColorConverter.ConvertFromString("#0f1012"), 90);
        g.Freeze();
        return g;
    }

    static void Board(DrawingContext c)
    {
        c.DrawImage(Draw.Bg0, new Rect(0, 0, 1600, 600));
        c.DrawRoundedRectangle(Panel1, new Pen(Edge, 1), new Rect(496.5, 24.5, 1079, 415), 16, 16);
    }

    void Head(string t, bool play)
    {
        var b = Draw.Piece(new(520, 30, 1032, 66), c =>
                                                   {
                                                       Board(c);
                                                       Draw.Icon(c, Draw.Back, 520, 45, 36, Draw.T1);
                                                       Draw.Text(c, t, 572, 44, 38, 28, 500, Draw.T1, 760);
                                                       if (play)
                                                       {
                                                           Draw.Tile(c, 1392, 38, 160, 50, Draw.B("#26282d"), 12);
                                                           Draw.Icon(c, Draw.Play, 1412, 51, 24, Draw.T1);
                                                           Draw.Text(c, "Odtwórz", 1444, 45, 36, 23, 500, Draw.T1);
                                                       }
                                                   });
        Scene.Raw("lh", "img listhead 100 520 30 1032 66", Draw.Qoi(Draw.Pixels(b)));
        Scene.Raw("lha", "noarea 200");
        Scene.Raw("lhb", "area lback 200 500 26 560 72 0");
        if (play)
            Scene.Raw("lhp", "area lplay 200 1384 30 176 66 1");
    }

    async Task DrawList(int p, string empty)
    {
        var l = _list;
        if (l == null || p < 0 || (p > 0 && p * Per >= l.Count))
            return;
        var it = l.Skip(p * Per).Take(Per).ToList();
        bool first = it.Any(i => i.Cover != null && !_pics.ContainsKey(i.Cover));
        if (first)
        {
            Paint();
            await Task.WhenAll(it.Select(i => Pic(i.Cover)));
            if (_list != l)
                return;
        }
        Paint();
        void Paint() => Scene.ListPage(
            p,
            Draw.Piece(new(496, 24, 1080, 416),
                       c =>
                       {
                           Board(c);
                           if (it.Count == 0)
                               Draw.Text(c, empty, 1036, 230, 40, 26, 400, Draw.T2, 0, 1);
                           for (int i = 0; i < it.Count; i++)
                           {
                               double x = i < 4 ? 520 : 1048, y = 102 + 82 * (i % 4);
                               var t = it[i];
                               if (i % 4 > 0)
                                   c.DrawRectangle(Draw.Sep, null, new Rect(x, y - 1, 504, 1));
                               Draw.Cover(c, t.Cover != null && _pics.TryGetValue(t.Cover, out var b) ? b : null, x, y + 11, 58, 6);
                               double w = t.Ms > 0 ? Draw.Text(c, $"{t.Ms / 60000}:{t.Ms / 1000 % 60:00}", x + 504, y + 22, 36, 22, 400,
                                                               Draw.T2, 0, 2) +
                                                         14
                                                   : 0;
                               Draw.Text(c, t.Title, x + 76, y + 11, 32, 26, 500, Draw.T1, 428 - w);
                               Draw.Text(c, t.Sub, x + 76, y + 43, 26, 21, 400, Draw.T2, 428 - w);
                           }
                       }),
            it.Select((_, i) => $"area i{p * Per + i} {100 + p} {(i < 4 ? 512 : 1040)} {102 + 82 * (i % 4)} 520 80 1"));
    }

    public void Quit()
    {
        Quitting = true;
        Link.Bye();
        Link.Dispose();
        S.Save();
    }
}
