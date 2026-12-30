using System.Runtime.InteropServices;
using System.Diagnostics;
namespace Panel;

public static class Audio
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class Enumerator
    {
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEnumerator
    {
        int EnumAudioEndpoints(int flow, int state, out ICollection c);
        [PreserveSig]
        int GetDefaultAudioEndpoint(int flow, int role, out IDevice d);
        [PreserveSig]
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice d);
    }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICollection
    {
        int GetCount(out int n);
        int Item(int i, out IDevice d);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        int OpenPropertyStore(int access, out IStore s);
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        int GetState(out int s);
    }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IStore
    {
        int GetCount(out int n);
        int GetAt(int i, out PropKey k);
        [PreserveSig]
        int GetValue(ref PropKey k, out PropVar v);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PropKey
    {
        public Guid F;
        public int Id;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    struct PropVar
    {
        [FieldOffset(0)]
        public short Vt;
        [FieldOffset(8)]
        public IntPtr P;
        [FieldOffset(8)]
        public int I;
    }

    [DllImport("ole32.dll")]
    static extern int PropVariantClear(ref PropVar v);
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IVolume
    {
        int RegisterControlChangeNotify(IntPtr p);
        int UnregisterControlChangeNotify(IntPtr p);
        int GetChannelCount(out int n);
        int SetMasterVolumeLevel(float l, IntPtr g);
        int SetMasterVolumeLevelScalar(float l, IntPtr g);
        int GetMasterVolumeLevel(out float l);
        int GetMasterVolumeLevelScalar(out float l);
        int SetChannelVolumeLevel(int c, float l, IntPtr g);
        int SetChannelVolumeLevelScalar(int c, float l, IntPtr g);
        int GetChannelVolumeLevel(int c, out float l);
        int GetChannelVolumeLevelScalar(int c, out float l);
        [PreserveSig]
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, IntPtr g);
        [PreserveSig]
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m);
    }
    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMeter
    {
        [PreserveSig]
        int GetPeakValue(out float v);
    }
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessions
    {
        int GetAudioSessionControl(IntPtr g, int f, out IntPtr s);
        int GetSimpleAudioVolume(IntPtr g, int f, out IntPtr v);
        int GetSessionEnumerator(out ISessionList l);
    }
    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessionList
    {
        int GetCount(out int n);
        int GetSession(int i, out ISession s);
    }
    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISession
    {
        int GetState(out int s);
        int GetDisplayName(out IntPtr n);
        int SetDisplayName(IntPtr n, IntPtr g);
        int GetIconPath(out IntPtr p);
        int SetIconPath(IntPtr p, IntPtr g);
        int GetGroupingParam(out Guid g);
        int SetGroupingParam(ref Guid g, IntPtr c);
        int Register(IntPtr n);
        int Unregister(IntPtr n);
        int GetSessionIdentifier(out IntPtr s);
        int GetSessionInstanceIdentifier(out IntPtr s);
        [PreserveSig]
        int GetProcessId(out int pid);
    }
    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISimpleVolume
    {
        int SetMasterVolume(float l, IntPtr g);
        int GetMasterVolume(out float l);
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, IntPtr g);
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m);
    }

    // Form: 3 headphones, 5 headset
    public sealed record Dev(string Id, string Name, int Form);
    static IEnumerator En() => (IEnumerator) new Enumerator();
    static T? Get<T>(IDevice d)

        where T : class
    {
        var g = typeof(T).GUID;
        return d.Activate(ref g, 23, IntPtr.Zero, out var o) == 0 ? o as T : null;
    }
    static T? Of<T>(string id)

        where T : class
    {
        try
        {
            return En().GetDevice(id, out var d) == 0 ? Get<T>(d) : null;
        }
        catch
        {
            return null;
        }
    }

    public static List<Dev> List(bool mic)
    {
        var r = new List<Dev>();
        try
        {
            En().EnumAudioEndpoints(mic ? 1 : 0, 1, out var c);
            c.GetCount(out int n);
            for (int i = 0; i < n; i++)
            {
                c.Item(i, out var d);
                d.GetId(out var id);
                d.OpenPropertyStore(0, out var s);
                var k = new PropKey { F = new("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 14 };
                s.GetValue(ref k, out var v);
                var name = v.Vt == 31 ? Marshal.PtrToStringUni(v.P) ?? "" : "";
                PropVariantClear(ref v);
                var f = new PropKey { F = new("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), Id = 0 };
                s.GetValue(ref f, out var w);
                r.Add(new Dev(id, name, w.I));
                PropVariantClear(ref w);
            }
        }
        catch (Exception e)
        {
            Log.Write("audio list: " + e.Message);
        }
        return r;
    }

    public static string? Default(bool mic)
    {
        try
        {
            if (En().GetDefaultAudioEndpoint(mic ? 1 : 0, 0, out var d) == 0)
            {
                d.GetId(out var id);
                return id;
            }
        }
        catch
        {
        }
        return null;
    }

    public static bool? Muted(string? id)
    {
        if (id == null)
            return null;
        var v = Of<IVolume>(id);
        return v != null && v.GetMute(out var m) == 0 ? m : null;
    }

    public static bool Mute(string? id, bool on) => id != null && Of<IVolume>(id) is
    {
    }

    v && v.SetMute(on, IntPtr.Zero) >= 0;

    public static float Peak(string id) => Of<IMeter>(id) is
    {
    }

    m && m.GetPeakValue(out var p) == 0 ? p : 0;

    public static string Short(string n)
    {
        var i = n.IndexOf('(');
        return n.Contains("Virtual") || i < 0 || !n.EndsWith(')') ? n : n[(i + 1)..^ 1];
    }

    public static bool IsHeadphones(Dev d) => !d.Name.Contains("Virtual") && !d.Name.Contains("Hands-Free") &&
                                              (d.Form is 3 or 5 || d.Name.Contains("Słuchawki") || d.Name.Contains("Headphones"));

    public static bool? ToggleApp(Func<Process, bool> mine)
    {
        bool? to = null;
        foreach (var d in List(false))
            try
            {
                if (Of<ISessions>(d.Id) is not {} m)
                    continue;
                m.GetSessionEnumerator(out var l);
                l.GetCount(out int n);
                for (int i = 0; i < n; i++)
                {
                    l.GetSession(i, out var s);
                    s.GetProcessId(out int pid);
                    if (pid == 0)
                        continue;
                    try
                    {
                        using var p = Process.GetProcessById(pid);
                        if (!mine(p))
                            continue;
                    }
                    catch
                    {
                        continue;
                    }
                    var v = (ISimpleVolume)s;
                    v.GetMute(out var now);
                    to ??= !now;
                    v.SetMute(to.Value, IntPtr.Zero);
                }
            }
            catch
            {
            }
        return to;
    }

    public static void Beep(bool high)
    {
        Task.Run(() =>
                 {
                     const int R = 22050;
                     int n = R * 9 / 100;
                     var w = new System.IO.MemoryStream();
                     var b = new System.IO.BinaryWriter(w);
                     b.Write("RIFF"u8);
                     b.Write(36 + n * 2);
                     b.Write("WAVEfmt "u8);
                     b.Write(16);
                     b.Write((short)1);
                     b.Write((short)1);
                     b.Write(R);
                     b.Write(R * 2);
                     b.Write((short)2);
                     b.Write((short)16);
                     b.Write("data"u8);
                     b.Write(n * 2);
                     for (int i = 0; i < n; i++)
                     {
                         double e = Math.Min(1, i / 200.0) * Math.Pow(1 - i / (double)n, 2);
                         b.Write((short)(Math.Sin(2 * Math.PI * (high ? 880 : 587) * i / R) * e * 5000));
                     }
                     w.Position = 0;
                     try
                     {
                         using var p = new System.Media.SoundPlayer(w);
                         p.PlaySync();
                     }
                     catch
                     {
                     }
                 });
    }
}
