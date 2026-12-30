using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
namespace Panel;

public sealed class Updater(Core core)
{
    public string Text { get; private set; } = "Oprogramowanie ekranu";
    public bool Busy { get; private set; }
    public bool Newer { get; private set; }
    public event Action? Changed;
    static string Pkg => Path.Combine(AppContext.BaseDirectory, "ekran", "ekran.tgz");

    static string? Sums(byte[] d)
    {
        try
        {
            using var t = new TarReader(new GZipStream(new MemoryStream(d), CompressionMode.Decompress));
            while (t.GetNextEntry() is {} e)
                if (e.Name.TrimStart('.', '/') == "sums" && e.DataStream != null)
                    return Norm(new StreamReader(e.DataStream).ReadToEnd());
        }
        catch (Exception e)
        {
            Log.Write("package: " + e.Message);
        }
        return null;
    }

    static string Norm(string s) => string.Join("|", s.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 40));

    void Say(string t, bool busy = false)
    {
        Text = t;
        Busy = busy;
        Changed?.Invoke();
    }

    public async Task Check(bool auto)
    {
        if (Busy)
            return;
        if (!core.Link.Up)
        {
            Say("Ekran nie jest połączony");
            return;
        }
        if (!File.Exists(Pkg))
        {
            Say("Brakuje pliku ekran.tgz");
            return;
        }
        Say("Sprawdzam…", true);
        var mine = Sums(await File.ReadAllBytesAsync(Pkg));
        var there = Norm(await core.Link.InstalledSums());
        Newer = mine != null && mine != there;
        Say(mine == null ? "Uszkodzony plik ekran.tgz" : Newer ? "Jest nowa wersja" : "Masz najnowszą wersję");
        if (auto && Newer && core.S.Is("auto") && core.S.Get("badver") != mine)
            await Install();
    }

    public async Task Install()
    {
        if (Busy)
            return;
        Say("Wgrywam, około 20 s…", true);
        var d = await File.ReadAllBytesAsync(Pkg);
        var (ok, text) = await core.Link.Update(d);
        Newer = !ok;
        if (!ok && !text.Contains("transfer") && Sums(d) is {} m && text.Contains("ERR"))
        {
            core.S.Pick["badver"] = m;
            core.S.Save();
        }
        Say(ok                                      ? "Masz najnowszą wersję"
            : text.Contains("previous one is back") ? "Nowa wersja nie ruszyła, wróciła poprzednia"
                                                    : "Nie udało się wgrać");
    }

    public async Task Back()
    {
        if (Busy)
            return;
        Say("Przywracam…", true);
        var (ok, _) = await core.Link.Back();
        if (ok)
        {
            core.S.On["auto"] = false;
            core.S.Save();
        }
        Newer = ok;
        Say(ok ? "Poprzednia wersja przywrócona" : "Brak poprzedniej wersji");
    }
}
