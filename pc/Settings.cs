using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
namespace Panel;

public sealed class Key
{
    public string? App { get; set; }
    public string? Shortcut { get; set; }
    public string Name { get; set; } = "";
    public string Tap { get; set; } = "Uruchom lub pokaż okno";
    public string Hold { get; set; } = "Nic nie rób";
    public Key Copy() => (Key)MemberwiseClone();
}

public sealed class Page
{
    public string Name { get; set; } = "";
    public Key?[] Keys { get; set; } = new Key?[12];
}

public sealed class CustomShortcut
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Combo { get; set; } = "";
}

public sealed class Settings
{
    public string Address { get; set; } = "192.168.1.22";
    public int Bright { get; set; } = 85;
    public List<Page> Pages { get; set; } = [];
    public List<CustomShortcut> Shortcuts { get; set; } = [];
    public Dictionary<string, bool> On { get; set; } = [];
    public Dictionary<string, string> Pick { get; set; } = [];
    public string City { get; set; } = "Warszawa";
    public double Lat { get; set; } = 52.23;
    public double Lon { get; set; } = 21.01;
    public string SpotifyClient { get; set; } = "";
    // encrypted for this Windows user
    public string SpotifyToken { get; set; } = "";

    static readonly Dictionary<string, bool> Def =
        new() { ["h24"] = true,   ["date"] = true,  ["queue"] = true, ["l7"] = true,   ["wait"] = true,
                ["hideH"] = true, ["hideM"] = true, ["hideK"] = true, ["chH"] = true,  ["chM"] = true,
                ["chK"] = true,   ["beepM"] = true, ["night"] = true, ["boot"] = true, ["auto"] = true };
    static readonly Dictionary<string, string> DefPick = new() { ["low"] = "15%", ["warn"] = "90%" };
    public bool Is(string k) => On.TryGetValue(k, out var v) ? v : Def.GetValueOrDefault(k);
    public string Get(string k, string def = "") => Pick.TryGetValue(k, out var v) ? v : DefPick.GetValueOrDefault(k, def);
    public int Percent(string k) => int.TryParse(Get(k).TrimEnd('%'), out var v) ? v : 0;

    public static string Dir { get; } = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "dane")).FullName;
    static string FilePath => Path.Combine(Dir, "ustawienia.json");
    static readonly JsonSerializerOptions J = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static Settings Load()
    {
        foreach (var f in new[] { FilePath, FilePath + ".kopia" })
            try
            {
                if (File.Exists(f) && JsonSerializer.Deserialize<Settings>(File.ReadAllText(f)) is {} s)
                {
                    foreach (var p in s.Pages)
                        if (p.Keys.Length != 12)
                        {
                            var k = p.Keys;
                            Array.Resize(ref k, 12);
                            p.Keys = k;
                        }
                    return s;
                }
            }
            catch (Exception e)
            {
                Log.Write("settings: " + e.Message);
            }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            var t = FilePath + ".nowy";
            File.WriteAllText(t, JsonSerializer.Serialize(this, J));
            if (File.Exists(FilePath))
                File.Replace(t, FilePath, FilePath + ".kopia");
            else
                File.Move(t, FilePath);
        }
        catch (Exception e)
        {
            Log.Write("settings save: " + e.Message);
        }
    }
}

public static class Log
{
    static readonly object L = new();
    static string F => Path.Combine(Settings.Dir, "panel.log");

    public static void Write(string m)
    {
        lock (L)
        try
        {
            if (File.Exists(F) && new FileInfo(F).Length > 500_000)
                File.Move(F, F + ".stary", true);
            File.AppendAllText(F, $"{DateTime.Now:MM-dd HH:mm:ss} {m}\r\n");
        }
        catch
        {
        }
    }
}
