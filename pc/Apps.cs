using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace Panel;

public static class Apps
{
    public sealed class App
    {
        public string Id = "", Name = "", Path = "";
        public BitmapSource? Icon;
    }

    public static List<App> All { get; private set; } = [];

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IItem {
        void BindToHandler(IntPtr bc, ref Guid h, ref Guid iid, out IntPtr o);
        void GetParent(out IItem p);
        [PreserveSig]
        int GetDisplayName(uint n, out IntPtr s);
        void GetAttributes(uint m, out uint a);
        void Compare(IItem o, uint h, out int r);
    }
    [ComImport, Guid("7E9FB0D3-919F-4307-AB2E-9B1860310C93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IItem2
    {
        void BindToHandler(IntPtr bc, ref Guid h, ref Guid iid, out IntPtr o);
        void GetParent(out IItem p);
        [PreserveSig]
        int GetDisplayName(uint n, out IntPtr s);
        void GetAttributes(uint m, out uint a);
        void Compare(IItem o, uint h, out int r);
        void GetPropertyStore(int f, ref Guid i, out IntPtr p);
        void GetPropertyStoreWithCreateObject(int f, IntPtr u, ref Guid i, out IntPtr p);
        void GetPropertyStoreForKeys(IntPtr k, uint c, int f, ref Guid i, out IntPtr p);
        void GetPropertyDescriptionList(IntPtr k, ref Guid i, out IntPtr p);
        void Update(IntPtr b);
        void GetProperty(ref PKey k, IntPtr v);
        void GetCLSID(ref PKey k, out Guid g);
        void GetFileTime(ref PKey k, out long t);
        void GetInt32(ref PKey k, out int i);
        [PreserveSig]
        int GetString(ref PKey k, out IntPtr s);
    }
    [ComImport, Guid("70629033-E363-4A28-A567-0DB78006E6D7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEnum
    {
        [PreserveSig]
        int Next(uint c, out IItem i, out uint n);
    }
    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IImage
    {
        [PreserveSig]
        int GetImage(SIZE s, int f, out IntPtr h);
    }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IStore
    {
        void GetCount(out int n);
        void GetAt(int i, out PKey k);
        [PreserveSig]
        int GetValue(ref PKey k, out PVar v);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PKey
    {
        public Guid F;
        public int Id;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    struct PVar
    {
        [FieldOffset(0)]
        public short Vt;
        [FieldOffset(8)]
        public IntPtr P;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SIZE
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAP
    {
        public int Type, W, H, Stride;
        public short Planes, Bpp;
        public IntPtr Bits;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BIH
    {
        public int Size, W, H;
        public short Planes, Bpp;
        public int Comp, Img, X, Y, U, I;
    }

    [DllImport("shell32.dll")]
    static extern int SHGetKnownFolderItem(ref Guid f, int fl, IntPtr t, ref Guid iid, out IItem i);
    [DllImport("shell32.dll")]
    static extern int SHGetPropertyStoreForWindow(IntPtr h, ref Guid iid, out IStore s);
    [DllImport("ole32.dll")]
    static extern int PropVariantClear(ref PVar v);
    [DllImport("gdi32.dll")]
    static extern int GetObject(IntPtr h, int n, ref BITMAP b);
    [DllImport("gdi32.dll")]
    static extern bool DeleteObject(IntPtr h);
    [DllImport("gdi32.dll")]
    static extern int GetDIBits(IntPtr dc, IntPtr h, int s, int n, byte[] b, ref BIH i, int u);
    [DllImport("user32.dll")]
    static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")]
    static extern int ReleaseDC(IntPtr h, IntPtr d);

    static string? Take(int hr, IntPtr p)
    {
        if (hr != 0 || p == IntPtr.Zero)
            return null;
        var s = Marshal.PtrToStringUni(p);
        Marshal.FreeCoTaskMem(p);
        return s;
    }

    public static void Load()
    {
        var l = new List<App>();
        try
        {
            var f = new Guid("1e87508d-89c2-42f0-8a7e-645a0f50ca58");
            var ii = typeof(IItem).GUID;
            Marshal.ThrowExceptionForHR(SHGetKnownFolderItem(ref f, 0, IntPtr.Zero, ref ii, out var root));
            var h = new Guid("94f60519-2850-4924-aa5a-d15e84868039");
            var ie = typeof(IEnum).GUID;
            root.BindToHandler(IntPtr.Zero, ref h, ref ie, out var ep);
            var en = (IEnum)Marshal.GetObjectForIUnknown(ep);
            Marshal.Release(ep);
            while (en.Next(1, out var it, out var n) == 0 && n == 1)
            {
                var name = Take(it.GetDisplayName(0, out var a), a);
                var id = Take(it.GetDisplayName(0x80018001, out var b), b);
                if (name == null || id == null)
                    continue;
                if (id.StartsWith("http", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("Uninstall", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("Odinstaluj", StringComparison.OrdinalIgnoreCase))
                    continue;
                var k = new PKey { F = new("b9b4b3fc-2b51-4a42-b5d8-324146afcf25"), Id = 2 };
                string path = "";
                try
                {
                    path = Take(((IItem2)it).GetString(ref k, out var s), s) ?? "";
                }
                catch
                {
                }
                var ex = System.IO.Path.GetExtension(path).ToLowerInvariant();
                if (path.Contains('\\') && ex is not(".exe" or ".msc" or ".bat" or ".cmd" or ".appref-ms" or ".lnk"))
                    continue;
                l.Add(new App { Id = id, Name = name, Path = path });
            }
        }
        catch (Exception e)
        {
            Log.Write("apps: " + e.Message);
        }
        All = [..l.GroupBy(a => a.Name.ToLowerInvariant())
                   .Select(g => g.First())
                   .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    public static App? Find(string? id) => id == null ? null : All.FirstOrDefault(a => a.Id == id);

    static readonly Dictionary<string, BitmapSource?> Cache = [];

    public static BitmapSource? Icon(string id)
    {
        lock (Cache) if (Cache.TryGetValue(id, out var c)) return c;
        BitmapSource? r = null;
        try
        {
            var f = new Guid("1e87508d-89c2-42f0-8a7e-645a0f50ca58");
            var ii = typeof(IImage).GUID;
            if (SHCreateItemInKnownFolder(ref f, 0x4000, id, ref ii, out var o) == 0 &&
                ((IImage)o).GetImage(new SIZE { X = 256, Y = 256 }, 0x4 | 0x1, out var bmp) == 0)
            {
                r = FromBitmap(bmp);
                DeleteObject(bmp);
                if (r != null && Framed(r) && ((IImage)o).GetImage(new SIZE { X = 48, Y = 48 }, 0x4, out bmp) == 0)
                {
                    r = FromBitmap(bmp);
                    DeleteObject(bmp);
                }
            }
        }
        catch (Exception e)
        {
            Log.Write("icon " + id + ": " + e.Message);
        }
        if (r != null)
        {
            double k = Math.Min(1, 140.0 / Math.Max(r.PixelWidth, r.PixelHeight));
            BitmapSource z = k < 1 ? new TransformedBitmap(r, new ScaleTransform(k, k)) : r;
            var px = new byte[z.PixelWidth * z.PixelHeight * 4];
            z.CopyPixels(px, z.PixelWidth * 4, 0);
            r = BitmapSource.Create(z.PixelWidth, z.PixelHeight, 96, 96, z.Format, null, px, z.PixelWidth * 4);
            r.Freeze();
        }
        lock (Cache) Cache[id] = r;
        return r;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHCreateItemInKnownFolder(ref Guid f, int fl, string n, ref Guid iid,
                                                [MarshalAs(UnmanagedType.IUnknown)] out object o);

    /// <summary>Windows draws old small icons in the middle of a big empty frame.</summary>
    static bool Framed(BitmapSource b)
    {
        int w = b.PixelWidth, h = b.PixelHeight;
        if (w < 200 || h < 200)
            return false;
        var p = new byte[w * h * 4];
        b.CopyPixels(p, w * 4, 0);
        int A(int x, int y) => p[(y * w + x) * 4 + 3];
        for (int i = w / 8; i < w * 7 / 8; i += 3)
            if (A(i, h / 8) > 20 || A(i, h * 7 / 8) > 20 || A(w / 8, i * h / w) > 20 || A(w * 7 / 8, i * h / w) > 20)
                return false;
        return true;
    }

    static BitmapSource? FromBitmap(IntPtr h)
    {
        var b = new BITMAP();
        GetObject(h, Marshal.SizeOf<BITMAP>(), ref b);
        int w = b.W, y = b.H;
        if (w < 1 || y < 1)
            return null;
        var px = new byte[w * y * 4];
        var i = new BIH { Size = 40, W = w, H = -y, Planes = 1, Bpp = 32 };
        var dc = GetDC(IntPtr.Zero);
        GetDIBits(dc, h, 0, y, px, ref i, 0);
        ReleaseDC(IntPtr.Zero, dc);
        int l = w, t = y, r = -1, d = -1;
        bool any = false;
        for (int k = 3; k < px.Length; k += 4)
            if (px[k] != 0)
            {
                any = true;
                break;
            }
        if (!any)
            for (int k = 3; k < px.Length; k += 4)
                px[k] = 255;
        for (int q = 0; q < y; q++)
            for (int x = 0; x < w; x++)
                if (px[(q * w + x) * 4 + 3] > 20)
                {
                    if (x < l)
                        l = x;
                    if (x > r)
                        r = x;
                    if (q < t)
                        t = q;
                    if (q > d)
                        d = q;
                }
        if (r < l)
            return null;
        var s = BitmapSource.Create(w, y, 96, 96, PixelFormats.Pbgra32, null, px, w * 4);
        return new CroppedBitmap(s, new Int32Rect(l, t, r - l + 1, d - t + 1));
    }

    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")]
    static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")]
    static extern IntPtr GetWindow(IntPtr h, uint c);
    [DllImport("user32.dll")]
    static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")]
    static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll")]
    static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("dwmapi.dll")]
    static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int s);
    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")]
    static extern bool ShowWindow(IntPtr h, int c);
    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")]
    static extern void keybd_event(byte k, byte s, int f, IntPtr e);
    [DllImport("kernel32.dll")]
    static extern IntPtr OpenProcess(int a, bool i, int p);
    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern bool QueryFullProcessImageName(IntPtr h, int f, StringBuilder s, ref int n);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern int GetApplicationUserModelId(IntPtr h, ref int n, StringBuilder s);

    static (string path, string aumid) Info(int pid)
    {
        var h = OpenProcess(0x1000, false, pid);
        if (h == IntPtr.Zero)
            return ("", "");
        try
        {
            var s = new StringBuilder(1024);
            int n = 1024;
            var p = QueryFullProcessImageName(h, 0, s, ref n) ? s.ToString() : "";
            var u = new StringBuilder(256);
            n = 256;
            return (p, GetApplicationUserModelId(h, ref n, u) == 0 ? u.ToString() : "");
        }
        finally
        {
            CloseHandle(h);
        }
    }

    static string WindowId(IntPtr h)
    {
        try
        {
            var i = typeof(IStore).GUID;
            if (SHGetPropertyStoreForWindow(h, ref i, out var s) != 0)
                return "";
            var k = new PKey { F = new("9f4c2855-9f79-4b39-a8d0-e1d42de1d5f3"), Id = 5 };
            s.GetValue(ref k, out var v);
            var r = v.Vt == 31 ? Marshal.PtrToStringUni(v.P) ?? "" : "";
            PropVariantClear(ref v);
            return r;
        }
        catch
        {
            return "";
        }
    }

    static readonly string[] Shared = [
        Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
    ];

    static bool Mine(App a, string path, string id)
    {
        if (id != "" && string.Equals(id, a.Id, StringComparison.OrdinalIgnoreCase))
            return true;
        if (a.Path == "" || path == "" || a.Path.StartsWith("::"))
            return a.Id == "Microsoft.Windows.Explorer" && path.EndsWith("\\explorer.exe", StringComparison.OrdinalIgnoreCase);
        if (string.Equals(path, a.Path, StringComparison.OrdinalIgnoreCase))
            return true;
        // Discord, Figma: a new folder with every version
        var d = Path.GetDirectoryName(a.Path) ?? "";
        if (Path.GetFileName(d).StartsWith("app-"))
            d = Path.GetDirectoryName(d) ?? "";
        return d.Length > 4 && !Shared.Contains(d, StringComparer.OrdinalIgnoreCase) &&
               path.StartsWith(d + "\\", StringComparison.OrdinalIgnoreCase) &&
               !d.StartsWith(Shared[0], StringComparison.OrdinalIgnoreCase);
    }

    public static bool Owns(App a, Process p)
    {
        var (x, i) = Info(p.Id);
        return Mine(a, x, i);
    }

    static List<IntPtr> Windows(App a)
    {
        var r = new List<IntPtr>();
        var seen = new Dictionary<int, (string, string)>();
        EnumWindows(
            (h, _) =>
            {
                if (!IsWindowVisible(h) || GetWindowTextLength(h) == 0 || GetWindow(h, 4) != IntPtr.Zero ||
                    (GetWindowLong(h, -20) & 0x80) != 0 || (DwmGetWindowAttribute(h, 14, out int cl, 4) == 0 && cl != 0))
                    return true;
                GetWindowThreadProcessId(h, out int pid);
                if (!seen.TryGetValue(pid, out var i))
                    seen[pid] = i = Info(pid);
                var w = WindowId(h);
                if (w != "" ? string.Equals(w, a.Id, StringComparison.OrdinalIgnoreCase) ||
                                  (All.All(x => x.Id != w) && Mine(a, i.Item1, i.Item2))
                            : Mine(a, i.Item1, i.Item2))
                    r.Add(h);
                return true;
            },
            IntPtr.Zero);
        return r;
    }

    public static int Count(App a) => Windows(a).Count;

    public static bool Show(App a)
    {
        var w = Windows(a);
        if (w.Count == 0)
            return false;
        var h = w[0];
        Front(h);
        return true;
    }

    public static void Front(IntPtr h)
    {
        // Windows lets a background program raise a window only right after a key
        keybd_event(0x12, 0, 0, IntPtr.Zero);
        keybd_event(0x12, 0, 2, IntPtr.Zero);
        if (IsIconic(h))
            ShowWindow(h, 9);
        SetForegroundWindow(h);
    }

    public static void Close(App a)
    {
        foreach (var h in Windows(a))
            PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero);
    }

    public static void Run(App a, bool admin)
    {
        try
        {
            if (admin && File.Exists(a.Path))
                Process.Start(new ProcessStartInfo(a.Path) { UseShellExecute = true, Verb = "runas" });
            else
                Process.Start(new ProcessStartInfo("explorer.exe", "\"shell:AppsFolder\\" + a.Id + "\"") { UseShellExecute = false });
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            Log.Write("start: " + e.Message);
        }
    }
}
