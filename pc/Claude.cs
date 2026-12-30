using System.IO;
using System.Text;
using System.Text.Json;
namespace Panel;

/// <summary>What Claude Code is doing, read from files it already keeps on this PC. Only states, limits and tool names are used.</summary>
public sealed class ClaudeWatch
{
    public static readonly string[] Moods =
        ["Pisze kod", "Szuka", "Myśli", "Testuje", "Czeka na Ciebie", "Skończył", "Odpoczywa", "Koniec limitu"];
    public static readonly string[] Texts = [
        "Claude pisze kod", "Claude szuka w plikach", "Claude myśli", "Claude testuje", "Claude czeka na Ciebie", "Claude skończył",
        "Claude odpoczywa", "Limit wyczerpany"
    ];
    public static readonly int[] Loop = [1300, 2800, 2800, 1500, 1500, 1500, 4400, 3600];
    public sealed record State(int Mood, int Five, int Seven, DateTime? Reset, bool HasLimits);
    public State Current { get; private set; } = new(6, 0, 0, null, false);
    public event Action? Changed;
    static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
    int _shown = 6;
    DateTime _since = DateTime.MinValue;
    readonly Dictionary<string, string> _files = [];

    public void Start() => _ = Task.Run(async () =>
                                        {
                                            while (true)
                                            {
                                                try
                                                {
                                                    Look();
                                                }
                                                catch (Exception e)
                                                {
                                                    Log.Write("claude: " + e.Message);
                                                }
                                                await Task.Delay(1000);
                                            }
                                        });

    static string? Read(string f)
    {
        try
        {
            using var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var r = new StreamReader(s);
            return r.ReadToEnd();
        }
        catch
        {
            return null;
        }
    }

    void Look()
    {
        int five = 0, seven = 0;
        DateTime? reset = null;
        bool has = false;
        var store = Path.Combine(Root, "plugins", "store");
        if (Directory.Exists(store) &&
            Directory.GetFiles(store, "token-usage-band*.json").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault() is {} f &&
            Read(f) is {} js)
            try
            {
                using var d = JsonDocument.Parse(js);
                foreach (var l in d.RootElement.GetProperty("limits").GetProperty("limits").EnumerateArray())
                {
                    int p = (int)Math.Round(l.GetProperty("percentUsed").GetDouble());
                    DateTime? at =
                        l.TryGetProperty("resetsAt", out var r) && r.ValueKind == JsonValueKind.String &&
                                DateTime.TryParse(r.GetString(), null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var t)
                            ? t
                            : null;
                    if (at <= DateTime.UtcNow)
                    {
                        p = 0;
                        at = null;
                    }
                    if (l.GetProperty("kind").GetString() == "five_hour")
                    {
                        five = p;
                        reset = at;
                        has = true;
                    }
                    else if (l.GetProperty("kind").GetString() == "seven_day")
                        seven = p;
                }
            }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                return;
            }
        int mood = five >= 100 ? 7 : Mood();
        if (mood != _shown && (DateTime.UtcNow - _since).TotalSeconds < 2.5 && mood is 0 or 1 or 2 or 3)
            mood = _shown;
        if (mood != _shown)
        {
            _shown = mood;
            _since = DateTime.UtcNow;
        }
        var n = new State(mood, five, seven, reset, has);
        if (n != Current)
        {
            Current = n;
            Changed?.Invoke();
        }
    }

    int Mood()
    {
        var dir = Path.Combine(Root, "sessions");
        if (!Directory.Exists(dir))
            return 6;
        int best = 6;
        DateTime when = DateTime.MinValue;
        bool busy = false, waits = false;
        foreach (var f in Directory.GetFiles(dir, "*.json"))
        {
            if (Read(f) is not {} js)
                continue;
            try
            {
                using var d = JsonDocument.Parse(js);
                var r = d.RootElement;
                if (!int.TryParse(Path.GetFileNameWithoutExtension(f), out int pid) || !Alive(pid))
                    continue;
                var st = r.TryGetProperty("status", out var x) ? x.GetString() ?? "" : "";
                var at =
                    DateTimeOffset.FromUnixTimeMilliseconds(r.TryGetProperty("statusUpdatedAt", out var u) ? u.GetInt64() : 0).UtcDateTime;
                if (st is "waiting" or "needs_input" or "permission")
                {
                    waits = true;
                    continue;
                }
                if (st == "busy")
                {
                    int m = Tool(r.GetProperty("sessionId").GetString()!);
                    if (m == 4)
                    {
                        waits = true;
                        continue;
                    }
                    if (!busy || at > when)
                    {
                        best = m;
                        when = at;
                    }
                    busy = true;
                }
                else if (!busy && at > when)
                {
                    when = at;
                    best = (DateTime.UtcNow - at).TotalSeconds < 90 && r.TryGetProperty("promptedAt", out _) ? 5 : 6;
                }
            }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
            {
            }
        }
        return waits ? 4 : best;
    }

    static bool Alive(int pid)
    {
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch
        {
            return false;
        }
    }

    int Tool(string session)
    {
        if (!_files.TryGetValue(session, out var file) || !File.Exists(file))
        {
            var pr = Path.Combine(Root, "projects");
            file = Directory.Exists(pr)
                       ? Directory.GetDirectories(pr).Select(d => Path.Combine(d, session + ".jsonl")).FirstOrDefault(File.Exists)
                       : null;
            if (file == null)
                return 2;
            _files[session] = file;
        }
        string tail;
        try
        {
            using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            int n = (int)Math.Min(s.Length, 400_000);
            s.Seek(-n, SeekOrigin.End);
            var b = new byte[n];
            s.ReadExactly(b);
            tail = Encoding.UTF8.GetString(b);
        }
        catch
        {
            return 2;
        }
        var lines = tail.Split('\n');
        for (int i = lines.Length - 1; i > 0; i--)
        {
            var l = lines[i];
            if (l.Length < 20 || !(l.Contains("\"type\":\"assistant\"") || l.Contains("\"type\":\"user\"")))
                continue;
            try
            {
                using var d = JsonDocument.Parse(l);
                var r = d.RootElement;
                var type = r.GetProperty("type").GetString();
                if (type is not("assistant" or "user"))
                    continue;
                if (r.TryGetProperty("isSidechain", out var sc) && sc.ValueKind == JsonValueKind.True)
                    continue;
                if (type == "user")
                    return 2;
                if (!r.GetProperty("message").TryGetProperty("content", out var c) || c.ValueKind != JsonValueKind.Array)
                    continue;
                foreach (var e in c.EnumerateArray().Reverse())
                    if (e.GetProperty("type").GetString() == "tool_use")
                        return Kind(e.GetProperty("name").GetString() ?? "");
                return 2;
            }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
            {
            }
        }
        return 2;
    }

    static int Kind(string n) => n switch { "Edit" or "Write" or "MultiEdit" or "NotebookEdit" => 0,
                                            "Read" or "Grep" or "Glob" or "LS" or "WebFetch" or "WebSearch" or "ToolSearch" or "Agent" or
                                            "Task" => 1,
                                            "Bash" or "PowerShell" or "Monitor" => 3,
                                            "AskUserQuestion" or "ExitPlanMode" => 4,
                                            _ when n.Contains("Browser") || n.Contains("chrome") || n.Contains("computer") => 3,
                                            _ => 2 };
}
