using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace Panel;

public sealed class Spotify(Settings s)
{
    public const string Redirect = "http://127.0.0.1:47823/panel";
    const string Scope =
        "playlist-read-private playlist-read-collaborative user-read-playback-state user-read-currently-playing user-modify-playback-state";
    public sealed record Item(string Title, string Sub, string? Cover, string Uri, string Id, int Ms);
    readonly HttpClient _h = new() { Timeout = TimeSpan.FromSeconds(10) };
    string _access = "";
    DateTime _until;
    readonly SemaphoreSlim _one = new(1);
    public bool Linked => Core.Dry || s.SpotifyToken != "" && s.SpotifyClient != "";
    public string Error { get; private set; } = "";
    static string Url64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public async Task<bool> Login(string client, CancellationToken ct)
    {
        Error = "";
        client = client.Trim();
        if (client.Length != 32 || !client.All(char.IsAsciiLetterOrDigit))
        {
            Error = "Client ID ma 32 znaki. Skopiuj go jeszcze raz.";
            return false;
        }
        var ver = Url64(RandomNumberGenerator.GetBytes(48));
        var state = Url64(RandomNumberGenerator.GetBytes(12));
        using var l = new HttpListener();
        l.Prefixes.Add("http://127.0.0.1:47823/");
        try
        {
            l.Start();
        }
        catch (HttpListenerException)
        {
            Error = "Port 47823 jest zajęty przez inny program.";
            return false;
        }
        using var stop = ct.Register(() =>
                                     {
                                         try
                                         {
                                             l.Stop();
                                         }
                                         catch
                                         {
                                         }
                                     });
        Process.Start(new ProcessStartInfo("https://accounts.spotify.com/authorize?response_type=code&client_id=" + client +
                                           "&scope=" + Uri.EscapeDataString(Scope) + "&redirect_uri=" + Uri.EscapeDataString(Redirect) +
                                           "&state=" + state + "&code_challenge_method=S256&code_challenge=" +
                                           Url64(SHA256.HashData(Encoding.ASCII.GetBytes(ver)))) { UseShellExecute = true });
        try
        {
            while (true)
            {
                var c = await l.GetContextAsync();
                var q = c.Request.QueryString;
                bool mine = c.Request.Url?.AbsolutePath == "/panel" && q["state"] == state;
                var code = q["code"];
                var b = Encoding.UTF8.GetBytes(
                    "<!doctype html><meta charset=utf-8><title>Tap Screen</title><body style='background:#0b0c0e;color:#e8e9ec;font:20px Segoe UI;display:grid;place-items:center;height:90vh'>" +
                    (mine && code != null ? "Gotowe. Możesz zamknąć tę kartę." : "Nie udało się połączyć konta."));
                c.Response.ContentType = "text/html; charset=utf-8";
                c.Response.OutputStream.Write(b);
                c.Response.Close();
                if (!mine)
                    continue;
                if (code == null)
                {
                    Error = "Spotify nie dał zgody.";
                    return false;
                }
                return await Token(new() { ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = Redirect,
                                           ["client_id"] = client, ["code_verifier"] = ver },
                                   client);
            }
        }
        catch (Exception e) when (e is HttpListenerException or ObjectDisposedException)
        {
            return false;
        }
    }

