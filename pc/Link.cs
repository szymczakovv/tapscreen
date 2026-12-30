using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
namespace Panel;

public sealed class Link : IDisposable
{
    public event Action<string>? Line;
    public event Action<bool>? Changed;
    public bool Up { get; private set; }
    public string Problem { get; private set; } = "Szukam ekranu…";
    public Func<string> Address = () => "";
    public Action<string>? Found;
    readonly CancellationTokenSource _stop = new();
    Process? _p;
    volatile bool _pause;
    readonly object _l = new();
    readonly Dictionary<string, (string line, byte[]? data)> _wait = [];
    readonly List<string> _order = [];
    readonly SemaphoreSlim _sig = new(0);
    static string F(string n) => Path.Combine(Settings.Dir, n);
    static readonly string Ssh = Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe");
    public static bool HasKey => File.Exists(F("klucz"));

    public void Start() => _ = Task.Factory.StartNew(Loop, TaskCreationOptions.LongRunning);

    public void Send(string key, string line, byte[]? data = null)
    {
        if (!Up)
            return;
        lock (_l)
        {
            if (_wait.ContainsKey(key))
                _order.Remove(key);
            _order.Add(key);
            _wait[key] = (line, data);
        }
        _sig.Release();
    }

    public static Process Run(string host, string cmd, bool alive = true)
    {
        Protect();
        var i = new ProcessStartInfo(Ssh) { UseShellExecute = false,      CreateNoWindow = true,
                                            RedirectStandardInput = true, RedirectStandardOutput = true,
                                            RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 };
        foreach (var a in new[] { "-T", "-F", "none", "-i", F("klucz"), "-o", "IdentitiesOnly=yes", "-o", "BatchMode=yes", "-o",
                                  "ConnectTimeout=5", "-o", "StrictHostKeyChecking=yes", "-o", "HostKeyAlias=panel", "-o",
                                  "UserKnownHostsFile=\"" + F("znany_ekran").Replace((char)92, (char)47) + "\"", "-o",
                                  "GlobalKnownHostsFile=none", "-o", "ServerAliveInterval=" + (alive ? 3 : 10), "-o",
                                  "ServerAliveCountMax=3", "-o", "IPQoS=lowdelay", "-o", "LogLevel=ERROR",
                                  // the first server on the card is from 2015 and only knows these
                                  "-o", "HostKeyAlgorithms=+ssh-rsa", "-o", "PubkeyAcceptedAlgorithms=+ssh-rsa", "-o", "MACs=+hmac-sha1",
                                  "root@" + host, cmd })
            i.ArgumentList.Add(a);
        var p = Process.Start(i)!;
        Job.Add(p);
        return p;
    }

    static bool _done;

