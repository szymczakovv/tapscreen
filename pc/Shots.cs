using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace Panel;

static class Shots
{
    public static async void Run(Core c, MainWindow w, string dir)
    {
        Directory.CreateDirectory(dir);
        await Task.Delay(9000);
        var page = c.Scene.Page;
        foreach (var s in new[] { "k1", "page", "clock", "bh", "music", "claude", "mic", "head", "scr" })
        {
            w.Select(s);
            await Task.Delay(s == "k1" ? 2500 : 500);
            Save(w, Path.Combine(dir, s + ".png"));
        }
        void Flag(string n, bool v)
        {
            typeof(MainWindow)
                .GetField(n, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(w, v);
            typeof(MainWindow)
                .GetMethod("Update", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(w, [true]);
        }
        w.Select("music");
        Flag("_connect", true);
        await Task.Delay(400);
        Save(w, Path.Combine(dir, "konto.png"));
        w.Select("k11");
        Flag("_rec", true);
        await Task.Delay(400);
        Save(w, Path.Combine(dir, "skrot.png"));
        Flag("_rec", false);
        typeof(MainWindow)
            .GetField("_lib", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(w, "sc");
        w.Select("bh");
        w.Select("k3");
        await Task.Delay(400);
        Save(w, Path.Combine(dir, "skroty.png"));
        var q = new Preview(c);
        c.S.Bright = 100;
        q.Measure(new Size(1600, 600));
        q.Arrange(new Rect(0, 0, 1600, 600));
        q.UpdateLayout();
        var z = new RenderTargetBitmap(1600, 600, 96, 96, PixelFormats.Pbgra32);
        z.Render(q);
        var pe = new PngBitmapEncoder();
        pe.Frames.Add(BitmapFrame.Create(z));
        using (var o = File.Create(Path.Combine(dir, "ekran.png"))) pe.Save(o);
        c.S.Bright = 85;
        Log.Write("shots done");
        Program.Exit();
    }

    public static async void Test(Core c)
    {
        var o = new System.Text.StringBuilder();
        await Task.Delay(8000);
        o.AppendLine("MIC");
        foreach (var d in Audio.List(true))
            o.AppendLine($"  {d.Name} | {Audio.Short(d.Name)} | form {d.Form} muted {Audio.Muted(d.Id)}");
        o.AppendLine("OUT");
        foreach (var d in Audio.List(false))
            o.AppendLine($"  {d.Name} | form {d.Form} heads {Audio.IsHeadphones(d)} muted {Audio.Muted(d.Id)}");
        if (Audio.List(true).LastOrDefault(d => d.Name.Contains("Virtual")) is {} v)
        {
            var was = Audio.Muted(v.Id);
            Audio.Mute(v.Id, was != true);
            var now = Audio.Muted(v.Id);
            Audio.Mute(v.Id, was == true);
            o.AppendLine($"mute test {v.Name}: {was} -> {now} -> {Audio.Muted(v.Id)}");
        }
        for (int i = 0; i < 3; i++)
            o.AppendLine($"battery {i}: {c.Bat.Now[i]}");
        var m = c.Media.Current;
        o.AppendLine($"media has={c.Media.Has} playing={m?.Playing} pos={m?.Now} dur={m?.Dur} cover={m?.Cover?.Length}");
        o.AppendLine("claude " + c.Claude.Current);
        foreach (var k in c.S.Pages.SelectMany(p => p.Keys).Where(k => k?.App != null).DistinctBy(k => k!.App))
        {
            var a = Apps.Find(k!.App);
            o.AppendLine($"  {k.Name}: windows {(a == null ? -1 : Apps.Count(a))} path {a?.Path}");
        }
        if (Apps.All.FirstOrDefault(a => a.Name is "Kalkulator" or "Calculator") is {} calc && Apps.Count(calc) == 0)
        {
            c.Do(new Key { App = calc.Id, Tap = "Uruchom lub pokaż okno" }, false);
            await Task.Delay(5000);
            int n1 = Apps.Count(calc);
            c.Do(new Key { App = calc.Id }, false);
            await Task.Delay(1500);
            int n2 = Apps.Count(calc);
            c.Do(new Key { App = calc.Id, Hold = "Zamknij program" }, true);
            await Task.Delay(2500);
            o.AppendLine($"calculator: opened {n1}, tapped again {n2}, after close {Apps.Count(calc)}");
        }
        if (Apps.All.FirstOrDefault(a => a.Name == "Spotify") is {} sp)
            o.AppendLine(
                $"spotify mute: {Audio.ToggleApp(p => Apps.Owns(sp, p))} {Audio.ToggleApp(p => Apps.Owns(sp, p))} windows {Apps.Count(sp)}");
        Shortcuts.Press(new("t", "", "F24", ""));
        o.AppendLine("keys sent");
        o.AppendLine("apps " + Apps.All.Count);
        File.WriteAllText(Path.Combine(Settings.Dir, "test.txt"), o.ToString());
    }

    static void Save(MainWindow w, string f)
    {
        var e = (FrameworkElement)w.Content;
        var b = new RenderTargetBitmap(1440, 960, 96, 96, PixelFormats.Pbgra32);
        var v = new DrawingVisual();
        using (var d = v.RenderOpen())
        {
            d.DrawRectangle(w.Background, null, new Rect(0, 0, 1440, 960));
            d.DrawRectangle(
                new VisualBrush(e) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, e.ActualWidth, e.ActualHeight) },
                null, new Rect(0, 0, 1440, 960));
        }
        b.Render(v);
        var p = new PngBitmapEncoder();
        p.Frames.Add(BitmapFrame.Create(b));
        using var s = File.Create(f);
        p.Save(s);
    }
}
