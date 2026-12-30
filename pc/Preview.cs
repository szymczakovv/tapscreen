using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
namespace Panel;

public sealed class Preview : FrameworkElement
{
    static readonly BitmapSource[] Dig = [..Enumerable.Range(0, 11).Select(i => Draw.Asset("dig" + i + ".png"))];
    static readonly int[] Adv = [737, 300, 729, 718, 793, 749, 726, 658, 770, 726, 210];
    readonly Core _c;
    readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromMilliseconds(80) };
    int _f, _n;

    public Preview(Core c)
    {
        _c = c;
        Width = 1600;
        Height = 600;
        IsHitTestVisible = false;
        ClipToBounds = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        c.Scene.Drawn += InvalidateVisual;
        _t.Tick += (_, _) =>
        {
            int m = c.Scene.Mascot.mood;
            int f = m < 0 ? 0 : (int)(Environment.TickCount64 / (ClaudeWatch.Loop[m] / 16) % 16);
            if (f != _f || ++_n % 6 == 0)
            {
                _f = f;
                InvalidateVisual();
            }
        };
        IsVisibleChanged += (_, _) => _t.IsEnabled = IsVisible;
    }

    protected override void OnRender(DrawingContext d)
    {
        var s = _c.Scene;
        d.DrawImage(Draw.Bg, new Rect(0, 0, 1600, 600));
        Clock(d);
        foreach (var (_, v) in s.Slots.OrderBy(p => p.Value.Z))
            d.DrawImage(v.Img, new Rect(v.X, v.Y, v.Img.PixelWidth, v.Img.PixelHeight));
        if (s.Page < s.Pages.Count)
            d.DrawImage(s.Pages[s.Page], Scene.Grid);
        d.DrawRectangle(Draw.Line, null, new Rect(745, 167, 274, 4));
        var p = s.Prog;
        if (p.dur > 0)
        {
            double x = Math.Clamp((p.pos + (p.play ? (DateTime.UtcNow - p.at).TotalMilliseconds : 0)) / p.dur, 0, 1);
            d.DrawRectangle(Draw.Fill, null, new Rect(745, 167, 274 * x, 4));
        }
        var m = s.Mascot;
        if (m.mood >= 0)
            d.DrawImage(Frame(m.mood, _f), new Rect(m.x, m.y, 108, 103));
        d.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)((100 - _c.S.Bright) * 1.5), 0, 0, 0)), null, new Rect(0, 0, 1600, 600));
    }

    static readonly BitmapSource?[,] Fr = new BitmapSource?[8, 16];

    static BitmapSource Frame(int m, int f)
    {
        if (Fr[m, f] is {} b)
            return b;
        var c = new CroppedBitmap(Draw.Clawd, new Int32Rect(f * 108, m * 103, 108, 103));
        c.Freeze();
        return Fr[m, f] = c;
    }

    void Clock(DrawingContext d)
    {
        var n = DateTime.Now;
        int h = _c.S.Is("h24") ? n.Hour : n.Hour % 12 == 0 ? 12 : n.Hour % 12;
        int x = 44 * 8;
        foreach (var k in (h + ":" + n.Minute.ToString("00")).Select(c => c == ':' ? 10 : c - '0'))
        {
            d.DrawImage(Dig[k], new Rect((x + 4) / 8 - 24, 45, Dig[k].PixelWidth, 158));
            x += Adv[k];
        }
        if (_c.S.Is("date"))
            Draw.Text(d, n.ToString("dddd, d MMMM", CultureInfo.GetCultureInfo("pl-PL")), 52, 209, 38, 30, 400, Draw.T2);
    }
}
