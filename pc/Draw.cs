using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace Panel;

public static class Draw
{
    public static BitmapSource Asset(string n)
    {
        var b = new BitmapImage();
        b.BeginInit();
        b.UriSource = new Uri("pack://application:,,,/Assets/" + n);
        b.CacheOption = BitmapCacheOption.OnLoad;
        b.EndInit();
        b.Freeze();
        return b;
    }

    public static readonly BitmapSource Bg = Asset("bg.png"), Bg0 = Asset("bg0.png"), KeyPlate = Asset("key.png"),
                                        Clawd = Asset("clawd.png");
    public static readonly FontFamily Font = new(new Uri("pack://application:,,,/"), "./Assets/#Albert Sans, Segoe UI");

    public static SolidColorBrush B(string c)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c));
        b.Freeze();
        return b;
    }

    public static readonly Brush T1 = B("#e8e9ec"), T2 = B("#a2a5ac"), Ico = B("#c3c6cc"), Red = B("#e0705f"), Line = B("#383a40"),
                                 Tick = B("#484b51"), Fill = B("#d9dbe0"), Sep = B("#17E2E8F4");
    public static readonly Brush RedTile = Freeze(new LinearGradientBrush((Color)ColorConverter.ConvertFromString("#96392f"),
                                                                          (Color)ColorConverter.ConvertFromString("#7f3029"), 90));

    static Brush Freeze(Brush b)
    {
        b.Freeze();
        return b;
    }

    public const string
        Head =
            "M12 3a9 9 0 0 0-9 9v5.500A3.500 3.500 0 0 0 6.500 21H8a1 1 0 0 0 1-1v-6a1 1 0 0 0-1-1H5v-1a7 7 0 0 1 14 0v1h-3a1 1 0 0 0-1 1v6a1 1 0 0 0 1 1h1.500a3.500 3.500 0 0 0 3.500-3.500V12a9 9 0 0 0-9-9z",
        Mouse =
            "M12 2a6.500 6.500 0 0 0-6.500 6.500v7a6.500 6.500 0 0 0 13 0v-7A6.500 6.500 0 0 0 12 2zM12 4a4.500 4.500 0 0 1 4.500 4.500v7a4.500 4.500 0 0 1-9 0v-7A4.500 4.500 0 0 1 12 4zM11 6.500h2v4h-2z",
        Keys =
            "M4 5h16a3 3 0 0 1 3 3v8a3 3 0 0 1-3 3H4a3 3 0 0 1-3-3V8a3 3 0 0 1 3-3zM4 7a1 1 0 0 0-1 1v8a1 1 0 0 0 1 1h16a1 1 0 0 0 1-1V8a1 1 0 0 0-1-1zM5.500 9h2v2h-2zM9.200 9h2v2h-2zM12.900 9h2v2h-2zM16.600 9h2v2h-2zM7.500 13.200h9v2h-9z",
        Mic =
            "M12 2a4 4 0 0 0-4 4v5a4 4 0 0 0 8 0V6a4 4 0 0 0-4-4zM5 10.5a1 1 0 0 1 2 0V11a5 5 0 0 0 10 0v-.5a1 1 0 0 1 2 0V11a7 7 0 0 1-6 6.900V20h2.500a1 1 0 0 1 0 2h-7a1 1 0 0 1 0-2H11v-2.100A7 7 0 0 1 5 11z",
        Prev =
            "M12 12.900V18a1 1 0 0 1-1.600.800l-8-6a1 1 0 0 1 0-1.600l8-6A1 1 0 0 1 12 6v5.100l8.400-5.900A1 1 0 0 1 22 6v12a1 1 0 0 1-1.600.800z",
        Next =
            "M12 12.900V18a1 1 0 0 0 1.600.800l8-6a1 1 0 0 0 0-1.600l-8-6A1 1 0 0 0 12 6v5.100L3.600 5.200A1 1 0 0 0 2 6v12a1 1 0 0 0 1.600.800z",
        Pause =
            "M6 4.500h4a.5.5 0 0 1 .5.5v14a.5.5 0 0 1-.5.5H6a.5.5 0 0 1-.5-.5V5a.5.5 0 0 1 .5-.5zM14 4.500h4a.5.5 0 0 1 .5.5v14a.5.5 0 0 1-.5.5h-4a.5.5 0 0 1-.5-.5V5a.5.5 0 0 1 .5-.5z",
        Play = "M7 4.200v15.600a1 1 0 0 0 1.500.900l13-7.800a1 1 0 0 0 0-1.800l-13-7.800A1 1 0 0 0 7 4.200z",
        Bolt = "M13 2L5 13.500h5.500L9.500 22 19 9.800h-6.200z",
        Note = "M20 3v12.500a3.500 3.500 0 1 1-2-3.200V7.500l-8 1.800v8.200a3.500 3.500 0 1 1-2-3.200V5.700z",
        Back = "M15.500 4.200L17 5.700 10.700 12l6.300 6.300-1.500 1.500L7.700 12z",
        Shuffle =
            "M17 3l5 4-5 4V8h-2.200l-2.900 3.900 2.900 4.100H17v-3l5 4-5 4v-3h-3.300l-3-4.300L7.500 18H2v-2h4.500l3-3.900L6.500 8H2V6h5.500l3.200 4.500L13.800 6H17z";
    static readonly Dictionary<string, Geometry> Geo = [];

    public static Geometry G(string d)
    {
        lock (Geo)
        {
            if (!Geo.TryGetValue(d, out var g))
            {
                var p = PathGeometry.CreateFromGeometry(Geometry.Parse(d));
                p.FillRule = FillRule.EvenOdd;
                p.Freeze();
                Geo[d] = g = p;
            }
            return g;
        }
    }

    public static void Icon(DrawingContext c, string d, double x, double y, double s, Brush b)
    {
        c.PushTransform(new MatrixTransform(s / 24, 0, 0, s / 24, x, y));
        c.DrawGeometry(b, null, G(d));
        c.Pop();
    }

    public static FormattedText F(string t, double size, int w, Brush b, double max = 0, int lines = 1, double lh = 0)
    {
        var f =
            new FormattedText(t, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                              new Typeface(Font, FontStyles.Normal, FontWeight.FromOpenTypeWeight(w), FontStretches.Normal), size, b, 1.0);
        if (max > 0)
        {
            f.MaxTextWidth = max;
            f.MaxLineCount = lines;
            f.Trimming = TextTrimming.CharacterEllipsis;
        }
        if (lh > 0)
            f.LineHeight = lh;
        return f;
    }

    public static double Text(DrawingContext c, string t, double x, double y, double lh, double size, int w, Brush b, double max = 0,
                              int align = 0)
    {
        var f = F(t, size, w, b, max);
        double tw = f.WidthIncludingTrailingWhitespace;
        Put(c, f, new Point(align == 0 ? x : align == 1 ? x - tw / 2 : x - tw, y + (lh - f.Height) / 2), w, b);
        return tw;
    }

    /// <summary>Medium text gets a hair of extra weight; without it light letters on black look thinner than in the design.</summary>
    public static void Put(DrawingContext c, FormattedText f, Point p, int w, Brush b)
    {
        c.DrawText(f, p);
        if (w >= 500)
            c.DrawGeometry(null, new Pen(b, .35), f.BuildGeometry(p));
    }

    public static void Tile(DrawingContext c, double x, double y, double w, double h, Brush b, double r = 16)
    {
        c.DrawRoundedRectangle(b, null, new Rect(x, y, w, h), r, r);
    }

    public static BitmapSource Piece(Int32Rect r, Action<DrawingContext> d, bool bare = false)
    {
        var v = new DrawingVisual();
        TextOptions.SetTextRenderingMode(v, TextRenderingMode.Grayscale);
        TextOptions.SetTextFormattingMode(v, TextFormattingMode.Ideal);
        RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
        using (var c = v.RenderOpen())
        {
            c.PushTransform(new TranslateTransform(-r.X, -r.Y));
            c.DrawImage(bare ? Bg0 : Bg, new Rect(0, 0, 1600, 600));
            d(c);
            c.Pop();
        }
        var b = new RenderTargetBitmap(r.Width, r.Height, 96, 96, PixelFormats.Pbgra32);
        b.Render(v);
        b.Freeze();
        return b;
    }

    public static BitmapSource? Decode(byte[]? d, int size)
    {
        if (d == null || d.Length == 0)
            return null;
        try
        {
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.DecodePixelHeight = size;
            b.StreamSource = new System.IO.MemoryStream(d);
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch
        {
            return null;
        }
    }

    public static void Cover(DrawingContext c, BitmapSource? img, double x, double y, double s, double r)
    {
        var q = new Rect(x, y, s, s);
        c.PushClip(new RectangleGeometry(q, r, r));
        if (img == null)
        {
            c.DrawRectangle(B("#1d1f22"), null, q);
            Icon(c, Note, x + s * .29, y + s * .28, s * .42, B("#5a5d64"));
        }
        else
        {
            double k = Math.Max(s / img.PixelWidth, s / img.PixelHeight), w = img.PixelWidth * k, h = img.PixelHeight * k;
            c.DrawImage(img, new Rect(x + (s - w) / 2, y + (s - h) / 2, w, h));
        }
        c.Pop();
    }

    public static byte[] Pixels(BitmapSource b)
    {
        var p = new byte[b.PixelWidth * b.PixelHeight * 4];
        b.CopyPixels(p, b.PixelWidth * 4, 0);
        return p;
    }

    /// <summary>QOI pixels (without its header), the only picture format the screen reads.</summary>
    public static byte[] Qoi(byte[] px)
    {
        var o = new byte[px.Length / 4 * 5 + 16];
        int n = 0, run = 0, len = px.Length;
        var ix = new uint[64];
        uint prev = 0xFF000000;
        Array.Clear(ix);
        for (int i = 0; i < len; i += 4)
        {
            byte b = px[i], g = px[i + 1], r = px[i + 2];
            uint v = 0xFF000000u | (uint)r << 16 | (uint)g << 8 | b;
            if (v == prev)
            {
                if (++run == 62 || i + 4 == len)
                {
                    o[n++] = (byte)(0xC0 | run - 1);
                    run = 0;
                }
                continue;
            }
            if (run > 0)
            {
                o[n++] = (byte)(0xC0 | run - 1);
                run = 0;
            }
            int k = (r * 3 + g * 5 + b * 7 + 255 * 11) % 64;
            if (ix[k] == v)
                o[n++] = (byte)k;
            else
            {
                ix[k] = v;
                int dr = (sbyte)(r - (byte)(prev >> 16)), dg = (sbyte)(g - (byte)(prev >> 8)), db = (sbyte)(b - (byte)prev), rg = dr - dg,
                    bg = db - dg;
                if (dr is >= -2 and < 2 && dg is >= -2 and < 2 && db is >= -2 and < 2)
                    o[n++] = (byte)(0x40 | dr + 2 << 4 | dg + 2 << 2 | db + 2);
                else if (dg is >= -32 and < 32 && rg is >= -8 and < 8 && bg is >= -8 and < 8)
                {
                    o[n++] = (byte)(0x80 | dg + 32);
                    o[n++] = (byte)(rg + 8 << 4 | bg + 8);
                }
                else
                {
                    o[n++] = 0xFE;
                    o[n++] = r;
                    o[n++] = g;
                    o[n++] = b;
                }
            }
            prev = v;
        }
        return o[..n];
    }

    public static uint Hash(byte[] d)
    {
        uint h = 2166136261;
        foreach (var b in d)
            h = (h ^ b) * 16777619;
        return h;
    }
}
