using System.Net.Http;
using System.Text.Json;
namespace Panel;

public static class Places
{
    public sealed record Place(string Name, string Where, double Lat, double Lon);
    static readonly HttpClient H = new() { Timeout = TimeSpan.FromSeconds(10) };

    public static async Task<Place?> Find(string name)
    {
        using var j = JsonDocument.Parse(await H.GetStringAsync("https://geocoding-api.open-meteo.com/v1/search?count=1&language=pl&name=" +
                                                                Uri.EscapeDataString(name)));
        if (!j.RootElement.TryGetProperty("results", out var r) || r.GetArrayLength() == 0)
            return null;
        var p = r[0];
        string S(string k) => p.TryGetProperty(k, out var v) ? v.GetString() ?? "" : "";
        var n = S("name");
        if (n.Length > 22)
            n = n[..21] + "…";
        return new(n, string.Join(", ", new[] { S("admin1"), S("country") }.Where(x => x != "" && x != n)),
                   Math.Round(p.GetProperty("latitude").GetDouble(), 2), Math.Round(p.GetProperty("longitude").GetDouble(), 2));
    }
}