    // ssh.exe refuses a key other accounts can read
    static void Protect()
    {
        if (_done)
            return;
        _done = true;
        try
        {
            var f = new FileInfo(F("klucz"));
            var s = new FileSecurity();
            s.SetAccessRuleProtection(true, false);
            s.AddAccessRule(
                new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.FullControl, AccessControlType.Allow));
            f.SetAccessControl(s);
        }
        catch (Exception e)
        {
            Log.Write("key rights: " + e.Message);
        }
    }

    void Loop()
    {
        int fails = 0;
        while (!_stop.IsCancellationRequested)
        {
            if (_pause || !HasKey)
            {
                if (!HasKey)
                    Problem = "Brakuje klucza do ekranu";
                Thread.Sleep(300);
                continue;
            }
            var t = Stopwatch.StartNew();
            bool was = Session(Address());
            if (was)
            {
                fails = 0;
                continue;
            }
            if (++fails >= 2 && !_pause)
            {
                Problem = "Szukam ekranu w sieci…";
                Changed?.Invoke(false);
                if (Find() is {} a && a != Address())
                {
                    Log.Write("screen moved to a new address");
                    Found?.Invoke(a);
                    fails = 0;
                    continue;
                }
            }
            _stop.Token.WaitHandle.WaitOne(Math.Max(0, Math.Min(2000 * fails, 15000) - (int)t.ElapsedMilliseconds));
        }
    }

    bool Session(string host)
    {
        Process p;
        try
        {
            p = _p = Run(host, "deskstrip --link");
        }
        catch (Exception e)
        {
            Problem = "Nie działa ssh.exe z Windows";
            Log.Write("ssh: " + e.Message);
            return false;
        }
        bool ok = false;
        var err = new StringBuilder();
        p.ErrorDataReceived += (_, e) =>
        {
            if (e.Data != null)
                err.AppendLine(e.Data);
        };
        p.BeginErrorReadLine();
        using var done = new CancellationTokenSource();
        try
        {
            var o = p.StandardOutput;
            var last = Stopwatch.StartNew();
            using var watch = new Timer(
                _ =>
                {
                    if (ok && last.ElapsedMilliseconds > 10000)
                        Kill(p);
                },
                null, 1000, 1000);
            while (o.ReadLine() is {} l)
            {
                last.Restart();
                if (!ok)
                {
                    if (!l.StartsWith("hello "))
                        continue;
                    ok = true;
                    lock (_l)
                    {
                        _wait.Clear();
                        _order.Clear();
                    }
                    Up = true;
                    Problem = "";
                    _ = Task.Factory.StartNew(() => Writer(p, done.Token), TaskCreationOptions.LongRunning);
                    Log.Write("connected");
                }
                if (l != "pong")
                    Line?.Invoke(l);
                if (l == "have")
                    Changed?.Invoke(true);
            }
        }
        catch (Exception e)
        {
            Log.Write("link: " + e.Message);
        }
        done.Cancel();
        _sig.Release();
        Kill(p);
        p.WaitForExit(2000);
        bool was = Up;
        Up = false;
        _p = null;
        if (ok)
        {
            Problem = "Ekran się rozłączył";
            Log.Write("disconnected " + err.ToString().Trim());
        }
        else
        {
            Problem = "Ekran nie odpowiada";
            Log.Write("no connection: " + err.ToString().Trim());
        }
        if (was)
            Changed?.Invoke(false);
        return ok;
    }

    void Writer(Process p, CancellationToken ct)
    {
        var s = p.StandardInput.BaseStream;
        var ping = Stopwatch.StartNew();
        try
        {
            while (!ct.IsCancellationRequested)
            {
                (string line, byte[]? data)? m = null;
                lock (_l) if (_order.Count > 0)
                {
                    var k = _order[0];
                    _order.RemoveAt(0);
                    m = _wait[k];
                    _wait.Remove(k);
                }
                if (m == null)
                {
                    if (ping.ElapsedMilliseconds > 2000)
                    {
                        ping.Restart();
                        m = ("ping", null);
                    }
                    else
                    {
                        if (!_sig.Wait(500))
                            continue;
                        while (_sig.CurrentCount > 0 && _sig.Wait(0))
                        {
                        }
                        continue;
                    }
                }
                var (l, d) = m.Value;
                s.Write(Encoding.UTF8.GetBytes(d == null ? l + "\n" : l + " #" + d.Length + "\n"));
                if (d != null)
                    s.Write(d);
                s.Flush();
            }
        }
        catch
        {
            Kill(p);
        }
    }

    static void Kill(Process? p)
    {
        try
        {
            if (p is { HasExited : false })
                p.Kill();
        }
        catch
        {
        }
    }

    public void Drop() => Kill(_p);

    public void Bye()
    {
        try
        {
            var s = _p?.StandardInput.BaseStream;
            if (Up && s != null)
            {
                Send("bye", "bye");
                Thread.Sleep(250);
            }
        }
        catch
        {
        }
    }

    /// <summary>Looks for the screen after its address changed. The key check happens in ssh, so another device is never accepted.</summary>
    static string? Find()
    {
        var c = new ConcurrentBag<string>();
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces().Where(
                     n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                          n.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork &&
                                                                        !g.Address.Equals(IPAddress.Any))))
            foreach (var u in n.GetIPProperties().UnicastAddresses.Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork))
            {
                var b = u.Address.GetAddressBytes();
                if (b[0] == 169)
                    continue;
                Parallel.For(1, 255, new ParallelOptions { MaxDegreeOfParallelism = 64 },
                             i =>
                             {
                                 if (i == b[3])
                                     return;
                                 var a = new IPAddress([b[0], b[1], b[2], (byte)i]);
                                 try
                                 {
                                     using var t = new TcpClient();
                                     if (!t.ConnectAsync(a, 22).Wait(500))
                                         return;
                                     t.ReceiveTimeout = 1500;
                                     var x = new byte[64];
                                     int k = t.GetStream().Read(x, 0, 64);
                                     if (Encoding.ASCII.GetString(x, 0, k).Contains("dropbear"))
                                         c.Add(a.ToString());
                                 }
                                 catch
                                 {
                                 }
                             });
            }
        foreach (var a in c)
            try
            {
                using var p = Run(a, "echo panel");
                var o = p.StandardOutput.ReadToEndAsync();
                if (o.Wait(9000) && o.Result.Contains("panel"))
                    return a;
                Kill(p);
            }
            catch
            {
            }
        return null;
    }

    /// <summary>Installs a package made by build-panel.sh. The screen itself goes back to the previous version if the new one fails.</summary>
    public async Task<(bool ok, string text)> Update(byte[] pkg) => await Task.Run(
        () => Remote(
            "trap '' HUP PIPE; rm -rf /usr/panel-new; mkdir -p /usr/panel-new && cd /usr/panel-new && tar xzf - && cat sums > /tmp/sums && sh ./install.sh && cp /tmp/sums /etc/panel.sums",
            pkg));
    public async Task<(bool ok, string text)> Back() => await Task.Run(
        () => Remote(
            "trap '' HUP PIPE; cd /usr/bin && [ -f deskstrip.old ] || { echo 'ERR no previous version'; exit 1; }; cp -p deskstrip /usr/t.new && cp -p deskstrip.old /usr/t.old && mv /usr/t.old deskstrip && mv /usr/t.new deskstrip.old; rm -f /etc/panel.sums; sync; /etc/init.d/strip restart; sleep 3; pidof deskstrip >/dev/null && echo OK",
            null));
    public async Task<string> InstalledSums() => await Task.Run(() => Remote("cat /etc/panel.sums 2>/dev/null; echo OK", null, false).text);
    (bool ok, string text) Remote(string cmd, byte[]? data, bool pause = true)
    {
        try
        {
            using var p = Run(Address(), cmd, false);
            var o = p.StandardOutput.ReadToEndAsync();
            var e = p.StandardError.ReadToEndAsync();
            if (data != null)
                p.StandardInput.BaseStream.Write(data);
            p.StandardInput.Close();
            if (!p.WaitForExit(120000))
            {
                Kill(p);
                return (false, "Ekran nie odpowiada");
            }
            var t = o.Result.Trim();
            Log.Write("remote: " + p.ExitCode + " " + t.Replace("\n", " | ") + " " + e.Result.Trim());
            return (p.ExitCode == 0 && t.Contains("OK"), t);
        }
        catch (Exception x)
        {
            Log.Write("remote: " + x.Message);
            return (false, x.Message);
        }
    }

    public void Dispose()
    {
        _pause = true;
        _stop.Cancel();
        Kill(_p);
    }
}

static class Job
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern IntPtr CreateJobObject(IntPtr a, string? n);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern bool SetInformationJobObject(IntPtr j, int c, byte[] i, int l);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern bool AssignProcessToJobObject(IntPtr j, IntPtr p);
    static readonly IntPtr J = Make();

    // kill on close
    static IntPtr Make()
    {
        var j = CreateJobObject(IntPtr.Zero, null);
        var b = new byte[144];
        b[17] = 0x20;
        SetInformationJobObject(j, 9, b, b.Length);
        return j;
    }

    public static void Add(Process p)
    {
        try
        {
            AssignProcessToJobObject(J, p.Handle);
        }
        catch
        {
        }
    }
}
