namespace Panel.Battery;

public enum DeviceKind
{
    Mouse,
    Keyboard,
    Headset
}

public sealed record BatteryReading(int Percent, bool Charging, string? Detail = null)
{
    public DateTime Time { get; init; } = DateTime.Now;
}

public interface IBatteryProvider : IDisposable
{
    string Name { get; }
    DeviceKind Kind { get; }
    /// <summary>Returns the current reading, or null when the device is absent / off.</summary>
    BatteryReading? Poll();
}

static class BLog
{
    public static bool Enabled;

    public static void Write(string msg)
    {
        if (!Enabled)
            return;
        try
        {
            File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "BatteryTray.log"),
                               $"{DateTime.Now:HH:mm:ss.fff} {msg}{Environment.NewLine}");
        }
        catch
        {
        }
    }
}

/// <summary>
/// ENDORFY Gem Plus Wireless (and other ENDORFY mice on VID 0x3299 receivers).
/// Protocol as used by ENDORFY's own driver:
///   request  = feature report 0x08, 17 bytes: [08 04 00 .. 00 chk], chk = 0x55 - sum(bytes 0..15)
///   response = input report 0x09 on the FF01 collection: [09 04 status 00 00 xx battery% charging .. chk]
/// </summary>
public sealed class EndorfyMouseProvider : IBatteryProvider
{
    public string Name => "ENDORFY Gem Plus Wireless";
    public DeviceKind Kind => DeviceKind.Mouse;

    // Mouse connected by cable, and 2.4 GHz receivers.
    // (Other VID 0x3299 devices, e.g. the Thock keyboard on a cable, must never get mouse commands.)
    static readonly ushort[] WiredPids = { 0x0010, 0x0064, 0x0068, 0x0073, 0x0011, 0x0065 };
    static readonly ushort[] DonglePids = { 0x006A, 0x006C, 0x006E, 0x0074, 0x006B, 0x006D };

    public BatteryReading? Poll()
    {
        var devs = Hid.Enumerate((v, p) => v == 0x3299 && (WiredPids.Contains(p) || DonglePids.Contains(p)));
        // When the cable is plugged in the mouse leaves the receiver, which then keeps answering with a
        // stale cached value - so ask the mouse directly over USB first.
        foreach (var feat in devs.Where(d => d.UsagePage == 0xFF02 && d.FeatureLen >= 17).OrderBy(d => WiredPids.Contains(d.Pid) ? 0 : 1))
        {
            var inp = devs.FirstOrDefault(d => d.UsagePage == 0xFF01 && d.InputLen >= 17 && d.Pid == feat.Pid && Same(d, feat));
            if (inp == null)
                continue;
            var r = Query(feat, inp, wired: WiredPids.Contains(feat.Pid));
            if (r != null)
                return r;
        }
        return null;
    }

    BatteryReading? Query(HidInfo feat, HidInfo inp, bool wired)
    {
        using var hIn = Hid.Open(inp.Path, overlapped: true);
        using var hFeat = Hid.Open(feat.Path);
        if (hIn.IsInvalid || hFeat.IsInvalid)
            return null;
        using var fs = new FileStream(hIn, FileAccess.Read, 0, true);

        var req = new byte[17];
        req[0] = 0x08;
        req[1] = 0x04;
        int sum = 0;
        for (int i = 0; i < 16; i++)
            sum += req[i];
        req[16] = (byte)(0x55 - sum);

        // Start listening before sending so we don't miss the answer.
        var answer = Task.Run(() =>
                              {
                                  var until = DateTime.Now.AddMilliseconds(1500);
                                  while (DateTime.Now < until)
                                  {
                                      var r = Hid.Read(fs, inp.InputLen, 300);
                                      if (r != null && r[0] == 0x09 && r[1] == 0x04)
                                          return r;
                                  }
                                  return null;
                              });
        Thread.Sleep(30);
        if (!Hid.HidD_SetFeature(hFeat, req, req.Length))
        {
            BLog.Write("mouse: SetFeature failed");
            return null;
        }
        var resp = answer.GetAwaiter().GetResult();
        BLog.Write($"mouse ({(wired ? "kabel" : "dongle")} {feat.Pid:X4}): " + (resp == null ? "no answer" : Hid.Hex(resp)));
        if (resp == null || resp[2] != 0)
            return null; // status != 0 => mouse asleep / out of range
        int pct = resp[6];
        if (pct > 100)
            return null;
        return new BatteryReading(pct, resp[7] != 0, wired ? "przez kabel" : null);
    }

    // Both collections must belong to the same receiver (same instance part of the path).
    static bool Same(HidInfo a, HidInfo? b)
    {
        if (b == null)
            return false;
        static string Key(string p)
        {
            var parts = p.Split('#');
            return parts.Length > 2 ? parts[2][..Math.Min(parts[2].Length, 12)] : p;
        }
        return Key(a.Path) == Key(b.Path);
    }

    public void Dispose()
    {
    }
}

/// <summary>
/// SteelSeries Arctis 7+ / 7P+ / 7X+ / Nova 7 style dongles (same protocol as HeadsetControl):
///   write [00 B0] to interface 3 (usage page FFC0), answer [00 B0 status level charging ...]
///   status 0x01 = headset off, level 0..4.
/// </summary>
public sealed class ArctisPlusProvider : IBatteryProvider
{
    static readonly ushort[] Pids = { 0x220E, 0x2212, 0x2216, 0x2236 };
    public string Name => "SteelSeries Arctis 7+";
    public DeviceKind Kind => DeviceKind.Headset;

    public BatteryReading? Poll()
    {
        var d = Hid.Enumerate((v, p) => v == 0x1038 && Pids.Contains(p)).FirstOrDefault(x => x.UsagePage == 0xFFC0);
        if (d == null)
            return null;
        using var h = Hid.Open(d.Path, overlapped: true);
        if (h.IsInvalid)
            return null;
        using var fs = new FileStream(h, FileAccess.ReadWrite, 0, true);
        var w = new byte[Math.Max(d.OutputLen, 2)];
        w[0] = 0x00;
        w[1] = 0xB0;
        try
        {
            if (!fs.WriteAsync(w, 0, w.Length).Wait(1000))
                return null;
        }
        catch (Exception e)
        {
            BLog.Write("arctis write: " + e.Message);
            return null;
        }

        var until = DateTime.Now.AddMilliseconds(1500);
        while (DateTime.Now < until)
        {
            var r = Hid.Read(fs, d.InputLen, 400);
            if (r == null || r[1] != 0xB0)
                continue;
            BLog.Write("arctis: " + Hid.Hex(r, 8));
            if (r[2] == 0x01)
                return null; // headset powered off / not paired
            int lvl = Math.Clamp((int)r[3], 0, 4);
            return new BatteryReading(lvl * 25, r[4] == 0x01, "dokładność 25%");
        }
        return null;
    }

    public void Dispose()
    {
    }
}
