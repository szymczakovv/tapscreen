using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Panel.Battery;

/// <summary>Minimal Windows HID access (SetupAPI + hid.dll), no external dependencies.</summary>
public sealed class HidInfo
{
    public required string Path { get; init; }
    public ushort Vid { get; init; }
    public ushort Pid { get; init; }
    public ushort UsagePage { get; init; }
    public ushort Usage { get; init; }
    public int InputLen { get; init; }
    public int OutputLen { get; init; }
    public int FeatureLen { get; init; }
    public string Product { get; init; } = "";

    public override string ToString() =>
        $"{Vid:X4}:{Pid:X4} up={UsagePage:X4} u={Usage:X4} in={InputLen} out={OutputLen} feat={FeatureLen} '{Product}' {Path}";
}

public static class Hid
{
    const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000;
    const uint FILE_SHARE_RW = 3, OPEN_EXISTING = 3, FILE_FLAG_OVERLAPPED = 0x40000000;
    const int DIGCF_PRESENT = 2, DIGCF_DEVICEINTERFACE = 0x10;

    [StructLayout(LayoutKind.Sequential)]
    struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid g;
        public int flags;
        public IntPtr reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct HIDD_ATTRIBUTES
    {
        public int Size;
        public ushort VendorID, ProductID, VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct HIDP_CAPS
    {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
        public ushort[] Reserved;
        public ushort a, b, c, d, e, f, g, h, i, j;
    }

    [DllImport("hid.dll")]
    static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll")]
    static extern bool HidD_GetAttributes(SafeFileHandle h, ref HIDD_ATTRIBUTES a);
    [DllImport("hid.dll")]
    static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
    [DllImport("hid.dll")]
    static extern bool HidD_FreePreparsedData(IntPtr p);
    [DllImport("hid.dll")]
    static extern int HidP_GetCaps(IntPtr p, ref HIDP_CAPS c);
    [DllImport("hid.dll")]
    static extern bool HidD_GetProductString(SafeFileHandle h, byte[] buf, int len);
    [DllImport("hid.dll")]
    public static extern bool HidD_SetFeature(SafeFileHandle h, byte[] buf, int len);
    [DllImport("hid.dll")]
    public static extern bool HidD_GetFeature(SafeFileHandle h, byte[] buf, int len);
    [DllImport("hid.dll")]
    public static extern bool HidD_SetOutputReport(SafeFileHandle h, byte[] buf, int len);
    [DllImport("hid.dll")]
    public static extern bool HidD_GetInputReport(SafeFileHandle h, byte[] buf, int len);

    [DllImport("setupapi.dll", SetLastError = true)]
    static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr hwnd, int flags);
    [DllImport("setupapi.dll", SetLastError = true)]
    static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr di, ref Guid g, int idx, ref SP_DEVICE_INTERFACE_DATA d);
    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA d, IntPtr detail, int size, out int req,
                                                       IntPtr di);
    [DllImport("setupapi.dll")]
    static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sa, uint disp, uint flags, IntPtr tmpl);

    public static SafeFileHandle Open(string path, bool overlapped = false)
    {
        var h = CreateFile(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_RW, IntPtr.Zero, OPEN_EXISTING,
                           overlapped ? FILE_FLAG_OVERLAPPED : 0, IntPtr.Zero);
        if (h.IsInvalid)
        {
            h.Dispose();
            h = CreateFile(path, 0, FILE_SHARE_RW, IntPtr.Zero, OPEN_EXISTING, overlapped ? FILE_FLAG_OVERLAPPED : 0, IntPtr.Zero);
        }
        return h;
    }

    public static List<HidInfo> Enumerate(Func<ushort, ushort, bool>? filter = null)
    {
        var result = new List<HidInfo>();
        HidD_GetHidGuid(out var guid);
        var set = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        try
        {
            var d = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
            for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref d); i++)
            {
                SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out int req, IntPtr.Zero);
                var buf = Marshal.AllocHGlobal(req);
                try
                {
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetail(set, ref d, buf, req, out _, IntPtr.Zero))
                        continue;
                    var path = Marshal.PtrToStringUni(buf + 4)!;
                    var info = Describe(path, filter);
                    if (info != null)
                        result.Add(info);
                }
                finally
                {
                    Marshal.FreeHGlobal(buf);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
        return result;
    }

    static HidInfo? Describe(string path, Func<ushort, ushort, bool>? filter)
    {
        using var h = CreateFile(path, 0, FILE_SHARE_RW, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (h.IsInvalid)
            return null;
        var a = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
        if (!HidD_GetAttributes(h, ref a))
            return null;
        if (filter != null && !filter(a.VendorID, a.ProductID))
            return null;
        var caps = new HIDP_CAPS();
        if (HidD_GetPreparsedData(h, out var pp))
        {
            HidP_GetCaps(pp, ref caps);
            HidD_FreePreparsedData(pp);
        }
        var sb = new byte[256];
        string product = HidD_GetProductString(h, sb, sb.Length) ? System.Text.Encoding.Unicode.GetString(sb).TrimEnd('\0') : "";
        return new HidInfo {
            Path = path,
            Vid = a.VendorID,
            Pid = a.ProductID,
            UsagePage = caps.UsagePage,
            Usage = caps.Usage,
            InputLen = caps.InputReportByteLength,
            OutputLen = caps.OutputReportByteLength,
            FeatureLen = caps.FeatureReportByteLength,
            Product = product,
        };
    }

    /// <summary>Reads one input report with timeout. Returns null on timeout/error.</summary>
    public static byte[]? Read(FileStream fs, int len, int timeoutMs)
    {
        var buf = new byte[len];
        try
        {
            using var cts = new CancellationTokenSource(timeoutMs);
            int n = fs.ReadAsync(buf, 0, len, cts.Token).GetAwaiter().GetResult();
            return n > 0 ? buf : null;
        }
        catch
        {
            return null;
        }
    }

    public static string Hex(byte[] b,
                             int n = -1) => BitConverter.ToString(b, 0, n < 0 ? b.Length : Math.Min(n, b.Length)).Replace('-', ' ');
}