    async Task<bool> Token(Dictionary<string, string> f, string client)
    {
        using var r = await _h.PostAsync("https://accounts.spotify.com/api/token", new FormUrlEncodedContent(f));
        if (!r.IsSuccessStatusCode)
        {
            Log.Write("spotify token: " + (int)r.StatusCode);
            Error = "Spotify odrzucił logowanie. Sprawdź Client ID i adres powrotu.";
            if ((int)r.StatusCode == 400 && f["grant_type"] == "refresh_token")
            {
                s.SpotifyToken = "";
                s.Save();
            }
            return false;
        }
        var j = await r.Content.ReadFromJsonAsync<JsonElement>();
        _access = j.GetProperty("access_token").GetString()!;
        _until = DateTime.UtcNow.AddSeconds(j.GetProperty("expires_in").GetInt32() - 60);
        if (j.TryGetProperty("refresh_token", out var t) && t.GetString() is {} rt)
        {
            s.SpotifyToken =
                Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(rt), null, DataProtectionScope.CurrentUser));
            s.SpotifyClient = client;
            s.Save();
        }
        return true;
    }

    public void Logout()
    {
        _access = "";
        s.SpotifyToken = "";
        s.Save();
    }

    async Task<JsonElement?> Call(HttpMethod m, string path, object? body = null)
    {
        if (!Linked)
            return null;
        await _one.WaitAsync();
        try
        {
            if (_until < DateTime.UtcNow || _access == "")
            {
                string rt;
                try
                {
                    rt = Encoding.UTF8.GetString(
                        ProtectedData.Unprotect(Convert.FromBase64String(s.SpotifyToken), null, DataProtectionScope.CurrentUser));
                }
                catch
                {
                    Logout();
                    return null;
                }
                if (!await Token(new() { ["grant_type"] = "refresh_token", ["refresh_token"] = rt, ["client_id"] = s.SpotifyClient },
                                 s.SpotifyClient))
                    return null;
            }
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (TaskCanceledException)
        {
            return null;
        }
        finally
        {
            _one.Release();
        }
        try
        {
            using var q = new HttpRequestMessage(m, path.StartsWith("http") ? path : "https://api.spotify.com/v1/" + path);
            q.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _access);
            if (body != null)
                q.Content = JsonContent.Create(body);
            using var r = await _h.SendAsync(q);
            if (!r.IsSuccessStatusCode)
            {
                Log.Write($"spotify {path.Split('?')[0]}: {(int)r.StatusCode}");
                return null;
            }
            var t = await r.Content.ReadAsStringAsync();
            if (t.Length < 2 || t[0] != '{')
                return default(JsonElement);
            using var d = JsonDocument.Parse(t);
            return d.RootElement.Clone();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            Log.Write("spotify: " + e.Message);
            return null;
        }
    }

    static string? Img(JsonElement e) => e.TryGetProperty("images", out var i) && i.ValueKind == JsonValueKind.Array
                                         && i.GetArrayLength() > 0? i [i.GetArrayLength() > 1? 1:0].GetProperty("url").GetString() : null;

    static Item? Track(JsonElement t)
    {
        if (t.ValueKind != JsonValueKind.Object || !t.TryGetProperty("name", out var n))
            return null;
        var a = t.TryGetProperty("artists", out var l)
                    ? string.Join(", ", l.EnumerateArray().Select(x => x.GetProperty("name").GetString()))
                : t.TryGetProperty("show", out var w) ? w.GetProperty("name").GetString() ?? ""
                                                      : "";
        return new Item(n.GetString() ?? "", a, t.TryGetProperty("album", out var al) ? Img(al) : Img(t),
                        t.GetProperty("uri").GetString() ?? "", t.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "",
                        t.TryGetProperty("duration_ms", out var d) ? d.GetInt32() : 0);
    }

    public async Task<List<Item>?> Queue()
    {
        if (Core.Dry)
            return [..Enumerable.Range(1, 2).Select(i => new Item("Następny utwór " + i, "Wykonawca", null, "", "x", 187000))];
        var j = await Call(HttpMethod.Get, "me/player/queue");
        if (j is not { ValueKind : JsonValueKind.Object } o || !o.TryGetProperty("queue", out var q))
            return null;
        return [..q.EnumerateArray().Take(2).Select(Track).OfType<Item>()];
    }

    public async Task<List<Item>?> Playlists()
    {
        if (Core.Dry)
            return [..Enumerable.Range(1, 19).Select(
                i => new Item(i % 4 == 0 ? "Bardzo długa nazwa playlisty do sprawdzenia skracania " + i : "Playlista " + i,
                              i + " " + Songs(i), null, "", "x", 0))];
        var j = await Call(HttpMethod.Get, "me/playlists?limit=50");
        if (j is not { ValueKind : JsonValueKind.Object } o)
            return null;
        return [..o.GetProperty("items")
                    .EnumerateArray()
                    .Where(p => p.ValueKind == JsonValueKind.Object)
                    .Select(p =>
                            {
                                int n = p.TryGetProperty("items", out var c) || p.TryGetProperty("tracks", out c)
                                            ? c.TryGetProperty("total", out var t) ? t.GetInt32() : 0
                                            : 0;
                                return new Item(p.GetProperty("name").GetString() ?? "", n + " " + Songs(n), Img(p),
                                                p.GetProperty("uri").GetString() ?? "", p.GetProperty("id").GetString() ?? "", 0);
                            })];
    }

    static string Songs(int n) => n == 1 ? "utwór" : n % 10 is >= 2 and <= 4 && n % 100 is < 12 or > 14 ? "utwory" : "utworów";

    public async Task<List<Item>?> Tracks(string id)
    {
        if (Core.Dry)
            return [..Enumerable.Range(1, 30).Select(i => new Item("Utwór " + i, "Wykonawca " + i, null, "", "x", 120000 + i * 1700))];
        var j = await Call(HttpMethod.Get, $"playlists/{id}/items?limit=96&additional_types=track") ??
                await Call(HttpMethod.Get, $"playlists/{id}/tracks?limit=96");
        if (j is not { ValueKind : JsonValueKind.Object } o)
            return null;
        return [..o.GetProperty("items")
                    .EnumerateArray()
                    .Select(x => x.TryGetProperty("item", out var t) || x.TryGetProperty("track", out t) ? Track(t) : null)
                    .OfType<Item>()];
    }

    public async Task<bool> Play(string context, string? track) =>
        Core.Dry
        || await Call(HttpMethod.Put, "me/player/play",
                      track == null ? new { context_uri = context } : new { context_uri = context, offset = new { uri = track } }) != null;

    public async Task<byte[]?> Picture(string? url)
    {
        if (url == null || !url.StartsWith("https://"))
            return null;
        try
        {
            return await _h.GetByteArrayAsync(url);
        }
        catch
        {
            return null;
        }
    }
}
